namespace Ashes.Semantics;

// A contract result is normalized at the return: a reference-counted value is retained for the
// caller, and every owned slot is released behind it. When the value returned is the one an owned
// slot holds (a call result an arm returns as it is), the retain and that slot's release cancel:
// the slot's reference is moved into the result instead, and the slot cleared so its release is
// skipped. Only the slots a call result reaching the returned value was stored into are tested.
public sealed partial class Lowering
{
    private static bool ReturnedOwnedSlotMoveEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_RETURNEDOWNEDSLOTMOVE") is null;

    // The result of a contract-typed function whose owned slots are all released behind it: the
    // reference of the owned slot holding it when there is one, the normalized copy otherwise.
    private int EmitContractResultMovedFromOwnedSlot(int bodyTemp, TypeRef type, TcoContext? loopTco)
    {
        List<GeneralRcOwnedSlot> sources = ReturnedOwnedSlotMoveEnabled && loopTco is null && CanTestRepresentation && type is TypeRef.TNamedType
            ? OwnedSlotsStoringSourcesOf(bodyTemp)
            : [];
        if (sources.Count == 0)
        {
            return EmitRuntimeManagedTcoDeepCopy(bodyTemp, type);
        }

        int resultSlot = NewLocal();
        string copyLabel = NewLabel("returned_owned_slot_copy");
        string doneLabel = NewLabel("returned_owned_slot_moved");
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int presentTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(presentTemp, bodyTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, copyLabel));
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, bodyTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, copyLabel));
        foreach (GeneralRcOwnedSlot owned in sources)
        {
            string nextLabel = NewLabel("returned_owned_slot_other");
            int heldTemp = NewTemp();
            Emit(new IrInst.LoadLocal(heldTemp, owned.Slot));
            int sameTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(sameTemp, heldTemp, bodyTemp));
            Emit(new IrInst.JumpIfFalse(sameTemp, nextLabel));
            Emit(new IrInst.StoreLocal(owned.Slot, zeroTemp));
            Emit(new IrInst.StoreLocal(resultSlot, bodyTemp));
            Emit(new IrInst.Jump(doneLabel));
            Emit(new IrInst.Label(nextLabel));
        }

        Emit(new IrInst.Label(copyLabel));
        Emit(new IrInst.StoreLocal(resultSlot, EmitRuntimeManagedTcoDeepCopy(bodyTemp, type)));
        Emit(new IrInst.Label(doneLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        return resultTemp;
    }

    // The plain owned slots (no predecessor, part or alias bookkeeping) one of whose stores is a
    // value the temp may be at run time: a temp read back through locals, or borrowed, reaches every
    // value stored into them.
    private List<GeneralRcOwnedSlot> OwnedSlotsStoringSourcesOf(int temp)
    {
        Dictionary<int, List<int>> storesBySlot = [];
        Dictionary<int, int> loadedSlotByTemp = [];
        Dictionary<int, int> borrowedByTemp = [];
        foreach (IrInst instruction in _inst)
        {
            switch (instruction)
            {
                case IrInst.StoreLocal store:
                    if (!storesBySlot.TryGetValue(store.Slot, out List<int>? stored))
                    {
                        stored = [];
                        storesBySlot[store.Slot] = stored;
                    }

                    stored.Add(store.Source);
                    break;
                case IrInst.LoadLocal load:
                    loadedSlotByTemp[load.Target] = load.Slot;
                    break;
                case IrInst.Borrow borrow:
                    borrowedByTemp[borrow.Target] = borrow.SourceTemp;
                    break;
            }
        }

        HashSet<int> sources = ValueSourcesOf(temp, storesBySlot, loadedSlotByTemp, borrowedByTemp);
        return _generalRcOwnedSlots
            .Where(owned => !owned.Predecessor
                && !owned.HandedOverParts
                && !owned.PartDuplicate
                && owned.AliasTemp < 0
                && storesBySlot.TryGetValue(owned.Slot, out List<int>? stored)
                && stored.Exists(sources.Contains))
            .ToList();
    }

    private static HashSet<int> ValueSourcesOf(
        int temp,
        Dictionary<int, List<int>> storesBySlot,
        Dictionary<int, int> loadedSlotByTemp,
        Dictionary<int, int> borrowedByTemp)
    {
        HashSet<int> sources = [];
        HashSet<int> visitedSlots = [];
        Stack<int> pending = new([temp]);
        while (pending.Count > 0)
        {
            int current = pending.Pop();
            if (borrowedByTemp.TryGetValue(current, out int borrowed))
            {
                pending.Push(borrowed);
            }
            else if (!loadedSlotByTemp.TryGetValue(current, out int slot))
            {
                sources.Add(current);
            }
            else if (visitedSlots.Add(slot) && storesBySlot.TryGetValue(slot, out List<int>? stored))
            {
                stored.ForEach(pending.Push);
            }
        }

        return sources;
    }
}
