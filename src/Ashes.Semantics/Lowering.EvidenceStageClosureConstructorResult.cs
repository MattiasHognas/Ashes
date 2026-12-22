using Ashes.Frontend;

namespace Ashes.Semantics;

// A dictionary call chain whose result is a constructor holding a closure (`Some(f)`) gets an arena
// value whose closure the last stage built over that stage's own captures, borrowed. The caller
// rebuilds the constructor cell in the arena, each string field copied and each closure field copied
// through its label's twin, so the result holds nothing of the stages and they are released behind
// it; a closure with no arena copy keeps them (GRC_NO_EVIDENCESTAGECLOSURECONSTRUCTORRESULT). Kept
// instead, as every such result was, the stages and their environments were never released.
public sealed partial class Lowering
{
    private static bool EvidenceStageClosureConstructorResultEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_EVIDENCESTAGECLOSURECONSTRUCTORRESULT") is null;

    // A chain whose intermediate-stage release answers for its stages kept them behind a result
    // holding a closure; with the result copied first, that release runs
    // (GRC_NO_INTERMEDIATESTAGERELEASEBEHINDRESULTCOPY).
    private static bool IntermediateStageReleaseBehindResultCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_INTERMEDIATESTAGERELEASEBEHINDRESULTCOPY") is null;

    // A type whose constructors hold scalars, strings and closures only, one of them a closure.
    private bool RequestsClosureConstructorStageHandOver(TypeRef resultType)
        => GeneralRcEnabled
            && StaticEvidenceClosureSlotEnabled
            && StaticEvidenceResultHandOverEnabled
            && WholeResultHandOverEnabled
            && TupleResultPartsEnabled
            && EvidenceStageStringTupleResultEnabled
            && EvidenceStageClosureConstructorResultEnabled
            && ArenaClosurePartCopyEnabled
            && Prune(resultType) is TypeRef.TNamedType named
            && !named.Symbol.IsZeroCost
            && !BuiltinRegistry.IsResourceTypeName(named.Symbol.Name)
            && !ContainsUnresolvedLayoutType(named, [])
            && ConstructorFieldTypes(named).All(field => IsArenaCopiedClosurePart(field) || Prune(field)
                is TypeRef.TStr or TypeRef.TInt or TypeRef.TUInt or TypeRef.TFloat or TypeRef.TBool or TypeRef.TRune)
            && ConstructorFieldTypes(named).Any(IsArenaCopiedClosurePart);

    private IEnumerable<TypeRef> ConstructorFieldTypes(TypeRef.TNamedType named)
        => named.Symbol.Constructors.SelectMany(constructor =>
            Enumerable.Range(0, constructor.Arity).Select(field => InstantiateConstructorParameterType(constructor, field, named)));

