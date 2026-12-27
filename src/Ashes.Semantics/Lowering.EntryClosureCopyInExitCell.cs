using Ashes.Frontend;

namespace Ashes.Semantics;

// A loop that stores its closure parameter takes a reference of its own at entry
// (Lowering.StoredClosureLoopParameter.cs): of an arena closure, a copy on the counted heap that
// the loop alone holds and its exit releases. A cell of an arena result that stores the parameter
// as it is (`then let w = ([st, cl(st(Unit))], i) in ..` over a closure type kept out of counted
// data) holds no reference, so after a loop that ran no round, or handed the parameter on
// unchanged, the result pointed at the copy the exit had freed. While the parameter still is that
// copy, such a cell stores the closure the loop was entered with instead: the caller's arena
// closure, which lives as long as the caller reads the result. A back edge that stores another
// closure forgets the copy, so a later closure at the freed copy's address is not taken for it
// (GRC_NO_ENTRYCLOSURECOPYINEXITCELL).
public sealed partial class Lowering
{
    // The slot holding the counted copy each loop made of the arena closure it was entered with.
    private readonly Dictionary<(TcoContext Tco, int Slot), int> _closureLoopEntryCopySlots = [];

    private int NoteClosureLoopEntryCopy(TcoContext tco, int slot, int copyTemp)
    {
        if (RuleSwitches.ENTRYCLOSURECOPYINEXITCELL)
        {
            int copySlot = NewLocal();
            Emit(new IrInst.StoreLocal(copySlot, copyTemp));
            _closureLoopEntryCopySlots[(tco, slot)] = copySlot;
        }

        return copyTemp;
    }

    // At the loop's exit: the arena cells of the result that store a closure parameter read out of
    // its slot.
    private void StoreEntryClosuresInExitCells(TcoContext? tco, int bodyTemp)
    {
        if (tco is null)
        {
            return;
        }

        List<int> parameters = [.. tco.RuntimeManagedSlotsInOrder.Where(slot => tco.TryGetRuntimeManagedActiveSlot(slot, out _))];
        HashSet<int>? reached = null;
        foreach (int slot in parameters)
        {
            if (!_closureLoopEntryCopySlots.Remove((tco, slot), out int copySlot)
                || !_closureLoopEntryValueSlots.TryGetValue((tco, slot), out int entryValueSlot))
            {
                continue;
            }

            if (reached is null)
            {
                reached = [];
                _ = LocalSlotsReachingTemps([bodyTemp], independentSlots: [.. parameters], visitedTemps: reached);
            }

            List<IrInst.StoreMemOffset> stores = [.. _inst.OfType<IrInst.StoreMemOffset>().Where(store
                => reached.Contains(store.BasePtr)
                    && DefinitionOf(store.BasePtr) is IrInst.Alloc { RuntimeManaged: false }
                    && IsReadOfSlot(store.Source, slot)
                    && !IsCaptureTheExitSettles(tco, store.Source))];
            if (stores.Count == 0)
            {
                continue;
            }

            foreach (IrInst.StoreMemOffset store in stores)
            {
                int storedTemp = -1;
                InsertEmitted(
                    _inst.FindIndex(instruction => ReferenceEquals(instruction, store)),
                    () => storedTemp = EmitEntryValueInsteadOfEntryCopy(store.Source, copySlot, entryValueSlot));
                _inst[_inst.FindIndex(instruction => ReferenceEquals(instruction, store))] = store with { Source = storedTemp };
            }

            ForgetEntryCopyBehindOtherSuccessors(slot, copySlot);
        }
    }

    // A capture of one of the loop's exit closures that the exit settles itself: stored as an arena
    // copy while the loop alone holds the parameter (Lowering.LoopExitClosureCapture.cs). The copy is
    // found by the stored temp, so the store keeps it.
    private bool IsCaptureTheExitSettles(TcoContext tco, int temp)
        => LoopExitClosureCaptureEnabled
            && ArmClosureRulesApply
            && !_inCoroutineBody
            && _loopExitClosureCaptures.Exists(capture => ReferenceEquals(capture.Tco, tco)
                && capture.CaptureTemp == temp
                && !CanArenaReset(Prune(capture.Type))
                && HasArenaCopyForLoopExit(Prune(capture.Type)));

    private bool IsReadOfSlot(int temp, int slot)
    {
        IrInst? definition = DefinitionOf(temp);
        while (definition is IrInst.Borrow borrow)
        {
            definition = DefinitionOf(borrow.SourceTemp);
        }

        return definition is IrInst.LoadLocal load && load.Slot == slot;
    }

    // The closure the loop was entered with when the value is the loop's copy of it, else the value.
    private int EmitEntryValueInsteadOfEntryCopy(int valueTemp, int copySlot, int entryValueSlot)
    {
        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, valueTemp));
        string keptLabel = NewLabel("entry_closure_copy_not_stored");
        int copyTemp = NewTemp();
        Emit(new IrInst.LoadLocal(copyTemp, copySlot));
        EmitSkipUnlessPresent(copyTemp, keptLabel);
        int sameTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(sameTemp, copyTemp, valueTemp));
        Emit(new IrInst.JumpIfFalse(sameTemp, keptLabel));
        int entryValueTemp = NewTemp();
        Emit(new IrInst.LoadLocal(entryValueTemp, entryValueSlot));
        Emit(new IrInst.StoreLocal(resultSlot, entryValueTemp));
        Emit(new IrInst.Label(keptLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        return resultTemp;
    }

    // Behind every store of the parameter's slot after the copy was noted: the copy's slot is
    // cleared unless the value stored is the copy itself.
    private void ForgetEntryCopyBehindOtherSuccessors(int slot, int copySlot)
    {
        int noted = _inst.FindIndex(instruction => instruction is IrInst.StoreLocal store && store.Slot == copySlot);
        for (int index = _inst.Count - 1; index > noted; index--)
        {
            if (_inst[index] is not IrInst.StoreLocal store || store.Slot != slot)
            {
                continue;
            }

            InsertEmitted(index + 1, () =>
            {
                string keptLabel = NewLabel("entry_closure_copy_handed_on");
                int copyTemp = NewTemp();
                Emit(new IrInst.LoadLocal(copyTemp, copySlot));
                int otherTemp = NewTemp();
                Emit(new IrInst.CmpIntNe(otherTemp, copyTemp, store.Source));
                Emit(new IrInst.JumpIfFalse(otherTemp, keptLabel));
                int zeroTemp = NewTemp();
                Emit(new IrInst.LoadConstInt(zeroTemp, 0));
                Emit(new IrInst.StoreLocal(copySlot, zeroTemp));
                Emit(new IrInst.Label(keptLabel));
            });
        }
    }
}
