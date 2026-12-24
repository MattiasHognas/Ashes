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

    // In a loop with a closure parameter of the result's type the result may be the next iteration's
    // value (`let next = same(mk(i)) in .. go(i - 1)(next)`). The loop holds that parameter counted: a
    // counted closure is retained at the back edge, and an arena one copied, which is sound only when
    // its environment has a normalizer. An arena copy made here has none to offer: it was copied word
    // for word, and its captures went with the iteration's arena (GRC_NO_LOOPCLOSURESUCCESSORKEPTCOUNTED).
    private bool MayBeLoopClosureSuccessor(TypeRef resultType)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_LOOPCLOSURESUCCESSORKEPTCOUNTED") is not null
            || (_tcoCtx ?? _generalRcBackEdgeLoop) is not { } loop)
        {
            return false;
        }

        string result = Pretty(ResolveTypeDeep(resultType));
        return loop.ParamTypes.Values.Any(type => ResolveTypeDeep(type) switch
        {
            TypeRef.TVar => true,
            TypeRef.TFun function => HasFreeTypeVariables(function) || string.Equals(Pretty(function), result, StringComparison.Ordinal),
            _ => false,
        });
    }

    // A task (`step(i)(mk(i))` with `step i st = async(..)`) lives in the arena whatever it answers, and
    // its frame holds the arguments its body reads: the type names no closure, the frame does. A fresh
    // closure of a declined type handed to such a call had no owner (GRC_NO_CLOSUREARGUMENTOFTASKCALL).
    private bool IsTaskOverItsArguments(TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_CLOSUREARGUMENTOFTASKCALL") is null
            && Prune(resultType) is TypeRef.TNamedType { Symbol.Name: "Task" };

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
            || Prune(finalResultType) is TypeRef.TFun && (argument is Expr.Var || result.PartialApplication || MayBeLoopClosureSuccessor(finalResultType))
            || (!(argument is not Expr.Var && IsTaskOverItsArguments(finalResultType))
                && (!ResultIsKnownToHoldClosure(finalResultType)
                    || CountedResultOwnsItsClosures(finalResultType, new HashSet<string>(StringComparer.Ordinal)))))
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

        // A closure with no copy to make (it shares its list with another value: one matched out of
        // the last call's tuple, `match lp(n)(s)(s) with | (f, g) -> lp(n)(g)(f)`) is handed over with
        // a reference of its own, which the call's arena result may hold: it is kept until nothing
        // this function returns reaches the argument (GRC_NO_DEMOTEDARGUMENTKEPTOWNER).
        copyTemp = EmitDemotedClosureArenaCopy(
            argumentTemp,
            closureType,
            Environment.GetEnvironmentVariable("GRC_NO_DEMOTEDARGUMENTKEPTOWNER") is null ? DemotedClosureIsItsOwnHolder : -1);
        _arenaCopiedClosureArguments.Add(argument);
        return true;
    }
}
