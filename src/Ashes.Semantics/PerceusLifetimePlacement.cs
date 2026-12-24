namespace Ashes.Semantics;

/// <summary>
/// An instruction list whose ordinary-value lifetime markers have been placed, together with the
/// temp count after the placement's own dup temps.
/// </summary>
/// <param name="Instructions">The instruction list with placed lifetime markers.</param>
/// <param name="TempCount">The temp count including temps the placement introduced.</param>
/// <param name="LocalCount">The local count including slots the placement introduced; -1 when the caller gave none.</param>
internal sealed record LifetimePlacementResult(List<IrInst> Instructions, int TempCount, int LocalCount = -1);

/// <summary>
/// Moves erased ordinary-value lifetime markers from lexical scope exits to control-flow precise
/// last-use points. Resource cleanup is deliberately outside this pass.
/// </summary>
internal static partial class PerceusLifetimePlacement
{
    public static IrProgram Place(IrProgram program, IReadOnlySet<IrInst>? borrowedArgumentCalls = null, IReadOnlySet<IrInst>? resultIndependentCalls = null)
    {
        IrFunction entry = Ashes.Frontend.CompilePhaseTiming.Measure("lower.placement.entry", () => Place(program.EntryFunction, borrowedArgumentCalls, resultIndependentCalls));
        var functions = new List<IrFunction>(program.Functions.Count);
        Ashes.Frontend.CompilePhaseTiming.Measure("lower.placement.functions", () =>
        {
            foreach (IrFunction function in program.Functions)
            {
                functions.Add(Place(function, borrowedArgumentCalls, resultIndependentCalls));
            }
        });

        return program with { EntryFunction = entry, Functions = functions };
    }

    public static IrFunction Place(IrFunction function, IReadOnlySet<IrInst>? borrowedArgumentCalls = null, IReadOnlySet<IrInst>? resultIndependentCalls = null)
    {
        // A coroutine's markers are placed on its linear pre-transform body, where the await
        // boundary is still an ordinary CFG edge. Its split state-dispatch form is not a second
        // placement candidate.
        if (function.LifetimesPlaced)
        {
            return function;
        }

        LifetimePlacementResult placed = Place([.. function.Instructions], function.TempCount, function.Label, borrowedArgumentCalls, function.LocalCount, resultIndependentCalls, function.ReturnsScalar);
        return function with
        {
            Instructions = placed.Instructions,
            TempCount = placed.TempCount,
            LocalCount = placed.LocalCount,
            LifetimesPlaced = true,
        };
    }

    /// <summary>
    /// Places lifetime markers on a linear instruction list. A coroutine body uses this before its
    /// state-machine split, so the placement sees the <see cref="IrInst.AwaitTask"/> boundary as an
    /// ordinary control-flow edge rather than a suspend that returns to its caller.
    /// </summary>
    public static LifetimePlacementResult Place(
        List<IrInst> body,
        int bodyTempCount,
        string functionLabel,
        IReadOnlySet<IrInst>? borrowedArgumentCalls = null,
        int localCount = -1,
        IReadOnlySet<IrInst>? resultIndependentCalls = null,
        bool returnsScalar = false)
    {
        List<IrInst> instructions = [.. body];
        int tempCount = bodyTempCount;
        int[] ownerSlots = instructions
            .OfType<IrInst.RcDrop>()
            .Where(drop => drop.OwnerSlot >= 0)
            .Select(drop => drop.OwnerSlot)
            .Distinct()
            .ToArray();
        int[]? dominators = null;
        var usedTempsByInstruction = new Dictionary<IrInst, int[]>(
            ReferenceEqualityComparer.Instance);
        HashSet<int> arenaAdtCells = CollectArenaAdtCells(instructions);

        foreach (int ownerSlot in ownerSlots)
        {
            if (!TryFindSoleAnchor(instructions, ownerSlot, out IrInst.RcDrop? anchor, out int anchorIndex))
            {
                continue;
            }

            PlaceOwner(
                instructions, ownerSlot, anchor, anchorIndex,
                ref tempCount, ref localCount, ref dominators, usedTempsByInstruction,
                functionLabel, borrowedArgumentCalls, arenaAdtCells, resultIndependentCalls, returnsScalar);
        }

        return new LifetimePlacementResult(instructions, tempCount, localCount);
    }

    // The owner's single lexical release anchor and its index; an owner with no anchor or more
    // than one keeps its lexical placement.
    private static bool TryFindSoleAnchor(
        List<IrInst> instructions,
        int ownerSlot,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out IrInst.RcDrop? anchor,
        out int anchorIndex)
    {
        anchor = null;
        anchorIndex = -1;
        for (int index = 0; index < instructions.Count; index++)
        {
            if (instructions[index] is IrInst.RcDrop { OwnerSlot: var slot } candidate && slot == ownerSlot)
            {
                if (anchor is not null)
                {
                    anchor = null;
                    return false;
                }

                anchor = candidate;
                anchorIndex = index;
            }
        }

        return anchor is not null;
    }

