using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static string StaticEvidenceParameterName(string kind, int ordinal) =>
        $"__{kind}_evidence_{ordinal}";

    private int ApplyStaticEvidenceArguments(int functionTemp, IEnumerable<int> evidenceTemps)
        => ApplyStaticEvidenceArguments(functionTemp, [.. evidenceTemps], requestLastHandOver: false, out _);

    // With requestLastHandOver, the last application asks its callee for the whole result, and
    // handOverMaskCellTemp is the cell its mask is written into (-1 when nothing was asked).
    private int ApplyStaticEvidenceArguments(int functionTemp, List<int> evidenceTemps, bool requestLastHandOver, out int handOverMaskCellTemp)
    {
        int applied = functionTemp;
        handOverMaskCellTemp = -1;
        bool releasesStages = ReleasesEvidenceApplicationStages(evidenceTemps.Count, requestLastHandOver);
        List<(int StageTemp, int MaskCellTemp)> stages = [];
        for (int i = 0; i < evidenceTemps.Count; i++)
        {
            int next = NewTemp();
            if (requestLastHandOver && i == evidenceTemps.Count - 1)
            {
                handOverMaskCellTemp = EmitWholeResultRequestingClosureCall(next, applied, evidenceTemps[i]);
                ReleaseHandedOverEvidenceThunkStages(stages, handOverMaskCellTemp);
            }
            else if (releasesStages)
            {
                stages.Add((next, EmitWholeResultRequestingClosureCall(next, applied, evidenceTemps[i])));
            }
            else
            {
                Emit(new IrInst.CallClosure(next, applied, evidenceTemps[i]));
            }

            applied = next;
        }
        return applied;
    }

    // A function value applied to its static evidence: the last application asks for the closure
    // whole, which is then taken as it is when its callee hands it over.
    private int ApplyStaticEvidenceValue(int functionTemp, List<int> evidenceTemps, TypeRef resultType, Expr? source = null, TraitDictionaryFunctionInfo? info = null)
    {
        if (source is not null && IsElementEvidenceRead(source) && !LoopLetKeepsCountedClosure(source, resultType))
        {
            if (_elementEvidenceThunkElement.Literal is { } literal && evidenceTemps.Count > 0 && RequestsStaticEvidenceResultHandOver(resultType))
            {
                int thunkElement = ApplyHandingOverEvidenceThunkElement(functionTemp, evidenceTemps, literal, _elementEvidenceThunkElement.Index);
                NoteEvidenceThunkElement(thunkElement, resultType);
                return thunkElement;
            }

            int appliedElement = ApplyStaticEvidenceArguments(functionTemp, evidenceTemps, RequestsElementEvidenceHandOver(evidenceTemps.Count, resultType), out _);
            if (evidenceTemps.Count > 0)
            {
                NoteElementEvidenceClosureResult(appliedElement, resultType);
            }

            return appliedElement;
        }

        if (evidenceTemps.Count > 0 && EvidenceThunkLiteralParts(info, resultType) is { } thunk)
        {
            return ApplyEvidenceAggregateThunk(functionTemp, evidenceTemps, resultType, thunk);
        }

        bool requests = evidenceTemps.Count > 0 && ThreadedEvidenceHandOverEnabled && RequestsStaticEvidenceResultHandOver(resultType);
        int applied = ApplyStaticEvidenceArguments(functionTemp, evidenceTemps, requests, out int handOverMaskCellTemp);
        return NormalizeStaticEvidenceResult(applied, resultType, handOverMaskCellTemp);
    }

    // A function generalized over a trait, read at its evidence as an element of an aggregate (a
    // tuple's `(double, 1)`, a list literal's `[double]`, an arena constructor's field), is the
    // closure its evidence application built, as any closure such an aggregate stores is. Copied
    // onto the reference-counted heap into an owned slot, it was held by an aggregate of no
    // contract type, which stays in the arena: the slot was never released, as the result reached
    // it, and the aggregate released nothing (GRC_NO_ARENAELEMENTEVIDENCEVALUE).
    private Expr? _elementEvidenceRead;

    private bool IsElementEvidenceRead(Expr root)
        => ReferenceEquals(root, _elementEvidenceRead)
            && Environment.GetEnvironmentVariable("GRC_NO_ARENAELEMENTEVIDENCEVALUE") is null;

    // The function an element reads: itself, or the root of its explicit evidence application
    // (`double(__trait_evidence_0)` in a body threading its dictionary).
    private static Expr? EvidenceValueReadRoot(Expr element)
    {
        Expr current = element;
        while (current is Expr.Call { Arg: Expr.Var evidence } call
            && evidence.Name.StartsWith("__trait_evidence_", StringComparison.Ordinal))
        {
            current = call.Func;
        }

        return current is Expr.Var or Expr.QualifiedVar ? current : null;
    }

    // A tuple element reading a constrained function meets its part of the tuple's expected type
    // before its evidence is chosen, as a list literal's element does: inside a body with several
    // dictionaries of one trait (a constrained value's thunk nested in a constrained function), the
    // reference's fresh type variable otherwise matched none of them, and the function went into
    // the tuple unapplied, its dictionary stage later called with the first real argument
    // (GRC_NO_TUPLEELEMENTEVIDENCETYPE).
    private LoweredValueRequest EvidenceReadTupleElementRequest(Expr element, LoweredValueRequest elementRequest, LoweredValueRequest tupleRequest, int elementCount, int index)
        => Environment.GetEnvironmentVariable("GRC_NO_TUPLEELEMENTEVIDENCETYPE") is null
            && (EvidenceValueReadRoot(element) is not null || IsLambdaElementUnderEvidence(element))
            && tupleRequest.ExpectedType is { } expected
            && Prune(expected) is TypeRef.TTuple expectedTuple
            && expectedTuple.Elements.Count == elementCount
                ? elementRequest.WithCallerReportedExpectedType(expectedTuple.Elements[index])
                : elementRequest;

    // A function literal in the tuple (`(given (y) -> y + y, x + x)`) meets its part first too: its
    // operators choose their dictionary while its body is lowered, and with a fresh parameter type
    // they matched none of several of one trait, so the program was rejected as ambiguous
    // (GRC_NO_TUPLELAMBDAEVIDENCETYPE).
    private bool IsLambdaElementUnderEvidence(Expr element)
        => element is Expr.Lambda
            && _activeTraitDictionaryParameters.Count > 0
            && Environment.GetEnvironmentVariable("GRC_NO_TUPLELAMBDAEVIDENCETYPE") is null;

    // Lowers an aggregate's element (a tuple's, a list literal's, a constructor's field); the
    // aggregate and the element's index name it when the aggregate is a constrained value's literal.
    // With arenaCell, the element goes into an arena constructor or a list literal's cell, which
    // takes the closure an evidence read applies (Lowering.ArenaElementEvidenceClosure.cs).
    private T LowerElementReadingEvidence<T>(Expr element, Func<T> lower, Expr? aggregate = null, int index = -1, bool arenaCell = false)
    {
        if (EvidenceValueReadRoot(element) is not { } root)
        {
            return AsAggregateElement(element, lower);
        }

        Expr? saved = _elementEvidenceRead;
        (Expr? Literal, int Index) savedThunkElement = _elementEvidenceThunkElement;
        bool savedArenaCell = _elementEvidenceArenaCell;
        _elementEvidenceRead = root;
        _elementEvidenceThunkElement = EvidenceThunkElement(aggregate, index);
        _elementEvidenceArenaCell = arenaCell;
        try
        {
            return lower();
        }
        finally
        {
            _elementEvidenceRead = saved;
            _elementEvidenceThunkElement = savedThunkElement;
            _elementEvidenceArenaCell = savedArenaCell;
        }
    }

    // The closure the last evidence application returned, released once the call's function result
    // is normalized when its callee handed it over whole: the stage is then the caller's alone, and
    // the normalized result holds its own references to whatever the stage captured.
    // With arenaResultTemp, a result still on the reference-counted heap after its arena request
    // may be a string the stage captured, so the stage is then kept.
    private void ReleaseHandedOverEvidenceStage(int stageTemp, int handOverMaskCellTemp, int arenaResultTemp = -1)
    {
        if (handOverMaskCellTemp < 0)
        {
            return;
        }

        string keptLabel = NewLabel("evidence_stage_not_handed_over");
        if (arenaResultTemp >= 0)
        {
            int countedTemp = NewTemp();
            Emit(new IrInst.IsReferenceCounted(countedTemp, arenaResultTemp));
            string arenaLabel = NewLabel("evidence_result_in_arena");
            Emit(new IrInst.JumpIfFalse(countedTemp, arenaLabel));
            Emit(new IrInst.Jump(keptLabel));
            Emit(new IrInst.Label(arenaLabel));
        }

        int maskTemp = EmitHandOverMaskLoad(handOverMaskCellTemp);
        int bitTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(bitTemp, WholeResultHandedOverBit));
        int wholeTemp = NewTemp();
        Emit(new IrInst.AndInt(wholeTemp, maskTemp, bitTemp));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int handedTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(handedTemp, wholeTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(handedTemp, keptLabel));
        Emit(new IrInst.RcDrop(stageTemp, "Function", RuntimeManaged: true));
        Emit(new IrInst.Label(keptLabel));
    }

    private static bool CountedArenaStringResultCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_COUNTEDARENASTRINGRESULTCOPY") is null;

    // The requested stages' releases behind a chain's result; returns the result, copied into the
    // arena first when it is a string a stage may hold.
    private int ReleaseRequestedEvidenceStages(List<(int Stage, int MaskCell)> requestedStages, bool stringResult, int resultTemp)
    {
        bool copiesCountedString = stringResult && requestedStages.Count > 0 && CountedArenaStringResultCopyEnabled;
        if (copiesCountedString)
        {
            resultTemp = CopyCountedArenaRequestedString(resultTemp);
        }
        foreach ((int stage, int maskCell) in requestedStages)
        {
            ReleaseHandedOverEvidenceStage(stage, maskCell, stringResult && !copiesCountedString ? resultTemp : -1);
        }
        return resultTemp;
    }

    // A chain's string result asked for as an arena copy but still on the reference-counted heap
    // is a string a handed-over stage captured, returned without a reference of its own: it is
    // copied into the arena, where the caller takes it, so the stages are released behind it.
    // Kept instead, the stages and their environments were never released.
    private int CopyCountedArenaRequestedString(int resultTemp)
    {
        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, resultTemp));
        string doneLabel = NewLabel("evidence_string_result_in_arena");
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, resultTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, doneLabel));
        int copyTemp = EmitDeepCopy(resultTemp, new TypeRef.TStr(), IrInst.CopyOutPurpose.ArenaResultBoundary);
        Emit(new IrInst.StoreLocal(resultSlot, copyTemp));
        Emit(new IrInst.Label(doneLabel));
        int copiedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(copiedTemp, resultSlot));
        return copiedTemp;
    }

    // Whether the closure call whose result NormalizeStaticEvidenceResult takes asks its callee to
    // hand that result over whole.
    private bool RequestsStaticEvidenceResultHandOver(TypeRef resultType)
        => GeneralRcEnabled
            && StaticEvidenceClosureSlotEnabled
            && StaticEvidenceResultHandOverEnabled
            && WholeResultHandOverEnabled
            && TupleResultPartsEnabled
            && Prune(resultType) is TypeRef.TFun;

    // A scalar result holds nothing of the stage it was computed by, so the stage can be asked for
    // and released behind it. With one dictionary the intermediate-stage release already answers
    // for the stage, so this is asked only of chains applying several.
    private bool RequestsStaticEvidenceStageHandOverForScalar(TypeRef resultType)
        => GeneralRcEnabled
            && StaticEvidenceClosureSlotEnabled
            && StaticEvidenceResultHandOverEnabled
            && WholeResultHandOverEnabled
            && TupleResultPartsEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_EVIDENCESTAGESCALARRESULT") is null
            && (Prune(resultType) is TypeRef.TInt or TypeRef.TUInt or TypeRef.TFloat or TypeRef.TBool or TypeRef.TRune
                || (NullaryResultStageEnabled
                    && Prune(resultType) is TypeRef.TNamedType named
                    && named.Symbol.Constructors.Count > 0
                    && named.Symbol.Constructors.All(constructor => constructor.Arity == 0))
                || (FlatResultStageEnabled && IsFlatScalarNamedType(Prune(resultType))));

    private static bool FlatResultStageEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_EVIDENCESTAGEFLATRESULT") is null;

    // A named type whose every constructor field is a scalar (`Maybe(Int)`).
    private bool IsFlatScalarNamedType(TypeRef type)
        => type is TypeRef.TNamedType named
            && named.Symbol.Constructors.Count > 0
            && named.Symbol.Constructors.All(constructor =>
                Enumerable.Range(0, constructor.Arity).All(field =>
                    Prune(InstantiateConstructorParameterType(constructor, field, named))
                        is TypeRef.TInt or TypeRef.TUInt or TypeRef.TFloat or TypeRef.TBool or TypeRef.TRune));

    // A result of a type whose constructors are all nullary (Unit) is a tag alone, holding nothing.
    private static bool NullaryResultStageEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_EVIDENCESTAGENULLARYRESULT") is null;

    // A call threading its enclosing function's evidence has no intermediate-stage release of its
    // own, so its one dictionary's stage is asked for as well.
    private static bool ThreadedSingleDictionaryStageEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_THREADEDSINGLEDICTIONARYSTAGE") is null;

    // A string result asked for as an arena copy holds nothing of the stages either.
    private bool RequestsStaticEvidenceStageHandOverForString(TypeRef resultType)
        => GeneralRcEnabled
            && StaticEvidenceClosureSlotEnabled
            && StaticEvidenceResultHandOverEnabled
            && WholeResultHandOverEnabled
            && TupleResultPartsEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_EVIDENCESTAGESTRINGRESULT") is null
            && Prune(resultType) is TypeRef.TStr;

    // The arena request on a chain's string result whatever releases its stages: returned on the
    // reference-counted heap, the string is owned by a caller that takes it as an arena value.
    private static bool ArenaStringResultEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_EVIDENCEARENASTRINGRESULT") is null;

    // Whether the intermediate-stage release answers for a one-dictionary chain's stages: the
    // dictionary-applied stage and every real-argument stage before the last. When it does not,
    // the stages may be asked for instead, so the two never release one stage.
    private bool IntermediateStageReleaseAnswers(Expr rootExpression, int realArgumentCount)
        => GeneralRcEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_STAGECLOSURERELEASE") is null
            && CalleeBuildsRuntimeManagedStages(rootExpression, realArgumentCount, dictionaryEntry: true);

    // Whether a chain with a scalar result asks for its stages: one applying several dictionaries,
    // one threading its enclosing function's evidence, and one whose stages nothing else releases.
    private bool RequestsScalarChainStageHandOver(Expr rootExpression, int dictionaryCount, int realArgumentCount, bool releasesIntermediateStages, TypeRef resultType)
        => (dictionaryCount > 1
                || (!releasesIntermediateStages && ThreadedSingleDictionaryStageEnabled)
                || UnreleasedSingleDictionaryStages(rootExpression, dictionaryCount, realArgumentCount, releasesIntermediateStages))
            && RequestsStaticEvidenceStageHandOverForScalar(resultType);

    // A one-dictionary chain whose intermediate-stage release does not answer for its stages (the
    // callee keeps them in owned slots it hands over when asked, rather than building them on the
    // reference-counted heap), so the stages are asked for instead.
    private bool UnreleasedSingleDictionaryStages(Expr rootExpression, int dictionaryCount, int realArgumentCount, bool releasesIntermediateStages)
        => Environment.GetEnvironmentVariable("GRC_NO_SINGLEDICTIONARYSCALARSTAGE") is null
            && dictionaryCount == 1
            && releasesIntermediateStages
            && !IntermediateStageReleaseAnswers(rootExpression, realArgumentCount);

    private static bool IntermediateEvidenceStageRequestEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_EVIDENCEINTERMEDIATESTAGE") is null;

    private static bool StaticEvidenceResultHandOverEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_EVIDENCERESULTHANDOVER") is null;

    // A closure call asking its callee for the whole result: the request word addresses a cleared
    // arena cell the callee writes its hand-over mask into. Returns the cell's temp.
    private int EmitWholeResultRequestingClosureCall(int target, int closureTemp, int argumentTemp)
    {
        int requestWordTemp = EmitTupleResultPartsRequestWord(-1, [], out TupleResultPartsRequest request);
        Emit(new IrInst.CallClosure(target, closureTemp, argumentTemp, requestWordTemp));
        return request.MaskCellTemp;
    }

    // A dictionary call taking a result of the contract's types over asks its callee whether the
    // result holds references of its own. A constrained body shared by every instance forwards the
    // question with its own arena request to a method call whose result it returns as it is; an
    // instance that cannot make the arena copy returns its owned counted result and answers yes, so
    // the call keeps that value instead of copying it and leaving the original to leak
    // (GRC_NO_DICTIONARYCALLINDEPENDENTRESULT).
    private bool AsksDictionaryCallResultIndependence(TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_DICTIONARYCALLINDEPENDENTRESULT") is null
            && IndependentResultSignalEnabled
            && IndependentCountedResultEnabled
            && TupleResultPartsEnabled
            && !_inCoroutineBody
            && Prune(resultType) is TypeRef.TList or TypeRef.TNamedType
            && IsGeneralRcValueType(resultType);

    // A closure call producing a static-evidence chain's result: one asking for the whole result
    // when the result is a function. Returns the mask cell's temp, -1 when nothing was asked.
    private static bool DictionaryChainArenaResultEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_DICTIONARYCHAINARENARESULT") is null;

    // A dictionary chain keeps a result outside the contract's types as an arena value: it reads no
    // returns bit and never releases it. A callee that built it on the reference-counted heap (a
    // tuple of a string list and a count) would hand over a reference nothing releases, so the
    // final application asks for an arena result, which such a callee deep-copies into the arena
    // before releasing its own. A string's request and a function's hand-over are asked for apart.
    // A result still abstract (`dbl(y)` inside a function generic over y's type) is kept as an arena
    // value whatever it turns out to be, so it is asked for too, as an ordinary call's is: `dbl` at
    // Str returned a counted string nothing released (GRC_NO_DICTIONARYCHAINABSTRACTRESULT).
    private bool DictionaryChainRequestsAbstractArenaResult(TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_DICTIONARYCHAINABSTRACTRESULT") is null
            && DictionaryChainArenaResultEnabled
            && GeneralRcEnabled
            && !_inCoroutineBody
            && RequestsArenaResult(resultType);

    private bool DictionaryChainRequestsArenaResult(TypeRef resultType)
    {
        TypeRef pruned = Prune(resultType);
        return DictionaryChainRequestsAbstractArenaResult(pruned)
            || DictionaryChainArenaResultEnabled
            && GeneralRcEnabled
            && !_inCoroutineBody
            && pruned is not (TypeRef.TFun or TypeRef.TStr)
            && !CanArenaReset(pruned)
            && !ContainsUnresolvedLayoutType(pruned, [])
            && !IsGeneralRcValueType(pruned)
            && CanNormalizeRuntimeManagedResultIntoArena(pruned);
    }

    private int EmitStaticEvidenceResultCall(int target, int closureTemp, int argumentTemp, TypeRef resultType, bool takesOwnedResult = false)
    {
        if (takesOwnedResult && AsksDictionaryCallResultIndependence(resultType))
        {
            EmitClosureCall(target, closureTemp, argumentTemp, borrowsArgument: false, tupleResultParts: []);
            if (_inst[^1] is IrInst.CallClosure call && _tupleResultPartsRequests.TryGetValue(call, out TupleResultPartsRequest? request))
            {
                _tupleResultPartsRequests[call] = request with { AsksIndependence = true };
            }

            return -1;
        }

        if (!RequestsStaticEvidenceResultHandOver(resultType))
        {
            EmitClosureCall(target, closureTemp, argumentTemp, borrowsArgument: false, requestsArenaResult: DictionaryChainRequestsArenaResult(resultType));
            return -1;
        }

        return EmitWholeResultRequestingClosureCall(target, closureTemp, argumentTemp);
    }

    private int NormalizeStaticEvidenceResult(int resultTemp, TypeRef resultType, int handOverMaskCellTemp = -1)
    {
        if (Prune(resultType) is not TypeRef.TFun)
        {
            return resultTemp;
        }

        int copiedFlagSlot = OwningEvidenceCopyHandOverEnabled && GeneralRcEnabled && StaticEvidenceClosureSlotEnabled ? NewLocal() : -1;
        int normalizedTemp = EmitStaticEvidenceResultCopy(resultTemp, handOverMaskCellTemp, copiedFlagSlot);
        if (!GeneralRcEnabled || !StaticEvidenceClosureSlotEnabled)
        {
            MarkRuntimeManagedTemp(normalizedTemp, type: Prune(resultType));
            return normalizedTemp;
        }

        // The copy is the function's own: kept in an owned slot released at its exit (a loop
        // releases the slot's earlier value at its back edge), as a call result of the contract's
        // types is (LowerGeneralRcCallResult). Handed on as a fresh value, a copy passed to a curried
        // call (`setWith(cmp)(key)(value)(m)` with `cmp` applied to its dictionary) had no owner and
        // was left behind on every call.
        int ownedSlot = NewLocal();
        int predecessorSlot = SaveGeneralRcOwnedPredecessor(ownedSlot);
        Emit(new IrInst.StoreLocal(ownedSlot, normalizedTemp));
        GeneralRcOwnedSlot owned = RegisterGeneralRcOwnedSlot(ownedSlot, Prune(resultType));
        _evidenceResultClosureSlots.Add(ownedSlot);
        NoteEvidenceResultCopySlot(owned, copiedFlagSlot);
        _evidenceResultSourceTemps[owned] = resultTemp;
        RegisterGeneralRcOwnedPredecessor(predecessorSlot, Prune(resultType), owned.Binders, ownedSlot);
        int keptTemp = NewTemp();
        Emit(new IrInst.LoadLocal(keptTemp, ownedSlot));
        NoteOwnedEvidenceClosureResult(keptTemp);
        return keptTemp;
    }

    private static bool EvidenceClosureCaptureNormalizerEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_EVIDENCECLOSURECAPTURENORMALIZER") is null;

    // The counted copy an owned slot keeps is the function's own reference, as a closure a callee
    // handed over whole is: a let bound to it and captured by a closure that leaves the function
    // gives that closure's copy a normalizer taking its own reference, so the slot is released
    // behind the copy (GRC_NO_EVIDENCECLOSURECAPTURENORMALIZER). Without it the copy shared the
    // capture, declined, and the slot was never released.
    private void NoteOwnedEvidenceClosureResult(int keptTemp)
    {
        if (EvidenceClosureCaptureNormalizerEnabled)
        {
            HandedOverClosureResults().Temps.Add(keptTemp);
        }
    }

    // The reference-counted copy of a static-evidence chain's closure result. A callee that handed
    // its result over whole returned its own reference-counted copy, which no one else holds, so
    // the result is taken as it is: copied, it was left behind.
    private int EmitStaticEvidenceResultCopy(int resultTemp, int handOverMaskCellTemp, int copiedFlagSlot)
    {
        int normalizedTemp = NewTemp();
        if (handOverMaskCellTemp < 0)
        {
            Emit(new IrInst.CopyOutClosure(normalizedTemp, resultTemp, RuntimeManaged: true, IrInst.CopyOutPurpose.RcNormalization));
            StoreEvidenceCopiedFlag(copiedFlagSlot, copied: true);
            return normalizedTemp;
        }

        int resultSlot = NewLocal();
        string copyLabel = NewLabel("evidence_result_not_handed_over");
        string doneLabel = NewLabel("evidence_result_taken");
        int maskTemp = EmitHandOverMaskLoad(handOverMaskCellTemp);
        int bitTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(bitTemp, WholeResultHandedOverBit));
        int wholeTemp = NewTemp();
        Emit(new IrInst.AndInt(wholeTemp, maskTemp, bitTemp));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int handedTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(handedTemp, wholeTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(handedTemp, copyLabel));
        Emit(new IrInst.StoreLocal(resultSlot, resultTemp));
        StoreEvidenceCopiedFlag(copiedFlagSlot, copied: false);
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(copyLabel));
        int copyTemp = NewTemp();
        Emit(new IrInst.CopyOutClosure(copyTemp, resultTemp, RuntimeManaged: true, IrInst.CopyOutPurpose.RcNormalization));
        Emit(new IrInst.StoreLocal(resultSlot, copyTemp));
        StoreEvidenceCopiedFlag(copiedFlagSlot, copied: true);
        Emit(new IrInst.Label(doneLabel));
        Emit(new IrInst.LoadLocal(normalizedTemp, resultSlot));
        return normalizedTemp;
    }

    private static bool StaticEvidenceClosureSlotEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_EVIDENCECLOSURESLOT") is null;

    private static Expr PrependStaticEvidenceParameters(
        Expr body,
        IReadOnlyList<string> parameterNames,
        Func<int, string, Expr, Expr> bindParameter)
    {
        for (int index = parameterNames.Count - 1; index >= 0; index--)
        {
            string parameterName = parameterNames[index];
            body = new Expr.Lambda(parameterName, bindParameter(index, parameterName, body));
        }
        return body;
    }
}
