namespace Ashes.Semantics;

internal static partial class PerceusLifetimePlacement
{
    // How an arena cell the owner is stored into holds the owner: borrowing its reference (the
    // owner outlives every use of the cell), retaining one the cell's releasing copy at a back edge
    // takes over, or retaining one that a copy-out past the owner's region reads before a release
    // the placement adds after that copy.
    private enum ArenaCellRetain
    {
        Borrow,
        Retain,
        RetainUntilCopiedOut,
    }

    // A copy of an owner alias makes the arena cells retain, since a cell holding the owner may
    // reach a back edge whose copy releases its children. A copy of the owner's own value carries
    // no cell, so on its own it leaves the cells borrowing, provided no alias outlives the owner's
    // region; one alias that a single copy-out past the region reads gets a retain and a release.
    // A copy among the hints (an arm or result normalization copy) retains the cell's children and
    // releases none of them, so it does not count (GRC_NO_CHILDRETAININGCOPY).
    private static ArenaCellRetain ClassifyArenaCells(
        List<IrInst> instructions,
        List<Block> blocks,
        HashSet<int> region,
        int ownerSlot,
        HashSet<int> ownerAliases,
        IReadOnlySet<IrInst>? childRetainingCopies,
        out int escapeLoad)
    {
        escapeLoad = -1;
        bool ownValueCopy = false;
        foreach (IrInst instruction in instructions)
        {
            if (instruction is IrInst.CopyOutArena { RuntimeManaged: true, Purpose: IrInst.CopyOutPurpose.RcNormalization } copy
                && ownerAliases.Contains(copy.SrcTemp)
                && childRetainingCopies?.Contains(copy) != true)
            {
                if (!IsOwnOwnerValue(instructions, copy.SrcTemp, ownerSlot))
                {
                    return ArenaCellRetain.Retain;
                }

                ownValueCopy = true;
            }
        }

        if (!ownValueCopy)
        {
            return ArenaCellRetain.Borrow;
        }

        List<int>? escapes = FindRegionEscapes(instructions, blocks, region, ownerSlot, ownerAliases);
        if (escapes is null)
        {
            return ArenaCellRetain.Retain;
        }

        if (escapes.Count == 0)
        {
            return ArenaCellRetain.Borrow;
        }

        escapeLoad = escapes.Count == 1 ? escapes[0] : -1;
        return escapeLoad >= 0 ? ArenaCellRetain.RetainUntilCopiedOut : ArenaCellRetain.Retain;
    }

    // A borrowing arena cell holds the owner's own reference, so a field read back out of it is
    // the owner (or a part of it) as surely as the stored alias: a copy that reads the cell and
    // retains the field it read keeps the owner live until that retain
    // (`GRC_NO_BORROWINGCELLFIELDREAD` turns this off).
    private static HashSet<int> WithBorrowingCellFieldReads(
        List<IrInst> instructions,
        List<Block> blocks,
        HashSet<int> region,
        HashSet<int> ownerAliases,
        HashSet<int> arenaAdtCells)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_BORROWINGCELLFIELDREAD") is not null)
        {
            return ownerAliases;
        }