    // The ADT cells that never release the fields stored into them: an arena- or stack-allocated
    // cell embeds an owner alias without a reference of its own, exactly like a StoreMemOffset into
    // a list literal's cons cell, so the owner stays live while the cell does and the store gets no
    // compensating dup (only a runtime-managed cell owns its field's reference and releases it).
    private static HashSet<int> CollectArenaAdtCells(List<IrInst> instructions)
    {
        var cells = new HashSet<int>();
        foreach (IrInst instruction in instructions)
        {
            switch (instruction)
            {
                case IrInst.AllocAdt { RuntimeManaged: false } alloc:
                    cells.Add(alloc.Target);
                    break;
                case IrInst.AllocAdtStack allocStack:
                    cells.Add(allocStack.Target);
                    break;
            }
        }

        return cells;
    }

    private static void PlaceOwner(
        List<IrInst> instructions,
        int ownerSlot,
        IrInst.RcDrop anchor,
        int anchorIndex,
        ref int tempCount,
        ref int localCount,
        ref int[]? dominators,
        Dictionary<IrInst, int[]> usedTempsByInstruction,
        string functionLabel,
        IReadOnlySet<IrInst>? borrowedArgumentCalls,
        HashSet<int> arenaAdtCells,
        IReadOnlySet<IrInst>? resultIndependentCalls,
        bool returnsScalar)
    {
        if (!TryRemoveLexicalAnchor(instructions, ownerSlot, anchor, anchorIndex, out OwnerRegion owner))
        {
            return;
        }

        List<Block> blocks = BuildBlocks(instructions);
        int definitionBlock = FindBlock(blocks, owner.DefinitionIndex);
        int boundaryBlock = FindBlock(blocks, Math.Min(owner.BoundaryIndex, Math.Max(0, instructions.Count - 1)));
        if (definitionBlock < 0 || boundaryBlock < 0)
        {
            return;
        }

        dominators = CurrentDominators(blocks, dominators);
        HashSet<int> region = ReachableBeforeBoundary(
            instructions, blocks, dominators, definitionBlock, boundaryBlock, functionLabel);
        if (region.Count == 0)
        {
            return;
        }

        HashSet<int> ownerAliases = CollectOwnerAliases(instructions, blocks, region, ownerSlot, arenaAdtCells, resultIndependentCalls);

        // An arena cell the owner is stored into borrows the owner's reference, unless an alias
        // carries the cell to a tail-call back edge: the back edge's copy of a by-name arena
        // successor releases the dying successor's children as owned references, so such a store
        // retains one for it exactly as a runtime-managed cell's store does.
        IReadOnlySet<IrInst>? callResultCopies = (resultIndependentCalls as ResultIndependentCallSet)?.CallResultCopies;
        ArenaCellRetain retain = ClassifyArenaCells(instructions, blocks, region, ownerSlot, ownerAliases, borrowedArgumentCalls, out int escapeLoad);
        HashSet<int> borrowingArenaCells = BorrowingArenaCells(instructions, retain, arenaAdtCells, ownerAliases, borrowedArgumentCalls, callResultCopies);
        HashSet<int> readBackCells = retain == ArenaCellRetain.Borrow
            ? arenaAdtCells
            : WithCellsReachingTheOwner(instructions, blocks, region, ownerSlot, ownerAliases, arenaAdtCells, borrowingArenaCells);
        HashSet<int> liveAliases = readBackCells.Count > 0
            ? WithBorrowingCellFieldReads(instructions, blocks, region, ownerAliases, readBackCells, callResultCopies)
            : ownerAliases;
        foreach (int blockIndex in region)
        {
            Block block = blocks[blockIndex];
            block.OwnerLoads = FindOwnerLoads(instructions, block, ownerSlot);
            block.OwnerUses = FindOwnerUses(
                instructions,
                block,
                ownerSlot,
                liveAliases,
                usedTempsByInstruction);
            block.HasUse = block.OwnerUses.Count > 0;
        }

        ComputeLiveness(blocks, region, definitionBlock);
        var retargets = new Dictionary<int, IrInst>();
        Dictionary<int, List<IrInst>> insertions = CollectInsertions(
            instructions, blocks, region, definitionBlock, owner, ownerSlot, anchor, functionLabel, borrowedArgumentCalls, borrowingArenaCells, retargets, ref tempCount);
        AddRetainingCellReleases(
            instructions, blocks, retain, escapeLoad, ownerAliases, arenaAdtCells, anchor, functionLabel, returnsScalar, insertions, ref tempCount, ref localCount);
        ApplyEdits(instructions, retargets, insertions);
    }

    private static void ApplyEdits(List<IrInst> instructions, Dictionary<int, IrInst> retargets, Dictionary<int, List<IrInst>> insertions)
    {
        foreach ((int index, IrInst replacement) in retargets)
        {
            instructions[index] = replacement;
        }

        foreach ((int index, List<IrInst> added) in insertions.OrderByDescending(pair => pair.Key))
        {
            instructions.InsertRange(index, added);
        }
    }

    // The immediate dominators, computed once per function and again only after an earlier owner's
    // split edges have appended blocks, so the region can take those blocks in.
    private static int[] CurrentDominators(List<Block> blocks, int[]? dominators)
        => dominators is not null && dominators.Length == blocks.Count
            ? dominators
            : IrControlFlowGraph.ComputeImmediateDominators(blocks);

