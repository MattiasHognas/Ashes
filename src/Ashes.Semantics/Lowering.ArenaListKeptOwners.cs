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

    private bool IsPlainOwnerBehindArenaList(GeneralRcOwnedSlot owned, TypeRef resultType)
        => IsPlainSlotBehindArenaResult(owned)
            && IsKeptOwnerReleasableType(owned.Type)
            && ReturnsArenaListBehindOwners(resultType);
}
