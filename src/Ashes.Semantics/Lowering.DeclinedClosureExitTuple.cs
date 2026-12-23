namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A loop's exits each return an arena tuple of its closure parameters (`then (k, a)`), whose
    // function type is declined for counted data: the return leaves the tuple in the arena, and the
    // reference it took to a counted parameter's closure had no owner, the loop releasing its own
    // behind it. The caller asks for the owners behind such a result
    // (BorrowsOwnersBehindDeclinedClosure), so the closures go onto a list handed over with the
    // others. One exit may retain an element another only borrows (`then (a, a) else .. (b, a)`,
    // `b` a parameter kept in the arena), so each exit notes the references it took in a slot per
    // element, empty in every other. Only for a caller that asks: for another the references stay
    // where they were (GRC_NO_DECLINEDCLOSUREEXITTUPLE).
    private void KeepClosuresOfDeclinedExitTuple(int resultTemp, TypeRef resultType, bool inLoop)
    {
        if (!inLoop
            || !KeptOwnerHandOverEnabled
            || Environment.GetEnvironmentVariable("GRC_NO_DECLINEDCLOSUREEXITTUPLE") is not null
            || Prune(resultType) is not TypeRef.TTuple tuple
            || !BorrowsOwnersBehindDeclinedClosure(tuple)
            || IsCountedClosureTupleCallResult(tuple)
            || ArenaCellsOfResult(resultTemp) is not { Count: > 0 } cells)
        {
            return;
        }

        List<int> slots = [];
        foreach (int part in ClosureElementParts(tuple))
        {
            if (NoteRetainsOfExitTuples(cells, part) is >= 0 and var slot)
            {
                slots.Add(slot);
            }
        }

        if (slots.Count == 0)
        {
            return;
        }

        int listSlot = NewLocal();
        int emptyTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(emptyTemp, 0));
        Emit(new IrInst.StoreLocal(listSlot, emptyTemp));
        string skipLabel = NewLabel("declined_exit_tuple_not_asked_for");
        EmitJumpUnlessTuplePartsRequested(resultTemp, skipLabel);
        foreach (int slot in slots)
        {
            int closureTemp = NewTemp();
            Emit(new IrInst.LoadLocal(closureTemp, slot));
            EmitOwnerListPush(closureTemp, listSlot);
        }

        Emit(new IrInst.Label(skipLabel));
        TypeRef closureType = Prune(tuple.Elements[ClosureElementParts(tuple)[0]]);
        _generalRcOwnedSlots.Add(new GeneralRcOwnedSlot(listSlot, new TypeRef.TList(closureType), Loop: null, Branches: [], HandedOwnersOf: resultTemp));
    }

    // Stores the reference each of the tuples took for the element, where nothing but the tuple uses
    // it, in a slot of its own; -1 when none took one. An exit is run once, and a local is empty
    // until it is stored.
    private int NoteRetainsOfExitTuples(List<int> cells, int part)
    {
        int slot = -1;
        foreach (int cell in cells)
        {
            List<IrInst.StoreMemOffset> stores = [.. _inst.OfType<IrInst.StoreMemOffset>().Where(store => store.BasePtr == cell && store.OffsetBytes == part * 8)];
            if (stores.Count != 1
                || FindLastInstruction(instruction => instruction is IrInst.RcDup { RuntimeManaged: true } duplicate && duplicate.Target == stores[0].Source) is var retain && retain < 0
                || TempUseCount(stores[0].Source, retain) != 1)
            {
                continue;
            }

            slot = slot >= 0 ? slot : NewLocal();
            int index = _inst.FindLastIndex(instruction => ReferenceEquals(instruction, stores[0]));
            _inst.Insert(index + 1, new IrInst.StoreLocal(slot, stores[0].Source) { Location = stores[0].Location });
            ShiftRecordedInstructionIndices(index, 1);
        }

        return slot;
    }
}
