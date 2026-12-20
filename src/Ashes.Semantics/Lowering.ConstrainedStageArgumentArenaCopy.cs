using Ashes.Frontend;

namespace Ashes.Semantics;

// A fresh reference-counted argument of a constrained call whose result can hold a closure: the
// closure the evidence chain returns may capture the argument, and a copy of that closure made later
// may share its captures word for word (a type-variable or self capture, a captured closure without
// a normalizer), so no release of the counted argument behind such a copy is sound, and the owned
// slot it was handed over to kept it for good. The caller passes the stage an arena deep copy
// instead and releases the counted argument before the call: the closure keeps the arena lifetime
// with everything it reads, as a closure the closure data gate declined does
// (GRC_NO_CONSTRAINEDSTAGEARGUMENTARENACOPY). A value whose deep copy would share anything with
// the original (a closure, a big integer, a resource) keeps the hand-over. The callee's ownership
// summary is not asked whether its result reaches the argument: a closure capturing a parameter
// it only compares through evidence is not counted as reaching it.
public sealed partial class Lowering
{
    private static bool ConstrainedStageArgumentArenaCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CONSTRAINEDSTAGEARGUMENTARENACOPY") is null;

    private int CopyArgumentOfConstrainedStageIntoArena(
        Expr argument,
        int argumentTemp,
        TypeRef loweredType,
        TypeRef.TFun stage,
        int remainingArguments)
    {
        TypeRef argumentType = Prune(loweredType);
        if (!ConstrainedStageArgumentArenaCopyEnabled
            || !GeneralRcEnabled
            || _inCoroutineBody
            || !IsFreshRuntimeArgument(argument, argumentTemp)
            || !ArenaDeepCopyCoversValue(argumentType)
            || !ResultTypeMayHoldClosure(FinalCallResultType(stage, remainingArguments), new HashSet<string>(StringComparer.Ordinal)))
        {
            return argumentTemp;
        }

        int arenaCopyTemp = EmitDeepCopyBehindRelease(argumentTemp, argumentType);
        EmitRuntimeManagedChildDrop(argumentTemp, argumentType);
        return arenaCopyTemp;
    }

    // A result type that holds a closure as itself or in one of its parts; an unresolved type
    // variable is not taken to.
    private bool ResultTypeMayHoldClosure(TypeRef type, HashSet<string> visiting)
        => Prune(type) switch
        {
            TypeRef.TFun => true,
            TypeRef.TList list => ResultTypeMayHoldClosure(list.Element, visiting),
            TypeRef.TTuple tuple => tuple.Elements.Any(element => ResultTypeMayHoldClosure(element, visiting)),
            TypeRef.TNamedType named => !ContainsUnresolvedLayoutType(named, [])
                && visiting.Add(Pretty(named))
                && !ResultCopyHoldsNoClosure(named, new HashSet<string>(StringComparer.Ordinal)),
            _ => false,
        };
}