        var aliases = new HashSet<int>(ownerAliases);
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (int blockIndex in region)
            {
                for (int i = blocks[blockIndex].Start; i < blocks[blockIndex].End; i++)
                {
                    changed |= instructions[i] switch
                    {
                        IrInst.GetAdtField field when arenaAdtCells.Contains(field.Ptr) && aliases.Contains(field.Ptr) => aliases.Add(field.Target),
                        IrInst.Borrow borrow when aliases.Contains(borrow.SourceTemp) => aliases.Add(borrow.Target),
                        _ => false,
                    };
                }
            }
        }

        return aliases;
    }

    // A copy of the owner's own value: its slot read, or a borrow of that read
    // (`GRC_NO_OWNVALUECOPY` turns the distinction off).
    private static bool IsOwnOwnerValue(List<IrInst> instructions, int temp, int ownerSlot)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_OWNVALUECOPY") is not null)
        {
            return false;
        }

        int current = temp;
        for (int depth = 0; depth < 16; depth++)
        {
            IrInst? definition = instructions.Find(instruction => instruction is IrInst.LoadLocal load && load.Target == current
                || instruction is IrInst.Borrow borrow && borrow.Target == current);
            switch (definition)
            {
                case IrInst.LoadLocal load:
                    return load.Slot == ownerSlot;
                case IrInst.Borrow borrow:
                    current = borrow.SourceTemp;
                    break;
                default:
                    return false;
            }
        }

        return false;
    }

    // The loads past the owner's region that read an alias out of a slot, or null when an alias
    // leaves the region another way: returned, or read by a load at or before its store (a
    // successor's back edge). The placed drop covers only uses inside the region.
    private static List<int>? FindRegionEscapes(
        List<IrInst> instructions,
        List<Block> blocks,
        HashSet<int> region,
        int ownerSlot,
        HashSet<int> ownerAliases)
    {
        var firstStoreBySlot = new Dictionary<int, int>();
        foreach (int blockIndex in region)
        {
            for (int i = blocks[blockIndex].Start; i < blocks[blockIndex].End; i++)
            {
                switch (instructions[i])
                {
                    case IrInst.StoreLocal store when store.Slot != ownerSlot && ownerAliases.Contains(store.Source):
                        firstStoreBySlot[store.Slot] = Math.Min(i, firstStoreBySlot.GetValueOrDefault(store.Slot, int.MaxValue));
                        break;
                    case IrInst.Return ret when ownerAliases.Contains(ret.Source):
                        return null;
                }
            }
        }

        var escapes = new List<int>();
        for (int i = 0; i < instructions.Count; i++)
        {
            if (instructions[i] is not IrInst.LoadLocal load || !firstStoreBySlot.TryGetValue(load.Slot, out int firstStore))
            {
                continue;
            }

            if (i <= firstStore)
            {
                return null;
            }

            if (!region.Contains(FindBlock(blocks, i)))
            {
                escapes.Add(i);
            }
        }

        return escapes;
    }

    // The retained reference of an arena cell carried past the owner's region by one load is
    // released once the cell has been read for the last time: a fresh slot records the value at
    // each retaining field store, and the block after the load's copy-out that every path from the load
    // reaches releases it (null-safe) and clears the slot. Without such a block, or when the load
    // is read by anything but a tag test or a field copy, the retain stays unreleased.
    private static void AddEscapedCellRelease(
        List<IrInst> instructions,
        List<Block> blocks,
        HashSet<int> ownerAliases,
        HashSet<int> arenaAdtCells,
        IrInst.RcDrop anchor,
        int escapeLoad,
        Dictionary<int, List<IrInst>> insertions,
        ref int tempCount,
        ref int localCount)
    {
        if (localCount < 0 || Environment.GetEnvironmentVariable("GRC_NO_ESCAPEDCELLRELEASE") is not null)
        {
            return;
        }

        int lastRead = LastCopyOutRead(instructions, escapeLoad);
        int releaseBlock = lastRead < 0 ? -1 : PostDominatingBlockAfter(blocks, FindBlock(blocks, escapeLoad), lastRead);
        if (releaseBlock < 0)
        {
            return;
        }

        int pendingSlot = localCount++;
        int zero = tempCount++;
        AddInsertion(insertions, 0, new IrInst.LoadConstInt(zero, 0));
        AddInsertion(insertions, 0, new IrInst.StoreLocal(pendingSlot, zero));
        foreach ((int index, List<IrInst> added) in insertions.ToList())
        {
            if (index < instructions.Count
                && instructions[index] is IrInst.SetAdtField store
                && arenaAdtCells.Contains(store.Ptr)
                && ownerAliases.Contains(store.Source)
                && added.Any(inserted => inserted is IrInst.RcDup dup && dup.SourceTemp == store.Source))
            {
                AddInsertion(insertions, index + 1, new IrInst.StoreLocal(pendingSlot, store.Source));
            }
        }

        int start = blocks[releaseBlock].Start;
        int at = start < instructions.Count && instructions[start] is IrInst.Label ? start + 1 : start;
        int pending = tempCount++;
        int cleared = tempCount++;
        AddInsertion(insertions, at, new IrInst.LoadLocal(pending, pendingSlot));
        AddInsertion(insertions, at, anchor with { SourceTemp = pending, OwnerSlot = -1, MayBeEmpty = true });
        AddInsertion(insertions, at, new IrInst.LoadConstInt(cleared, 0));
        AddInsertion(insertions, at, new IrInst.StoreLocal(pendingSlot, cleared));
    }

    // The index of the last instruction that reads the loaded cell, when every read is a tag test,
    // a borrow, a field read, or a copy (a field read's value only tested, duplicated or copied);
    // otherwise -1.
    private static int LastCopyOutRead(List<IrInst> instructions, int escapeLoad)
    {
        var cell = new HashSet<int> { ((IrInst.LoadLocal)instructions[escapeLoad]).Target };
        var fields = new HashSet<int>();
        int last = escapeLoad;
        for (int i = escapeLoad + 1; i < instructions.Count; i++)
        {
            IrInst instruction = instructions[i];
            bool readsCell = StateMachineTransform.GetUsedTemps(instruction).Any(temp => cell.Contains(temp) || fields.Contains(temp));
            if (!readsCell)
            {
                continue;
            }

            switch (instruction)
            {
                case IrInst.Borrow borrow when cell.Contains(borrow.SourceTemp):
                    cell.Add(borrow.Target);
                    break;
                case IrInst.GetAdtField field when cell.Contains(field.Ptr):
                    fields.Add(field.Target);
                    break;
                case IrInst.GetAdtTag or IrInst.IsReferenceCounted or IrInst.RcDup or IrInst.CopyOutArena:
                    break;
                default:
                    return -1;
            }

            last = i;
        }

        return last;
    }

    // The first block past an instruction that every path from a block reaches before leaving the
    // function or looping back to it; -1 when none does.
    private static int PostDominatingBlockAfter(List<Block> blocks, int fromBlock, int afterIndex)
    {
        for (int candidate = 0; candidate < blocks.Count; candidate++)
        {
            if (blocks[candidate].Start > afterIndex && AllPathsReach(blocks, fromBlock, candidate))
            {
                return candidate;
            }
        }

        return -1;
    }

    private static bool AllPathsReach(List<Block> blocks, int fromBlock, int target)
    {
        var seen = new HashSet<int> { fromBlock };
        var work = new Stack<int>();
        work.Push(fromBlock);
        while (work.Count > 0)
        {
            Block block = blocks[work.Pop()];
            if (block.Successors.Count == 0)
            {
                return false;
            }

            foreach (int successor in block.Successors)
            {
                if (successor == target)
                {
                    continue;
                }

                if (blocks[successor].Start <= blocks[fromBlock].Start)
                {
                    return false;
                }

                if (seen.Add(successor))
                {
                    work.Push(successor);
                }
            }
        }

        return true;
    }
}
