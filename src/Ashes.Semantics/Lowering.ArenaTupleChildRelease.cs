namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool ArenaTupleChildElementReleaseEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ARENATUPLECHILDELEMENTS") is null;

    // A named successor (`let next = match .. | Full((s, k)) -> Full((s, k + 1))`) is copied without
    // a literal to release through, and its tuple field is an arena tuple with no reference count:
    // the copy retained each element, and the references the arena tuple's construction took (a
    // retain of a pattern child, a fresh string) were never released. They are released element by
    // element when every value reaching the successor is a cell this function built whose tuple
    // stores, for each heap element, a retain or a fresh concatenation
    // (GRC_NO_ARENATUPLECHILDELEMENTS).
    // The parameter slots of the loop whose back edge is copying a successor, and the body they belong to.
    private HashSet<int>? _successorCopyParameterSlots;

    private List<IrInst>? _successorCopyBody;

    private void NoteSuccessorCopyLoop(IReadOnlyCollection<(int Slot, int ActiveSlot)> parameters)
    {
        _successorCopyParameterSlots = [.. parameters.Select(parameter => parameter.Slot)];
        _successorCopyBody = _inst;
    }

    private bool ArenaTupleChildOwnsElements(int successorTemp, ConstructorSymbol constructor, int fieldIndex, TypeRef childType, out List<int> tuples)
    {
        tuples = [];
        if (!ArenaTupleChildElementReleaseEnabled
            || _successorCopyParameterSlots is not { } parameterSlots
            || !ReferenceEquals(_successorCopyBody, _inst)
            || Prune(childType) is not TypeRef.TTuple tuple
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

            if (ConstructionFieldSource(cell, fieldIndex) is not int storedTemp
                || LetBoundTupleOrSelf(storedTemp, parameterSlots) is not int tupleTemp
                || FindLastInstruction(instruction => instruction is IrInst.Alloc { RuntimeManaged: false } built && built.Target == tupleTemp) < 0
                || !ArenaTupleStoresOwnedElements(tupleTemp, tuple))
            {
                return false;
            }

            tuples.Add(tupleTemp);
            found = true;
        }

        return found;
    }

    private bool ArenaTupleStoresOwnedElements(int tupleTemp, TypeRef.TTuple tuple)
    {
        for (int index = 0; index < tuple.Elements.Count; index++)
        {
            if (CanArenaReset(Prune(tuple.Elements[index])))
            {
                continue;
            }

            if (ConstructionWordSource(tupleTemp, index * 8) is int held && IsSlotHeldLetTupleElement(held))
            {
                return false;
            }

            if (Prune(tuple.Elements[index]) is not TypeRef.TStr
                && IsReleasableTupleElement(tuple.Elements[index])
                && ConstructionWordSource(tupleTemp, index * 8) is int word
                && TupleStoresOwnedNonTextElement(word))
            {
                continue;
            }

            if (Prune(tuple.Elements[index]) is not TypeRef.TStr
                || ConstructionWordSource(tupleTemp, index * 8) is not int stored
                || !(IsDefinedByRealizedRetain(stored)
                    || IsPendingRetainOfExitRelease(stored)
                    || FindLastInstruction(instruction => instruction is IrInst.ConcatStr concat && concat.Target == stored) >= 0
                    || IsStaticLiteralWord(stored)
                    || IsArenaSettledText(stored)
                    || AcceptsParameterFieldRetainCandidate(tupleTemp, index * 8, stored)))
            {
                return false;
            }
        }

        NoteExitReleaseTuple(tupleTemp, tuple);
        return true;
    }

    // A field written as the name of a tuple its own `let` bound (`let t = (s, k + 1) in Full(t)`)
    // stores a read of the let's slot: the tuple is the slot's one store, when the slot is read
    // once, into this field alone (GRC_NO_ARENATUPLELETELEMENT).
    private int? LetBoundTupleOrSelf(int storedTemp, HashSet<int> parameterSlots)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_ARENATUPLELETELEMENT") is not null)
        {
            return storedTemp;
        }

        int temp = storedTemp;
        int definition = FindLastInstruction(instruction => instruction is IrInst.Borrow borrow && borrow.Target == temp);
        if (definition >= 0)
        {
            if (TempUseCount(temp, definition) != 1)
            {
                return storedTemp;
            }

            temp = ((IrInst.Borrow)_inst[definition]).SourceTemp;
        }

        int load = FindLastInstruction(instruction => instruction is IrInst.LoadLocal read && read.Target == temp);
        if (load < 0
            || _inst[load] is not IrInst.LoadLocal { Slot: int slot }
            || parameterSlots.Contains(slot)
            || TempUseCount(temp, load) != 1
            || CountSlotReadsBesidesOwnerDrop(slot) != 1
            || _inst.Where(instruction => instruction is IrInst.StoreLocal store && store.Slot == slot).ToList() is not [IrInst.StoreLocal only])
        {
            return storedTemp;
        }

        return only.Source;
    }

    // The reads of a slot, leaving out the one its own scope's end makes to drop the value it owns
    // (no release for an arena tuple).
    private int CountSlotReadsBesidesOwnerDrop(int slot)
    {
        int count = 0;
        for (int index = 0; index < _inst.Count; index++)
        {
            if (_inst[index] is not IrInst.LoadLocal read || read.Slot != slot)
            {
                continue;
            }

            bool ownerDrop = index + 1 < _inst.Count
                && _inst[index + 1] is IrInst.RcDrop { RuntimeManaged: false } drop
                && drop.SourceTemp == read.Target
                && drop.OwnerSlot == slot
                && TempUseCount(read.Target, index) == 1;
            if (!ownerDrop)
            {
                count++;
            }
        }

        return count;
    }

    // The texts copied into the arena where they were counted.
    private readonly Dictionary<object, HashSet<int>> _arenaTexts = NewFunctionTempNotes();

    // A text stored as an element is not counted once it was settled in the arena (`Some((tx(j),
    // []))`, or a literal lowered as such a call's sibling is), so the release of each element passes
    // it by; it must not keep the other elements' references from being released
    // (GRC_NO_ARENATUPLESETTLEDTEXT).
    private bool IsArenaSettledText(int stored)
        => Environment.GetEnvironmentVariable("GRC_NO_ARENATUPLESETTLEDTEXT") is null
            && IsNotedFunctionTemp(_arenaTexts, stored);

    // A string literal stored as an element: static, not reference counted, so the release of
    // each element (guarded by its representation) passes it by (GRC_NO_ARENATUPLELITERALELEMENT).
    private bool IsStaticLiteralWord(int stored)
        => Environment.GetEnvironmentVariable("GRC_NO_ARENATUPLELITERALELEMENT") is null
            && FindLastInstruction(instruction => instruction is IrInst.LoadConstStr literal && literal.Target == stored) >= 0;

    // An arm that builds its pair on the counted heap, for a closure in it over the state, beside one
    // that builds an arena pair of the state's parts (`let next = if c then (tx(i), given (j) -> s +
    // tx(j)) else (s, f) in loop(i + 1)(n)(next)`). Every release of an arena tuple's elements asks
    // whether the tuple is counted first, so the counted arm is passed by and does not keep the
    // references of the other (GRC_NO_COUNTEDTUPLEBESIDEARENATUPLE).
    private bool IsCountedTupleArm(int temp)
        => DefinitionOf(temp) is IrInst.Alloc { RuntimeManaged: true }
            && Environment.GetEnvironmentVariable("GRC_NO_COUNTEDTUPLEBESIDEARENATUPLE") is null;

    // Every value reaching the temp through borrows, local slots and joins, when each is an arena
    // cell this function built; false when any other value (a parameter, a call result) reaches it.
    // With `parameterReads` given, a read of a parameter is noted there by its slot and passed by.
    // With `countedCallResults` given, a call's counted result is passed by as well.
    // With `countedTuples` given, so is a tuple built on the counted heap.
    private bool TryCollectSuccessorCells(int valueTemp, HashSet<int> parameterSlots, out List<int> cells, HashSet<int>? parameterReads = null, bool countedCallResults = false, bool countedTuples = false)
    {
        cells = [];
        var visited = new HashSet<int>();
        var pending = new Stack<int>();
        StoredValuesOfReleasedElement(valueTemp).ForEach(pending.Push);
        while (pending.Count > 0)
        {
            int temp = pending.Pop();
            if (!visited.Add(temp))
            {
                continue;
            }

            if (IsArenaCell(temp))
            {
                cells.Add(temp);
                continue;
            }

            if (IsDemotedCountedJoinArm(temp))
            {
                continue;
            }

            int index = FindLastInstruction(instruction =>
                instruction is IrInst.Borrow borrow && borrow.Target == temp
                    || instruction is IrInst.LoadLocal load && load.Target == temp);
            switch (index >= 0 ? _inst[index] : null)
            {
                case IrInst.Borrow borrow:
                    pending.Push(borrow.SourceTemp);
                    break;
                case IrInst.LoadLocal load when !parameterSlots.Contains(load.Slot):
                    foreach (IrInst instruction in _inst)
                    {
                        if (instruction is IrInst.StoreLocal store && store.Slot == load.Slot)
                        {
                            pending.Push(store.Source);
                        }
                    }

                    break;
                case IrInst.LoadLocal load when parameterReads is not null:
                    parameterReads.Add(load.Slot);
                    break;
                case null when FindLastInstruction(instruction => instruction is IrInst.LoadConstInt { Value: 0 } zero && zero.Target == temp) >= 0:
                    break;
                case null when (countedTuples && IsCountedTupleArm(temp)) || (countedCallResults && IsRetainedPartArm(temp)):
                    break;
                case null when RetainedSuccessorArmSource(temp) is int retained:
                    pending.Push(retained);
                    break;
                case null when countedCallResults && IsCountedCallResultArm(temp):
                    break;
                default:
                    return false;
            }
        }

        return cells.Count > 0;
    }

    private bool TryEmitArenaTupleChildRelease(int successorTemp, ConstructorSymbol constructor, int fieldIndex, int childTemp, TypeRef childType, bool namedSuccessor)
    {
        if (!namedSuccessor
            || _sourceChildReleaseNeedsRetain
            || !CanTestRepresentation
            || !ArenaTupleChildOwnsElements(successorTemp, constructor, fieldIndex, childType, out List<int> tuples))
        {
            return false;
        }

        (int Element, List<int> Stored)? outer = _releasedElementRead;
        _releasedElementRead = (childTemp, tuples);
        EmitArenaTupleChildRelease(childTemp, (TypeRef.TTuple)Prune(childType));
        _releasedElementRead = outer;
        return true;
    }

    // Releases a tuple child of the dying successor: whole when it is reference counted, and
    // element by element when it is an arena tuple that owns its string elements.
    private void EmitArenaTupleChildRelease(int childTemp, TypeRef.TTuple tuple)
    {
        int referenceCountedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(referenceCountedTemp, childTemp));
        string arenaLabel = NewLabel("rc_source_tuple_in_arena");
        string doneLabel = NewLabel("rc_source_tuple_done");
        Emit(new IrInst.JumpIfFalse(referenceCountedTemp, arenaLabel));
        EmitRuntimeManagedTcoSourceChildDrop(childTemp, tuple);
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(arenaLabel));
        EmitArenaTupleElementsRelease(childTemp, tuple);
        Emit(new IrInst.Label(doneLabel));
    }

    // Releases the reference each heap element of an arena tuple holds.
    private void EmitArenaTupleElementsRelease(int childTemp, TypeRef.TTuple tuple)
    {
        for (int index = 0; index < tuple.Elements.Count; index++)
        {
            if (CanArenaReset(Prune(tuple.Elements[index])) || !IsReleasableTupleElement(tuple.Elements[index]))
            {
                continue;
            }

            int elementTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(elementTemp, childTemp, index * 8));
            int elementCountedTemp = NewTemp();
            Emit(new IrInst.IsReferenceCounted(elementCountedTemp, elementTemp));
            string skipLabel = NewLabel("rc_source_tuple_element_in_arena");
            Emit(new IrInst.JumpIfFalse(elementCountedTemp, skipLabel));
            EmitRuntimeManagedTcoSourceChildDrop(elementTemp, Prune(tuple.Elements[index]));
            if (!TryEmitArenaListElementRelease(childTemp, index, elementTemp, tuple.Elements[index], skipLabel))
            {
                Emit(new IrInst.Label(skipLabel));
            }

            EmitArenaConstructorElementRelease(childTemp, index, elementTemp, tuple.Elements[index]);
        }
    }
}
