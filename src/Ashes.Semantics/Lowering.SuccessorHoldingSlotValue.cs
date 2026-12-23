namespace Ashes.Semantics;

// `match b with | Full(xs, f) -> go(doubled(i))(i - 1) | Box(s, xs) -> go(b)(i - 1) | ..`: the call's
// result waits in an owned slot of the iteration and is the next `b`, stored into the parameter as it
// is. The match of `b` in the following arm finds that store and notes the names its patterns bind for
// the slot, which are names of the next iteration. The successor mentions none of them, and the value
// just handed on was released. A successor that is the slot's value, or a cell or closure built over
// it in place, holds it whatever the names say. The search ends at a loop parameter, a call, a copy
// and a retain: what lies behind those is judged as before (GRC_NO_SUCCESSORHOLDINGSLOTVALUE).
public sealed partial class Lowering
{
    private bool SuccessorHoldsSlotValue(PendingTcoReset info, GeneralRcOwnedSlot owned, bool successorsNormalized)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORHOLDINGSLOTVALUE") is not null)
        {
            return false;
        }

        HashSet<int> kept = [.. _inst.OfType<IrInst.StoreLocal>()
            .Where(store => store.Slot == owned.Slot && DefinitionOf(store.Source) is not IrInst.LoadConstInt)
            .Select(store => store.Source)];
        HashSet<int> visited = [];
        Stack<int> pending = new(Enumerable.Range(0, info.ArgTemps.Length)
            .Where(index => !CanArenaReset(Prune(info.ArgTypes[index]))
                && !info.PassThrough[index]
                && !(successorsNormalized && info.ParamPlacements[index]?.Representation == TcoPlacementRepresentation.RuntimeRc))
            .Select(index => info.ArgTemps[index]));
        while (pending.TryPop(out int temp))
        {
            if (kept.Contains(temp))
            {
                return true;
            }

            if (visited.Add(temp))
            {
                PushValuesHeldInPlace(temp, [.. info.ParamSlots], pending);
            }
        }

        return false;
    }

    // What the temp is or points at without a call, a copy or a retain between.
    private void PushValuesHeldInPlace(int temp, HashSet<int> parameterSlots, Stack<int> pending)
    {
        switch (DefinitionOf(temp))
        {
            case IrInst.LoadLocal load when !parameterSlots.Contains(load.Slot):
                foreach (IrInst.StoreLocal store in _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == load.Slot))
                {
                    pending.Push(store.Source);
                }

                break;
            case IrInst.Borrow borrow:
                pending.Push(borrow.SourceTemp);
                break;
            case IrInst.MakeClosure closure:
                pending.Push(closure.EnvPtrTemp);
                break;
            case IrInst.Alloc or IrInst.AllocAdt:
                foreach (IrInst instruction in _inst)
                {
                    if (instruction is IrInst.StoreMemOffset store && store.BasePtr == temp)
                    {
                        pending.Push(store.Source);
                    }
                    else if (instruction is IrInst.SetAdtField field && field.Ptr == temp)
                    {
                        pending.Push(field.Source);
                    }
                }

                break;
        }
    }
}
