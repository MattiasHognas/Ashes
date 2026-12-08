using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A let owner an arena closure reads (a closure literal that captured it without taking it over,
    // or a closure a call returned from it as an argument) stays unreleased at the end of the let when
    // the let's value can hold a closure: the closure may outlive the let and read the owner later. A
    // closure that took the owner over moved it already, and a closure copied onto the
    // reference-counted heap holds references of its own; any other arena closure keeps the arena
    // lifetime, so the owner is kept for the rest of the program (GRC_NO_ARENACLOSUREOWNERKEPT).
    private static bool ArenaClosureOwnerKeptEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ARENACLOSUREOWNERKEPT") is null;

    private static void NoteArenaClosureBorrow(OwnershipInfo? owned)
    {
        if (ArenaClosureOwnerKeptEnabled
            && owned is { RuntimeManaged: true, IsResource: false, IsResourceBearing: false, IsDropped: false })
        {
            owned.BorrowedByArenaClosure = true;
        }
    }

    // A call whose result can hold an arena closure may have built it over a variable argument.
    private void NoteCallResultClosureBorrows(List<Expr> arguments, int resultTemp, TypeRef resultType)
    {
        if (!ArenaClosureOwnerKeptEnabled
            || ResultCopyHoldsNoClosure(resultType, new HashSet<string>(StringComparer.Ordinal))
            || (Prune(resultType) is TypeRef.TFun && IsRuntimeManagedResultTemp(resultTemp)))
        {
            return;
        }

        foreach (Expr argument in arguments)
        {
            if (argument is Expr.Var variable)
            {
                NoteArenaClosureBorrow(LookupOwnedValue(variable.Name));
            }
        }
    }

    private void KeepOwnerBorrowedByEscapingArenaClosure(string name, (int Temp, TypeRef Type) result)
    {
        if (!ArenaClosureOwnerKeptEnabled
            || LookupOwnedValue(name) is not { BorrowedByArenaClosure: true, ReleaseKind: ResourceReleaseKind.None } owner
            || (IsRuntimeManagedResultTemp(result.Temp)
                && (Prune(result.Type) is TypeRef.TFun || CountedResultOwnsItsClosures(result.Type, new HashSet<string>(StringComparer.Ordinal))))
            || ResultCopyHoldsNoClosure(result.Type, new HashSet<string>(StringComparer.Ordinal)))
        {
            return;
        }

        owner.ReleaseKind = ResourceReleaseKind.Moved;
    }
}

public sealed partial class Lowering
{
    // A captured top-level function with an empty environment is a code pointer the closure never
    // owns: a closure capturing it still qualifies for the counted heap, so its environment can take
    // the let owners it reads over (GRC_NO_EMPTYENVFUNCTIONCAPTUREOWNS).
    private bool IsEmptyEnvironmentFunctionCapture(string name, OwnershipInfo owned)
        => Environment.GetEnvironmentVariable("GRC_NO_EMPTYENVFUNCTIONCAPTUREOWNS") is null
            && IsFunctionOwnership(owned)
            && !owned.IsResource
            && !owned.IsResourceBearing
            && Lookup(name) is not Binding.Self
            && TryResolveKnownFunctionLabel(name, out string label)
            && _closureLayoutsByLabel.TryGetValue(label, out var layout)
            && layout.Captures.Count == 0
            && layout.Records == 0;
}

public sealed partial class Lowering
{
    // A counted value holds a closure only of a type admitted to counted data, whose copy onto the
    // counted heap gave the closure references of its own to what it captured: such a value no longer
    // reads the let's owner. A type variable or a declined closure type may still hold a borrow.
    private bool CountedResultOwnsItsClosures(TypeRef type, HashSet<string> visiting)
        => Prune(type) switch
        {
            TypeRef.TFun function => IsClosureDataAdmissible(function),
            TypeRef.TInt or TypeRef.TUInt or TypeRef.TFloat or TypeRef.TRune or TypeRef.TBool => true,
            TypeRef.TStr or TypeRef.TBytes or TypeRef.TBigInt => true,
            TypeRef.TList list => CountedResultOwnsItsClosures(list.Element, visiting),
            TypeRef.TTuple tuple => tuple.Elements.All(element => CountedResultOwnsItsClosures(element, visiting)),
            TypeRef.TNamedType named => !BuiltinRegistry.IsResourceTypeName(named.Symbol.Name)
                && (!visiting.Add(Pretty(named))
                    || named.Symbol.Constructors.All(constructor => Enumerable.Range(0, constructor.Arity).All(index =>
                        CountedResultOwnsItsClosures(InstantiateConstructorParameterType(constructor, index, named), visiting)))),
            _ => false,
        };
}
