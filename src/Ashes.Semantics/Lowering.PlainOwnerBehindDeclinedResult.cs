namespace Ashes.Semantics;

/// <summary>
/// A plain call result an arena result with a declined closure inside borrows. In
/// <c>two n = Jobs(churn(n)([])) :: []</c> the list <c>churn</c> returned is counted and sits in an
/// owned slot of <c>two</c>, and the arena cell answered over it points into it. The caller asks for
/// the owners behind such a result by its type (BorrowsOwnersBehindDeclinedClosure), but the
/// function answered only with owners of a contract type, so a list of strings stayed in its slot and
/// nobody released it. Such a slot is handed over as any other plain slot is, as a list of its one
/// value (<c>GRC_NO_PLAINOWNERBEHINDDECLINEDRESULT</c>).
/// </summary>
public sealed partial class Lowering
{
    private static bool PlainOwnerBehindDeclinedResultEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_PLAINOWNERBEHINDDECLINEDRESULT") is null;

    private bool IsPlainOwnerBehindDeclinedResult(GeneralRcOwnedSlot owned, TypeRef resultType)
        => PlainOwnerBehindDeclinedResultEnabled
            && IsPlainSlotBehindArenaResult(owned)
            && IsKeptOwnerReleasableType(owned.Type)
            && BorrowsOwnersBehindDeclinedClosure(resultType);
}
