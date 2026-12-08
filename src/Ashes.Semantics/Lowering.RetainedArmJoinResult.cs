namespace Ashes.Semantics;

// A match arm returning a pattern binding retains it and releases the pattern owner's reference
// (`| (_, entries) -> entries` out of a loop's tuple parameter), so its join holds a reference of
// its own as a join of retains does, and so does an if whose branch returns such a join
// (GRC_NO_RETAINEDOWNERJOIN). A function returning one of the contract's types hands that
// reference over as it is (GRC_NO_RETAINEDJOINRESULT): retained again at the return as a borrowed
// value, the result kept a reference nobody released once the loop's exit had released its
// parameters.
public sealed partial class Lowering
{
    private static bool RetainedOwnerJoinRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_RETAINEDOWNERJOIN") is null;

    private static bool RetainedArmJoinResultRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_RETAINEDJOINRESULT") is null;

    private bool HandsOverRetainedOwnerReference(JoinArm arm, int source)
        => RetainedOwnerJoinRuleEnabled && (IsRetainedPatternOwnerArm(arm) || IsRetainedArmJoinTemp(source));

    private bool KeepsRetainedArmJoinResult(int bodyTemp)
        => RetainedArmJoinResultRuleEnabled && IsRetainedArmJoinTemp(bodyTemp);
}
