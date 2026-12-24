namespace Ashes.Semantics;

// The words of a coroutine's frame a task given up while it waits (`Ashes.Task.race`) releases.
public sealed partial class Lowering
{
    private static bool DeadFrameWordClearedEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_DEADFRAMEWORDCLEARED") is null;

    private static bool OwnedTextFrameWordEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_OWNEDTEXTFRAMEWORD") is null;

    // A loop saves every local across its await, another body those read further down in either arm of
    // a branch. A slot nothing reads behind the await before storing
    // it again holds no reference of the task's any more: it was read into another place (`let q = if
    // .. then tx(i) + s else s` passes the slot of the chosen arm on to the let's), or its value was
    // released on this path. The frame's dropper released such a word beside the live one. The slot
    // is cleared in front of the await (GRC_NO_DEADFRAMEWORDCLEARED). The slots of the ownership
    // contract are left alone: a back edge resolved later releases them without naming them here.
    private List<IrInst> WithDeadOwnedSlotsClearedAtAwaits(List<IrInst> placed)
    {
        if (!DeadFrameWordClearedEnabled || !placed.Exists(instruction => instruction is IrInst.AwaitTask))
        {
            return placed;
        }

        int[] owned = [.. placed.OfType<IrInst.StoreLocal>()
            .Select(store => store.Slot)
            .Distinct()
            .Where(slot => !_generalRcOwnedSlots.Exists(contract => contract.Slot == slot))
            .Where(slot =>ResolveSavedLocalOwnershipFact(slot, placed) is { Representation: LoweredTempRepresentation.RuntimeRc })];
        List<IrInst> cleared = [];
        List<IrInst> body = _inst;
        _inst = placed;
        try
        {
            Dictionary<string, int> labels = LabelIndices(placed);
            for (int index = 0; index < placed.Count; index++)
            {
                if (placed[index] is IrInst.AwaitTask suspension)
                {
                    foreach (int slot in owned.Where(slot => !IsSlotLiveBehind(index, slot, labels)))
                    {
                        int zeroTemp = NewTemp();
                        _ = _releasedOwnerClears.Add(zeroTemp);
                        cleared.Add(new IrInst.LoadConstInt(zeroTemp, 0) { Location = suspension.Location });
                        cleared.Add(new IrInst.StoreLocal(slot, zeroTemp) { Location = suspension.Location });
                    }
                }

                cleared.Add(placed[index]);
            }
        }
        finally
        {
            _inst = body;
        }

        return cleared;
    }

    // Whether control can run from behind the instruction to a read or a release of the slot without
    // storing it. A pending back edge names the slots it may read.
    private bool IsSlotLiveBehind(int index, int slot, Dictionary<string, int> labels)
    {
        HashSet<int> seen = [];
        Stack<int> pending = new(FlowSuccessors(index, labels));
        while (pending.Count > 0)
        {
            int next = pending.Pop();
            if (next >= _inst.Count || !seen.Add(next))
            {
                continue;
            }

            if (StateMachineTransform.GetReadLocalSlots(_inst[next]).Contains(slot)
                || _inst[next] is IrInst.RcDrop { OwnerSlot: var owner } && owner == slot)
            {
                return true;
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

        return false;
    }

    // A let of a text or bytes the body made itself (`let q = tx(i) + "!" in match await ..`) is saved
    // as the temp its release behind the await names. The instruction that made it records no type, and
    // a word of unknown type is not released with the frame: the type is the release's
    // (GRC_NO_OWNEDTEXTFRAMEWORD).
    private void TypeOwnedTextTempsByTheirReleases(List<IrInst> placed)
    {
        if (!OwnedTextFrameWordEnabled)
        {
            return;
        }

        foreach (IrInst instruction in placed)
        {
            if (instruction is IrInst.RcDrop { RuntimeManaged: true, OwnerSlot: >= 0 } release
                && FlatOwnedType(release.TypeName) is { } type
                && _tempOwnershipFacts.TryGetValue(release.SourceTemp, out LoweredTempOwnershipFact? fact)
                && fact is { Representation: LoweredTempRepresentation.RuntimeRc, Type: null })
            {
                _tempOwnershipFacts[release.SourceTemp] = fact with { Type = type };
            }
        }
    }

    private static TypeRef? FlatOwnedType(string typeName) => typeName switch
    {
        "String" => new TypeRef.TStr(),
        "Bytes" => new TypeRef.TBytes(),
        _ => null,
    };
}
