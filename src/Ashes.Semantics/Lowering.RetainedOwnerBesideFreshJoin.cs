namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool RetainedOwnerBesideFreshJoinRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_RETAINEDOWNERBESIDEFRESHJOIN") is null;

    // A match every arm of which reaches its join handing over a reference of its own, at least one
    // by retaining the pattern binding of a loop parameter it returns (`| Some(found) -> found`
    // beside `| None -> compute(temps)`), owns its value: the join is reference-counted and fresh, so
    // the `let` it is bound to releases it. The retained arm's value is left as it is when the
    // result type has no scope copy-out (a list of lists, a list of strings), so the arm never
    // carried the reference-counted fact such a copy gives it; the join was taken as an arena value
    // and neither arm's reference was ever released. With an arm that never reaches the join the
    // same holds already (ReachingArmsAllNewlyProduced).
    private bool RetainedOwnerBesideFreshArms(IReadOnlyList<JoinArm> arms)
    {
        if (!RetainedOwnerBesideFreshJoinRuleEnabled || !GeneralRcEnabled)
        {
            return false;
        }

        List<JoinArm> reaching = arms.Where(arm => !IsOwnershipNeutralArm(arm)).ToList();
        return reaching.Count > 1
            && reaching.Any(IsRetainedPatternOwnerArm)
            && reaching.All(arm => !BorrowsLoopParameter(arm)
                && arm.Store is { } store
                && (IsRetainedPatternOwnerArm(arm) || (arm.Owned && IsNewlyProducedRcTemp(store.Source))));
    }
}
