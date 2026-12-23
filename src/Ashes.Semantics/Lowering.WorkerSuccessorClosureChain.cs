namespace Ashes.Semantics;

// The back edge copies an arena successor of a counted closure slot onto the counted heap
// (GRC_NO_ARENASUCCESSORCLOSURECOPY). The copy is one level deep where a normalizer may retain what
// the closure captured and finds counted. In a function a parallel worker may run it may not: the
// worker's counted heap ends with the worker, so every normalizer there copies its captures whole
// (CanTestRepresentation). A successor over the previous closure
// (`go(i - 1)(given (x) -> f(x) + next(x))`) then copied the chain behind it on every iteration,
// quadratic in the iterations and as deep in the stack as the chain is long. Such a position keeps
// the arena placement, where a successor holds the previous closure as it is. A successor that
// reaches no closure parameter of the loop is still copied, so the arena is reset behind it
// (GRC_NO_WORKERSUCCESSORCHAINARENA).
public sealed partial class Lowering
{
    private bool WorkerSuccessorCopyReachesPreviousClosure(TcoContext tco, int ordinal, TypeRef parameterType)
        => Environment.GetEnvironmentVariable("GRC_NO_WORKERSUCCESSORCHAINARENA") is null
            && !CanTestRepresentation
            && parameterType is TypeRef.TFun function
            && !ContainsUnresolvedLayoutType(function, [])
            && IsClosureDataAdmissible(function)
            && _pendingTcoResets.Values.Any(reset => ReferenceEquals(reset.Tco, tco)
                && ordinal < reset.ArgTemps.Length
                && !reset.PassThrough[ordinal]
                && !reset.RuntimeManagedArgResults[ordinal]
                && HoldsPreviousClosure(reset));

    // Whether anything the back edge's closure arguments are built from is a closure parameter of
    // the loop.
    private bool HoldsPreviousClosure(PendingTcoReset reset)
    {
        HashSet<int> closureSlots = [.. reset.ParamSlots.Where((_, index) => Prune(reset.ArgTypes[index]) is TypeRef.TFun)];
        HashSet<int> reached = [.. reset.ArgTemps.Where((_, index) => !reset.PassThrough[index] && Prune(reset.ArgTypes[index]) is TypeRef.TFun)];
        HashSet<int> slots = [];
        bool grew = true;
        while (grew)
        {
            int size = reached.Count + slots.Count;
            for (int index = _inst.Count - 1; index >= 0; index--)
            {
                ReachSourcesOf(_inst[index], reached, slots);
            }

            grew = reached.Count + slots.Count > size;
        }

        return slots.Overlaps(closureSlots);
    }

    // The values an instruction builds a reached value from, or stores into one, are reached too.
    private static void ReachSourcesOf(IrInst instruction, HashSet<int> reached, HashSet<int> slots)
    {
        bool builds = instruction switch
        {
            IrInst.StoreLocal store => slots.Contains(store.Slot),
            IrInst.StoreMemOffset store => reached.Contains(store.BasePtr),
            IrInst.SetAdtField store => reached.Contains(store.Ptr),
            _ => StateMachineTransform.GetDefinedTemps(instruction).Any(reached.Contains),
        };
        if (!builds)
        {
            return;
        }

        if (instruction is IrInst.LoadLocal load)
        {
            slots.Add(load.Slot);
        }

        reached.UnionWith(StateMachineTransform.GetUsedTemps(instruction));
    }
}
