namespace Ashes.Semantics;

internal static partial class PerceusLifetimePlacement
{
    // How an arena cell the owner is stored into holds the owner: borrowing its reference (the
    // owner outlives every use of the cell), retaining one, retaining one the cell's releasing copy
    // at a back edge or the function's result takes over (no cell only closures hold), or retaining one
    // that a copy-out past the owner's region reads before a release the placement adds after that copy.
    private enum ArenaCellRetain
    {
        Borrow,
        Retain,
        RetainUnlessClosureHeld,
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
        bool callTextCopy = false;
        foreach (IrInst instruction in instructions)
        {
            if (instruction is IrInst.CopyOutArena { RuntimeManaged: true, Purpose: IrInst.CopyOutPurpose.RcNormalization } copy
                && ownerAliases.Contains(copy.SrcTemp)
                && childRetainingCopies?.Contains(copy) != true)
            {
                if (!CopiesBytesOnly(copy) && !IsOwnOwnerValue(instructions, copy.SrcTemp, ownerSlot))
                {
                    return ArenaCellRetain.RetainUnlessClosureHeld;
                }

                bool callText = CopiesTextOfACall(instructions, copy, ownerSlot);
                callTextCopy |= callText;
                ownValueCopy |= !callText;
            }
        }

        if (!ownValueCopy && !callTextCopy)
        {
            return ArenaCellRetain.Borrow;
        }

        ArenaCellRetain retained = ownValueCopy ? ArenaCellRetain.Retain : ArenaCellRetain.RetainUnlessClosureHeld;
        List<int>? escapes = FindRegionEscapes(instructions, blocks, region, ownerSlot, ownerAliases);
        if (escapes is null)
        {
            return retained;
        }

        if (escapes.Count == 0)
        {
            return ArenaCellRetain.Borrow;
        }

        escapeLoad = escapes.Count == 1 ? escapes[0] : -1;
        return escapeLoad >= 0 ? ArenaCellRetain.RetainUntilCopiedOut : retained;
    }

    // A copy of a text or a big integer (`acc + show(Some(v))` copies what `show` answered out of the
    // call's region): the value has no children, so the copy releases none, whatever cell the owner
    // was stored into for the call (GRC_NO_BYTESCOPYRELEASESNOCELL).
    private static bool CopiesBytesOnly(IrInst.CopyOutArena copy)
        => copy is { StaticSizeBytes: -1 or IrInst.CopyOutArena.BigIntSize, DeferredElementType: null }
            && Environment.GetEnvironmentVariable("GRC_NO_BYTESCOPYRELEASESNOCELL") is null;

    // Such a copy of anything but the owner itself: `go(i - 1)(sum + k(i))(st)(given (j) -> match r with
    // ..)`, `r` an arena cell over the owner that only the next round's closure reads. The round's copy
    // of `k(i)` made the store into `r` retain, though no copy of `r` takes that reference over. The
    // cells only closures hold borrow; one the function answers (`a :: loop(i + 1)(n)(a)`) outlives the
    // owner and retains as before (GRC_NO_CALLTEXTCOPYNOOWNVALUE).
    private static bool CopiesTextOfACall(List<IrInst> instructions, IrInst.CopyOutArena copy, int ownerSlot)
        => CopiesBytesOnly(copy)
            && Environment.GetEnvironmentVariable("GRC_NO_CALLTEXTCOPYNOOWNVALUE") is null
            && !IsOwnOwnerValue(instructions, copy.SrcTemp, ownerSlot);

    // A borrowing arena cell holds the owner's own reference, so a field read back out of it is
    // the owner (or a part of it) as surely as the stored alias: a copy that reads the cell and
    // retains the field it read keeps the owner live until that retain
    // (`GRC_NO_BORROWINGCELLFIELDREAD` turns this off).
    private static HashSet<int> WithBorrowingCellFieldReads(
        List<IrInst> instructions,
        List<Block> blocks,
        HashSet<int> region,
        HashSet<int> ownerAliases,
        HashSet<int> arenaAdtCells,
        IReadOnlySet<IrInst>? callResultCopies)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_BORROWINGCELLFIELDREAD") is not null)
        {
            return ownerAliases;
        }

