namespace Ashes.Semantics;

// A function returning an arena tuple a call handed back (`let p = (pairUp, 1) in same(p)`, p a
// constrained value whose closure element the read took over into an owned slot) left the slot to
// leak: the tuple reaches the closure, so the slot was never released, and the tuple is no literal
// of this function's whose field a copy could replace. Right before the return, when the tuple's
// type has one closure element and scalars or strings otherwise, and the element is at run time the
// counted closure of one owned slot, the function returns a new arena tuple holding the closure's
// arena copy running the twin of its label (Lowering.ArenaClosureTwin.cs), and releases the slot.
// The strings are copied too: the call that handed the tuple back may have read one out of the
// closure's environment. The copy holds nothing of any other owned closure either (the arms of
// `either(c)(p)(r)`), so those slots are released with it. The tuple handed back is left as it was: it may be another function's. A
// dispatcher declining the closure, a result on the counted heap, an element that is no owned
// slot's value or a closure two slots hold leaves everything as it was
// (GRC_NO_RETURNEDTUPLEOWNEDCLOSUREPARTCOPY).
public sealed partial class Lowering
{
    private static bool ReturnedTupleOwnedClosurePartCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_RETURNEDTUPLEOWNEDCLOSUREPARTCOPY") is null;

    // The owned slots keeping the closure element a constrained value's read took over, by the
    // instruction list of the function they are emitted into. The element's type keeps the body's
    // type variables: its copy runs the twin of an evidence body label.
    private readonly Dictionary<List<IrInst>, HashSet<int>> _evidenceThunkElementSlotsByBody = new(ReferenceEqualityComparer.Instance);

    private void NoteEvidenceThunkElementSlot(int slot)
    {
        if (!_evidenceThunkElementSlotsByBody.TryGetValue(_inst, out HashSet<int>? slots))
        {
            slots = [];
            _evidenceThunkElementSlotsByBody[_inst] = slots;
        }

        slots.Add(slot);
    }

    private bool HasArenaCopyOfOwnedClosureSlot(GeneralRcOwnedSlot owned)
    {
        if (owned is { Predecessor: true } or { Loop: not null } or { HandedOwnersOf: >= 0 } or { KeptOf: >= 0 }
            || Prune(owned.Type) is not TypeRef.TFun function)
        {
            return false;
        }

        if (!HasFreeTypeVariables(function) && !ContainsUnresolvedLayoutType(function, []))
        {
            return true;
        }

        if (!_evidenceThunkElementSlotsByBody.TryGetValue(_inst, out HashSet<int>? slots) || !slots.Contains(owned.Slot))
        {
            return false;
        }

        _evidenceCaptureDispatcherTypes.Add(Pretty(ResolveTypeDeep(function)));
        return true;
    }

    // The index of the tuple's one closure element when every other element is a scalar or a
    // string; -1 otherwise.
    private int SoleClosurePart(TypeRef.TTuple tuple)
    {
        int part = -1;
        for (int index = 0; index < tuple.Elements.Count; index++)
        {
            TypeRef element = Prune(tuple.Elements[index]);
            if (element is TypeRef.TFun)
            {
                if (part >= 0)
                {
                    return -1;
                }

                part = index;
            }
            else if (element is not (TypeRef.TStr or TypeRef.TInt or TypeRef.TUInt or TypeRef.TFloat or TypeRef.TBool or TypeRef.TRune))
            {
                return -1;
            }
        }

        return part;
    }

