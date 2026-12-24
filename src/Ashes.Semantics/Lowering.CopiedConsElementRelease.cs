using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A reference-counted tuple literal copies an element written as a cons and built in the arena
    // (`(step(xs), i :: acc)`) onto the heap, and the copy takes references of its own to the
    // cell's head and tail. The arena cell is dead once copied and releases nothing, so a retain
    // its construction made for the head or the tail, held by the cell alone, is released right
    // behind the copy (GRC_NO_COPIEDCONSELEMENTRELEASE).
    private static bool CopiedConsElementReleaseRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_COPIEDCONSELEMENTRELEASE") is null;

    private void ReleaseRetainsOfCopiedConsElements(
        Expr.TupleLit tuple,
        int[] elementTemps,
        List<LoweredValue> elements,
        bool[] normalized)
    {
        if (!CopiedConsElementReleaseRuleEnabled)
        {
            return;
        }

        for (int i = 0; i < elements.Count && i < tuple.Elements.Count; i++)
        {
            if (normalized[i]
                && elements[i].Temp != elementTemps[i]
                && IsCopiedConsElementShape(StripOrSelf(tuple.Elements[i]))
                && Prune(elements[i].Type) is TypeRef.TList list
                && !ContainsUnresolvedLayoutType(list, [])
                && IsArenaListCellAllocation(elementTemps[i]))
            {
                ReleaseCopiedConsChainRetains(elementTemps[i], list);
            }
        }
    }

    // A list literal (`(s, [s])`, `s` bound by a pattern) is the same chain of cells, its last tail
    // the empty list (GRC_NO_COPIEDLITERALELEMENTRELEASE).
    private static bool IsCopiedConsElementShape(Expr element)
        => element is Expr.Cons
            || (element is Expr.ListLit { Elements.Count: > 0 }
                && Environment.GetEnvironmentVariable("GRC_NO_COPIEDLITERALELEMENTRELEASE") is null);

    // The allocations of the arena cons cells whose retains were released behind their copy: no
    // other rule releases them again.
    private readonly HashSet<IrInst> _copiedConsCellsWithReleasedRetains = new(ReferenceEqualityComparer.Instance);

    private void NoteCopiedConsCellWithReleasedRetains(int cellTemp)
    {
        int allocation = FindLastInstruction(instruction => instruction is IrInst.Alloc alloc && alloc.Target == cellTemp);
        if (allocation >= 0)
        {
            _copiedConsCellsWithReleasedRetains.Add(_inst[allocation]);
        }
    }

    private bool IsCopiedConsCellWithReleasedRetains(int cellTemp)
    {
        int allocation = FindLastInstruction(instruction => instruction is IrInst.Alloc alloc && alloc.Target == cellTemp);
        return allocation >= 0 && _copiedConsCellsWithReleasedRetains.Contains(_inst[allocation]);
    }

    private static bool CopiedConsChainReleaseRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_COPIEDCONSCHAINRELEASE") is null;

    // The copy copies every arena cell of the chain up to the first reference-counted one, so a
    // cell written as the tail of the copied cell (`a :: b :: acc`), allocated here in the arena
    // and stored into nothing but that tail, is dead too: its own head and tail retains are
    // released the same way (GRC_NO_COPIEDCONSCHAINRELEASE).
    // With `joinedField`, the chain is a field of a constructor a join copied: a head built for the cell
    // goes with it, and a retain read from a loop's parameter is the loop's to withdraw.
    private void ReleaseCopiedConsChainRetains(int cellTemp, TypeRef.TList list, bool joinedField = false)
    {
        int cell = cellTemp;
        for (int depth = 0; depth < 64; depth++)
        {
            NoteCopiedConsCellWithReleasedRetains(cell);
            ReleaseCopiedConsCellRetain(cell, HeapLayouts.ListHeadIndex, list.Element, joinedField);
            int tailOffset = HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex);
            if (!CopiedConsChainReleaseRuleEnabled
                || ConstructionWordSource(cell, tailOffset) is not int tail
                || !IsArenaListCellAllocation(tail)
                || !IsStoredOnlyAsTailOf(tail, cell, tailOffset))
            {
                ReleaseCopiedConsCellRetain(cell, HeapLayouts.ListTailIndex, list, joinedField);
                return;
            }

            cell = tail;
        }
    }

    // Whether every use of the cell after its allocation is a store into it or the one store of it
    // as the tail of the outer cell.
    private bool IsStoredOnlyAsTailOf(int innerCell, int outerCell, int tailOffset)
    {
        int allocation = FindLastInstruction(instruction => instruction is IrInst.Alloc alloc && alloc.Target == innerCell);
        int tailStores = 0;
        for (int index = allocation + 1; index < _inst.Count; index++)
        {
            IrInst instruction = _inst[index];
            if (!StateMachineTransform.GetUsedTemps(instruction).Contains(innerCell))
            {
                continue;
            }

            if (instruction is IrInst.StoreMemOffset store && store.BasePtr == innerCell && store.Source != innerCell)
            {
                continue;
            }

            if (instruction is IrInst.StoreMemOffset tailStore
                && tailStore.BasePtr == outerCell
                && tailStore.OffsetBytes == tailOffset
                && tailStore.Source == innerCell)
            {
                tailStores++;
                continue;
            }

            return false;
        }

        return allocation >= 0 && tailStores == 1;
    }

    // A two-word cell this function allocated in the arena, stored into nothing but the copy.
    private bool IsArenaListCellAllocation(int cellTemp)
    {
        int allocation = FindLastInstruction(instruction => instruction is IrInst.Alloc alloc && alloc.Target == cellTemp);
        return allocation >= 0
            && _inst[allocation] is IrInst.Alloc { RuntimeManaged: false };
    }

    private void ReleaseCopiedConsCellRetain(int cellTemp, int wordIndex, TypeRef wordType, bool joinedField)
    {
        if (CanArenaReset(Prune(wordType))
            || Prune(wordType) is TypeRef.TFun or TypeRef.TVar
            || ConstructionWordSource(cellTemp, HeapLayouts.List.PayloadWordOffsetBytes(wordIndex)) is not int stored)
        {
            return;
        }

        int retain = FindLastInstruction(instruction => StateMachineTransform.GetDefinedTemps(instruction).Contains(stored));
        if (joinedField && retain >= 0
            && (_inst[retain] is not IrInst.RcDup taken || (_tcoCtx is { } loop && ReadsLoopParameter(taken.SourceTemp, [.. loop.ParamSlots]))))
        {
            ReleaseHeadBuiltForCopiedCell(stored, wordType);
            return;
        }

        if (retain < 0
            || _inst[retain] is not IrInst.RcDup duplicate
            || TempUseCount(stored, retain) != 1
            || (_callArgumentRetainFrame is { } frame && frame.Retains.Exists(recorded => recorded.Temp == stored)))
        {
            return;
        }

        if (PatternOwnerAggregateDuplicates.Contains(stored))
        {
            ReleaseNormalizedPatternOwnerDuplicate(stored, wordType);
            return;
        }

        if (duplicate.RuntimeManaged)
        {
            EmitRuntimeManagedChildDrop(stored, wordType);
            return;
        }

        // A marker of a loop parameter not placed yet: a retain once the parameter is reference
        // counted, erased where it stays in the arena, and the release goes with it.
        int pending = _tcoParameterAggregateRetains.FindIndex(marker => marker.DupTemp == stored && ReferenceEquals(marker.Tco, _tcoCtx));
        if (pending < 0)
        {
            return;
        }

        int flagTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(flagTemp, 1));
        _pendingRuntimeArgumentFlags[flagTemp] = _tcoParameterAggregateRetains[pending].Slot;
        string skipLabel = NewLabel("copied_cons_retain_absent");
        Emit(new IrInst.JumpIfFalse(flagTemp, skipLabel));
        EmitRuntimeManagedChildDrop(stored, wordType);
        Emit(new IrInst.Label(skipLabel));
    }
}