    private static bool TryRemoveLexicalAnchor(
        List<IrInst> instructions,
        int ownerSlot,
        IrInst.RcDrop anchor,
        int anchorIndex,
        out OwnerRegion owner)
    {
        int definitionIndex = instructions.FindIndex(instruction => instruction is IrInst.StoreLocal { Slot: var slot } && slot == ownerSlot);
        if (definitionIndex < 0 || instructions[definitionIndex] is not IrInst.StoreLocal definition)
        {
            owner = null!;
            return false;
        }

        instructions.RemoveAt(anchorIndex);
        int boundaryIndex = anchorIndex;
        if (anchorIndex > 0
            && instructions[anchorIndex - 1] is IrInst.LoadLocal load
            && load.Slot == ownerSlot
            && load.Target == anchor.SourceTemp)
        {
            instructions.RemoveAt(anchorIndex - 1);
            boundaryIndex--;
        }

        owner = new OwnerRegion(definitionIndex, boundaryIndex, definition.Source);
        return true;
    }

    // A back edge into the block that defines the owner (a loop whose body binds it before any
    // branch, an irrefutable tuple pattern at the loop head) re-runs the definition, which binds the
    // next iteration's own reference: the owner reaching that edge is dead there, not live around
    // the loop, so its last use on the edge's path releases it.
    private static void ComputeLiveness(List<Block> blocks, HashSet<int> region, int definitionBlock)
    {
        bool redefinedAtBackEdge = Environment.GetEnvironmentVariable("GRC_NO_REDEFINEDOWNERBACKEDGE") is null;
        bool changed;
        do
        {
            changed = false;
            foreach (int blockIndex in region.OrderByDescending(index => index))
            {
                Block block = blocks[blockIndex];
                bool liveOut = block.Successors.Any(successor => region.Contains(successor)
                    && blocks[successor].LiveIn
                    && !(successor == definitionBlock && redefinedAtBackEdge));
                bool liveIn = block.HasUse || liveOut;
                if (block.LiveOut != liveOut || block.LiveIn != liveIn)
                {
                    block.LiveOut = liveOut;
                    block.LiveIn = liveIn;
                    changed = true;
                }
            }
        }
        while (changed);
    }

    private static Dictionary<int, List<IrInst>> CollectInsertions(
        List<IrInst> instructions,
        List<Block> blocks,
        HashSet<int> region,
        int definitionBlock,
        OwnerRegion owner,
        int ownerSlot,
        IrInst.RcDrop anchor,
        string functionLabel,
        IReadOnlySet<IrInst>? borrowedArgumentCalls,
        HashSet<int> arenaAdtCells,
        Dictionary<int, IrInst> retargets,
        ref int tempCount)
    {
        var insertions = new Dictionary<int, List<IrInst>>();
        foreach (int blockIndex in region)
        {
            Block block = blocks[blockIndex];
            IrInst.RcDrop placedDrop = anchor with { SourceTemp = owner.DefinitionTemp };
            if (block.HasUse && !block.LiveOut)
            {
                int lastUse = block.OwnerUses[^1];
                if (!IsReleasedByPendingBackEdge(instructions[lastUse], ownerSlot))
                {
                    AddInsertion(insertions, LifetimeInsertionIndex(instructions, lastUse), placedDrop);
                }
            }
            else if (!block.LiveIn && blockIndex == definitionBlock)
            {
                AddInsertion(insertions, owner.DefinitionIndex + 1, placedDrop);
            }
            else if (!block.LiveIn && HasLiveBranchPredecessor(blocks, region, blockIndex))
            {
                if (AllPredecessorsLiveOut(blocks, region, blockIndex))
                {
                    int entryIndex = block.Start < instructions.Count && instructions[block.Start] is IrInst.Label
                        ? block.Start + 1
                        : block.Start;
                    AddInsertion(insertions, entryIndex, placedDrop);
                }
                else
                {
                    foreach (int predecessor in block.Predecessors)
                    {
                        if (IsLiveBranch(blocks, region, predecessor))
                        {
                            SplitLiveEdge(instructions, blocks, predecessor, blockIndex, placedDrop, functionLabel, ownerSlot, retargets, insertions);
                        }
                    }
                }
            }

            AddCallDups(instructions, block, anchor.RuntimeManaged, anchor.MayBeEmpty, borrowedArgumentCalls, arenaAdtCells, ref tempCount, insertions);
        }

        return insertions;
    }