    // The temp to return: the result, or its copy when an owned slot's closure was its element.
    private int CopyOwnedClosurePartOfReturnedTuple(int resultTemp, TypeRef resultType, List<GeneralRcOwnedSlot> kept, bool inLoop)
    {
        if (!ReturnedTupleOwnedClosurePartCopyEnabled
            || !ArenaClosureTwinEnabled
            || !GeneralRcEnabled
            || inLoop
            || _inCoroutineBody
            || Prune(resultType) is not TypeRef.TTuple tuple
            || SoleClosurePart(tuple) is not (>= 0 and int part)
            || IsRuntimeManagedResultTemp(resultTemp)
            || ArenaLiteralTemp(resultTemp, 0) is not null)
        {
            return resultTemp;
        }

        List<GeneralRcOwnedSlot> slots = [.. kept.Where(HasArenaCopyOfOwnedClosureSlot)];
        if (slots.Count == 0)
        {
            return resultTemp;
        }

        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, resultTemp));
        string doneLabel = NewLabel("returned_tuple_closure_part_kept");
        string arenaLabel = NewLabel("returned_tuple_in_arena");
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, resultTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, arenaLabel));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(arenaLabel));
        EmitSkipIfOwnedClosuresShareValue([.. kept.Where(owned => Prune(owned.Type) is TypeRef.TFun)], doneLabel);
        int partTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(partTemp, resultTemp, part * 8));
        EmitSkipUnlessReferenceCounted(partTemp, doneLabel);
        foreach (GeneralRcOwnedSlot owned in slots)
        {
            EmitReturnedTupleCopyIfOwnedPart(resultTemp, resultSlot, tuple, partTemp, owned, slots, doneLabel);
        }

        Emit(new IrInst.Label(doneLabel));
        int returnedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(returnedTemp, resultSlot));
        return returnedTemp;
    }

    private void EmitReturnedTupleCopyIfOwnedPart(int resultTemp, int resultSlot, TypeRef.TTuple tuple, int partTemp, GeneralRcOwnedSlot owned, List<GeneralRcOwnedSlot> slots, string doneLabel)
    {
        string nextLabel = NewLabel("returned_tuple_closure_part_other");
        int valueTemp = NewTemp();
        Emit(new IrInst.LoadLocal(valueTemp, owned.Slot));
        int sameTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(sameTemp, partTemp, valueTemp));
        Emit(new IrInst.JumpIfFalse(sameTemp, nextLabel));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int copyTemp = NewTemp();
        Emit(new IrInst.CallKnown(copyTemp, ArenaClosureCopyDispatcherLabel(Prune(owned.Type)), zeroTemp, partTemp));
        _resultIndependentArgumentCalls.Add(_inst[^1]);
        int copiedTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(copiedTemp, copyTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(copiedTemp, doneLabel));
        Emit(new IrInst.StoreLocal(resultSlot, CopyReturnedTupleAroundClosure(resultTemp, tuple, copyTemp)));
        EmitGeneralRcOwnedSlotDrops(slots);
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(nextLabel));
    }

    private int CopyReturnedTupleAroundClosure(int resultTemp, TypeRef.TTuple tuple, int closureTemp)
    {
        int tupleTemp = NewTemp();
        Emit(new IrInst.Alloc(tupleTemp, tuple.Elements.Count * 8));
        for (int index = 0; index < tuple.Elements.Count; index++)
        {
            TypeRef element = Prune(tuple.Elements[index]);
            int elementTemp = closureTemp;
            if (element is not TypeRef.TFun)
            {
                elementTemp = NewTemp();
                Emit(new IrInst.LoadMemOffset(elementTemp, resultTemp, index * 8));
                if (element is TypeRef.TStr)
                {
                    elementTemp = EmitDeepCopy(elementTemp, element, IrInst.CopyOutPurpose.ArenaResultBoundary);
                }
            }

            Emit(new IrInst.StoreMemOffset(tupleTemp, index * 8, elementTemp));
        }

        return tupleTemp;
    }

    // The closure of an arena tuple a callee returned may be an arena copy already, running a twin:
    // a dispatcher copying arena closures too meets the twin with its label's copier, since both
    // environments have one layout. Declining it kept the stages it was asked to release.
    private void EmitArenaClosureCopyDispatchTwinCase(string closureLabel, string copier, int codeTemp, int environmentTemp, int resultSlot, string doneLabel)
    {
        if (ReturnedTupleOwnedClosurePartCopyEnabled && ArenaClosureTwinLabel(closureLabel) is { } twin)
        {
            EmitArenaClosureCopyDispatchCase(twin, copier, codeTemp, environmentTemp, resultSlot, doneLabel);
        }
    }
}
