namespace Ashes.Semantics;

/// <summary>
/// One predicate for both sides of the kept-owner hand-over (Lowering.KeptOwnerHandOver.cs): the
/// function that returns an arena value borrowing counted values it owns, and the caller that asks
/// for those owners. A caller asks exactly when the static type of its call's result satisfies the
/// predicate, and a function answers exactly when its own result type does, so no function keeps
/// owners for a caller that never asks and no caller releases a value an unasked result still
/// borrows. The answer is always the same request cell's second word; a caller that cannot name the
/// function receives the erased owner (Lowering.ErasedKeptOwner.cs)
/// (<c>GRC_NO_UNIFIEDKEPTOWNERS</c>).
/// </summary>
public sealed partial class Lowering
{
    private static bool UnifiedKeptOwnersEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_UNIFIEDKEPTOWNERS") is null;

    // A list of cells of a type with a function field: a loop's accumulator of such cells stays in
    // the arena, and a cell it holds may be a counted value that shares cells with another (one new
    // cell over a list the loop keeps), which no copy may take and whose owner is a slot of the
    // loop. A tuple holding such a cell, and a value of a non-regular type, answer through the
    // older predicates of ResultHandsKeptOwnersOver; this one adds only what they leave out.
    private bool BorrowsOwnersAsHolderList(TypeRef resultType)
        => UnifiedKeptOwnersEnabled
            && HolderTupleKeptOwnersEnabled
            && !ContainsUnresolvedLayoutType(Prune(resultType), [])
            && HoldsHolderList(resultType, inList: false);

    // The same for a shared value an owned slot of the loop holds: the accumulator keeps it past
    // this iteration, so its reference moves from the slot, which the next iteration stores again,
    // onto the list.
    private void MoveSharedSlotValueBehindAccumulator(GeneralRcOwnedSlot owned, int heldTemp, string sharedLabel, string doneLabel)
    {
        if (!UnifiedKeptOwnersEnabled)
        {
            return;
        }

        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(sharedLabel));
        KeepOwnerBehindArenaValue(heldTemp, Prune(owned.Type), heldTemp);
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreLocal(owned.Slot, zeroTemp));
    }

    // A list of such cells, at any depth of lists, alone or as an element of a tuple.
    private bool HoldsHolderList(TypeRef type, bool inList)
        => Prune(type) switch
        {
            TypeRef.TList list => HoldsHolderList(list.Element, inList: true),
            TypeRef.TTuple tuple => tuple.Elements.Any(element => HoldsHolderList(element, inList)),
            TypeRef.TNamedType named => inList && RequestsClosureHolderResult(named),
            _ => false,
        };

    // The shared path of an arena copy a loop makes of a value it accumulates
    // (Lowering.SoleOwnerCopy.cs): the value shares cells with another, so the accumulator's arena
    // cell keeps pointing at it and its reference needs an owner that lives as long as the
    // accumulator. It goes onto a list beside the loop, one cell per iteration, released at the
    // function's return unless the result reaches the value, and handed to the caller with a
    // result that does. Before this the reference was left to nobody.
    private void KeepSharedValueBehindAccumulator(int valueTemp, TypeRef type, string sharedLabel, string doneLabel)
    {
        if (!UnifiedKeptOwnersEnabled)
        {
            return;
        }

        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(sharedLabel));
        KeepOwnerBehindArenaValue(valueTemp, Prune(type), valueTemp);
    }
}
