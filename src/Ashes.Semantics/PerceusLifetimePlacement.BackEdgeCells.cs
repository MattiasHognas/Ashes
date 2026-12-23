namespace Ashes.Semantics;

/// <summary>
/// The reference an arena cell took to an owner, in a function with loops. The back edge's copy of a
/// successor takes over the references of the cells it copies, so such a function kept every one of
/// them: a call storing a name in a cell (`match lower(Var(binding))(k) with ..`), inlined into a
/// tail-call loop, left one reference behind at each iteration. Whether the cell reaches a successor
/// is decided for each back edge here. An edge the cell does not reach releases the reference right
/// before its jump; an edge it reaches forgets it, as before, for the copy to take over
/// (GRC_NO_BACKEDGECELLRELEASE). No program is known that takes the second kind of edge: a loop
/// carrying the cell has had its owner placed by another rule in every one tried. That edge is
/// reasoned about and untested.
/// </summary>
internal static partial class PerceusLifetimePlacement
{
    private sealed record CellLoop(int EdgeBlock, int HeaderBlock, HashSet<int> Blocks);

    // The back-edge jumps the reference is released before and those it is forgotten before, and the
    // values that may reach a cell. Null when the function's loops are not understood.
    private sealed record BackEdgeCellPlan(List<int> Releases, List<int> Forgets, HashSet<int> Reaching)
    {
        public bool ReturnMayHoldCell(IrInst.Return ret)
            => Releases.Count + Forgets.Count > 0 && Reaching.Contains(ret.Source);
    }

    // Before each back edge, the pending references are released, or left to the copy of a successor
    // holding the cell, and their slots emptied for the next iteration.
    private static void AddBackEdgeCellReleases(Dictionary<int, List<IrInst>> insertions, BackEdgeCellPlan plan, List<int> pendingSlots, IrInst.RcDrop anchor, ref int tempCount)
    {
        foreach (int jump in plan.Releases.Concat(plan.Forgets))
        {
            foreach (int slot in plan.Releases.Contains(jump) ? pendingSlots : [])
            {
                int pending = tempCount++;
                AddInsertion(insertions, jump, new IrInst.LoadLocal(pending, slot));
                AddInsertion(insertions, jump, anchor with { SourceTemp = pending, OwnerSlot = -1, MayBeEmpty = true });
            }

            int cleared = tempCount++;
            AddInsertion(insertions, jump, new IrInst.LoadConstInt(cleared, 0));
            foreach (int slot in pendingSlots)
            {
                AddInsertion(insertions, jump, new IrInst.StoreLocal(slot, cleared));
            }
        }
    }

