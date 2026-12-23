namespace Ashes.Semantics;

// A named successor's list field may be an arena cons this iteration built onto a
// reference-counted tail (`Full(xs) -> Full("e" + .. :: xs)`): the back edge's copy of the list
// took references of its own, and the reference the arena cons holds to its tail (and to a
// retained string head) was never released, since only a reference-counted child was. The arena
// cells of such a field are walked and each word's reference released, down to the first
// reference-counted cell, which is released whole, when every value reaching the successor is a
// cell this function built whose list field is a retain of a loop parameter's data or an arena
// cons storing, for its string head, a retain, a literal or a fresh concatenation, and for its tail a retain
// of a loop parameter's data, nil, or another such cons (GRC_NO_ARENALISTCHILDWORDS). A loop
// parameter is reference counted inside the body, and a counted cell never points at an arena
// value, so the walk never leaves the cells this iteration built.
public sealed partial class Lowering
{
    private static bool ArenaListChildWordReleaseEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ARENALISTCHILDWORDS") is null;

    private bool IsOwnedWordRetain(int stored)
        => IsDefinedByRealizedRetain(stored) || IsPendingRetainOfExitRelease(stored);

    // A literal's cell whose head is a retain an owned slot already holds (`Jobs([s])` with `s` a part
    // of a counted value, as a group's dispatch loop lowers it) has that retain released by the slot at
    // the back edge, so the walk of the cells must not release the same word again
    // (GRC_NO_ARENALISTSLOTOWNEDHEAD).
    private bool HeadRetainIsHeldByOwnedSlot(int head)
        => Environment.GetEnvironmentVariable("GRC_NO_ARENALISTSLOTOWNEDHEAD") is null
            && IsFreshHeadOwnedBySlot(head);

    // The walk is emitted while the function's deferred back edges are spliced in, under a fresh
    // temp table, so a body that noted such a head keeps its key for the splice to read the note.
    private bool BodyNotedSlotOwnedHeads(object bodyKey)
        => Environment.GetEnvironmentVariable("GRC_NO_ARENALISTSLOTOWNEDHEAD") is null
            && _freshHeadsOwnedBySlot.ContainsKey(bodyKey);

    // A retain whose value is a loop parameter or data read out of one.
    private bool IsOwnedRetainOfParameterData(int stored, HashSet<int> parameterSlots)
    {
        if (!IsOwnedWordRetain(stored))
        {
            return false;
        }

        var visited = new HashSet<int>();
        var pending = new Stack<int>();
        pending.Push(stored);
        while (pending.Count > 0)
        {
            int temp = pending.Pop();
            if (!visited.Add(temp))
            {
                continue;
            }

            int index = FindLastInstruction(instruction => StateMachineTransform.GetDefinedTemps(instruction).Contains(temp));
            switch (index >= 0 ? _inst[index] : null)
            {
                case IrInst.RcDup duplicate:
                    pending.Push(duplicate.SourceTemp);
                    break;
                case IrInst.Borrow borrow:
                    pending.Push(borrow.SourceTemp);
                    break;
                case IrInst.GetAdtField field:
                    pending.Push(field.Ptr);
                    break;
                case IrInst.LoadMemOffset load:
                    pending.Push(load.BasePtr);
                    break;
                case IrInst.LoadLocal load when parameterSlots.Contains(load.Slot):
                    break;
                case IrInst.LoadLocal load:
                    foreach (IrInst instruction in _inst)
                    {
                        if (instruction is IrInst.StoreLocal store && store.Slot == load.Slot)
                        {
                            pending.Push(store.Source);
                        }
                    }

                    break;
                default:
                    return false;
            }
        }

        return true;
    }

    private bool ArenaConsStoresOwnedWords(int consTemp, TypeRef.TList list, HashSet<int> parameterSlots)
    {
        TypeRef element = Prune(list.Element);
        bool heapHead = !CanArenaReset(element);
        if (heapHead && element is not TypeRef.TStr)
        {
            return false;
        }

        int current = consTemp;
        for (int depth = 0; depth < 64; depth++)
        {
            if (!IsArenaListCellAllocation(current)
                || IsCopiedConsCellWithReleasedRetains(current)
                || ConstructionWordSource(current, HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex)) is not int tail
                || ConstructionWordSource(current, HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListHeadIndex)) is not int head)
            {
                return false;
            }

