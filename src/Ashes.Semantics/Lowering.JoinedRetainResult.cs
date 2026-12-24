namespace Ashes.Semantics;

// A let's counted tuple taken apart by an arm that chooses between its parts (`let w = ((i, x),
// st) in match w with | ((k, a), b) -> if k == 1 then b else a`): each branch retains the part it
// answers, and the tuple is released where the let ends. The joins around it are no joins of
// retained arms by the facts they carry, so the function's return took the value for a borrowed one
// and retained it again. Read from the instructions, every way the result was stored ends in a
// retain nothing else reads: the result owns that reference and is returned as it is
// (GRC_NO_JOINEDRETAINRESULT).
public sealed partial class Lowering
{
    private bool OwnsRetainMovedThroughJoins(int resultTemp)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_JOINEDRETAINRESULT") is not null)
        {
            return false;
        }

        bool retained = false;
        HashSet<int> visited = [];
        Stack<int> pending = new([resultTemp]);
        while (pending.TryPop(out int temp))
        {
            if (!visited.Add(temp) || (temp != resultTemp && IsOwnershipNeutralTemp(temp)))
            {
                continue;
            }

            int index = _inst.FindLastIndex(instruction => StateMachineTransform.GetDefinedTemps(instruction).Contains(temp));
            switch (index >= 0 ? _inst[index] : null)
            {
                case IrInst.LoadConstInt { Value: 0 }:
                    break;
                case IrInst.RcDup { RuntimeManaged: true } when TempUseCount(temp, index) == 1:
                    retained = true;
                    break;
                case IrInst.LoadLocal load when (temp == resultTemp || TempUseCount(temp, index) == 1) && IsReadOnce(load.Slot):
                    List<int> stored = [.. _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == load.Slot).Select(store => store.Source)];
                    if (stored.Count == 0)
                    {
                        return false;
                    }

                    stored.ForEach(pending.Push);
                    break;
                default:
                    return false;
            }
        }

        return retained;
    }

    private bool IsReadOnce(int slot)
        => _inst.Count(instruction => instruction is IrInst.LoadLocal load && load.Slot == slot) == 1;
}
