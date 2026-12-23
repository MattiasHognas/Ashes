namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // The tuples a function's exits build beside each other, when at least one is counted: the arena
    // ones, and whether nothing but the result holds the counted ones.
    private readonly record struct OwnTupleExits(List<int> ArenaCells, bool OnlyTheResultHoldsCounted);

    // A function whose exits each build a tuple, one of them on the reference-counted heap since it
    // holds a closure a `let` bound (`then (a, b) else if n == 1 then let c = mk(3) in (c, a)`), and
    // another in the arena. The return copied whichever it got, retaining a counted one a second
    // time, and the reference it was built with was left behind with everything it holds. A counted
    // tuple nothing but the result holds is returned as it is, and only an arena one copied.
    // A join that keeps its counted arm in an owned slot (Lowering.OwnedArmOfMixedJoin.cs) reads the
    // joined value once more and releases that reference behind the return: there the copy keeps its
    // retain. An arena tuple is copied either way, so the retains it took of loop parameters are
    // withdrawn in both (WithdrawClosureRetainsOfCopiedExitTuple). Null when any other value can be
    // the result, or when no counted tuple can (GRC_NO_OWNTUPLEJOINRESULT).
    private OwnTupleExits? TuplesOfExitsBesideCountedOnes(int resultTemp)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_OWNTUPLEJOINRESULT") is not null)
        {
            return null;
        }

        List<int> arenaCells = [];
        bool sawCounted = false;
        bool onlyResultHolds = true;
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
                case IrInst.Alloc { RuntimeManaged: true }:
                    sawCounted = true;
                    onlyResultHolds &= IsHandedOnOnce(temp);
                    break;
                case IrInst.LoadConstInt { Value: 0 }:
                    break;
                case IrInst.LoadLocal load when IsLoopParameterRead(load.Slot):
                    return null;
                case IrInst.LoadLocal load:
                    onlyResultHolds &= UseCountOfTemp(temp) <= (temp == resultTemp ? 0 : 1)
                        && _inst.Count(instruction => instruction is IrInst.LoadLocal read && read.Slot == load.Slot) == 1;
                    foreach (IrInst.StoreLocal store in _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == load.Slot))
                    {
                        pending.Push(store.Source);
                    }

                    break;
                default:
                    return null;
            }
        }

        return sawCounted ? new OwnTupleExits(arenaCells, onlyResultHolds) : null;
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
