namespace Ashes.Semantics;

/// <summary>
/// A loop beside a tuple or list state holding an arena closure
/// (`match mk(i) with x -> loop(i + 1)(n)(Rec(name = "w", jobs = x.jobs, num = 1))((r, given (j) ->
/// show(st)))`) keeps its other states in the arena as well, pointing into the call results of the
/// rounds. Where a back edge cannot prove an earlier round's result out of reach, the next round
/// stored its slot again and nobody owned it. The save of the predecessor holds the code keeping
/// what the slot still has on a list the loop releases at its return
/// (Lowering.ClosureLoopKeptOwner.cs), behind a constant switched on only where the loop's result
/// holds closures. A back edge that leaves the predecessor unreleased switches it on too: the slot
/// and its predecessor are released at the return as they are, so the values before them are the
/// loop's in the same way (<c>GRC_NO_UNRELEASEDPREDECESSORKEPT</c>).
/// </summary>
public sealed partial class Lowering
{
    private static bool UnreleasedPredecessorKeptEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_UNRELEASEDPREDECESSORKEPT") is null;

    // The constants to switch on once the body being spliced is complete.
    private readonly HashSet<int> _keepGuardsToSwitchOn = [];

    private void KeepPredecessorLeftByBackEdge(PendingTcoReset info, GeneralRcOwnedSlot predecessor)
    {
        if (!UnreleasedPredecessorKeptEnabled)
        {
            return;
        }

        foreach (ClosureLoopKeepGuard guard in _closureLoopKeepGuards)
        {
            if (ReferenceEquals(guard.Loop, info.Tco) && guard.OwnedSlot == predecessor.Origin)
            {
                _keepGuardsToSwitchOn.Add(guard.GuardTemp);
            }
        }
    }

    // One pass over the spliced body for all of its back edges.
    private void SwitchKeepGuardsOn()
    {
        if (_keepGuardsToSwitchOn.Count == 0)
        {
            return;
        }

        for (int index = 0; index < _inst.Count; index++)
        {
            if (_inst[index] is IrInst.LoadConstInt { Value: 0 } constant && _keepGuardsToSwitchOn.Contains(constant.Target))
            {
                _inst[index] = constant with { Value = 1 };
            }
        }

        _keepGuardsToSwitchOn.Clear();
    }
}
