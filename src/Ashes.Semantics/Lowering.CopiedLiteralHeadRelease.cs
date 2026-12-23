namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A list literal left in the arena keeps each fresh reference-counted head in an owned slot
    // (KeepArenaListLiteralFreshHeadOwned), released only at the function's return. When the literal
    // is handed straight to a consumer that copies it (EmitReferenceOrCopy), the copy takes
    // references of its own, so the heads are released right behind the copy instead: in a loop,
    // the slot would otherwise be overwritten by the next iteration's head
    // (GRC_NO_COPIEDLITERALHEADRELEASE).
    private static bool CopiedLiteralHeadReleaseRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_COPIEDLITERALHEADRELEASE") is null;

    private readonly List<GeneralRcOwnedSlot> _pendingLiteralHeadOwners = [];

    private readonly Dictionary<List<IrInst>, Dictionary<int, List<GeneralRcOwnedSlot>>> _literalHeadOwnersByBody =
        new(ReferenceEqualityComparer.Instance);

    private void NotePendingLiteralHeadOwner(GeneralRcOwnedSlot owned)
    {
        if (CopiedLiteralHeadReleaseRuleEnabled)
        {
            _pendingLiteralHeadOwners.Add(owned);
        }
    }

    // The literal just lowered into listTemp owns the heads noted since pendingStart.
    private void ClaimLiteralHeadOwners(int pendingStart, int listTemp)
    {
        if (_pendingLiteralHeadOwners.Count <= pendingStart)
        {
            return;
        }

        List<GeneralRcOwnedSlot> owners = _pendingLiteralHeadOwners.GetRange(pendingStart, _pendingLiteralHeadOwners.Count - pendingStart);
        _pendingLiteralHeadOwners.RemoveRange(pendingStart, owners.Count);
        if (!_literalHeadOwnersByBody.TryGetValue(_inst, out Dictionary<int, List<GeneralRcOwnedSlot>>? literals))
        {
            literals = [];
            _literalHeadOwnersByBody[_inst] = literals;
        }

        literals[listTemp] = owners;
    }

    // The function a join arm's store is being rewritten in, while its normalization is lowered into
    // a list of its own: the owners noted for the arm's value are that function's.
    private List<IrInst>? _armStoreFunction;

    private void ReleaseLiteralHeadsBehindCopy(int sourceTemp)
    {
        List<IrInst> body = _armStoreFunction is { } function && Environment.GetEnvironmentVariable("GRC_NO_COPIEDCELLTAILRELEASE") is null
            ? function
            : _inst;
        if (!_literalHeadOwnersByBody.TryGetValue(body, out Dictionary<int, List<GeneralRcOwnedSlot>>? literals)
            || !literals.Remove(sourceTemp, out List<GeneralRcOwnedSlot>? owners))
        {
            return;
        }

        EmitGeneralRcOwnedSlotDrops(owners);
    }

    // An escaping arena cons cell keeps the retain of its counted tail in an owned slot the same
    // way (`p :: js` as an arm's value, `js` a part of a matched call result). When the cell itself
    // is what a copying consumer reads, the copy holds the tail's cells by references of its own,
    // and the retain is released behind it: in a loop the next round's retain would overwrite the
    // slot (GRC_NO_COPIEDCELLTAILRELEASE).
    private GeneralRcOwnedSlot? _pendingCellTailOwner;

    private void NotePendingCellTailOwner(GeneralRcOwnedSlot owned)
    {
        if (CopiedLiteralHeadReleaseRuleEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_COPIEDCELLTAILRELEASE") is null)
        {
            _pendingCellTailOwner = owned;
        }
    }

    // The cell just built into cellTemp holds the tail whose retain was noted for it. Answers the cell.
    private int ClaimCellTailOwner(int cellTemp)
    {
        List<GeneralRcOwnedSlot> owners = [.. _pendingCellAliasOwners];
        _pendingCellAliasOwners.Clear();
        if (_pendingCellTailOwner is { } owner)
        {
            owners.Add(owner);
            _pendingCellTailOwner = null;
        }

        if (owners.Count == 0)
        {
            return cellTemp;
        }

        if (!_literalHeadOwnersByBody.TryGetValue(_inst, out Dictionary<int, List<GeneralRcOwnedSlot>>? literals))
        {
            literals = [];
            _literalHeadOwnersByBody[_inst] = literals;
        }

        literals[cellTemp] = owners;
        return cellTemp;
    }

    // A cell over a let's list left in the arena (`let p = tx(i) in let x = [p, p] in .. tx(i + 7) ::
    // x`) retains each owner the list borrows, once for every word that names it, into owned slots
    // of their own. A copying consumer of the cell (a join that normalizes the arm's value for a
    // counted loop parameter) holds the texts by references of its own, and the back edge keeps
    // such a slot for a successor that reaches the list, so the references were released by
    // nothing. They are the cell's, released behind its copy like its tail's retain; a cell no
    // consumer copies keeps them as before (GRC_NO_COPIEDCELLALIASOWNERRELEASE).
    private readonly List<GeneralRcOwnedSlot> _pendingCellAliasOwners = [];

    private bool _notingCellTailAliasOwners;

    private void NotePendingCellAliasOwner(GeneralRcOwnedSlot owned)
    {
        if (_notingCellTailAliasOwners
            && CopiedLiteralHeadReleaseRuleEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_COPIEDCELLTAILRELEASE") is null
            && Environment.GetEnvironmentVariable("GRC_NO_COPIEDCELLALIASOWNERRELEASE") is null)
        {
            _pendingCellAliasOwners.Add(owned);
        }
    }
}
