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

    private void ReleaseLiteralHeadsBehindCopy(int sourceTemp)
    {
        if (!_literalHeadOwnersByBody.TryGetValue(_inst, out Dictionary<int, List<GeneralRcOwnedSlot>>? literals)
            || !literals.Remove(sourceTemp, out List<GeneralRcOwnedSlot>? owners))
        {
            return;
        }

        EmitGeneralRcOwnedSlotDrops(owners);
    }
}
