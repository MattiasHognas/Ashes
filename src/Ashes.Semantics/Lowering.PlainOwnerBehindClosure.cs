namespace Ashes.Semantics;

// The unnamed argument of a call returning a closure of a declined type, itself an argument of the
// call that makes the function's result (`beside(delayList(churn(2)([])))(n)`), waits in a plain
// owned slot, since the closure reads it. A result reaching it keeps the slot from release, and the
// hand-over of the owners behind such a result took only slots of the general contract's types: a
// list of strings was left to nobody. Any value a release by type releases is handed over. A user
// type that may itself be the counted value in a slot is left to its own rule
// (IsMixedHolderResult) (GRC_NO_PLAINOWNERBEHINDCLOSURE).
public sealed partial class Lowering
{
    private bool IsPlainOwnerBehindDeclinedClosure(GeneralRcOwnedSlot owned, TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_PLAINOWNERBEHINDCLOSURE") is null
            && !owned.Predecessor
            && IsPlainSlotBehindArenaResult(owned)
            && IsPlainOwnedValueSlot(owned)
            && BorrowsOwnersBehindDeclinedClosure(resultType)
            && !IsMixedHolderResult(resultType);
}
