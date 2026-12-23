namespace Ashes.Semantics;

// A constrained value whose body binds a string its closure captures
// (`let kept = (let tag = tagOf(1) in let two x y = (x + x, y + y, tag) in two)`) builds the string
// again each time it is applied to its dictionaries. The closure of the last stage then comes back
// counted, and the string stayed with the function, released by nothing. A counted copy of a closure
// whose environment is owned when copied holds a reference of its own to every capture, so the
// string is released behind one: behind the copy the function made itself, or behind a copy of the
// closure its callee handed over, which takes that closure's place. That copy is one cell and one
// environment; the captures that are counted already are retained, not copied
// (GRC_NO_VALUESBEHINDEVIDENCECLOSURE).
public sealed partial class Lowering
{
    private static bool ValuesBehindEvidenceClosureEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_VALUESBEHINDEVIDENCECLOSURE") is null;

    private void ReleaseValuesBehindEvidenceClosure(
        int resultTemp,
        TypeRef resultType,
        int resultSlot,
        (List<GeneralRcOwnedSlot> Values, List<KeptOwnerAwaitingResultCopy> Owners) kept,
        string doneLabel)
    {
        if (!ValuesBehindEvidenceClosureEnabled || resultType is not TypeRef.TFun)
        {
            return;
        }

        foreach (GeneralRcOwnedSlot owner in _generalRcOwnedSlots.ToList())
        {
            if (!_evidenceResultCopyFlagSlots.TryGetValue(owner, out int flagSlot))
            {
                continue;
            }

            string nextLabel = NewLabel("evidence_closure_values_kept");
            string ownedLabel = NewLabel("evidence_closure_owns_captures");
            EmitSkipUnlessOwningWhenCopied(resultTemp, owner, nextLabel);
            int flagTemp = NewTemp();
            Emit(new IrInst.LoadLocal(flagTemp, flagSlot));
            int zeroTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(zeroTemp, 0));
            int handedOverTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(handedOverTemp, flagTemp, zeroTemp));
            Emit(new IrInst.JumpIfFalse(handedOverTemp, ownedLabel));
            int copyTemp = NewTemp();
            Emit(new IrInst.CopyOutClosure(copyTemp, resultTemp, RuntimeManaged: true, IrInst.CopyOutPurpose.RcNormalization));
            EmitGeneralRcOwnedSlotDrops([owner]);
            Emit(new IrInst.StoreLocal(owner.Slot, copyTemp));
            Emit(new IrInst.StoreLocal(resultSlot, copyTemp));
            StoreEvidenceCopiedFlag(flagSlot, copied: true);
            Emit(new IrInst.Label(ownedLabel));
            EmitGeneralRcOwnedSlotDrops(kept.Values);
            EmitKeptOwnerDrops(kept.Owners);
            Emit(new IrInst.Jump(doneLabel));
            Emit(new IrInst.Label(nextLabel));
        }
    }

    // Jumps unless the result is the counted closure in the slot and a copy of it owns every capture.
    private void EmitSkipUnlessOwningWhenCopied(int resultTemp, GeneralRcOwnedSlot owner, string label)
    {
        EmitSkipUnlessReferenceCounted(resultTemp, label);
        int valueTemp = NewTemp();
        Emit(new IrInst.LoadLocal(valueTemp, owner.Slot));
        int sameTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(sameTemp, resultTemp, valueTemp));
        Emit(new IrInst.JumpIfFalse(sameTemp, label));
        int packedTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(packedTemp, resultTemp, 16));
        int bitTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(bitTemp, ClosureEnvironmentOwnedWhenCopiedBit));
        int ownedTemp = NewTemp();
        Emit(new IrInst.AndInt(ownedTemp, packedTemp, bitTemp));
        Emit(new IrInst.JumpIfFalse(ownedTemp, label));
    }
}
