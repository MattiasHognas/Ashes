using Ashes.Frontend;

namespace Ashes.Semantics;

// A call chain releases the stages it applied behind a result holding a closure once the result is
// copied into the arena. A closure in the result without an arena copy (one of an open type, over
// the closure of the level below: `match levels(n - 1) with | (g, u) -> (given (x) -> g(x), base)`)
// may read what a stage captured, its evidence, so the stages were kept, and nothing owned them:
// the closure, its environment and what they hold were left behind on every call. The function
// that applied them owns them until it returns: they are released there, unless its own result
// still holds the call's, and handed to a caller that asks then (GRC_NO_STAGESKEPTBEHINDRESULT).
public sealed partial class Lowering
{
    // The result read back, the stages released behind it or, when the copy was not complete, kept.
    private int ReleaseOrKeepStagesBehindResult(int resultSlot, int releaseSlot, string keptName, Action release, Action<int> keep)
    {
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        string keptLabel = NewLabel(keptName);
        int releaseTemp = NewTemp();
        Emit(new IrInst.LoadLocal(releaseTemp, releaseSlot));
        Emit(new IrInst.JumpIfFalse(releaseTemp, keptLabel));
        release();
        if (Environment.GetEnvironmentVariable("GRC_NO_STAGESKEPTBEHINDRESULT") is not null || _inCoroutineBody)
        {
            Emit(new IrInst.Label(keptLabel));
            return resultTemp;
        }

        string doneLabel = NewLabel(keptName + "_done");
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(keptLabel));
        keep(resultTemp);
        Emit(new IrInst.Label(doneLabel));
        return resultTemp;
    }

    private int ReleaseOrKeepRequestedStages(List<(int Stage, int MaskCell)> requestedStages, int resultSlot, int releaseSlot, string keptName)
        => ReleaseOrKeepStagesBehindResult(
            resultSlot,
            releaseSlot,
            keptName,
            () => requestedStages.ForEach(requested => ReleaseHandedOverEvidenceStage(requested.Stage, requested.MaskCell)),
            resultTemp => requestedStages.ForEach(requested => KeepHandedOverStage(requested.Stage, requested.MaskCell, resultTemp)));

    // A stage its callee handed over whole is this function's; one it did not is its callee's still.
    private void KeepHandedOverStage(int stageTemp, int maskCellTemp, int resultTemp)
    {
        if (maskCellTemp < 0)
        {
            return;
        }

        string notHandedLabel = NewLabel("kept_stage_not_handed_over");
        int bitTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(bitTemp, WholeResultHandedOverBit));
        int wholeTemp = NewTemp();
        Emit(new IrInst.AndInt(wholeTemp, EmitHandOverMaskLoad(maskCellTemp), bitTemp));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int handedTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(handedTemp, wholeTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(handedTemp, notHandedLabel));
        KeepStageOwner(stageTemp, resultTemp);
        Emit(new IrInst.Label(notHandedLabel));
    }

    // The stages the intermediate-stage release answers for. One that borrowed its captures loses
    // its dropper first, as that release takes it, so only its own cells are freed at the return.
    private void KeepIntermediateStages(Expr rootExpression, List<int> stageTemps, int resultTemp, bool dictionaryEntry = true)
    {
        List<string>? stageLabels = StageClosureLabels(rootExpression, stageTemps.Count, dictionaryEntry);
        for (int index = 0; index < stageTemps.Count; index++)
        {
            if (StageHeldByOwnedSlot(stageTemps[index]))
            {
                continue;
            }

            if ((index > 0 || !dictionaryEntry) && !(stageLabels is not null && StageOwnsRetainedOuterCaptures(stageLabels[index])))
            {
                string arenaLabel = NewLabel("kept_stage_in_arena");
                EmitSkipUnlessReferenceCounted(stageTemps[index], arenaLabel);
                int noDropperTemp = NewTemp();
                Emit(new IrInst.LoadConstInt(noDropperTemp, 0));
                Emit(new IrInst.StoreMemOffset(stageTemps[index], 24, noDropperTemp));
                Emit(new IrInst.Label(arenaLabel));
            }

            KeepStageOwner(stageTemps[index], resultTemp);
        }
    }

    // A curried call returning a closure (`let f = adder(i)(1) in f(2) + f(3)`, `adder` reading an
    // owned string of its scope) released none of its stages, since the closure may read them, and
    // nothing owned them. They are this function's as well, until it returns or its round of the
    // loop ends, when no other rule released them behind this call (GRC_NO_STAGESBEHINDCLOSURERESULT).
    private void KeepStagesBehindClosureResult(Expr rootExpression, List<int> stageTemps, (int Temp, TypeRef Type) result, int emittedBefore)
    {
        if (stageTemps.Count == 0
            || _inst.Count != emittedBefore
            || !GeneralRcEnabled
            || _inCoroutineBody
            || Prune(result.Type) is not TypeRef.TFun
            || Environment.GetEnvironmentVariable("GRC_NO_STAGESBEHINDCLOSURERESULT") is not null
            || !CalleeBuildsRuntimeManagedStages(rootExpression, stageTemps.Count)
            || !LocalStageReleaseIsSound(rootExpression, stageTemps.Count, dictionaryEntry: false))
        {
            return;
        }

        KeepIntermediateStages(rootExpression, stageTemps, result.Temp, dictionaryEntry: false);
    }

    // In a loop that hands on only values owning themselves (Lowering.RoundKeptOwners.cs) no
    // successor borrows from the result, so the stage belongs to the round and is released at its
    // back edge; in any other loop it stays on the list until the return.
    private void KeepStageOwner(int stageTemp, int resultTemp)
    {
        KeepOwnerOfRound(stageTemp, StageOwnerType(), resultTemp);
        _ = _keptStageSlots.Add((_inst, _generalRcOwnedSlots[^1].Slot));
    }

    // The slots keeping stages, by the body they belong to. A stage is no part of any result: a
    // function handing over the owners of a constructor with a closure beside a string
    // (`Held(f)(u)`), which leaves out the slots that may hold the constructor or a part of it, hands
    // these over all the same.
    private readonly HashSet<(List<IrInst> Body, int Slot)> _keptStageSlots = [];

    private bool IsKeptStageList(GeneralRcOwnedSlot owned)
        => _keptStageSlots.Contains((_inst, owned.Slot));

    private void KeepOwnerOfRound(int ownerTemp, TypeRef ownerType, int resultTemp)
    {
        KeepOwnerBehindArenaValue(ownerTemp, ownerType, resultTemp);
        if (!LoopHandsOnOnlySelfOwningValues())
        {
            return;
        }

        GeneralRcOwnedSlot kept = _generalRcOwnedSlots[^1];
        _generalRcOwnedSlots.RemoveAt(_generalRcOwnedSlots.Count - 1);
        _ = RegisterGeneralRcOwnedSlot(kept.Slot, kept.Type);
        _generalRcOwnedSlots[^1] = _generalRcOwnedSlots[^1] with { HandedOwnersOf = resultTemp };
    }

    // A let of a constrained value (`let p = levels(n)`, a pair with a closure of an open type) is
    // made by each read of it, and the stages kept behind it are the reader's to ask for, as the
    // owners behind a call's result are.
    private bool AsksOwnersBehindReadValue(List<int> dictionaries, TypeRef resultType)
        => dictionaries.Count > 0
            && Environment.GetEnvironmentVariable("GRC_NO_STAGESKEPTBEHINDRESULT") is null
            && KeptOwnerHandOverEnabled
            && ErasedKeptOwnerEnabled
            && GeneralRcEnabled
            && !_inCoroutineBody
            && !IsGeneralRcValueType(resultType)
            && HoldsClosuresInSight(resultType);

    private int ReadValueWithKeptOwners(int functionTemp, List<int> dictionaries, TypeRef resultType)
    {
        int applied = dictionaries.Count == 1 ? functionTemp : ApplyStaticEvidenceArguments(functionTemp, dictionaries.Take(dictionaries.Count - 1));
        int wordTemp = EmitKeptOwnerRequestWord(-1, ErasedKeptOwnerContract, out int cellTemp);
        int resultTemp = NewTemp();
        Emit(new IrInst.CallClosure(resultTemp, applied, dictionaries[^1], wordTemp));
        EmitKeptOwnerReceipt(new KeptOwnerRequest(cellTemp, resultTemp, ErasedKeptOwnerContract, resultType, []));
        return FinishDictionaryCallResult(new DictionaryCallWindow(-1, -1), resultTemp, resultType);
    }

    // A closure is released by its header, whatever its type.
    private static TypeRef.TFun StageOwnerType()
        => new(new TypeRef.TNever(), new TypeRef.TNever());
}
