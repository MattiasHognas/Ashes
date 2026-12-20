namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A static-evidence chain's closure result the function copied onto the reference-counted heap
    // (NormalizeStaticEvidenceResult) holds references of its own to whatever it captured when its
    // label's environment is owned when copied (bit 58 of the packed size word, which the copy
    // keeps): the normalizer copied every capture, and every captured closure's type is admitted,
    // so a nested closure was copied through a normalizer of the same kind. Handed over whole as the
    // function's result, it no longer needs the owned values that flowed into the closure it was
    // copied from (a part of a fresh tuple applied to a constrained stage), so those are released
    // behind it rather than left to leak (`GRC_NO_OWNINGEVIDENCECOPYHANDOVER`). A dropper alone is
    // no such proof: a normalizer copies a type-variable or self capture word for word beside the
    // captures it owns, and a captured closure without a normalizer keeps its environment shared, so
    // `around("lit")(firstOf((fresh, "x")))` (`initial` compared through Equatable evidence) had its
    // copy read the released tuple's string.
    private static bool OwningEvidenceCopyHandOverEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_OWNINGEVIDENCECOPYHANDOVER") is null;

    // The owned slots holding such a result, with the local recording whether it was copied here
    // (1) or taken as its callee handed it over (0).
    private readonly Dictionary<GeneralRcOwnedSlot, int> _evidenceResultCopyFlagSlots = new(ReferenceEqualityComparer.Instance);

    private void StoreEvidenceCopiedFlag(int flagSlot, bool copied)
    {
        if (flagSlot < 0)
        {
            return;
        }

        int flagTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(flagTemp, copied ? 1 : 0));
        Emit(new IrInst.StoreLocal(flagSlot, flagTemp));
    }

    private void NoteEvidenceResultCopySlot(GeneralRcOwnedSlot owned, int flagSlot)
    {
        if (flagSlot >= 0)
        {
            _evidenceResultCopyFlagSlots[owned] = flagSlot;
        }
    }

    // On the requested path, for a result that is one of these copies: the mask, the release of the
    // releasable slots and of every other candidate, and the jump to `doneLabel`. Falls through when
    // the result is none of them, was handed over rather than copied, or its copy shares a capture.
    private void EmitOwningEvidenceCopyHandOvers(int resultTemp, List<GeneralRcOwnedSlot> candidates, List<GeneralRcOwnedSlot> releasable, string doneLabel)
    {
        if (!OwningEvidenceCopyHandOverEnabled
            || candidates.Exists(candidate => candidate.HandedOverParts || candidate.PartDuplicate))
        {
            return;
        }

        foreach (GeneralRcOwnedSlot candidate in candidates)
        {
            if (!_evidenceResultCopyFlagSlots.TryGetValue(candidate, out int flagSlot))
            {
                continue;
            }

            string nextLabel = NewLabel("evidence_copy_not_owning");
            int valueTemp = NewTemp();
            Emit(new IrInst.LoadLocal(valueTemp, candidate.Slot));
            int sameTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(sameTemp, resultTemp, valueTemp));
            Emit(new IrInst.JumpIfFalse(sameTemp, nextLabel));
            int flagTemp = NewTemp();
            Emit(new IrInst.LoadLocal(flagTemp, flagSlot));
            Emit(new IrInst.JumpIfFalse(flagTemp, nextLabel));
            int packedTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(packedTemp, resultTemp, 16));
            int bitTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(bitTemp, ClosureEnvironmentOwnedWhenCopiedBit));
            int ownedTemp = NewTemp();
            Emit(new IrInst.AndInt(ownedTemp, packedTemp, bitTemp));
            Emit(new IrInst.JumpIfFalse(ownedTemp, nextLabel));
            EmitResultHandOverMask(WholeResultHandedOverBit);
            EmitGeneralRcOwnedSlotDrops(releasable);
            EmitGeneralRcOwnedSlotDrops([.. candidates.Where(other => !ReferenceEquals(other, candidate))]);
            Emit(new IrInst.Jump(doneLabel));
            Emit(new IrInst.Label(nextLabel));
        }
    }
}