    // A join that some predecessor reaches without the owner (a branch whose own path already
    // released it, or a block outside the region) cannot drop at its entry: the drop would run
    // twice on that path. The live branch's edge gets its own block instead — its explicit
    // target rewritten to a fresh label whose block drops and jumps on to the join — and a
    // fallthrough edge drops right before the join's label, which only that predecessor reaches.
    private static void SplitLiveEdge(
        List<IrInst> instructions,
        List<Block> blocks,
        int predecessorIndex,
        int joinIndex,
        IrInst.RcDrop placedDrop,
        string functionLabel,
        int ownerSlot,
        Dictionary<int, IrInst> retargets,
        Dictionary<int, List<IrInst>> insertions)
    {
        Block predecessor = blocks[predecessorIndex];
        Block join = blocks[joinIndex];
        string? joinLabel = join.Start < instructions.Count && instructions[join.Start] is IrInst.Label label ? label.Name : null;
        if (joinLabel is null)
        {
            AddInsertion(insertions, join.Start, placedDrop);
            return;
        }

        string edgeLabel = $"{functionLabel}_rc_edge_{ownerSlot}_{predecessorIndex}";
        int terminatorIndex = predecessor.End - 1;
        bool retargeted = false;
        switch (instructions[terminatorIndex])
        {
            case IrInst.Jump jump when string.Equals(jump.Target, joinLabel, StringComparison.Ordinal):
                retargets[terminatorIndex] = jump with { Target = edgeLabel };
                retargeted = true;
                break;
            case IrInst.JumpIfFalse jumpIfFalse when string.Equals(jumpIfFalse.Target, joinLabel, StringComparison.Ordinal):
                retargets[terminatorIndex] = jumpIfFalse with { Target = edgeLabel };
                retargeted = true;
                break;
            case IrInst.SwitchTag switchTag when string.Equals(switchTag.DefaultLabel, joinLabel, StringComparison.Ordinal)
                || switchTag.Cases.Any(c => string.Equals(c.Label, joinLabel, StringComparison.Ordinal)):
                retargets[terminatorIndex] = switchTag with
                {
                    Cases = [.. switchTag.Cases.Select(c => string.Equals(c.Label, joinLabel, StringComparison.Ordinal) ? (c.Tag, edgeLabel) : c)],
                    DefaultLabel = string.Equals(switchTag.DefaultLabel, joinLabel, StringComparison.Ordinal) ? edgeLabel : switchTag.DefaultLabel,
                };
                retargeted = true;
                break;
        }

        if (retargeted)
        {
            AddInsertion(insertions, instructions.Count, new IrInst.Label(edgeLabel));
            AddInsertion(insertions, instructions.Count, placedDrop);
            AddInsertion(insertions, instructions.Count, new IrInst.Jump(joinLabel));
        }

        if (predecessorIndex + 1 == joinIndex && instructions[terminatorIndex] is not IrInst.Jump and not IrInst.SwitchTag and not IrInst.Return)
        {
            AddInsertion(insertions, join.Start, placedDrop);
        }
    }

    private static bool IsLiveBranch(List<Block> blocks, HashSet<int> region, int blockIndex)
        => region.Contains(blockIndex) && blocks[blockIndex].Successors.Count > 1 && blocks[blockIndex].LiveOut;

    private static bool AllPredecessorsLiveOut(List<Block> blocks, HashSet<int> region, int blockIndex)
        => blocks[blockIndex].Predecessors.All(predecessor => region.Contains(predecessor) && blocks[predecessor].LiveOut);

    private static int LifetimeInsertionIndex(List<IrInst> instructions, int lastUse)
    {
        // A returned alias (an escaping cell or call result that embeds the owner) is a use whose
        // "after" is unreachable; the drop goes before the return, where lowering's escape handling
        // has already retained or copied what the result keeps.
        if (instructions[lastUse] is IrInst.Return)
        {
            return lastUse;
        }

        // A branch whose condition is an alias (a call's result, read only as a truth value or a
        // tag) ends its block: the drop goes before it, so every path out of the block takes it.
        // After it, the drop would sit on the fallthrough path alone.
        if (instructions[lastUse] is IrInst.JumpIfFalse or IrInst.SwitchTag
            && Environment.GetEnvironmentVariable("GRC_NO_BRANCHUSEDROP") is null)
        {
            return lastUse;
        }

        int insertionIndex = lastUse + 1;
        if (IsArenaCopyOut(instructions[lastUse])
            && insertionIndex < instructions.Count
            && instructions[insertionIndex] is IrInst.ReclaimArenaChunks)
        {
            insertionIndex++;
        }

        return insertionIndex;
    }

    private static bool IsArenaCopyOut(IrInst instruction)
        => instruction is IrInst.CopyOutArena
            or IrInst.CopyOutArenaToSpace
            or IrInst.CopyOutList
            or IrInst.CopyOutClosure;

    private static void AddCallDups(
        List<IrInst> instructions,
        Block block,
        bool runtimeManaged,
        bool mayBeEmpty,
        IReadOnlySet<IrInst>? borrowedArgumentCalls,
        HashSet<int> arenaAdtCells,
        ref int tempCount,
        Dictionary<int, List<IrInst>> insertions)
    {
        for (int loadOrdinal = 0; loadOrdinal < block.OwnerLoads.Count; loadOrdinal++)
        {
            int loadIndex = block.OwnerLoads[loadOrdinal];
            int sourceTemp = ((IrInst.LoadLocal)instructions[loadIndex]).Target;
            var aliases = new HashSet<int> { sourceTemp };
            bool handedToCall = false;
            for (int i = loadIndex + 1; i < block.End; i++)
            {
                if (instructions[i] is IrInst.Borrow borrow && aliases.Contains(borrow.SourceTemp))
                {
                    aliases.Add(borrow.Target);
                    continue;
                }

                // A runtime-managed record's field store creates a new reference the cell owns
                // outright and releases with its structural drop, while the owner's placed drop
                // still releases the binding's own reference after its last use. Without a
                // compensating dup the two releases outnumber the two references and the field is
                // freed out from under the record. An arena cell releases nothing: it borrows the
                // field and keeps the owner live instead (see CollectArenaAdtCells).
                if (instructions[i] is IrInst.SetAdtField fieldStore && aliases.Contains(fieldStore.Source))
                {
                    if (!arenaAdtCells.Contains(fieldStore.Ptr))
                    {
                        AddInsertion(insertions, i, new IrInst.RcDup(tempCount++, fieldStore.Source, runtimeManaged, mayBeEmpty) { Location = fieldStore.Location });
                    }

                    continue;
                }

                if (instructions[i] is IrInst.StoreMemOffset envStore
                    && aliases.Contains(envStore.Source)
                    && IsCountedClosureEnvironment(instructions, envStore.BasePtr, i))
                {
                    AddInsertion(insertions, i, new IrInst.RcDup(tempCount++, envStore.Source, runtimeManaged, mayBeEmpty) { Location = envStore.Location });
                    continue;
                }

                if (instructions[i] is IrInst.CallClosure call
                    && aliases.Contains(call.ArgTemp)
                    && (borrowedArgumentCalls is null || !borrowedArgumentCalls.Contains(call))
                    && (loadOrdinal + 1 < block.OwnerLoads.Count || block.LiveOut))
                {
                    // The owner may be an empty list (a null reference with no header), which the
                    // duplicate skips like the owner's own duplicate does.
                    AddInsertion(insertions, i, new IrInst.RcDup(tempCount++, call.ArgTemp, runtimeManaged, CallDupMayBeEmpty(mayBeEmpty)) { Location = call.Location });
                    handedToCall = true;
                    break;
                }
            }

            if (!handedToCall)
            {
                AddFieldStoreDupsPastForwardSkips(instructions, block.End, aliases, runtimeManaged, mayBeEmpty, arenaAdtCells, ref tempCount, insertions);
            }
        }
    }

