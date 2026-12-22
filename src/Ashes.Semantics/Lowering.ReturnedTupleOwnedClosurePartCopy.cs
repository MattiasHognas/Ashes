namespace Ashes.Semantics;

// A function returning an arena tuple a call handed back (`let p = (pairUp, 1) in same(p)`, p a
// constrained value whose closure element the read took over into an owned slot) left the slot to
// leak: the tuple reaches the closure, so the slot was never released, and the tuple is no literal
// of this function's whose field a copy could replace. Right before the return, the function
// returns a new arena tuple holding the closure's arena copy running the twin of its label
// (Lowering.ArenaClosureTwin.cs), and releases the slot. The strings are copied too: the call that
// handed the tuple back may have read one out of the closure's environment. The copy holds nothing
// of any other owned closure either (the arms of `either(c)(p)(r)`), so those slots are released
// with it. The tuple handed back is left as it was: it may be another function's. The copy, and the
// other shapes it covers, are in Lowering.ReturnedAggregateOwnedClosureCopy.cs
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
