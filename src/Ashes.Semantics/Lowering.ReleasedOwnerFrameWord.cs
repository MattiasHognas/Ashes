namespace Ashes.Semantics;

// A counted let of a turn (`let t = tx(i) in go(i - 1)(sum + t)`) in the loop of an async helper. A
// loop saves every local across its await, since the way back to its start may read any of them, and
// the frame's dropper releases the words that hold owned values. The let's own release left its slot
// as it was, so a task given up while it waited (`Ashes.Task.race`) released the text of the turn
// before a second time. A slot is cleared behind its owner's release, unless the slot is read again
// before it is stored (GRC_NO_RELEASEDOWNERFRAMEWORD). A body without a loop saves only the locals
// read after its await.
public sealed partial class Lowering
{
    private static bool ReleasedOwnerFrameWordEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_RELEASEDOWNERFRAMEWORD") is null;

    // The zeros stored into released owners' slots of the coroutine being finished: no owner's value,
    // they say nothing of what the frame word holds otherwise.
    private readonly HashSet<int> _releasedOwnerClears = [];

    private List<IrInst> PlaceCoroutineBody(string coroutineLabel)
    {
        LifetimePlacementResult placed = PerceusLifetimePlacement.Place(
            _inst, _nextTempSlot, coroutineLabel, _borrowedArgumentCalls, resultIndependentCalls: _resultIndependentArgumentCalls);
        _nextTempSlot = placed.TempCount;
        TypeOwnedTextTempsByTheirReleases(placed.Instructions);
        return WithDeadOwnedSlotsClearedAtAwaits(WithReleasedOwnerSlotsCleared(placed.Instructions));
    }

    private List<IrInst> WithReleasedOwnerSlotsCleared(List<IrInst> placed)
    {
        _releasedOwnerClears.Clear();
        if (!ReleasedOwnerFrameWordEnabled || !placed.Exists(instruction => instruction is IrInst.AwaitTask) || !HasLoop(placed))
        {
            return placed;
        }

        List<IrInst> cleared = [];
        List<IrInst> body = _inst;
        _inst = placed;
        try
        {
            Dictionary<string, int> labels = LabelIndices(placed);
            for (int index = 0; index < placed.Count; index++)
            {
                cleared.Add(placed[index]);
                NoteOwnersClearedByBackEdge(placed[index], index, labels);
                if (placed[index] is IrInst.RcDrop { RuntimeManaged: true, OwnerSlot: >= 0 and int slot } drop
                    && !IsSlotReadAfter(index, slot, labels))
                {
                    int zeroTemp = NewTemp();
                    _ = _releasedOwnerClears.Add(zeroTemp);
                    cleared.Add(new IrInst.LoadConstInt(zeroTemp, 0) { Location = drop.Location });
                    cleared.Add(new IrInst.StoreLocal(slot, zeroTemp) { Location = drop.Location });
                }
            }
        }
        finally
        {
            _inst = body;
        }

        return cleared;
    }

    private static Dictionary<string, int> LabelIndices(List<IrInst> instructions)
    {
        Dictionary<string, int> labels = new(StringComparer.Ordinal);
        for (int index = 0; index < instructions.Count; index++)
        {
            if (instructions[index] is IrInst.Label label)
            {
                labels[label.Name] = index;
            }
        }

        return labels;
    }

    private static bool HasLoop(List<IrInst> instructions)
    {
        HashSet<string> passed = new(StringComparer.Ordinal);
        foreach (IrInst instruction in instructions)
        {
            if (instruction is IrInst.Label label)
            {
                passed.Add(label.Name);
            }
            else if (instruction is IrInst.Jump jump && passed.Contains(jump.Target))
            {
                return true;
            }
        }

        return false;
    }

    // The owners of cleared slots a back edge releases as well. It does so for one whose value the
    // result of the let may view (`let t = tx(i) in .. await .. (let q = tx(n) in .. await .. go(i -
    // 1)(sum + q))`), where the release behind the last use has run already: only a slot still
    // holding its value is released there.
    private readonly HashSet<OwnershipInfo> _ownersClearedBehindRelease = new(ReferenceEqualityComparer.Instance);

    private void EmitIterationOwnedDropUnlessCleared(OwnershipInfo info)
    {
        if (!_ownersClearedBehindRelease.Contains(info))
        {
            EmitOwnedValueDrop(info);
            return;
        }

        string clearedLabel = NewLabel("iteration_owner_released");
        int valueTemp = NewTemp();
        Emit(new IrInst.LoadLocal(valueTemp, info.Slot));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int presentTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(presentTemp, valueTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, clearedLabel));
        EmitOwnedValueDrop(info);
        if (_ownersClearedByBackEdge.Contains(info))
        {
            Emit(new IrInst.StoreLocal(info.Slot, zeroTemp));
        }

        Emit(new IrInst.Label(clearedLabel));
    }

    // The owners a back edge releases whose slot nothing reads behind it: the slot is cleared there,
    // as it is behind a release at a last use, since the frame saves it at the next turn's await.
    private readonly HashSet<OwnershipInfo> _ownersClearedByBackEdge = new(ReferenceEqualityComparer.Instance);

    private void NoteOwnersClearedByBackEdge(IrInst instruction, int index, Dictionary<string, int> labels)
    {
        if (instruction is not IrInst.TcoResetPending edge || !_pendingTcoResets.TryGetValue(edge.Id, out PendingTcoReset? reset))
        {
            return;
        }

        foreach (OwnershipInfo owned in reset.IterationOwnedDrops)
        {
            if (owned.RuntimeManaged && !IsSlotReadAfter(index, owned.Slot, labels))
            {
                _ = _ownersClearedBehindRelease.Add(owned);
                _ = _ownersClearedByBackEdge.Add(owned);
            }
        }
    }

    // Whether control can run from behind the instruction to a read of the slot without storing it. A
    // back edge's release of the owner is no such read; its owners are noted.
    private bool IsSlotReadAfter(int index, int slot, Dictionary<string, int> labels)
    {
        List<OwnershipInfo> releasedAgain = [];
        HashSet<int> seen = [];
        Stack<int> pending = new(FlowSuccessors(index, labels));
        while (pending.Count > 0)
        {
            int next = pending.Pop();
            if (next >= _inst.Count || !seen.Add(next))
            {
                continue;
            }

            if (_inst[next] is IrInst.LoadLocal load && load.Slot == slot)
            {
                return true;
            }

            if (_inst[next] is IrInst.TcoResetPending edge && edge.ReadLocalSlots.Contains(slot))
            {
                if (!_pendingTcoResets.TryGetValue(edge.Id, out PendingTcoReset? reset)
                    || reset.IterationOwnedDrops.Where(owner => owner.Slot == slot).ToList() is not { Count: > 0 } released)
                {
                    return true;
                }

                releasedAgain.AddRange(released);
            }

            if (_inst[next] is IrInst.StoreLocal store && store.Slot == slot)
            {
                continue;
            }

            foreach (int successor in FlowSuccessors(next, labels))
            {
                pending.Push(successor);
            }
        }

        _ownersClearedBehindRelease.UnionWith(releasedAgain);
        return false;
    }
}