    // A field store reads an alias made in the owner load's block, and code that skips forward
    // over a few instructions may sit between the two (`Fn(f(Unit), f)` in a loop: the keep of the
    // owned slot's last value, emitted between the read of `f` and the cell's stores, skips its
    // push when the slot is empty). The store is past the block's end then and got no reference,
    // while the back edge's copy of the cell released the field as an owned one: the closure was
    // freed under the list that held it. The scan goes on behind such a skip, as far as the
    // straight-line code its label starts (GRC_NO_FIELDSTOREDUPPASTSKIP).
    private static void AddFieldStoreDupsPastForwardSkips(
        List<IrInst> instructions,
        int blockEnd,
        HashSet<int> aliases,
        bool runtimeManaged,
        bool mayBeEmpty,
        HashSet<int> arenaAdtCells,
        ref int tempCount,
        Dictionary<int, List<IrInst>> insertions)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_FIELDSTOREDUPPASTSKIP") is not null)
        {
            return;
        }

        int index = blockEnd;
        while (index > 0
            && index < instructions.Count
            && instructions[index - 1] is IrInst.JumpIfFalse skip
            && ForwardSkipLabelIndex(instructions, index, skip.Target) is int labelIndex and >= 0)
        {
            for (index = labelIndex + 1; index < instructions.Count; index++)
            {
                IrInst instruction = instructions[index];
                if (instruction is IrInst.Label or IrInst.Jump or IrInst.SwitchTag or IrInst.Return or IrInst.CallClosure or IrInst.CallKnown)
                {
                    return;
                }

                if (instruction is IrInst.JumpIfFalse)
                {
                    index++;
                    break;
                }

                if (instruction is IrInst.Borrow borrow && aliases.Contains(borrow.SourceTemp))
                {
                    aliases.Add(borrow.Target);
                }
                else if (instruction is IrInst.SetAdtField fieldStore && aliases.Contains(fieldStore.Source) && !arenaAdtCells.Contains(fieldStore.Ptr))
                {
                    AddInsertion(insertions, index, new IrInst.RcDup(tempCount++, fieldStore.Source, runtimeManaged, mayBeEmpty) { Location = fieldStore.Location });
                }
            }
        }
    }

    // The label a conditional jump skips forward to, when nothing but straight-line code and more
    // skips to the same label lie between: a dozen or so instructions at most.
    private static int ForwardSkipLabelIndex(List<IrInst> instructions, int from, string target)
    {
        for (int index = from; index < instructions.Count && index < from + 24; index++)
        {
            switch (instructions[index])
            {
                case IrInst.Label label:
                    return string.Equals(label.Name, target, StringComparison.Ordinal) ? index : -1;
                case IrInst.JumpIfFalse skip when string.Equals(skip.Target, target, StringComparison.Ordinal):
                    break;
                case IrInst.JumpIfFalse or IrInst.Jump or IrInst.SwitchTag or IrInst.Return or IrInst.CallClosure or IrInst.CallKnown:
                    return -1;
            }
        }

        return -1;
    }

    // A reference-counted closure's environment owns what it stores, as a reference-counted record
    // owns its fields: its dropper releases the capture. Lowering moves an owner into it by leaving
    // the owner's release out; an owner whose release is still placed (another path keeps it, such
    // as a loop's other back edge handing the previous closure on) stores a reference of its own
    // (GRC_NO_CLOSUREENVSTOREDUP).
    private static bool IsCountedClosureEnvironment(List<IrInst> instructions, int envTemp, int storeIndex)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_CLOSUREENVSTOREDUP") is not null)
        {
            return false;
        }

        bool countedAllocation = false;
        for (int index = storeIndex - 1; index >= 0 && index >= storeIndex - 256; index--)
        {
            if (instructions[index] is IrInst.Alloc { RuntimeManaged: true } alloc && alloc.Target == envTemp)
            {
                countedAllocation = true;
                break;
            }
        }

        if (!countedAllocation)
        {
            return false;
        }

        for (int index = storeIndex + 1; index < instructions.Count && index <= storeIndex + 256; index++)
        {
            if (instructions[index] is IrInst.MakeClosure { RuntimeManaged: true } make && make.EnvPtrTemp == envTemp)
            {
                return true;
            }
        }

        return false;
    }

    private static bool CallDupMayBeEmpty(bool mayBeEmpty)
        => mayBeEmpty && Environment.GetEnvironmentVariable("GRC_NO_CALLDUPEMPTY") is null;

    private static HashSet<int> CollectOwnerAliases(
        List<IrInst> instructions,
        List<Block> blocks,
        HashSet<int> region,
        int ownerSlot,
        HashSet<int> arenaAdtCells,
        IReadOnlySet<IrInst>? resultIndependentCalls = null)
    {
        var aliases = new HashSet<int>();
        foreach (int blockIndex in region)
        {
            foreach (int loadIndex in FindOwnerLoads(instructions, blocks[blockIndex], ownerSlot))
            {
                aliases.Add(((IrInst.LoadLocal)instructions[loadIndex]).Target);
            }
        }

        // Follow aliases to a fixpoint through Borrow; a local slot that holds an alias (StoreLocal
        // then a LoadLocal the store can reach — the conditional runtime-argument retain routes a
        // borrowed owner through a fresh slot); an arena cell that embeds an alias without a reference of its own
        // (StoreMemOffset of an alias into a list literal's cons cell, a tuple, or a closure env, or
        // SetAdtField of an alias into an arena- or stack-allocated constructor cell),
        // a closure made over such an env, and the result of a call that receives an alias as its
        // argument, closure, or environment. A transient closure holds the borrow in its arena/stack
        // env until applied, so the owner must stay live until that application; a callee's result
        // may carry the argument's pointer out (a curried stage's returned closure captured it, a
        // list-building loop consed a matched head into the list it returns), so the owner must stay
        // live until the result's last use — its copy-out past the call window reads the pointer.
        // Else the drop lands right after the capture or the call, a use-after-free (benign for a
        // recycled small string, a segfault for an OS-backed >4 KiB string). All only lengthen
        // liveness, so the drop lands after the last real use, never earlier.
        var aliasStores = new Dictionary<int, List<AliasStore>>();
        var viewAliases = new HashSet<int>();
        var viewSlots = new HashSet<int>();
        int[] orderedRegion = [.. region.OrderBy(index => blocks[index].Start)];
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (int blockIndex in orderedRegion)
            {
                Block block = blocks[blockIndex];
                for (int i = block.Start; i < block.End; i++)
                {
                    changed |= PropagateAlias(instructions[i], i, block, aliases, viewAliases, viewSlots, aliasStores, arenaAdtCells, resultIndependentCalls);
                }
            }
        }

        return aliases;
    }

    // Records a view alias; true when it is new to either set.
    private static bool AddViewAlias(HashSet<int> aliases, HashSet<int> viewAliases, int temp)
    {
        bool newView = viewAliases.Add(temp);
        return aliases.Add(temp) || newView;
    }

    // Whether the capture groups of a regular expression match are treated as views of its subject,
    // here and where lowering binds a viewing builtin's new argument.
    internal static bool CapturesViewSubjectEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CAPTURESVIEWSUBJECT") is null;

    // Records a store of an alias into a slot; the store's index and block are what a later load
    // of the slot is checked against.
    private static bool AddAliasStore(Dictionary<int, List<AliasStore>> aliasStores, AliasStore store)
    {
        if (!aliasStores.TryGetValue(store.Slot, out List<AliasStore>? stores))
        {
            stores = [];
            aliasStores[store.Slot] = stores;
        }

        if (stores.Contains(store))
        {
            return false;
        }

        stores.Add(store);
        return true;
    }

    // One propagation step over a single instruction; returns whether it discovered a new alias or
    // alias-holding store.
    private static bool PropagateAlias(
        IrInst instruction,
        int index,
        Block block,
        HashSet<int> aliases,
        HashSet<int> viewAliases,
        HashSet<int> viewSlots,
        Dictionary<int, List<AliasStore>> aliasStores,
        HashSet<int> arenaAdtCells,
        IReadOnlySet<IrInst>? resultIndependentCalls = null)
    {
        switch (instruction)
        {
            // A view kept in a slot or read through a borrow is still a view: a `let` binding an
            // `uncons` result, matched later, reads the pieces out of what the load gives back.
            case IrInst.Borrow viewBorrow when viewAliases.Contains(viewBorrow.SourceTemp):
                return AddViewAlias(aliases, viewAliases, viewBorrow.Target);
            case IrInst.Borrow borrow when aliases.Contains(borrow.SourceTemp):
                return aliases.Add(borrow.Target);
            case IrInst.StoreLocal viewStore when viewAliases.Contains(viewStore.Source):
                bool newViewSlot = viewSlots.Add(viewStore.Slot);
                return AddAliasStore(aliasStores, new AliasStore(viewStore.Slot, index, block.Start, block.End)) || newViewSlot;
            case IrInst.StoreLocal store when aliases.Contains(store.Source):
                return AddAliasStore(aliasStores, new AliasStore(store.Slot, index, block.Start, block.End));
            case IrInst.LoadLocal when resultIndependentCalls is ResultIndependentCallSet { OwnedTextLoads: { } owned } && owned.Contains(instruction):
                return false;
            case IrInst.LoadLocal viewLoad when viewSlots.Contains(viewLoad.Slot) && LoadSeesAliasStore(aliasStores, viewLoad.Slot, index, block):
                return AddViewAlias(aliases, viewAliases, viewLoad.Target);
            case IrInst.LoadLocal load when LoadSeesAliasStore(aliasStores, load.Slot, index, block):
                return aliases.Add(load.Target);
            // A cell or arena record holding a view holds the backing's bytes: what is read back out
            // of it is a view too.
            case IrInst.StoreMemOffset viewCellStore when viewAliases.Contains(viewCellStore.Source):
                return AddViewAlias(aliases, viewAliases, viewCellStore.BasePtr);
            case IrInst.SetAdtField viewFieldStore when viewAliases.Contains(viewFieldStore.Source) && arenaAdtCells.Contains(viewFieldStore.Ptr):
                return AddViewAlias(aliases, viewAliases, viewFieldStore.Ptr);
            case IrInst.StoreMemOffset cellStore when aliases.Contains(cellStore.Source):
                return aliases.Add(cellStore.BasePtr);
            case IrInst.SetAdtField fieldStore when aliases.Contains(fieldStore.Source) && arenaAdtCells.Contains(fieldStore.Ptr):
                return aliases.Add(fieldStore.Ptr);
            case IrInst.MakeClosure mc when aliases.Contains(mc.EnvPtrTemp):
                return aliases.Add(mc.Target);
            case IrInst.MakeClosureStack mcs when aliases.Contains(mcs.EnvPtrTemp):
                return aliases.Add(mcs.Target);
            case IrInst.CallClosure call:
                return PropagateCallClosureAlias(call, aliases, resultIndependentCalls);
            case IrInst.CallKnown known when aliases.Contains(known.ArgTemp) || aliases.Contains(known.EnvTemp):
                return aliases.Add(known.Target);
            // A view names its backing value's bytes instead of copying them, so the result holds
            // the owner as surely as a Borrow does — one level deeper, since the pieces are read
            // back out of the tuple the instruction allocates. Only what a view reaches follows
            // that extra level (the two reads below are tracked against `viewAliases`, not every
            // alias): a field read of an ordinary aggregate holding the owner is a value of its
            // own, and lengthening its liveness would keep whole graphs alive for a scope longer.
            case IrInst.TextUncons uncons when !uncons.RuntimeManaged && aliases.Contains(uncons.TextTemp):
                return AddViewAlias(aliases, viewAliases, uncons.Target);
            case IrInst.TextUnconsText unconsText when !unconsText.RuntimeManaged && aliases.Contains(unconsText.TextTemp):
                return AddViewAlias(aliases, viewAliases, unconsText.Target);
            case IrInst.BytesSubView subView when aliases.Contains(subView.BytesTemp):
                return AddViewAlias(aliases, viewAliases, subView.Target);
            case IrInst.RegexCaptures captures when CapturesViewSubjectEnabled && aliases.Contains(captures.Subject):
                return AddViewAlias(aliases, viewAliases, captures.Target);
            case IrInst.GetAdtField field when viewAliases.Contains(field.Ptr):
                return AddViewAlias(aliases, viewAliases, field.Target);
            case IrInst.LoadMemOffset read when viewAliases.Contains(read.BasePtr):
                return AddViewAlias(aliases, viewAliases, read.Target);
            default:
                return PropagateOperationTaskAlias(instruction, aliases);
        }
    }

    // A call's result is an alias when it receives one as its argument or closure, unless lowering
    // proved the result holds nothing of the argument (a callee building its result from other
    // values, a closure it returns capturing none of the argument); its closure still carries one
    // (`GRC_NO_RESULTHOLDSNOTHINGCALL` keeps every such result an alias).
    private static bool PropagateCallClosureAlias(IrInst.CallClosure call, HashSet<int> aliases, IReadOnlySet<IrInst>? resultIndependentCalls)
    {
        if (resultIndependentCalls is ResultIndependentCallSet { ScalarResults: { } scalarResults }
            && scalarResults.Contains(call))
        {
            return false;
        }

        if (aliases.Contains(call.ClosureTemp))
        {
            return aliases.Add(call.Target);
        }

        return aliases.Contains(call.ArgTemp)
            && resultIndependentCalls?.Contains(call) != true
            && aliases.Add(call.Target);
    }

    // A load reads an alias out of its slot only past a store of one: a store later in the load's
    // own block is a different value (a loop parameter's successor stored after the old value was
    // read for its release walk), while a store in any other block may reach the load.
    private static bool LoadSeesAliasStore(Dictionary<int, List<AliasStore>> aliasStores, int slot, int loadIndex, Block block)
    {
        if (!aliasStores.TryGetValue(slot, out List<AliasStore>? stores))
        {
            return false;
        }

        foreach (AliasStore store in stores)
        {
            bool sameBlock = store.BlockStart == block.Start && store.BlockEnd == block.End;
            if (!sameBlock || store.Index < loadIndex)
            {
                return true;
            }
        }

        return false;
    }

    private static List<int> FindOwnerUses(
        List<IrInst> instructions,
        Block block,
        int ownerSlot,
        HashSet<int> aliases,
        Dictionary<IrInst, int[]> usedTempsByInstruction)
    {
        var uses = new List<int>();
        for (int i = block.Start; i < block.End; i++)
        {
            if (instructions[i] is IrInst.LoadLocal { Slot: var slot } && slot == ownerSlot)
            {
                uses.Add(i);
                continue;
            }

            int[] usedTemps = GetUsedTemps(
                instructions[i],
                usedTempsByInstruction);
            if (usedTemps.Any(aliases.Contains))
            {
                uses.Add(i);
            }
        }

        return uses;
    }

    private static int[] GetUsedTemps(
        IrInst instruction,
        Dictionary<IrInst, int[]> usedTempsByInstruction)
    {
        if (usedTempsByInstruction.TryGetValue(instruction, out int[]? usedTemps))
        {
            return usedTemps;
        }

        HashSet<int> collected = [];
        IrOptimizer.CollectUsedTemps(instruction, collected);
        CollectPendingBackEdgeReads(instruction, collected);
        usedTemps = [.. collected];
        usedTempsByInstruction[instruction] = usedTemps;
        return usedTemps;
    }

    private static List<int> FindOwnerLoads(List<IrInst> instructions, Block block, int ownerSlot)
    {
        var loads = new List<int>();
        for (int i = block.Start; i < block.End; i++)
        {
            if (instructions[i] is IrInst.LoadLocal { Slot: var slot } && slot == ownerSlot)
            {
                loads.Add(i);
            }
        }

        return loads;
    }

    private static bool HasLiveBranchPredecessor(List<Block> blocks, HashSet<int> region, int blockIndex)
    {
        foreach (int predecessor in blocks[blockIndex].Predecessors)
        {
            if (region.Contains(predecessor)
                && blocks[predecessor].Successors.Count > 1
                && blocks[predecessor].LiveOut)
            {
                return true;
            }
        }

        return false;
    }

    private static void AddInsertion(Dictionary<int, List<IrInst>> insertions, int index, IrInst instruction)
    {
        if (!insertions.TryGetValue(index, out List<IrInst>? added))
        {
            added = [];
            insertions[index] = added;
        }

        added.Add(instruction);
    }

    private static HashSet<int> ReachableBeforeBoundary(
        List<IrInst> instructions,
        List<Block> blocks,
        int[] dominators,
        int start,
        int boundary,
        string functionLabel)
    {
        var reachable = new HashSet<int>();
        var pending = new Stack<int>();
        pending.Push(start);
        while (pending.Count > 0)
        {
            int current = pending.Pop();
            // Pattern-bound owners can be defined inside a recursive match arm. A back edge from
            // that arm reaches the loop header and sibling arms, but the owner does not exist on
            // paths entering those blocks from the function entry. Restrict placement to blocks
            // dominated by the definition so a drop never references the arm-local definition
            // temp on an unrelated path.
            if ((current > boundary && !IsSplitEdgeWithin(instructions, blocks, current, boundary, functionLabel))
                || !IrControlFlowGraph.Dominates(dominators, start, current)
                || !reachable.Add(current)
                || current == boundary)
            {
                continue;
            }

            foreach (int successor in blocks[current].Successors)
            {
                pending.Push(successor);
            }
        }

        return reachable;
    }

    // An earlier owner's split edge (`<function>_rc_edge_<slot>_<block>`) sits after the function's
    // last block but stands on an edge between two blocks; one that rejoins a block before the
    // boundary is part of the region, so the owner is released on that edge too.
    private static bool IsSplitEdgeWithin(List<IrInst> instructions, List<Block> blocks, int blockIndex, int boundary, string functionLabel)
    {
        Block block = blocks[blockIndex];
        return block.Start < instructions.Count
            && instructions[block.Start] is IrInst.Label label
            && label.Name.StartsWith(functionLabel + "_rc_edge_", StringComparison.Ordinal)
            && block.Successors.Count == 1
            && block.Successors[0] <= boundary
            && Environment.GetEnvironmentVariable("GRC_NO_SPLITEDGEREGION") is null;
    }

    // Block graph construction and dominators are shared infrastructure (IrControlFlowGraph) —
    // this pass builds its own Block wrapper only to carry its liveness-specific mutable state
    // (OwnerLoads/OwnerUses/HasUse/LiveIn/LiveOut) alongside the shared graph shape. Wrapping,
    // rather than reimplementing, keeps this pass's block graph and its Successors/Predecessors
    // edges byte-for-byte identical to what IrControlFlowGraph.Build produces.

    private static List<Block> BuildBlocks(List<IrInst> instructions)
        => [.. IrControlFlowGraph.Build(instructions).Select(b => new Block(b))];

    private static int FindBlock(List<Block> blocks, int instructionIndex)
        => blocks.FindIndex(block => instructionIndex >= block.Start && instructionIndex < block.End);

    private sealed class Block : IHasCfgEdges
    {
        public Block(IrCfgBlock cfgBlock)
        {
            Start = cfgBlock.Start;
            End = cfgBlock.End;
            Successors = cfgBlock.Successors;
            Predecessors = cfgBlock.Predecessors;
        }

        public int Start { get; }
        public int End { get; }
        public List<int> Successors { get; }
        public List<int> Predecessors { get; }
        public List<int> OwnerLoads { get; set; } = [];
        public List<int> OwnerUses { get; set; } = [];
        public bool HasUse { get; set; }
        public bool LiveIn { get; set; }
        public bool LiveOut { get; set; }
    }

    private sealed record OwnerRegion(int DefinitionIndex, int BoundaryIndex, int DefinitionTemp);

    // A `StoreLocal` of an alias into a slot, with the block it sits in.
    private sealed record AliasStore(int Slot, int Index, int BlockStart, int BlockEnd);
}
