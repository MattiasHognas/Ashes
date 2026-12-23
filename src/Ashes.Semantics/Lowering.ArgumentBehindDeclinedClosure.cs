namespace Ashes.Semantics;

// An argument no name holds, consumed by a call whose result holds a closure of a declined type
// (`held(join(""))(churn(3)([]))`, `held` returning `Some` of a closure over a list it made of the
// argument's strings). The result is an arena value the caller does not copy, so it may read the
// argument's parts, and the caller released the argument's cells alone: the strings in them were left
// to nobody. The argument is kept whole until the result is used up, as for a result of a non-regular
// type (Lowering.ArgumentBehindArenaResult.cs): until the function returns, or in a loop that hands
// nothing of a round on, until the back edge (GRC_NO_ARGUMENTBEHINDDECLINEDCLOSURE).
public sealed partial class Lowering
{
    private static bool ArgumentBehindDeclinedClosureEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ARGUMENTBEHINDDECLINEDCLOSURE") is null;

    private bool KeepsArgumentBehindDeclinedClosure(int temp, TypeRef valueType, TypeRef? resultType)
    {
        if (!ArgumentBehindDeclinedClosureEnabled
            || !GeneralRcEnabled
            || _inCoroutineBody
            || resultType is null
            || _finishingCallResultTemp < 0
            || !(ReadsArgumentThroughArenaHolders(resultType) || (BorrowsOwnersBehindDeclinedClosure(resultType) && !IsMixedHolderResult(resultType)))
            || HasFreeTypeVariables(valueType)
            || ContainsUnresolvedLayoutType(valueType, [])
            || Prune(valueType) is not TypeRef.TList)
        {
            return false;
        }

        KeepOwnerBehindArenaValue(temp, valueType, _finishingCallResultTemp);
        if (LoopHandsOnOnlySelfOwningValues())
        {
            GeneralRcOwnedSlot kept = _generalRcOwnedSlots[^1];
            _generalRcOwnedSlots.RemoveAt(_generalRcOwnedSlots.Count - 1);
            _ = RegisterGeneralRcOwnedSlot(kept.Slot, kept.Type);
            _generalRcOwnedSlots[^1] = _generalRcOwnedSlots[^1] with { HandedOwnersOf = kept.HandedOwnersOf };
        }

        return true;
    }

    // A list, a tuple or a constructor of cells of a type with such a closure beside counted fields
    // (`match c with | x :: rest -> [Cell(rest)]`, `Cell(List(Str)) | Fn(Int -> Int)`) stays in the
    // arena too, and its cells may read the argument's own cells, not only their heads: released
    // alone they were read freed. A value of such a type on its own may come back counted and is
    // asked for whole (GRC_NO_ARGUMENTBEHINDARENAHOLDERS).
    private bool ReadsArgumentThroughArenaHolders(TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_ARGUMENTBEHINDARENAHOLDERS") is null
            && !RequestsClosureHolderResult(resultType)
            && (BorrowsOwnersAsHolderList(resultType) || IsMixedHolderResult(resultType) || IsRecordHoldingClosure(resultType));
}
