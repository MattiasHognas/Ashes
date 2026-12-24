namespace Ashes.Semantics;

// The closure a suspending task's body answers (`async(let _w = await sleep(0) in let q = mk(i) in
// if i == 0 then q else st)`). A function doing the same tells the caller that asked whether the
// counted closure is the caller's own now; a task has no such caller, so the closure was stored in
// the task as it was, counted, and never released. The task stores the closure's arena copy, which
// shares nothing with it, and behind the copy the body gives up what it held for the result: the
// owned slots that were kept because the result might be, or be read from, their values, and the
// reference the closure itself came with, which the body notes in a local at the places a function
// would write its answer for the caller. A closure the body only read (a parameter, a capture) is
// left to its owner. An arena closure, or one with no copy to make, is stored as before, with every
// slot kept (GRC_NO_SUSPENDINGTASKCLOSURERESULT).
public sealed partial class Lowering
{
    // The local telling whether the closure answered came with a reference of its own; -1 outside
    // the end of such a body.
    private int _taskClosureResultOwnedSlot = -1;

    // Returns the enclosing body's local, for the end of this one.
    private int BeginSuspendingTaskClosureResult(TypeRef valueType, TcoContext? loop)
    {
        int outer = _taskClosureResultOwnedSlot;
        _taskClosureResultOwnedSlot = -1;
        TypeRef type = Prune(valueType);
        if (Environment.GetEnvironmentVariable("GRC_NO_SUSPENDINGTASKCLOSURERESULT") is null
            && loop is null
            && type is TypeRef.TFun
            && CanTestRepresentation
            && ArenaClosureTwinEnabled
            && !_collectInferredTraitElaboration
            && !ContainsUnresolvedLayoutType(type, [])
            && !HasFreeTypeVariables(type)
            && WithCountedCells(() => HasReturnedAggregateCopy(type, 0)))
        {
            _taskClosureResultOwnedSlot = NewLocal();
            EmitClearSlot(_taskClosureResultOwnedSlot);
        }

        return outer;
    }

    private void NoteTaskClosureResultOwned()
    {
        int ownedTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(ownedTemp, 1));
        Emit(new IrInst.StoreLocal(_taskClosureResultOwnedSlot, ownedTemp));
    }

    // The arena copy of the closure when it is counted, the closure itself otherwise.
    private int FinishSuspendingTaskClosureResult(int closureTemp, TypeRef type)
    {
        List<GeneralRcOwnedSlot> kept = [.. _generalRcOwnedSlots.Where(owned => !owned.UnstartedTask && HoldsClosurePart(Prune(owned.Type), 0))];
        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, closureTemp));
        string doneLabel = NewLabel("suspending_task_closure_result_done");
        EmitSkipUnlessReferenceCounted(closureTemp, doneLabel);
        int copyTemp = WithCountedCells(() => EmitReturnedAggregateCopy(closureTemp, type, 0, doneLabel));
        Emit(new IrInst.StoreLocal(resultSlot, copyTemp));
        if (IsNewlyProducedRcTemp(closureTemp)
            && DefinitionOf(closureTemp) is { } definition
            && !_stageClosureResultCopies.Contains(definition))
        {
            NoteTaskClosureResultOwnedUnlessKept(closureTemp, kept);
        }

        string unownedLabel = NewLabel("suspending_task_closure_result_unowned");
        int ownedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(ownedTemp, _taskClosureResultOwnedSlot));
        Emit(new IrInst.JumpIfFalse(ownedTemp, unownedLabel));
        EmitRuntimeManagedChildDrop(closureTemp, type);
        Emit(new IrInst.Label(unownedLabel));
        EmitGeneralRcOwnedSlotDrops(kept);
        Emit(new IrInst.Label(doneLabel));
        int storedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(storedTemp, resultSlot));
        return storedTemp;
    }

    // A call's own closure is the body's reference, the same one a slot keeping it holds.
    private void NoteTaskClosureResultOwnedUnlessKept(int closureTemp, List<GeneralRcOwnedSlot> kept)
    {
        string keptLabel = NewLabel("suspending_task_closure_result_kept");
        foreach (GeneralRcOwnedSlot owned in kept)
        {
            string otherLabel = NewLabel("suspending_task_closure_other");
            int heldTemp = NewTemp();
            Emit(new IrInst.LoadLocal(heldTemp, owned.Slot));
            int sameTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(sameTemp, heldTemp, closureTemp));
            Emit(new IrInst.JumpIfFalse(sameTemp, otherLabel));
            Emit(new IrInst.Jump(keptLabel));
            Emit(new IrInst.Label(otherLabel));
        }

        NoteTaskClosureResultOwned();
        Emit(new IrInst.Label(keptLabel));
    }
}
