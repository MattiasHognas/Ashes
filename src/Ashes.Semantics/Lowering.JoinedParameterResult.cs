namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // Whether the slot the result is read from is a join whose every arm stored the function's
    // parameter: `if c then p else p`, or the same choice through a `match`. The entry normalization
    // owns that parameter, so the joined result is the owned parameter exactly as a bare read of it
    // is: the function advertises a counted result and answers a caller's arena request by copying
    // it into the arena and releasing it (GRC_NO_JOINEDPARAMETERRESULT).
    private bool JoinSlotHoldsOnlyParameter(int joinSlot, int argumentSlot)
    {
        if (!RuleSwitches.JOINEDPARAMETERRESULT)
        {
            return false;
        }

        bool stored = false;
        for (int index = 0; index < _inst.Count; index++)
        {
            if (_inst[index] is not IrInst.StoreLocal { Slot: int slot, Source: int source } || slot != joinSlot)
            {
                continue;
            }

            if (!IsLoadOfSlotBefore(index, source, argumentSlot))
            {
                return false;
            }

            stored = true;
        }

        return stored;
    }

    private bool IsLoadOfSlotBefore(int storeIndex, int temp, int expectedSlot)
    {
        for (int index = storeIndex - 1; index >= 0; index--)
        {
            if (_inst[index] is IrInst.LoadLocal { Target: int target, Slot: int slot } && target == temp)
            {
                return slot == expectedSlot;
            }
        }

        return false;
    }
}
