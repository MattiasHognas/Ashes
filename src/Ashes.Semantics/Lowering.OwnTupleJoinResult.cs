namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A function whose exits each build a tuple, one of them on the reference-counted heap since it
    // holds a closure a `let` bound (`then (a, b) else if n == 1 then let c = mk(3) in (c, a)`), and
    // another in the arena. The return copied whichever it got, retaining a counted one a second
    // time, and the reference it was built with was left behind with everything it holds. Nothing but
    // the result holds a tuple built in the exit, so a counted one is returned as it is and only an
    // arena one copied (GRC_NO_OWNTUPLEJOINRESULT). Null when any other value can be the result, or
    // when no counted tuple can: the arena cells among them otherwise.
    private List<int>? ArenaTuplesBesideOwnCountedOnes(int resultTemp)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_OWNTUPLEJOINRESULT") is not null)
        {
            return null;
        }

        List<int> arenaCells = [];
        bool sawCounted = false;
        HashSet<int> visited = [];
        Stack<int> pending = new([resultTemp]);
        while (pending.TryPop(out int temp))
        {
            if (!visited.Add(temp))
            {
                continue;
            }

            switch (DefinitionOf(temp))
            {
                case IrInst.Alloc { RuntimeManaged: false }:
                    arenaCells.Add(temp);
                    break;
                case IrInst.Alloc { RuntimeManaged: true } when IsHandedOnOnce(temp):
                    sawCounted = true;
                    break;
                case IrInst.LoadConstInt { Value: 0 }:
                    break;
                case IrInst.LoadLocal load when _inst.Count(instruction => instruction is IrInst.LoadLocal read && read.Slot == load.Slot) == 1:
                    foreach (IrInst.StoreLocal store in _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == load.Slot))
                    {
                        pending.Push(store.Source);
                    }

                    break;
                default:
                    return null;
            }
        }

        return sawCounted ? arenaCells : null;
    }

    // A cell whose fields are filled and which is then stored in one local: no other cell, call or
    // owner holds it.
    private bool IsHandedOnOnce(int cellTemp)
    {
        int stores = 0;
        foreach (IrInst instruction in _inst)
        {
            switch (instruction)
            {
                case IrInst.StoreMemOffset field when field.BasePtr == cellTemp && field.Source != cellTemp:
                    break;
                case IrInst.StoreLocal store when store.Source == cellTemp:
                    stores++;
                    break;
                default:
                    if (StateMachineTransform.GetUsedTemps(instruction).Contains(cellTemp))
                    {
                        return false;
                    }

                    break;
            }
        }

        return stores == 1;
    }
}
