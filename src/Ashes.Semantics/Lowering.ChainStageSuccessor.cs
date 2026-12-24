namespace Ashes.Semantics;

/// <summary>
/// A stage of a curried call that goes through a slot before it is applied (a call of a function
/// with a trait requirement asks each stage for its closure and applies the arena copy the slot
/// holds: <c>saved |&gt; put(labelOf(c))(facts) |&gt; record(tail)(facts)</c>, <c>put</c> comparing its
/// keys). The search for the parameters an argument reaches through the call's result ended at that
/// slot, found none, and the back edge released the text of an earlier round while the list
/// <c>put</c> had answered still held it. The chain goes on behind the slot
/// (<c>GRC_NO_CHAINSTAGESLOTSUCCESSOR</c>).
/// </summary>
public sealed partial class Lowering
{
    // The results of every call that applies one of these closures after it was read back from a slot,
    // and of the later stages of that call.
    private HashSet<int> ResultsOfStagesKeptInSlots(HashSet<int> stages)
    {
        HashSet<int> results = [];
        if (stages.Count == 0 || Environment.GetEnvironmentVariable("GRC_NO_CHAINSTAGESLOTSUCCESSOR") is not null)
        {
            return results;
        }

        HashSet<int> made = [.. stages];
        HashSet<int> slots = [];
        HashSet<int> readBack = [];
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (IrInst instruction in _inst)
            {
                switch (instruction)
                {
                    case IrInst.StoreLocal store when made.Contains(store.Source):
                        changed |= slots.Add(store.Slot);
                        break;
                    case IrInst.LoadLocal load when slots.Contains(load.Slot):
                        changed |= readBack.Add(load.Target);
                        break;
                    case IrInst.CallKnown copy when made.Contains(copy.ArgTemp) && copy.FuncLabel.StartsWith("__arena_closure_copy_", StringComparison.Ordinal):
                        changed |= made.Add(copy.Target);
                        break;
                    case IrInst.CallClosure call when readBack.Contains(call.ClosureTemp) || results.Contains(call.ClosureTemp):
                        changed |= results.Add(call.Target);
                        changed |= made.Add(call.Target);
                        break;
                }
            }
        }

        return results;
    }
}