    // The requested stages' releases behind a constructor result copied into the arena first.
    private int ReleaseRequestedStagesBehindConstructor(List<(int Stage, int MaskCell)> requestedStages, int resultTemp, TypeRef resultType)
    {
        (int resultSlot, int releaseSlot) = CopyClosureConstructorResultIntoArena(resultTemp, (TypeRef.TNamedType)Prune(resultType));
        string keptLabel = NewLabel("evidence_constructor_result_stages_kept");
        int releaseTemp = NewTemp();
        Emit(new IrInst.LoadLocal(releaseTemp, releaseSlot));
        Emit(new IrInst.JumpIfFalse(releaseTemp, keptLabel));
        foreach ((int stage, int maskCell) in requestedStages)
        {
            ReleaseHandedOverEvidenceStage(stage, maskCell);
        }

        Emit(new IrInst.Label(keptLabel));
        int copiedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(copiedTemp, resultSlot));
        return copiedTemp;
    }

    // The slot holding the result, rebuilt in the arena when it is an arena cell, and the slot
    // saying whether the stages may be released behind it: not behind a cell on the counted heap,
    // whose closure nothing copied, nor behind a closure field its dispatcher had no copy for.
    private (int ResultSlot, int ReleaseSlot) CopyClosureConstructorResultIntoArena(int resultTemp, TypeRef.TNamedType named)
    {
        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, resultTemp));
        int releaseSlot = NewLocal();
        int oneTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(oneTemp, 1));
        Emit(new IrInst.StoreLocal(releaseSlot, oneTemp));
        string doneLabel = NewLabel("evidence_constructor_result_copied");
        string arenaLabel = NewLabel("evidence_constructor_result_in_arena");
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int presentTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(presentTemp, resultTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, doneLabel));
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, resultTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, arenaLabel));
        Emit(new IrInst.StoreLocal(releaseSlot, zeroTemp));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(arenaLabel));
        bool tagless = IsTaglessAdt(named);
        int tagTemp = -1;
        if (!tagless)
        {
            tagTemp = NewTemp();
            Emit(new IrInst.GetAdtTag(tagTemp, resultTemp));
        }

        foreach (ConstructorSymbol constructor in named.Symbol.Constructors)
        {
            EmitClosureConstructorCopyCase(constructor, named, resultTemp, tagTemp, resultSlot, releaseSlot, doneLabel);
        }

        Emit(new IrInst.Label(doneLabel));
        return (resultSlot, releaseSlot);
    }

    // One constructor's copy; a constructor of scalars alone holds nothing and stays as it is.
    private void EmitClosureConstructorCopyCase(
        ConstructorSymbol constructor,
        TypeRef.TNamedType named,
        int resultTemp,
        int tagTemp,
        int resultSlot,
        int releaseSlot,
        string doneLabel)
    {
        List<TypeRef> fields = [.. Enumerable.Range(0, constructor.Arity)
            .Select(field => Prune(InstantiateConstructorParameterType(constructor, field, named)))];
        if (!fields.Exists(field => field is TypeRef.TStr or TypeRef.TFun))
        {
            return;
        }

        bool tagless = tagTemp < 0;
        string nextLabel = NewLabel("evidence_constructor_result_next");
        if (!tagless)
        {
            int knownTagTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(knownTagTemp, GetConstructorTag(constructor)));
            int matchesTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(matchesTemp, tagTemp, knownTagTemp));
            Emit(new IrInst.JumpIfFalse(matchesTemp, nextLabel));
        }

        int dest = NewTemp();
        Emit(new IrInst.AllocAdt(dest, GetConstructorTag(constructor), constructor.Arity, Tagless: tagless));
        for (int i = 0; i < fields.Count; i++)
        {
            int field = NewTemp();
            Emit(new IrInst.GetAdtField(field, resultTemp, i, tagless));
            int stored = fields[i] switch
            {
                TypeRef.TStr => EmitDeepCopy(field, fields[i], IrInst.CopyOutPurpose.ArenaResultBoundary),
                TypeRef.TFun => CopyClosurePartOrKeepStages(field, fields[i], releaseSlot),
                _ => field,
            };
            Emit(new IrInst.SetAdtField(dest, i, stored, tagless));
        }

        Emit(new IrInst.StoreLocal(resultSlot, dest));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(nextLabel));
    }

    // A tuple or constructor result holding a closure, behind whose arena copy a chain's stages
    // can be released.
    private bool IsStageBorrowingResultWithArenaCopy(TypeRef resultType)
        => Prune(resultType) is TypeRef.TTuple tuple
            ? RequestsStringTupleStageHandOver(tuple) && tuple.Elements.Any(IsArenaCopiedClosurePart)
            : RequestsClosureConstructorStageHandOver(resultType);

    // The intermediate-stage release of a dictionary entry's chain. Behind a result holding a
    // closure it runs once the result is copied into the arena, and only when the copy is complete.
    private int ReleaseIntermediateStagesOfDictionaryChain(Expr rootExpression, List<int> stageTemps, int resultTemp, TypeRef resultType, bool stagesAskedFor)
    {
        if (stagesAskedFor
            || !IntermediateStageReleaseBehindResultCopyEnabled
            || !EvidenceStageClosureConstructorResultEnabled
            || !StageReleaseKeptForClosureResult(resultType)
            || !IsStageBorrowingResultWithArenaCopy(resultType)
            || !IntermediateStageReleaseApplies(rootExpression, stageTemps, resultType, dictionaryEntry: true, resultCopied: true))
        {
            ReleaseIntermediateStageClosures(rootExpression, stageTemps, resultType, dictionaryEntry: true);
            return resultTemp;
        }

        (int resultSlot, int releaseSlot) = Prune(resultType) is TypeRef.TTuple tuple
            ? CopyClosureTupleResultIntoArena(resultTemp, tuple)
            : CopyClosureConstructorResultIntoArena(resultTemp, (TypeRef.TNamedType)Prune(resultType));
        string keptLabel = NewLabel("intermediate_stages_kept_behind_result");
        int releaseTemp = NewTemp();
        Emit(new IrInst.LoadLocal(releaseTemp, releaseSlot));
        Emit(new IrInst.JumpIfFalse(releaseTemp, keptLabel));
        ReleaseIntermediateStageClosures(rootExpression, stageTemps, resultType, dictionaryEntry: true, resultCopied: true);
        Emit(new IrInst.Label(keptLabel));
        int copiedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(copiedTemp, resultSlot));
        return copiedTemp;
    }

    // As the constructor's copy: an arena tuple rebuilt, a counted one keeping the stages.
    private (int ResultSlot, int ReleaseSlot) CopyClosureTupleResultIntoArena(int resultTemp, TypeRef.TTuple tuple)
    {
        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, resultTemp));
        int releaseSlot = NewLocal();
        int oneTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(oneTemp, 1));
        Emit(new IrInst.StoreLocal(releaseSlot, oneTemp));
        string doneLabel = NewLabel("intermediate_tuple_result_copied");
        string arenaLabel = NewLabel("intermediate_tuple_result_in_arena");
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, resultTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, arenaLabel));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreLocal(releaseSlot, zeroTemp));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(arenaLabel));
        Emit(new IrInst.StoreLocal(resultSlot, CopyArenaTupleWithClosureParts(resultTemp, tuple, releaseSlot)));
        Emit(new IrInst.Label(doneLabel));
        return (resultSlot, releaseSlot);
    }
}
