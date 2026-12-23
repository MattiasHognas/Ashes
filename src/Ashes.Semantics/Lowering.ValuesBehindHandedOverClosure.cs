namespace Ashes.Semantics;

// A function returning the closure a callee handed over (`let tag = .. in over(given (s) -> s + tag)(xs)`)
// kept its own reference to a value that closure captured: a counted result has no independent arena
// copy, so the value stayed with the function, released by nothing. Whether the closure holds a
// reference of its own cannot be read from it (one it captured may borrow the value), but it can be
// read from the value: when the function's reference is not the last one, the function gives it up.
// Nothing is freed here. A value only the function holds is kept, since the closure may borrow it
// (GRC_NO_VALUESBEHINDHANDEDOVERCLOSURE).
public sealed partial class Lowering
{
    private static bool ValuesBehindHandedOverClosureEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_VALUESBEHINDHANDEDOVERCLOSURE") is null;

    private void ReleaseValuesBehindHandedOverClosure(int resultTemp, TypeRef resultType, List<GeneralRcOwnedSlot> values, List<KeptOwnerAwaitingResultCopy> owners)
    {
        if (!ValuesBehindHandedOverClosureEnabled || resultType is not TypeRef.TFun || values.Count + owners.Count == 0)
        {
            return;
        }

        // Two slots may hold the result: the values are given up for the first one only.
        string settledLabel = NewLabel("handed_over_closure_settled");
        foreach (GeneralRcOwnedSlot closure in _generalRcOwnedSlots.ToList())
        {
            if (closure.Predecessor || _evidenceResultCopyFlagSlots.ContainsKey(closure) || Prune(closure.Type) is not TypeRef.TFun)
            {
                continue;
            }

            string nextLabel = NewLabel("handed_over_closure_other");
            EmitSkipUnlessReferenceCounted(resultTemp, nextLabel);
            int closureTemp = NewTemp();
            Emit(new IrInst.LoadLocal(closureTemp, closure.Slot));
            int sameTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(sameTemp, resultTemp, closureTemp));
            Emit(new IrInst.JumpIfFalse(sameTemp, nextLabel));
            foreach (GeneralRcOwnedSlot value in values)
            {
                EmitReleaseBehindHandedOverClosure(resultTemp, value.Slot, () => EmitGeneralRcOwnedSlotDrops([value]));
            }

            foreach (KeptOwnerAwaitingResultCopy owner in owners)
            {
                EmitReleaseBehindHandedOverClosure(resultTemp, owner.Owner.Slot, () =>
                {
                    EmitKeptOwnerDrops([owner]);
                    int givenUpTemp = NewTemp();
                    Emit(new IrInst.LoadConstInt(givenUpTemp, 0));
                    Emit(new IrInst.StoreLocal(owner.Owner.Slot, givenUpTemp));
                });
            }

            Emit(new IrInst.Jump(settledLabel));
            Emit(new IrInst.Label(nextLabel));
        }

        Emit(new IrInst.Label(settledLabel));
    }

    private void EmitUnlessLastReference(int slot, Action release)
    {
        string keptLabel = NewLabel("last_reference_kept");
        string sharedLabel = NewLabel("value_held_elsewhere");
        int valueTemp = NewTemp();
        Emit(new IrInst.LoadLocal(valueTemp, slot));
        EmitSkipUnlessReferenceCounted(valueTemp, keptLabel);
        int lastTemp = NewTemp();
        Emit(new IrInst.RcIsUnique(lastTemp, valueTemp));
        Emit(new IrInst.JumpIfFalse(lastTemp, sharedLabel));
        Emit(new IrInst.Jump(keptLabel));
        Emit(new IrInst.Label(sharedLabel));
        release();
        Emit(new IrInst.Label(keptLabel));
    }
}
