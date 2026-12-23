namespace Ashes.Semantics;

// `longest(if length(x) > length(best) then x else if .. then best + "+" else best)(rest)`: every arm
// of the join is counted, one owns its value and another is the loop's own parameter as it was read.
// The join counts as owned, so the back edge released the parameter it had just handed on, and an
// exit the parameter its result held. The general contract retains such an arm when it normalizes
// the join (NormalizeMixedJoinArms); a loop slot is counted without the contract too, in code a
// parallel worker may run and in a program some handler of which can leave a post that owns nothing.
// There the arm alone takes its reference and the other arms are left as they are. A placed slot's
// value is counted, so nothing is copied for an accumulator handed on
// (GRC_NO_PARAMETERARMOUTSIDECONTRACT).
public sealed partial class Lowering
{
    private bool RetainParameterArmsOutsideContract(List<JoinArm> arms, TypeRef resultType)
    {
        List<JoinArm> reaching = arms.FindAll(ReachesJoin);
        if (Environment.GetEnvironmentVariable("GRC_NO_PARAMETERARMOUTSIDECONTRACT") is not null
            || _inCoroutineBody
            || reaching.Count < 2
            || reaching.Any(arm => arm.Store is null)
            || !reaching.All(IsReferenceCountedJoinArm)
            || !OwnedArmBesideBorrowedParameter(reaching)
            || CanArenaReset(resultType)
            || ContainsUnresolvedLayoutType(resultType, []))
        {
            return false;
        }

        foreach (JoinArm arm in reaching)
        {
            if (!IsOwnedJoinArm(arm))
            {
                _ = ReplaceJoinArmStore(arm.Store!, source => EmitReferenceOrCopy(
                    source,
                    () => EmitRuntimeManagedTcoDeepCopyByCopy(source, resultType, releaseAdtSourceChildren: false, sourceExpression: null)));
            }
        }

        return true;
    }

    // An arm every exit of which calls the loop again (`else let next = .. in go(i - 1)(next)`) hands
    // the join nothing, though the value standing for it is read back through the let as an owned one.
    private bool ReachesJoin(JoinArm arm)
    {
        if (arm.Body is not { } body || _tcoCtx is not { } tco)
        {
            return true;
        }

        List<Ashes.Frontend.Expr> exits = [];
        CollectLoopExitLeaves(body, tco.SelfName, exits, 0);
        return exits.Count > 0;
    }
}
