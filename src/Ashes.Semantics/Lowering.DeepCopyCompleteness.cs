using System.Diagnostics;

namespace Ashes.Semantics;

/// <summary>
/// Whether <see cref="EmitDeepCopy"/> really copies a value of a type. Where it cannot, it returns a
/// shallow copy (a closure's cell over the same environment) or the value itself (a big integer, a
/// type variable, a resource, a list whose element the list copiers do not reach), so a rule that
/// releases the original, or stops retaining it, on the strength of the copy frees what the "copy"
/// still names. Every such rule asks this predicate, or one stricter than it, first.
/// </summary>
public sealed partial class Lowering
{
    // Mirrors the emitters branch by branch: strings and bytes are copied out, a tuple element by
    // element, a list only by one of EmitListDeepCopy's copying branches, and a named type by its
    // synthesized copier, which copies a field of a type already being copied through that type's
    // registered copier and any other field by its own deep copy.
    // Set while the question is asked for a value whose resources move along with the copy: a socket
    // and a file are one word each, which names no memory.
    private bool _deepCopyMovesDescriptors;

    private bool EmitDeepCopyIsComplete(TypeRef type)
        => DeepCopyCompleteAt(type, new HashSet<string>(StringComparer.Ordinal));

    private bool DeepCopyCompleteAt(TypeRef type, HashSet<string> path)
    {
        TypeRef pruned = DeepCopyRepresentation(type);
        if (pruned is TypeRef.TNamedType { Symbol.IsZeroCost: true })
        {
            return false;
        }

        if (CanArenaReset(pruned))
        {
            return true;
        }

        return pruned switch
        {
            TypeRef.TStr or TypeRef.TBytes => true,
            TypeRef.TTuple tuple => tuple.Elements.All(element => DeepCopyCompleteAt(element, path)),
            TypeRef.TList list => ListDeepCopyCopiesEveryCell(DeepCopyRepresentation(list.Element)),
            TypeRef.TNamedType { Symbol.Name: "Socket" or "FileHandle" } => _deepCopyMovesDescriptors,
            TypeRef.TNamedType named when !BuiltinRegistry.IsResourceTypeName(named.Symbol.Name) => AdtDeepCopyCompleteAt(named, path),
            _ => false,
        };
    }

    // A zero-cost type is represented as its payload, so the deep copy copies the payload; a named
    // type's copier would read the payload as a constructor cell (GRC_NO_ZEROCOSTDEEPCOPY).
    private TypeRef DeepCopyRepresentation(TypeRef type)
        => Environment.GetEnvironmentVariable("GRC_NO_ZEROCOSTDEEPCOPY") is null
            ? EraseZeroCostTypeRepresentation(type)
            : Prune(type);

    // The branches of EmitListDeepCopy that copy every cell and every head; any other element
    // leaves the list itself.
    private bool ListDeepCopyCopiesEveryCell(TypeRef element)
        => CanArenaReset(element)
            || element is TypeRef.TStr
            || element is TypeRef.TList inner && CanArenaReset(Prune(inner.Element))
            || IsDeepCopyOutSafeType(element) && DeepCopyCompleteAt(element, new HashSet<string>(StringComparer.Ordinal));

    private bool AdtDeepCopyCompleteAt(TypeRef.TNamedType named, HashSet<string> path)
    {
        TypeSymbol symbol = named.Symbol;
        if (symbol.Constructors.Count == 0 || IsNonRegularRecursiveType(named))
        {
            return false;
        }

        if (!path.Add(Pretty(named)))
        {
            return true;
        }

        Dictionary<TypeParameterSymbol, TypeRef>? typeParamMap = null;
        if (symbol.TypeParameters.Count > 0 && named.TypeArgs.Count == symbol.TypeParameters.Count)
        {
            typeParamMap = [];
            for (int index = 0; index < symbol.TypeParameters.Count; index++)
            {
                typeParamMap[symbol.TypeParameters[index]] = named.TypeArgs[index];
            }
        }

        bool complete = symbol.Constructors.All(constructor => constructor.ParameterTypes.All(field =>
            DeepCopyCompleteAt(ResolveFieldType(field, typeParamMap), path)));
        path.Remove(Pretty(named));
        return complete;
    }

    // The deep copy a rule stores in place of a value whose reference it then releases or no longer
    // takes: the rule must have proven the copy complete.
    private int EmitDeepCopyBehindRelease(
        int temp,
        TypeRef type,
        IrInst.CopyOutPurpose purpose = IrInst.CopyOutPurpose.IndependentClone)
    {
        Debug.Assert(EmitDeepCopyIsComplete(type), $"A released value's deep copy of {Pretty(type)} would share it.");
        return EmitDeepCopy(temp, type, purpose);
    }
}