            if (heapHead && HeadRetainIsHeldByOwnedSlot(head))
            {
                return false;
            }

            if (heapHead
                && !IsOwnedWordRetain(head)
                && FindLastInstruction(instruction => instruction is IrInst.ConcatStr concat && concat.Target == head
                    || instruction is IrInst.LoadConstStr literal && literal.Target == head) < 0)
            {
                return false;
            }

            if (IsOwnedRetainOfParameterData(tail, parameterSlots)
                || FindLastInstruction(instruction => instruction is IrInst.LoadConstInt { Value: 0 } nil && nil.Target == tail) >= 0)
            {
                NoteExitReleaseList(consTemp, list);
                return true;
            }

            current = tail;
        }

        return false;
    }

    private bool ArenaListChildOwnsWords(int successorTemp, ConstructorSymbol constructor, int fieldIndex, TypeRef childType)
    {
        if (!ArenaListChildWordReleaseEnabled
            || _successorCopyParameterSlots is not { } parameterSlots
            || !ReferenceEquals(_successorCopyBody, _inst)
            || Prune(childType) is not TypeRef.TList list
            || !TryCollectSuccessorCells(successorTemp, parameterSlots, out List<int> cells))
        {
            return false;
        }

        bool found = false;
        foreach (int cell in cells)
        {
            int allocation = FindLastInstruction(instruction => instruction is IrInst.AllocAdt { RuntimeManaged: false } adt && adt.Target == cell);
            if (allocation < 0)
            {
                return false;
            }

            if (((IrInst.AllocAdt)_inst[allocation]).Tag != GetConstructorTag(constructor))
            {
                continue;
            }

            if (ConstructionFieldSource(cell, fieldIndex) is not int stored)
            {
                return false;
            }

            if (IsOwnedRetainOfParameterData(stored, parameterSlots))
            {
                continue;
            }

            if (!ArenaConsStoresOwnedWords(stored, list, parameterSlots))
            {
                return false;
            }

            found = true;
        }

        return found;
    }

    private bool TryEmitArenaListChildRelease(int successorTemp, ConstructorSymbol constructor, int fieldIndex, int childTemp, TypeRef childType, bool namedSuccessor)
    {
        if (!namedSuccessor
            || _sourceChildReleaseNeedsRetain
            || !CanTestRepresentation
            || !ArenaListChildOwnsWords(successorTemp, constructor, fieldIndex, childType))
        {
            return false;
        }

        EmitArenaListWordsRelease(childTemp, (TypeRef.TList)Prune(childType));
        return true;
    }

    // Walks a list from an arena cons: each arena cell's string head is released and its tail
    // followed; the first reference-counted cell is released whole and ends the walk.
    private void EmitArenaListWordsRelease(int listTemp, TypeRef.TList list)
    {
        int currentSlot = NewLocal();
        Emit(new IrInst.StoreLocal(currentSlot, listTemp));
        string loopLabel = NewLabel("rc_source_list_walk");
        string arenaLabel = NewLabel("rc_source_list_in_arena");
        string doneLabel = NewLabel("rc_source_list_done");
        Emit(new IrInst.Label(loopLabel));
        int currentTemp = NewTemp();
        Emit(new IrInst.LoadLocal(currentTemp, currentSlot));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int presentTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(presentTemp, currentTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, doneLabel));
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, currentTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, arenaLabel));
        EmitRuntimeManagedTcoSourceChildDrop(currentTemp, list);
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(arenaLabel));
        if (Prune(list.Element) is TypeRef.TStr)
        {
            int headTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(headTemp, currentTemp, HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListHeadIndex)));
            int headCountedTemp = NewTemp();
            Emit(new IrInst.IsReferenceCounted(headCountedTemp, headTemp));
            string skipLabel = NewLabel("rc_source_list_head_in_arena");
            Emit(new IrInst.JumpIfFalse(headCountedTemp, skipLabel));
            EmitRuntimeManagedTcoSourceChildDrop(headTemp, Prune(list.Element));
            Emit(new IrInst.Label(skipLabel));
        }

        int tailTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(tailTemp, currentTemp, HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex)));
        Emit(new IrInst.StoreLocal(currentSlot, tailTemp));
        Emit(new IrInst.Jump(loopLabel));
        Emit(new IrInst.Label(doneLabel));
    }
}
