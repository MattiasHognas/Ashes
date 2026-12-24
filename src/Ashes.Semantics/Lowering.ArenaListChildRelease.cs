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

    // A tail chosen by a match or an if (`"c" :: (match js with | _ :: t -> t | [] -> [])`), every arm
    // of which hands the join a reference of its own: the cell is the join's one reader, and holds
    // that reference (GRC_NO_ARENACONSJOINTAIL).
    private bool IsOwnedJoinTail(int tail)
        => Environment.GetEnvironmentVariable("GRC_NO_ARENACONSJOINTAIL") is null
            && FindLastInstruction(instruction => instruction is IrInst.LoadLocal load && load.Target == tail) is int read and >= 0
            && _inst[read] is IrInst.LoadLocal { Slot: int slot }
            && TempUseCount(tail, read) == 1
            && _inst.Count(instruction => instruction is IrInst.LoadLocal load && load.Slot == slot) == 1
            && (IsNormalizedJoinTemp(tail) || EveryArmStoresItsOwnReference(tail, settledRetains: true))
            && !((_resolvingBackEdgeLoop ?? _emittingSuccessorLetCellRelease?.Tco ?? _tcoCtx) is { } loop && IsHeldByOwnedSlot(tail, loop));

    // What the arena cells of a list hold: nothing the caller may release, a reference to every head
    // and to the tail, or one to every head while an owned slot of the loop holds the chosen tail and
    // releases it.
    private enum ArenaConsWords
    {
        Borrowed,
        Owned,
        TailHeldBySlot,
    }

    private bool ArenaConsStoresOwnedWords(int consTemp, TypeRef.TList list, HashSet<int> parameterSlots)
        => ArenaConsWordsOf(consTemp, list, parameterSlots) == ArenaConsWords.Owned;

    private bool IsJoinTailHeldBySlot(int tail)
        => Environment.GetEnvironmentVariable("GRC_NO_ARENACONSJOINTAIL") is null
            && (_resolvingBackEdgeLoop ?? _emittingSuccessorLetCellRelease?.Tco ?? _tcoCtx) is { } loop
            && IsHeldByOwnedSlot(tail, loop);

    private ArenaConsWords ArenaConsWordsOf(int consTemp, TypeRef.TList list, HashSet<int> parameterSlots)
    {
        TypeRef element = Prune(list.Element);
        bool heapHead = !CanArenaReset(element);
        if (heapHead && element is not TypeRef.TStr)
        {
            return ArenaConsWords.Borrowed;
        }

        int current = consTemp;
        for (int depth = 0; depth < 64; depth++)
        {
            if (!IsArenaListCellAllocation(current)
                || IsCopiedConsCellWithReleasedRetains(current)
                || ConstructionWordSource(current, HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex)) is not int tail
                || ConstructionWordSource(current, HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListHeadIndex)) is not int head)
            {
                return ArenaConsWords.Borrowed;
            }

            if (heapHead && HeadRetainIsHeldByOwnedSlot(head))
            {
                return ArenaConsWords.Borrowed;
            }

            if (heapHead
                && !IsOwnedWordRetain(head)
                && !IsArenaSettledText(head)
                && FindLastInstruction(instruction => instruction is IrInst.ConcatStr concat && concat.Target == head
                    || instruction is IrInst.LoadConstStr literal && literal.Target == head) < 0)
            {
                return ArenaConsWords.Borrowed;
            }

            if (IsOwnedRetainOfParameterData(tail, parameterSlots)
                || IsOwnedJoinTail(tail)
                || FindLastInstruction(instruction => instruction is IrInst.LoadConstInt { Value: 0 } nil && nil.Target == tail) >= 0)
            {
                NoteExitReleaseList(consTemp, list, ArenaConsWords.Owned);
                return ArenaConsWords.Owned;
            }

            if (IsJoinTailHeldBySlot(tail))
            {
                NoteExitReleaseList(consTemp, list, ArenaConsWords.TailHeldBySlot);
                return ArenaConsWords.TailHeldBySlot;
            }

            current = tail;
        }

        return ArenaConsWords.Borrowed;
    }

    private bool ArenaListChildOwnsWords(int successorTemp, ConstructorSymbol constructor, int fieldIndex, TypeRef childType)
    {
        if (!ArenaListChildWordReleaseEnabled
            || _successorCopyParameterSlots is not { } parameterSlots
            || !ReferenceEquals(_successorCopyBody, _inst)
            || Prune(childType) is not TypeRef.TList list
            || !TryCollectSuccessorCells(successorTemp, parameterSlots, out List<int> cells, countedCallResults: true))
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

    // An arena cons written as an element of an arena tuple (`match a with | (k, s, js) -> (k + 1, s,
    // s :: js)`) holds its words as a constructor's list field does. The release of the tuple's
    // elements tests whether each is reference counted and passed the cons by, so the counted tail
    // and head it retained were left behind on every round. Emitted behind the release of a counted
    // element, with the label the arena form jumps to (GRC_NO_ARENATUPLELISTELEMENT).
    private bool TryEmitArenaListElementRelease(int tupleTemp, int index, int elementTemp, TypeRef elementType, string arenaLabel)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_ARENATUPLELISTELEMENT") is not null
            || Prune(elementType) is not TypeRef.TList list
            || (_emittingSuccessorLetCellRelease?.Tco ?? _resolvingBackEdgeLoop) is not { } loop
            || !TryCollectSuccessorCells(tupleTemp, [.. loop.ParamSlots], out List<int> tuples, countedCallResults: true))
        {
            return false;
        }

        HashSet<int> parameterSlots = [.. loop.ParamSlots];
        ArenaConsWords? held = null;
        foreach (int tuple in tuples)
        {
            if (ConstructionWordSource(tuple, index * 8) is not int stored)
            {
                return false;
            }

            if (!IsArenaListCellAllocation(stored))
            {
                continue;
            }

            ArenaConsWords words = IsCellOfOneHolder(stored) ? ArenaConsWordsOf(stored, list, parameterSlots) : ArenaConsWords.Borrowed;
            if (words == ArenaConsWords.Borrowed || (held is { } other && other != words))
            {
                return false;
            }

            held = words;
        }

        if (held is null)
        {
            return false;
        }

        string doneLabel = NewLabel("rc_tuple_list_element_done");
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(arenaLabel));
        EmitArenaListWordsRelease(elementTemp, list, releasesTail: held == ArenaConsWords.Owned);
        Emit(new IrInst.Label(doneLabel));
        return true;
    }

    // Walks a list from an arena cons: each arena cell's string head is released and its tail
    // followed; the first reference-counted cell is released whole, unless an owned slot holds it,
    // and ends the walk. With `headTuples` given, heads of any type are released, an arena tuple among
    // them being one of those.
    private void EmitArenaListWordsRelease(int listTemp, TypeRef.TList list, bool releasesTail = true, List<int>? headTuples = null)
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
        if (releasesTail)
        {
            EmitRuntimeManagedTcoSourceChildDrop(currentTemp, list);
        }

        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(arenaLabel));
        if (headTuples is not null)
        {
            EmitArenaCellHeadRelease(currentTemp, Prune(list.Element), headTuples);
        }
        else if (Prune(list.Element) is TypeRef.TStr)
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