        // A call may answer such a cell out of a closure's captures: the copy of what it answered
        // reads the owner as the copy of the cell itself does.
        if (callResultCopies is { Count: > 0 })
        {
            arenaAdtCells = [.. arenaAdtCells, .. instructions.OfType<IrInst.CopyOutArena>().Where(callResultCopies.Contains).Select(copy => copy.SrcTemp)];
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

    // The borrowing cells and the arena cells holding the owner through another value: a closure over
    // it (`Some(mk(t))`), or a slot of its own. Only a store of the owner itself gets a retain, so
    // where the function's cells retain, such a cell still borrows, and a copy reading its field
    // needs the owner until it has copied the field. The owner's release stood in front of
    // that copy, which then retained a freed capture (GRC_NO_CELLREACHINGOWNERREADBACK).
    private static HashSet<int> WithCellsReachingTheOwner(
        List<IrInst> instructions,
        List<Block> blocks,
        HashSet<int> region,
        int ownerSlot,
        HashSet<int> ownerAliases,
        HashSet<int> arenaAdtCells,
        HashSet<int> borrowingArenaCells)
    {
        if (arenaAdtCells.Count == 0 || Environment.GetEnvironmentVariable("GRC_NO_CELLREACHINGOWNERREADBACK") is not null)
        {
            return borrowingArenaCells;
        }

        var own = new HashSet<int>();
        var cells = new HashSet<int>(borrowingArenaCells);
        foreach (int blockIndex in region.Order())
        {
            for (int i = blocks[blockIndex].Start; i < blocks[blockIndex].End; i++)
            {
                switch (instructions[i])
                {
                    case IrInst.LoadLocal load when load.Slot == ownerSlot:
                        own.Add(load.Target);
                        break;
                    case IrInst.Borrow borrow when own.Contains(borrow.SourceTemp):
                        own.Add(borrow.Target);
                        break;
                    case IrInst.SetAdtField store when arenaAdtCells.Contains(store.Ptr)
                        && ownerAliases.Contains(store.Source)
                        && !own.Contains(store.Source):
                        cells.Add(store.Ptr);
                        break;
                }
            }
        }

        return cells;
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
    private static bool AddEscapedCellRelease(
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
            return false;
        }

        int lastRead = LastCopyOutRead(instructions, escapeLoad);
        int releaseBlock = lastRead < 0 ? -1 : PostDominatingBlockAfter(blocks, FindBlock(blocks, escapeLoad), lastRead);
        if (releaseBlock < 0)
        {
            return false;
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
        return true;
    }

    // The releases of the references retaining arena cells took: after the copy-out that reads the
    // one alias carried past the owner's region, or else before the function's returns.
    private static void AddRetainingCellReleases(
        List<IrInst> instructions,
        List<Block> blocks,
        ArenaCellRetain retain,
        int escapeLoad,
        HashSet<int> ownerAliases,
        HashSet<int> arenaAdtCells,
        IrInst.RcDrop anchor,
        string functionLabel,
        bool returnsScalar,
        Dictionary<int, List<IrInst>> insertions,
        ref int tempCount,
        ref int localCount)
    {
        bool escapedReleased = retain == ArenaCellRetain.RetainUntilCopiedOut
            && AddEscapedCellRelease(
                instructions, blocks, ownerAliases, arenaAdtCells, anchor, escapeLoad, insertions, ref tempCount, ref localCount);
        if (retain != ArenaCellRetain.Borrow && !escapedReleased)
        {
            AddReturnedCellReleases(
                instructions, blocks, ownerAliases, arenaAdtCells, anchor, functionLabel, returnsScalar, insertions, ref tempCount, ref localCount);
        }
    }

    // A retaining arena cell's reference outlives every reader of the cell once the function
    // returns a reference-counted value: such a value never points at arena memory, so nothing the
    // caller receives reaches the cell, and the reference is released right before the return. In a
    // function with loops each back edge is decided on its own (PlanBackEdgeCells). An await keeps
    // the reference, as does a return of anything else (GRC_NO_RETURNEDCELLRELEASE).
    private static void AddReturnedCellReleases(
        List<IrInst> instructions,
        List<Block> blocks,
        HashSet<int> ownerAliases,
        HashSet<int> arenaAdtCells,
        IrInst.RcDrop anchor,
        string functionLabel,
        bool returnsScalar,
        Dictionary<int, List<IrInst>> insertions,
        ref int tempCount,
        ref int localCount)
    {
        if (localCount < 0
            || Environment.GetEnvironmentVariable("GRC_NO_RETURNEDCELLRELEASE") is not null)
        {
            return;
        }

        List<int> cellStores = RetainingCellStores(instructions, ownerAliases, arenaAdtCells, insertions);
        BackEdgeCellPlan? loops = null;
        if (cellStores.Count == 0
            || (HasBackEdgeOrAwait(instructions) && (loops = PlanBackEdgeCells(instructions, blocks, ownerAliases, cellStores)) is null))
        {
            return;
        }

        List<int> pendingSlots = [];
        foreach (int index in cellStores)
        {
            int slot = localCount++;
            pendingSlots.Add(slot);
            AddInsertion(insertions, index + 1, new IrInst.StoreLocal(slot, ((IrInst.SetAdtField)instructions[index]).Source));
        }

        int zero = tempCount++;
        AddInsertion(insertions, 0, new IrInst.LoadConstInt(zero, 0));
        foreach (int slot in pendingSlots)
        {
            AddInsertion(insertions, 0, new IrInst.StoreLocal(slot, zero));
        }

        if (loops is not null)
        {
            AddBackEdgeCellReleases(insertions, loops, pendingSlots, anchor, ref tempCount);
        }

        for (int index = 0; index < instructions.Count; index++)
        {
            if (instructions[index] is IrInst.Label copied && copied.Name.StartsWith(Lowering.ReturnedResultCopiedLabel, StringComparison.Ordinal))
            {
                AddCopiedResultCellRelease(insertions, index + 1, pendingSlots, anchor, ref tempCount);
            }

            if (instructions[index] is IrInst.Return ret && loops?.ReturnMayHoldCell(ret) != true)
            {
                string skipLabel = returnsScalar && Environment.GetEnvironmentVariable("GRC_NO_SCALARRETURNEDCELLRELEASE") is null
                    ? ""
                    : $"{functionLabel}_returned_cell_{anchor.OwnerSlot}_{index}";
                AddReturnedCellRelease(insertions, index, ret.Source, pendingSlots, anchor, skipLabel, ref tempCount);
            }
        }
    }

    // Where the function has replaced its result by a copy sharing nothing, no cell of its own is
    // reached any more, though the result it returns is an arena value.
    private static void AddCopiedResultCellRelease(
        Dictionary<int, List<IrInst>> insertions,
        int index,
        List<int> pendingSlots,
        IrInst.RcDrop anchor,
        ref int tempCount)
    {
        foreach (int slot in pendingSlots)
        {
            int pending = tempCount++;
            AddInsertion(insertions, index, new IrInst.LoadLocal(pending, slot));
            AddInsertion(insertions, index, anchor with { SourceTemp = pending, OwnerSlot = -1, MayBeEmpty = true });
            int cleared = tempCount++;
            AddInsertion(insertions, index, new IrInst.LoadConstInt(cleared, 0));
            AddInsertion(insertions, index, new IrInst.StoreLocal(slot, cleared));
        }
    }

    // The field stores of arena cells that take a reference of their own to the owner.
    private static List<int> RetainingCellStores(List<IrInst> instructions, HashSet<int> ownerAliases, HashSet<int> arenaAdtCells, Dictionary<int, List<IrInst>> insertions)
        => [.. insertions
            .Where(insertion => insertion.Key < instructions.Count
                && instructions[insertion.Key] is IrInst.SetAdtField store
                && arenaAdtCells.Contains(store.Ptr)
                && ownerAliases.Contains(store.Source)
                && insertion.Value.Exists(inserted => inserted is IrInst.RcDup dup && dup.SourceTemp == store.Source))
            .Select(insertion => insertion.Key)];

    // Behind a counted result only, tested at run time, unless the skip label is empty: a function
    // returning a scalar reaches no cell through its result, whose word tests as uncounted
    // (GRC_NO_SCALARRETURNEDCELLRELEASE).
    private static void AddReturnedCellRelease(
        Dictionary<int, List<IrInst>> insertions,
        int returnIndex,
        int returnedTemp,
        List<int> pendingSlots,
        IrInst.RcDrop anchor,
        string skipLabel,
        ref int tempCount)
    {
        bool tested = skipLabel.Length > 0;
        if (tested)
        {
            int counted = tempCount++;
            AddInsertion(insertions, returnIndex, new IrInst.IsReferenceCounted(counted, returnedTemp));
            AddInsertion(insertions, returnIndex, new IrInst.JumpIfFalse(counted, skipLabel));
        }

        foreach (int slot in pendingSlots)
        {
            int pending = tempCount++;
            AddInsertion(insertions, returnIndex, new IrInst.LoadLocal(pending, slot));
            AddInsertion(insertions, returnIndex, anchor with { SourceTemp = pending, OwnerSlot = -1, MayBeEmpty = true });
        }

        if (tested)
        {
            AddInsertion(insertions, returnIndex, new IrInst.Label(skipLabel));
        }
    }

    // A branch to a label defined at or before it (a tail-call loop's back edge), or an await. The
    // loop of an inline list drop (`rcdrop_list`) only releases, and the one copying a list into the
    // arena (`counted_list_arena_copy`) only reads it, so their back edges do not count. Nor does
    // that of a copy of a call's list onto the counted heap (`rc_normalize_list`, made inline where
    // the callee is not known to return its list owned: a local function captured by the caller, as
    // `entriesOf` is by `asCell lower k = match active("b")(entriesOf(k)) with ..`), which retains
    // what the cells hold (GRC_NO_LISTCOPYNOBACKEDGE).
    private static bool HasBackEdgeOrAwait(List<IrInst> instructions)
    {
        bool listCopyCounts = Environment.GetEnvironmentVariable("GRC_NO_LISTCOPYNOBACKEDGE") is not null;
        HashSet<string> defined = new(StringComparer.Ordinal);
        foreach (IrInst instruction in instructions)
        {
            switch (instruction)
            {
                case IrInst.Label label when !label.Name.StartsWith("rcdrop_list_", StringComparison.Ordinal)
                    && (listCopyCounts || !label.Name.StartsWith("rc_normalize_list_", StringComparison.Ordinal))
                    && !label.Name.StartsWith("counted_list_arena_copy_", StringComparison.Ordinal):
                    defined.Add(label.Name);
                    break;
                case IrInst.Jump jump when defined.Contains(jump.Target):
                case IrInst.JumpIfFalse branch when defined.Contains(branch.Target):
                case IrInst.AwaitTask:
                    return true;
                case IrInst.SwitchTag switchTag when defined.Contains(switchTag.DefaultLabel)
                    || switchTag.Cases.Any(c => defined.Contains(c.Label)):
                    return true;
            }
        }

        return false;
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
                case IrInst.CmpIntNe or IrInst.CmpIntEq or IrInst.CallKnown when IsPresenceTestOrDrop(instruction, cell):
                    break;
                default:
                    return -1;
            }

            last = i;
        }

        return last;
    }

    // The loaded value released where the function drops a call result it owns (`general_rc_owned`:
    // a test for an absent result, then its dropper called on it) is read by that test and that drop
    // alone; the cell's retain is released after the drop (GRC_NO_DROPPEDESCAPEREAD turns this off).
    private static bool IsPresenceTestOrDrop(IrInst instruction, HashSet<int> cell)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_DROPPEDESCAPEREAD") is not null)
        {
            return false;
        }

        return instruction switch
        {
            IrInst.CmpIntNe test => cell.Contains(test.Left) != cell.Contains(test.Right),
            IrInst.CmpIntEq test => cell.Contains(test.Left) != cell.Contains(test.Right),
            IrInst.CallKnown call => cell.Contains(call.ArgTemp)
                && !cell.Contains(call.EnvTemp)
                && call.FuncLabel.StartsWith("__rcdrop", StringComparison.Ordinal),
            _ => false,
        };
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
