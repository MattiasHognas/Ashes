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
                && StripOrSelf(tuple.Elements[i]) is Expr.Cons
                && Prune(elements[i].Type) is TypeRef.TList list
                && !ContainsUnresolvedLayoutType(list, [])
                && IsArenaListCellAllocation(elementTemps[i]))
            {
                NoteCopiedConsCellWithReleasedRetains(elementTemps[i]);
                ReleaseCopiedConsCellRetain(elementTemps[i], HeapLayouts.ListHeadIndex, list.Element);
                ReleaseCopiedConsCellRetain(elementTemps[i], HeapLayouts.ListTailIndex, list);
            }
        }
    }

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

    // A two-word cell this function allocated in the arena, stored into nothing but the copy.
    private bool IsArenaListCellAllocation(int cellTemp)
    {
        int allocation = FindLastInstruction(instruction => instruction is IrInst.Alloc alloc && alloc.Target == cellTemp);
        return allocation >= 0
            && _inst[allocation] is IrInst.Alloc { RuntimeManaged: false };
    }

    private void ReleaseCopiedConsCellRetain(int cellTemp, int wordIndex, TypeRef wordType)
    {
        if (CanArenaReset(Prune(wordType))
            || Prune(wordType) is TypeRef.TFun or TypeRef.TVar
            || ConstructionWordSource(cellTemp, HeapLayouts.List.PayloadWordOffsetBytes(wordIndex)) is not int stored)
        {
            return;
        }

        int retain = FindLastInstruction(instruction => StateMachineTransform.GetDefinedTemps(instruction).Contains(stored));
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
