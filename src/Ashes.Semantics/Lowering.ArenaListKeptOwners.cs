using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// `let g ts = let inner y = bump(y)(3) in inner(pick(ts)) :: ts`: the list is of a type outside the
/// contract, so the cell is an arena cell, which owns nothing, and the counted value at its head
/// waits in an owned slot the return cannot release behind a result that reaches it. So does
/// `first(ts)(none) :: []`, whose slot holds the counted copy of an argument the callee may return.
/// Such a slot goes to a caller that asks, as the owners behind any other arena result do: the
/// function gets a contract where its return is lowered, the callers lowered after it ask, and each
/// keeps the bag until its own return or hands it on with a result that reaches the list
/// (<c>GRC_NO_ARENALISTKEPTOWNERS</c>).
/// </summary>
public sealed partial class Lowering
{
    private static bool ArenaListKeptOwnersEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_ARENALISTKEPTOWNERS") is null;

    // A list the contract does not govern and the arena has no copy for: returned as it was built.
    private bool ReturnsArenaListBehindOwners(TypeRef resultType)
        => ArenaListKeptOwnersEnabled
            && UnifiedKeptOwnersEnabled
            && Prune(resultType) is TypeRef.TList list
            && !IsGeneralRcValueType(list)
            && GetCallCopyOutKind(list, out _, out _) == CopyOutKind.None
            && !ContainsUnresolvedLayoutType(list, []);

    // Such a function defined inside another one and called from a third (`let run n = totals(onto(n)
    // (ts))(0)` beside a local `onto`) reaches its caller as a capture without a name: the caller asks
    // for owners of any type (GRC_NO_UNNAMEDARENALISTOWNERS).
    private KeptOwnerContract? UnnamedArenaListContract(Expr rootExpr, TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_UNNAMEDARENALISTOWNERS") is null
            && ErasedKeptOwnerEnabled
            && KeptOwnerHandOverEnabled
            && GeneralRcEnabled
            && !_inCoroutineBody
            && ReturnsArenaListBehindOwners(resultType)
            && !TryResolveKnownFunctionLabel(rootExpr, out _)
                ? ErasedKeptOwnerContract
                : null;

    // A loop whose rounds put such calls' results into the list it answers (`built(i - 1)(onto(i)
    // (ts))`) has received a bag a round, all on one list: that goes to the loop's own caller. The
    // loop's other slots hold one round's value and stay where they are.
    private bool HandsBagsOnBehindLoopsArenaList(TypeRef resultType, List<GeneralRcOwnedSlot> kept, bool inLoop)
        => inLoop
            && Environment.GetEnvironmentVariable("GRC_NO_UNNAMEDARENALISTOWNERS") is null
            && ReturnsArenaListBehindOwners(resultType)
            && !HoldsClosuresInSight(resultType)
            && kept.Exists(IsReceivedKeptOwnerBag);

    private List<GeneralRcOwnedSlot> BagsAloneBehindLoopsArenaList(TypeRef resultType, List<GeneralRcOwnedSlot> kept, bool inLoop)
        => HandsBagsOnBehindLoopsArenaList(resultType, kept, inLoop) && !ResultHandsKeptOwnersOver(resultType)
            ? [.. kept.Where(IsReceivedKeptOwnerBag)]
            : kept;

    private bool IsPlainOwnerBehindArenaList(GeneralRcOwnedSlot owned, TypeRef resultType)
        => IsPlainSlotBehindArenaResult(owned)
            && IsKeptOwnerReleasableType(owned.Type)
            && ReturnsArenaListBehindOwners(resultType);
}
