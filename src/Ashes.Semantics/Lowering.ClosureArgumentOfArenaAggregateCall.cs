using Ashes.Frontend;

namespace Ashes.Semantics;

// A counted closure handed to a call whose result is, or is an aggregate of, a closure type the closure
// data gate declines (`retn(mk(2))(1)` with `retn (g) (n) = [g, mk(n)]`): the result stays in the arena
// and may hold the argument as it is, so the caller could release neither a fresh closure nor the
// let it read the closure from, and kept it for the rest of the program. The call is handed the
// closure's arena copy, running the twin of its label (Lowering.ArenaClosureTwin.cs), as an argument
// of any other type is (CopyArgumentKeptByDeclinedClosureResult): a fresh closure is released
// behind the copy, and a let's owner is released at the end of its scope. A closure whose label has
// no copy is passed as before. A call returning a function (`overClosure(overString(text))`) takes the
// copy of a fresh closure only: it is copied while it is counted, and the arena closure wrapping it is
// not copied again, so a chain copies each link once. A let's closure wrapped at every step of a loop
// is left to its owner (GRC_NO_CLOSUREARGUMENTOFARENAAGGREGATECALL).
public sealed partial class Lowering
{
    private static bool ClosureArgumentOfArenaAggregateCallEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CLOSUREARGUMENTOFARENAAGGREGATECALL") is null;

    private bool TryCopyClosureArgumentOfArenaAggregateCall(Expr argument, int argumentTemp, TypeRef argumentType, (TypeRef Type, bool PartialApplication) result, out int copyTemp)
    {
        TypeRef finalResultType = result.Type;
        copyTemp = argumentTemp;
        if (!ClosureArgumentOfArenaAggregateCallEnabled
            || !ArenaClosureOwnerKeptEnabled
            || !ArenaClosureTwinEnabled
            || !GeneralRcEnabled
            || _inCoroutineBody
            || _collectInferredTraitElaboration
            || _closureLabelFacts is null
            || Prune(finalResultType) is TypeRef.TFun && (argument is Expr.Var || result.PartialApplication)
            || !ResultIsKnownToHoldClosure(finalResultType)
            || CountedResultOwnsItsClosures(finalResultType, new HashSet<string>(StringComparer.Ordinal)))
        {
            return false;
        }

        if (argument is not Expr.Var)
        {
            if (!IsFreshRuntimeArgument(argument, argumentTemp)
                || IsDeclinedFreshClosureElement(CreateLoweredValue(argumentTemp, argumentType)) is not { } fresh)
            {
                return false;
            }

            copyTemp = EmitFreshClosureArenaCopy(argumentTemp, fresh, demoted: true);
            return true;
        }

        if (CopiedTupleClosureType(argument) is not { } closureType || IsClosureTypeAdmitted(closureType))
        {
            return false;
        }

        copyTemp = EmitDemotedClosureArenaCopy(argumentTemp, closureType);
        _arenaCopiedClosureArguments.Add(argument);
        return true;
    }
}
