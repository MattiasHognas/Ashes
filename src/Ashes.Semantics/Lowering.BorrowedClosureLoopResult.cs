namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A loop's reference-counted closure slot starts inactive when the first iteration's closure is
    // the caller's, and a loop that runs no iteration returns that closure: the caller takes the
    // result as a counted closure of its own, reclaims the window it built the argument in and
    // releases the result. The exit hands over a reference of its own instead: a retain when the
    // closure is counted, a copy onto the counted heap when it is an arena closure. Only a slot that
    // still holds the closure it was entered with is the caller's: a loop that does not keep the flag
    // of a slot it fills with counted closures leaves it inactive over a closure it owns. A result that
    // is also the value of an active slot already carries that slot's reference
    // (GRC_NO_BORROWEDCLOSURELOOPRESULT).
    private int OwnBorrowedClosureLoopResult(TcoContext? tco, int bodyTemp, TypeRef bodyType, bool bodyRuntimeManaged)
    {
        if (tco is null
            || !bodyRuntimeManaged
            || !ClosureSlotRulesApply
            || Prune(bodyType) is not TypeRef.TFun
            || Environment.GetEnvironmentVariable("GRC_NO_BORROWEDCLOSURELOOPRESULT") is not null)
        {
            return bodyTemp;
        }

        int borrowedSlot = -1;
        int ownedSlot = -1;
        foreach (int slot in tco.RuntimeManagedSlotsInOrder)
        {
            if (!tco.IsRuntimeManagedClosureSlot(slot)
                || !tco.RuntimeManagedClosureActiveSlots.TryGetValue(slot, out int activeSlot)
                || !_closureLoopEntryValueSlots.TryGetValue((tco, slot), out int entryValueSlot))
            {
                continue;
            }

            if (borrowedSlot < 0)
            {
                borrowedSlot = NewLocal();
                ownedSlot = NewLocal();
                int zeroTemp = NewTemp();
                Emit(new IrInst.LoadConstInt(zeroTemp, 0));
                Emit(new IrInst.StoreLocal(borrowedSlot, zeroTemp));
                Emit(new IrInst.StoreLocal(ownedSlot, zeroTemp));
            }

            EmitNoteResultIsClosureParameter((slot, activeSlot, entryValueSlot), bodyTemp, borrowedSlot, ownedSlot);
        }

        return borrowedSlot < 0 ? bodyTemp : EmitReferenceToBorrowedClosureResult(bodyTemp, borrowedSlot, ownedSlot);
    }

    private void EmitNoteResultIsClosureParameter((int Slot, int ActiveSlot, int EntryValueSlot) parameter, int bodyTemp, int borrowedSlot, int ownedSlot)
    {
        int parameterTemp = NewTemp();
        Emit(new IrInst.LoadLocal(parameterTemp, parameter.Slot));
        int matchesTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(matchesTemp, parameterTemp, bodyTemp));
        string doneLabel = NewLabel("rc_closure_loop_result_other");
        Emit(new IrInst.JumpIfFalse(matchesTemp, doneLabel));
        int activeTemp = NewTemp();
        Emit(new IrInst.LoadLocal(activeTemp, parameter.ActiveSlot));
        int oneTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(oneTemp, 1));
        string inactiveLabel = NewLabel("rc_closure_loop_result_borrowed");
        Emit(new IrInst.JumpIfFalse(activeTemp, inactiveLabel));
        Emit(new IrInst.StoreLocal(ownedSlot, oneTemp));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(inactiveLabel));
        int entryValueTemp = NewTemp();
        Emit(new IrInst.LoadLocal(entryValueTemp, parameter.EntryValueSlot));
        int unchangedTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(unchangedTemp, entryValueTemp, bodyTemp));
        Emit(new IrInst.JumpIfFalse(unchangedTemp, doneLabel));
        Emit(new IrInst.StoreLocal(borrowedSlot, oneTemp));
        Emit(new IrInst.Label(doneLabel));
    }

    private int EmitReferenceToBorrowedClosureResult(int bodyTemp, int borrowedSlot, int ownedSlot)
    {
        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, bodyTemp));
        string keepLabel = NewLabel("rc_closure_loop_result_owned");
        int borrowedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(borrowedTemp, borrowedSlot));
        Emit(new IrInst.JumpIfFalse(borrowedTemp, keepLabel));
        int ownedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(ownedTemp, ownedSlot));
        string takeLabel = NewLabel("rc_closure_loop_result_take");
        Emit(new IrInst.JumpIfFalse(ownedTemp, takeLabel));
        Emit(new IrInst.Jump(keepLabel));
        Emit(new IrInst.Label(takeLabel));
        // A counted closure is retained by the exit transfer's own rule for a borrowed slot
        // (GRC_NO_BORROWEDCLOSUREEXITRETAIN); only an arena closure is copied here.
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, bodyTemp));
        string copyLabel = NewLabel("rc_closure_loop_result_copy");
        Emit(new IrInst.JumpIfFalse(countedTemp, copyLabel));
        if (Environment.GetEnvironmentVariable("GRC_NO_BORROWEDCLOSUREEXITRETAIN") is not null)
        {
            Emit(new IrInst.RcDup(NewTemp(), bodyTemp, RuntimeManaged: true));
        }

        Emit(new IrInst.Jump(keepLabel));
        Emit(new IrInst.Label(copyLabel));
        int referenceTemp = NewTemp();
        Emit(new IrInst.CopyOutClosure(referenceTemp, bodyTemp, RuntimeManaged: true, IrInst.CopyOutPurpose.RcNormalization));
        Emit(new IrInst.StoreLocal(resultSlot, referenceTemp));
        Emit(new IrInst.Label(keepLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        if (IsRuntimeManagedResultTemp(bodyTemp))
        {
            MarkRuntimeManagedTemp(resultTemp);
        }

        return resultTemp;
    }
}
