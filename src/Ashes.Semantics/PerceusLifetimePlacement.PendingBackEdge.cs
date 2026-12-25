namespace Ashes.Semantics;

// A coroutine's body is placed before its loop's back edges are resolved: the marker of a pending
// back edge stands where the successors are retained or copied. `let q = t + "!" in match await ..
// with | Ok(_) -> go(i - 1)(q)` stores `q` as the next state and retains it at the marker, so the
// let's release belongs behind the marker, not behind the store
// (GRC_NO_PENDINGEDGEREADSOWNER). An ordinary function is placed after its back edges are resolved.
internal static partial class PerceusLifetimePlacement
{
    private static bool PendingBackEdgeReadsEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_PENDINGEDGEREADSOWNER") is null;

    private static void CollectPendingBackEdgeReads(IrInst instruction, HashSet<int> used)
    {
        if (instruction is IrInst.TcoResetPending edge && PendingBackEdgeReadsEnabled)
        {
            used.UnionWith(edge.UsedTemps);
        }
    }

    // An owner whose last use is a back edge that releases the iteration's owners itself, this one
    // among them, behind the successors: a release behind the marker would be its second.
    private static bool IsReleasedByPendingBackEdge(IrInst lastUse, int ownerSlot)
        => lastUse is IrInst.TcoResetPending edge && edge.ReleasedOwnerSlots.Contains(ownerSlot);
}
