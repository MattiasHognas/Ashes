namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A back edge handing a counted closure position on (`| Hollow -> loop(i + 1)(n)(st)`) keeps what
    // the slot holds. Beside an edge that normalizes nothing and stores a closure left in the arena
    // (`| Box(x, _) -> let a = (given (u) -> x(u) + ".") in let b = a in loop(i + 1)(n)(b)`, its
    // function type left out of counted data) that may be an arena closure of an earlier round, which
    // points to counted values the loop still owns. The edge handing it on then gives back its own
    // round's arena alone, not all since the loop's entry, and releases an earlier round's owned
    // value only where that closure cannot hold it (GRC_NO_ARENACLOSUREINLEFTSLOT).
    private bool LeavesArenaClosureInSlot(PendingTcoReset info, int index)
        => Environment.GetEnvironmentVariable("GRC_NO_ARENACLOSUREINLEFTSLOT") is null
            && info.RuntimeManagedClosureActiveSlots[index] >= 0
            && Prune(info.ArgTypes[index]) is TypeRef.TFun
            && BackEdgeLeavesSlot(info, index)
            && _pendingTcoResets.Values.Any(edge => ReferenceEquals(edge.Tco, info.Tco) && MayStoreArenaClosure(edge, index));

    private bool MayStoreArenaClosure(PendingTcoReset edge, int index)
    {
        PendingTcoReset current = TcoBackEdgeRefreshRuntimeManagedParams(edge);
        return !BackEdgeLeavesSlot(current, index)
            && !current.RuntimeManagedArgResults[index]
            && !TcoBackEdgeTakesRuntimeManagedReset(current);
    }

    // The edge as the releases of the loop's owned values see it: such a slot is neither handed on
    // from before the values nor counted, but an arena successor of its type.
    private PendingTcoReset WithArenaClosuresInLeftSlots(PendingTcoReset info)
    {
        bool[] left = [.. Enumerable.Range(0, info.ArgTypes.Length).Select(index => LeavesArenaClosureInSlot(info, index))];
        return !left.Contains(true)
            ? info
            : info with
            {
                PassThrough = [.. info.PassThrough.Select((passed, index) => passed && !left[index])],
                ParamPlacements = [.. info.ParamPlacements.Select((placement, index) => left[index] ? null : placement)],
            };
    }
}