    private static BackEdgeCellPlan? PlanBackEdgeCells(List<IrInst> instructions, List<Block> blocks, HashSet<int> ownerAliases, List<int> cellStores)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_BACKEDGECELLRELEASE") is not null
            || instructions.Exists(instruction => instruction is IrInst.AwaitTask)
            || CollectValuesReachingCell(instructions, ownerAliases, cellStores) is not { } reaching)
        {
            return null;
        }

        var plan = new BackEdgeCellPlan([], [], reaching);
        foreach (CellLoop loop in CollectCellLoops(instructions, blocks))
        {
            int stored = cellStores.Count(store => loop.Blocks.Contains(FindBlock(blocks, store)));
            if (stored == 0)
            {
                // A loop beside the cell, in which nothing reads it, cannot hand it to a successor.
                if (LoopReads(instructions, blocks, loop, reaching))
                {
                    return null;
                }

                continue;
            }

            int jump = blocks[loop.EdgeBlock].End - 1;
            if (stored != cellStores.Count || instructions[jump] is not IrInst.Jump)
            {
                return null;
            }

            bool copyTakesOver = SuccessorHoldsCell(instructions, blocks, loop, reaching)
                && !BackEdgeCopiesOnlyReadCells(instructions, blocks, loop, reaching, cellStores);
            (copyTakesOver ? plan.Forgets : plan.Releases).Add(jump);
        }

        return plan;
    }

    // The loops of the function, one for each back edge, without those that only release or copy a
    // list.
    private static List<CellLoop> CollectCellLoops(List<IrInst> instructions, List<Block> blocks)
    {
        var loops = new List<CellLoop>();
        for (int blockIndex = 0; blockIndex < blocks.Count; blockIndex++)
        {
            foreach (int header in blocks[blockIndex].Successors.Where(successor => successor <= blockIndex))
            {
                if (instructions[blocks[header].Start] is IrInst.Label { Name: var name }
                    && (name.StartsWith("rcdrop_list_", StringComparison.Ordinal) || name.StartsWith("rc_normalize_list_", StringComparison.Ordinal)))
                {
                    continue;
                }

                var members = new HashSet<int> { header, blockIndex };
                var pending = new Stack<int>([blockIndex]);
                while (pending.TryPop(out int current))
                {
                    foreach (int predecessor in current == header ? [] : blocks[current].Predecessors)
                    {
                        if (members.Add(predecessor))
                        {
                            pending.Push(predecessor);
                        }
                    }
                }

                // Reached from the function's start without passing the label: a jump back in the
                // text alone, to a join further on.
                if (header != 0 && members.Contains(0))
                {
                    continue;
                }

                loops.Add(new CellLoop(blockIndex, header, members));
            }
        }

        return loops;
    }

    private static bool LoopReads(List<IrInst> instructions, List<Block> blocks, CellLoop loop, HashSet<int> reaching)
        => loop.Blocks.Any(blockIndex => instructions
            .GetRange(blocks[blockIndex].Start, blocks[blockIndex].End - blocks[blockIndex].Start)
            .Exists(instruction => StateMachineTransform.GetUsedTemps(instruction).Any(reaching.Contains)));

    // Every temp whose value may point at a cell: the owner's aliases, the cells, and whatever is
    // read from, stored into or computed over one of them, whichever way control goes. Null when
    // such a value is written where it is not followed.
    private static HashSet<int>? CollectValuesReachingCell(List<IrInst> instructions, HashSet<int> ownerAliases, List<int> cellStores)
    {
        var reaching = new HashSet<int>(ownerAliases);
        reaching.UnionWith(cellStores.Select(index => ((IrInst.SetAdtField)instructions[index]).Ptr));
        var slots = new HashSet<int>();
        bool copiesAreNew = Environment.GetEnvironmentVariable("GRC_NO_BACKEDGECOPYONLYREADSCELL") is null;
        HashSet<int> allocated = CollectNewCells(instructions, copiesAreNew);
        var unfollowed = new HashSet<int>();
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (IrInst instruction in instructions)
            {
                if (instruction is IrInst.LoadLocal load)
                {
                    changed |= slots.Contains(load.Slot) && reaching.Add(load.Target);
                    continue;
                }

                if (HoldsNoPointerToOperand(instruction) || !StateMachineTransform.GetUsedTemps(instruction).Any(reaching.Contains))
                {
                    continue;
                }

                switch (instruction)
                {
                    case IrInst.StoreLocal store:
                        changed |= slots.Add(store.Slot);
                        break;
                    case IrInst.StoreMemOffset { BasePtr: var cell, Source: var stored } when !reaching.Contains(stored) || allocated.Contains(cell):
                        changed |= reaching.Contains(stored) && reaching.Add(cell);
                        break;
                    case IrInst.SetAdtField { Ptr: var cell, Source: var stored } when !reaching.Contains(stored) || allocated.Contains(cell):
                        changed |= reaching.Contains(stored) && reaching.Add(cell);
                        break;
                    // A store through a pointer read back out of a local (the last cell of the list a
                    // copy is building, linked to the next) is followed once the pointer is known
                    // to be among the values.
                    case IrInst.StoreMemOffset { BasePtr: var linked } when copiesAreNew:
                        unfollowed.Add(linked);
                        break;
                    default:
                        int[] defined = [.. StateMachineTransform.GetDefinedTemps(instruction)];
                        if (defined.Length == 0)
                        {
                            return null;
                        }

                        foreach (int temp in defined)
                        {
                            changed |= reaching.Add(temp);
                        }

                        break;
                }
            }
        }

        return unfollowed.IsSubsetOf(reaching) ? reaching : null;
    }

    // The cells the function builds. A copy's cell is as new as an allocation: the copy fills it
    // field by field, and the stores are followed like those into a cell built here.
    private static HashSet<int> CollectNewCells(List<IrInst> instructions, bool copiesAreNew)
        => [.. instructions
            .Where(instruction => instruction is IrInst.Alloc or IrInst.AllocStack or IrInst.AllocAdt or IrInst.AllocAdtStack
                || (copiesAreNew && instruction is IrInst.CopyOutArena { RuntimeManaged: true, Purpose: IrInst.CopyOutPurpose.RcNormalization }))
            .SelectMany(StateMachineTransform.GetDefinedTemps)];

    // An instruction whose result is a number, a truth value or a string of its own, or which only
    // reads, releases or returns its operand.
    private static bool HoldsNoPointerToOperand(IrInst instruction)
        => instruction is IrInst.AddInt or IrInst.SubInt or IrInst.MulInt or IrInst.DivInt or IrInst.DivUInt
            or IrInst.AddFloat or IrInst.SubFloat or IrInst.MulFloat or IrInst.DivFloat
            or IrInst.CmpIntEq or IrInst.CmpIntNe or IrInst.GetAdtTag or IrInst.TextByteLength
            or IrInst.IsReferenceCounted or IrInst.RcIsUnique or IrInst.ConcatStr or IrInst.TextFromInt or IrInst.TextFromFloat
            or IrInst.JumpIfFalse or IrInst.SwitchTag or IrInst.RcDrop or IrInst.Return
            || IsReleaseCall(instruction);

    private static bool IsReleaseCall(IrInst instruction)
        => instruction is IrInst.CallKnown { FuncLabel: var label } && label.StartsWith("__rcdrop_", StringComparison.Ordinal);

    // Whether a value that may point at the cell is in a local at the back edge that the next
    // iteration, or what follows the loop, reads before storing it. A local read only to release
    // the counted value in it (a predecessor's slot) holds nothing: a counted value has references
    // of its own to everything it reaches, and never points at arena memory.
    private static bool SuccessorHoldsCell(List<IrInst> instructions, List<Block> blocks, CellLoop loop, HashSet<int> reaching)
    {
        var usesByTemp = new Dictionary<int, List<IrInst>>();
        foreach (IrInst instruction in instructions)
        {
            foreach (int temp in StateMachineTransform.GetUsedTemps(instruction))
            {
                if (!usesByTemp.TryGetValue(temp, out List<IrInst>? uses))
                {
                    uses = [];
                    usesByTemp[temp] = uses;
                }

                uses.Add(instruction);
            }
        }

        foreach (int slot in instructions.OfType<IrInst.StoreLocal>().Where(store => reaching.Contains(store.Source)).Select(store => store.Slot).Distinct())
        {
            if (StoredCellReachesEdge(instructions, blocks, loop, slot, reaching)
                && SlotReadAsValueFrom(instructions, blocks, loop.HeaderBlock, slot, usesByTemp))
            {
                return true;
            }
        }

        return false;
    }

    // Backward from the edge: whether some path's last store to the slot within the iteration holds
    // a value that may point at the cell, or no store lies on it and the value came with the iteration.
    private static bool StoredCellReachesEdge(List<IrInst> instructions, List<Block> blocks, CellLoop loop, int slot, HashSet<int> reaching)
    {
        var seen = new HashSet<int> { loop.EdgeBlock };
        var pending = new Stack<int>([loop.EdgeBlock]);
        while (pending.TryPop(out int blockIndex))
        {
            int last = blocks[blockIndex].End - 1;
            while (last >= blocks[blockIndex].Start && !(instructions[last] is IrInst.StoreLocal store && store.Slot == slot))
            {
                last--;
            }

            if (last >= blocks[blockIndex].Start)
            {
                if (reaching.Contains(((IrInst.StoreLocal)instructions[last]).Source))
                {
                    return true;
                }

                continue;
            }

            foreach (int predecessor in blockIndex == loop.HeaderBlock ? [] : blocks[blockIndex].Predecessors)
            {
                if (loop.Blocks.Contains(predecessor) && seen.Add(predecessor))
                {
                    pending.Push(predecessor);
                }
            }
        }

        return false;
    }

    private static bool SlotReadAsValueFrom(List<IrInst> instructions, List<Block> blocks, int start, int slot, Dictionary<int, List<IrInst>> usesByTemp)
    {
        var seen = new HashSet<int> { start };
        var pending = new Stack<int>([start]);
        while (pending.TryPop(out int blockIndex))
        {
            bool stored = false;
            for (int index = blocks[blockIndex].Start; index < blocks[blockIndex].End && !stored; index++)
            {
                if (instructions[index] is IrInst.LoadLocal load && load.Slot == slot && !OnlyReleased(instructions, load.Target, usesByTemp, followSlots: true))
                {
                    return true;
                }

                stored = instructions[index] is IrInst.StoreLocal store && store.Slot == slot;
            }

            foreach (int successor in stored ? [] : blocks[blockIndex].Successors)
            {
                if (seen.Add(successor))
                {
                    pending.Push(successor);
                }
            }
        }

        return false;
    }

    // A loaded value that is tested, released where it is counted, or moved to a local every read of
    // which only does the same (the slot of the value before it).
    private static bool OnlyReleased(List<IrInst> instructions, int temp, Dictionary<int, List<IrInst>> usesByTemp, bool followSlots)
        => usesByTemp.GetValueOrDefault(temp, []).TrueForAll(use => use switch
        {
            IrInst.CmpIntNe or IrInst.CmpIntEq or IrInst.IsReferenceCounted or IrInst.RcDrop => true,
            IrInst.CallKnown call => IsReleaseCall(call) && call.EnvTemp != temp,
            IrInst.StoreLocal store => followSlots
                && instructions.OfType<IrInst.LoadLocal>().Where(load => load.Slot == store.Slot).All(load => OnlyReleased(instructions, load.Target, usesByTemp, followSlots: false)),
            _ => false,
        });

    // Whether the copies this loop makes of a successor holding a cell only read the field the cell's
    // reference is in: the lowering saw the child as borrowed from its binding (`loop(i + 1)(Cell(more))(more)`,
    // the text handed on by its name as well), so its copy took a reference of its own and released
    // none. Such a copy takes nothing over, and the edge releases the reference as one the cell does
    // not reach. Every read of that field off a value that may be the cell is looked at, in the copy's
    // branch for the cell's constructor where the branch is known; a read used any other way than to
    // test, retain or copy the child leaves the edge as it was (GRC_NO_BACKEDGECOPYONLYREADSCELL).
    private static bool BackEdgeCopiesOnlyReadCells(List<IrInst> instructions, List<Block> blocks, CellLoop loop, HashSet<int> reaching, List<int> cellStores)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_BACKEDGECOPYONLYREADSCELL") is not null)
        {
            return false;
        }

        var tagByLabel = new Dictionary<string, long>(StringComparer.Ordinal);
        var usesByTemp = new Dictionary<int, List<IrInst>>();
        foreach (IrInst instruction in instructions)
        {
            if (instruction is IrInst.SwitchTag branches)
            {
                foreach ((long tag, string label) in branches.Cases)
                {
                    tagByLabel[label] = tag;
                }
            }

            foreach (int temp in StateMachineTransform.GetUsedTemps(instruction))
            {
                if (!usesByTemp.TryGetValue(temp, out List<IrInst>? uses))
                {
                    uses = [];
                    usesByTemp[temp] = uses;
                }

                uses.Add(instruction);
            }
        }

        return cellStores.TrueForAll(storeIndex => instructions.Find(instruction => instruction is IrInst.AllocAdt allocation
                && allocation.Target == ((IrInst.SetAdtField)instructions[storeIndex]).Ptr) is IrInst.AllocAdt cell
            && FieldOfCellIsOnlyRead(instructions, blocks, loop, reaching, (IrInst.SetAdtField)instructions[storeIndex], cell.Tag, tagByLabel, usesByTemp));
    }

    private static bool FieldOfCellIsOnlyRead(
        List<IrInst> instructions,
        List<Block> blocks,
        CellLoop loop,
        HashSet<int> reaching,
        IrInst.SetAdtField store,
        long cellTag,
        Dictionary<string, long> tagByLabel,
        Dictionary<int, List<IrInst>> usesByTemp)
    {
        bool read = false;
        long? branchTag = null;
        for (int index = 0; index < instructions.Count; index++)
        {
            if (instructions[index] is IrInst.Label { Name: var name })
            {
                branchTag = tagByLabel.TryGetValue(name, out long tag)
                    ? tag
                    : name.StartsWith("rc_normalize_adt_end", StringComparison.Ordinal) ? null : branchTag;
                continue;
            }

            if (instructions[index] is not IrInst.GetAdtField field
                || field.FieldIndex != store.FieldIndex
                || !reaching.Contains(field.Ptr)
                || (branchTag is long known && known != cellTag)
                || !loop.Blocks.Contains(FindBlock(blocks, index)))
            {
                continue;
            }

            read = true;
            if (!usesByTemp.GetValueOrDefault(field.Target, []).TrueForAll(use => OnlyReadsCopiedChild(use, field.Target)))
            {
                return false;
            }
        }

        return read;
    }

    private static bool OnlyReadsCopiedChild(IrInst use, int child)
        => use switch
        {
            IrInst.IsReferenceCounted or IrInst.RcDup or IrInst.CopyOutArena or IrInst.CopyOutList or IrInst.CopyOutClosure
                or IrInst.GetAdtTag or IrInst.GetAdtField or IrInst.LoadMemOffset or IrInst.CmpIntNe or IrInst.CmpIntEq => true,
            IrInst.SetAdtField stored => stored.Source == child,
            _ => false,
        };
}
