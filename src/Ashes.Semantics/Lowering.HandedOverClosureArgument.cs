namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A reference-counted closure handed to a call whose result is itself a closure (a generic
    // identity, `same(mk(n))`) may come back as that result, so the caller cannot release it after
    // the call, and an arena-tracked binding of the result releases nothing. The reference waits in
    // an owned slot, released once the function's result or the loop's successors hold references
    // of their own, as a handed-over argument of any other type does; a callee that adopted it
    // consumed it, so the slot is left empty (`GRC_NO_HANDEDCLOSUREARGSLOT`).
    private static bool HandedOverClosureArgumentSlotEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_HANDEDCLOSUREARGSLOT") is null;

    // The owned slots parked for handed-over closure arguments.
    private readonly HashSet<GeneralRcOwnedSlot> _parkedClosureArgumentSlots = new(ReferenceEqualityComparer.Instance);

    private bool ParksHandedOverClosureArgument
        => HandedOverClosureArgumentSlotEnabled && !_inCoroutineBody;

    private void NoteParkedClosureArgumentSlot(GeneralRcOwnedSlot owned)
    {
        if (owned.Type is TypeRef.TFun)
        {
            _parkedClosureArgumentSlots.Add(owned);
        }
    }

    // A reference-counted result taken over as the caller's own (EmitStageClosureResultCopy) that
    // is the very closure a parked slot holds has no reference of its own: the slot's reference
    // moves to it, so the slot is emptied and its release at the return skips it. Left in the slot,
    // the release freed the closure the caller was handed.
    private void MoveParkedClosureSlotsHeldByResult(int resultTemp)
    {
        foreach (GeneralRcOwnedSlot owned in _generalRcOwnedSlots)
        {
            if (!_parkedClosureArgumentSlots.Contains(owned))
            {
                continue;
            }

            int heldTemp = NewTemp();
            Emit(new IrInst.LoadLocal(heldTemp, owned.Slot));
            int sameTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(sameTemp, heldTemp, resultTemp));
            string keptLabel = NewLabel("rc_parked_closure_kept");
            Emit(new IrInst.JumpIfFalse(sameTemp, keptLabel));
            int zeroTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(zeroTemp, 0));
            Emit(new IrInst.StoreLocal(owned.Slot, zeroTemp));
            Emit(new IrInst.Label(keptLabel));
        }
    }
}
