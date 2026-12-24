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

    // The slots keeping the reference an arena cell's name took of a value the cell reads, by the
    // body they belong to.
    private readonly HashSet<(List<IrInst> Body, int Slot)> _aliasOwnerSlots = [];

    // `let t = str(n) in let o = Some(t) in (Some(mkSome(o)), n) :: built(n - 1)`: the closure captures
    // the arena cell `o`, and the call took a reference to the text the cell reads. Its slot is
    // marked with the cell, which the result reaches, and a marked slot was no plain one: the return
    // left the text to nobody. At the return the mark has done its work, and the slot goes to the
    // caller as the slot of a value the function owns does (GRC_NO_ALIASOWNERBEHINDDECLINEDRESULT).
    private bool IsAliasOwnerBehindDeclinedResult(GeneralRcOwnedSlot owned, TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_ALIASOWNERBEHINDDECLINEDRESULT") is null
            && _aliasOwnerSlots.Contains((_inst, owned.Slot))
            && IsPlainOwnerBehindDeclinedResult(owned with { AliasTemp = -1 }, resultType);
}
