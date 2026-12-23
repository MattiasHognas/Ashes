using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// The hand-over of a result that is one of the function's owned values returned as it is, or an
/// arena cell built around one, when the result's type is outside the contract's types (a generic
/// <c>Result(e, T)</c> whose <c>Ok</c> arm returns an owned call result, or wraps one in
/// <c>Ok</c>, say). Such a value is reached by the result and was left unreleased, and the caller,
/// which may know the concrete type, did not know it owned it. A caller asks with the tuple-parts
/// request naming no parts. A function that is asked, and whose reference-counted result is at run
/// time the value an owned slot holds, leaves that slot unreleased and writes
/// <see cref="WholeResultHandedOverBit"/> into the caller's mask; one whose arena result is a cell
/// of a constructor with one contract field, holding an owned slot's reference-counted value, and
/// scalar fields otherwise, copies the cell onto the reference-counted heap with the slot's
/// reference moved into it, and hands that copy over the same way. The caller takes the result as
/// its own owned value.
/// </summary>
public sealed partial class Lowering
{
    private const long WholeResultHandedOverBit = 1L << 62;

    private static bool WholeResultHandOverEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_WHOLERESULTHANDOVER") is null;

    private static bool WrappedResultHandOverEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_WRAPPEDRESULTHANDOVER") is null;

    // The functions, by label, that may hand their whole result over when asked.
    private readonly HashSet<string> _wholeResultHandOverLabels = new(StringComparer.Ordinal);

    // A constructor whose cell can be handed over: its tag, arity, layout, and the one field of a
    // contract type, the others scalars.
    private sealed record WrappedResultConstructor(int Tag, int Arity, bool Tagless, int ContractField, int[] StringFields);

    // A string field beside the wrapped value (`Two(Str, List(Str))`): the reference-counted copy of the
    // cell takes a reference of its own to it, a retain of a counted string or a counted copy of an
    // arena one, so the copy owns every field its release reads (GRC_NO_WRAPPEDSTRINGFIELDS).
    private static bool WrappedStringFieldsEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_WRAPPEDSTRINGFIELDS") is null;

    /// <summary>
    /// The return of a result outside the contract's types that may be an owned slot's value or a
    /// cell wrapping one: when the caller asked, the slot's reference is handed over as described
    /// above and the other releasable slots are released; otherwise the releasable slots are. The
    /// temp to return, -1 when no owned slot can be the result or wrapped by it.
    /// </summary>
    private int TryHandOverOwnedResultWhole(string label, int resultTemp, TypeRef resultType, List<GeneralRcOwnedSlot> releasable, bool inLoop)
    {
        List<GeneralRcOwnedSlot> candidates = WholeResultCandidates(releasable, inLoop);
        List<GeneralRcOwnedSlot> wrapped = [.. candidates, .. WrappedOwnFieldLoopCandidates(releasable)];
        if (wrapped.Count == 0)
        {
            return -1;
        }

        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, resultTemp));
        string keepLabel = NewLabel("whole_result_not_requested");
        string doneLabel = NewLabel("whole_result_handed_over");
        string arenaLabel = NewLabel("whole_result_arena");
        EmitJumpUnlessTuplePartsRequested(keepLabel);
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, resultTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, arenaLabel));
        EmitOwningEvidenceCopyHandOvers(resultTemp, candidates, releasable, doneLabel);
        foreach (GeneralRcOwnedSlot candidate in candidates)
        {
            int valueTemp = NewTemp();
            Emit(new IrInst.LoadLocal(valueTemp, candidate.Slot));
            EmitHandOverIfSame(resultTemp, valueTemp, releasable, HandedOverValueLabel(resultType, candidates, doneLabel), () => { }, () => EmitOtherClosureCandidateDrops(resultTemp, resultType, candidate, candidates));
        }

        EmitOwnedPartResultHandOvers(label, resultTemp, resultType, candidates, releasable, doneLabel);

        List<GeneralRcOwnedSlot> closureCandidates = ClosureResultCopyCandidates(resultType, candidates);
        string closureCopyLabel = NewLabel("whole_result_closure_copy");
        Emit(new IrInst.Jump(closureCandidates.Count > 0 ? closureCopyLabel : keepLabel));
        Emit(new IrInst.Label(arenaLabel));
        EmitArenaResultHandOvers(resultTemp, resultSlot, resultType, wrapped, candidates, releasable, keepLabel, doneLabel);
        Emit(new IrInst.Label(closureCopyLabel));
        if (closureCandidates.Count > 0)
        {
            EmitClosureResultCopyOrHandOn(label, resultTemp, resultSlot, resultType, releasable, closureCandidates, keepLabel, doneLabel);
        }

        Emit(new IrInst.Label(keepLabel));
        EmitFillValuePlacesBehindKeptArenaResult(resultTemp, candidates);
        EmitGeneralRcOwnedSlotDrops(releasable);
        EmitOtherResultValueReleases(resultTemp, resultType, candidates, doneLabel);
        Emit(new IrInst.Label(doneLabel));
        _wholeResultHandOverLabels.Add(label);
        _tupleResultPartLabels.TryAdd(label, []);
        int handedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(handedTemp, resultSlot));
        return handedTemp;
    }

    // An arena result handed over as a counted copy: a cell around one owned value, around several,
    // and last a cell around parts of owned values.
    private void EmitArenaResultHandOvers(
        int resultTemp,
        int resultSlot,
        TypeRef resultType,
        List<GeneralRcOwnedSlot> wrapped,
        List<GeneralRcOwnedSlot> candidates,
        List<GeneralRcOwnedSlot> releasable,
        string keepLabel,
        string doneLabel)
    {
        List<WrappedResultConstructor> wrappers = WrappedResultConstructors(resultType);
        foreach (WrappedResultConstructor wrapper in wrappers)
        {
            EmitWrappedResultHandOver(resultTemp, resultSlot, wrapper, wrapped, releasable, keepLabel, doneLabel);
        }

        foreach (SeveralHeapFieldConstructor constructor in SeveralHeapFieldConstructors(resultType))
        {
            EmitSeveralHeapFieldHandOver(resultTemp, resultSlot, constructor, wrapped, releasable, keepLabel, doneLabel);
        }

        EmitResultOfOwnedPartsHandOver(resultTemp, resultSlot, resultType, wrappers, candidates, releasable, doneLabel);
    }

    private static bool ClosureResultCopyEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_CLOSURERESULTCOPY") is null;

    // The owned closures a function result that is none of them may still point into: the closures
    // a function applied to its static evidence keeps, say, while returning another closure.
    private List<GeneralRcOwnedSlot> ClosureResultCopyCandidates(TypeRef resultType, List<GeneralRcOwnedSlot> candidates)
    {
        List<GeneralRcOwnedSlot> closures = ClosureResultCopyEnabled && Prune(resultType) is TypeRef.TFun
            ? [.. candidates.Where(candidate => candidate.Type is TypeRef.TFun)]
            : [];
        if (closures.Count > 0)
        {
            DemandCountedCopyOfClosureType(resultType);
        }

        return closures;
    }

    // A requested closure result that is none of the owned closures: copied onto the
    // reference-counted heap, where it holds its own references to whatever it captured, so the
    // owned closures are released behind it, and the copy is handed over in its place. Kept as it
    // was, the owned closures were left to leak.
    private void EmitClosureResultCopyHandOver(
        int resultTemp,
        int resultSlot,
        List<GeneralRcOwnedSlot> releasable,
        List<GeneralRcOwnedSlot> closureCandidates,
        string keepLabel,
        string doneLabel)
    {
        int copyTemp = NewTemp();
        Emit(new IrInst.CopyOutClosure(copyTemp, resultTemp, RuntimeManaged: true, IrInst.CopyOutPurpose.RcNormalization));
        EmitSharedCaptureCopyDecline(copyTemp, keepLabel);
        Emit(new IrInst.StoreLocal(resultSlot, copyTemp));
        EmitResultHandOverMask(WholeResultHandedOverBit);
        EmitGeneralRcOwnedSlotDrops(releasable);
        EmitGeneralRcOwnedSlotDrops(closureCandidates);
        EmitGeneralRcOwnedSlotDrops(OwnStageArgumentsBehindCopy(releasable));
        Emit(new IrInst.Jump(doneLabel));
    }

    private static bool SharedCaptureCopyDeclineEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_SHAREDCAPTURECOPYDECLINE") is null;

    private const long ClosureEnvironmentSizeMask = (1L << 58) - 1;

    // A copy whose environment no normalizer copied (no dropper, a non-empty environment) shares
    // the captures with the original, so the owned closures it may capture cannot be released
    // behind it: the copy is freed again and the result kept as it was, unreleased.
    private void EmitSharedCaptureCopyDecline(int copyTemp, string keepLabel)
    {
        if (!SharedCaptureCopyDeclineEnabled)
        {
            return;
        }

        NoteSharedCaptureCopyDeclined(copyTemp);

        string ownsLabel = NewLabel("closure_copy_owns_captures");
        int dropperTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(dropperTemp, copyTemp, 24));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int noDropperTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(noDropperTemp, dropperTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(noDropperTemp, ownsLabel));
        int packedTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(packedTemp, copyTemp, 16));
        int maskTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(maskTemp, ClosureEnvironmentSizeMask));
        int sizeTemp = NewTemp();
        Emit(new IrInst.AndInt(sizeTemp, packedTemp, maskTemp));
        int emptyTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(emptyTemp, sizeTemp, zeroTemp));
        string sharesLabel = NewLabel("closure_copy_shares_captures");
        Emit(new IrInst.JumpIfFalse(emptyTemp, sharesLabel));
        Emit(new IrInst.Jump(ownsLabel));
        Emit(new IrInst.Label(sharesLabel));
        Emit(new IrInst.RcDrop(copyTemp, "Function", RuntimeManaged: true));
        Emit(new IrInst.Jump(keepLabel));
        Emit(new IrInst.Label(ownsLabel));
    }

    // When `heldTemp` is the value `candidateTemp`: the copy `moveInto` makes, the mask, the
    // releasable slots' release, and the jump to `doneLabel`.
    private void EmitHandOverIfSame(int heldTemp, int candidateTemp, List<GeneralRcOwnedSlot> releasable, string doneLabel, Action moveInto, Action? releaseOthers = null)
    {
        string nextLabel = NewLabel("whole_result_other_value");
        int sameTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(sameTemp, heldTemp, candidateTemp));
        Emit(new IrInst.JumpIfFalse(sameTemp, nextLabel));
        moveInto();
        EmitResultHandOverMask(WholeResultHandedOverBit);
        EmitGeneralRcOwnedSlotDrops(releasable);
        releaseOthers?.Invoke();
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(nextLabel));
    }

    private static bool OtherClosureCandidateReleaseEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_OTHERCLOSURECANDIDATERELEASE") is null;

    // A closure result handed over as one owned slot's value (`if b then f else g`, both closures
    // kept in owned slots) left every other owned closure unreleased. A counted closure that owns
    // its captures (it has a dropper, or captures nothing) holds a reference of its own to whatever
    // it captured, so the other owned closures are released behind it; one that holds the very
    // value handed over is left alone (`GRC_NO_OTHERCLOSURECANDIDATERELEASE`).
    private void EmitOtherClosureCandidateDrops(int resultTemp, TypeRef resultType, GeneralRcOwnedSlot handed, List<GeneralRcOwnedSlot> candidates)
    {
        List<GeneralRcOwnedSlot> others = [.. candidates.Where(other => !ReferenceEquals(other, handed) && other.Slot != handed.Slot && Prune(other.Type) is TypeRef.TFun)];
        if (!OtherClosureCandidateReleaseEnabled || Prune(resultType) is not TypeRef.TFun || others.Count == 0)
        {
            return;
        }

        ReleaseOtherSlotsHoldingHandedClosure(resultTemp, others);
        string skipLabel = NewLabel("whole_result_closure_shares_captures");
        string ownsLabel = NewLabel("whole_result_closure_owns_captures");
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int dropperTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(dropperTemp, resultTemp, 24));
        int hasDropperTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(hasDropperTemp, dropperTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(hasDropperTemp, skipLabel));
        Emit(new IrInst.Jump(ownsLabel));
        Emit(new IrInst.Label(skipLabel));
        int packedTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(packedTemp, resultTemp, 16));
        int maskTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(maskTemp, ClosureEnvironmentSizeMask));
        int sizeTemp = NewTemp();
        Emit(new IrInst.AndInt(sizeTemp, packedTemp, maskTemp));
        int emptyTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(emptyTemp, sizeTemp, zeroTemp));
        string doneLabel = NewLabel("whole_result_other_closures_done");
        Emit(new IrInst.JumpIfFalse(emptyTemp, doneLabel));
        Emit(new IrInst.Label(ownsLabel));
        foreach (GeneralRcOwnedSlot other in others)
        {
            int valueTemp = NewTemp();
            Emit(new IrInst.LoadLocal(valueTemp, other.Slot));
            string keptLabel = NewLabel("whole_result_other_closure_kept");
            int differsTemp = NewTemp();
            Emit(new IrInst.CmpIntNe(differsTemp, valueTemp, resultTemp));
            Emit(new IrInst.JumpIfFalse(differsTemp, keptLabel));
            EmitGeneralRcOwnedSlotDrops([other]);
            Emit(new IrInst.Label(keptLabel));
        }

        Emit(new IrInst.Label(doneLabel));
    }

    // An arena result of the wrapper's constructor whose contract field holds an owned slot's
    // reference-counted value: copied onto the reference-counted heap field by field, the slot's
    // reference moving into the copy, which becomes the result.
    private void EmitWrappedResultHandOver(
        int resultTemp,
        int resultSlot,
        WrappedResultConstructor wrapper,
        List<GeneralRcOwnedSlot> candidates,
        List<GeneralRcOwnedSlot> releasable,
        string keepLabel,
        string doneLabel)
    {
        string otherLabel = NewLabel("whole_result_other_constructor");
        EmitSkipUnlessPresent(resultTemp, keepLabel);
        if (!wrapper.Tagless)
        {
            int tagTemp = NewTemp();
            Emit(new IrInst.GetAdtTag(tagTemp, resultTemp));
            int expectedTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(expectedTemp, wrapper.Tag));
            int sameTagTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(sameTagTemp, tagTemp, expectedTemp));
            Emit(new IrInst.JumpIfFalse(sameTagTemp, otherLabel));
        }

        int fieldTemp = NewTemp();
        Emit(new IrInst.GetAdtField(fieldTemp, resultTemp, wrapper.ContractField, wrapper.Tagless));
        EmitSkipUnlessReferenceCounted(fieldTemp, otherLabel);
        foreach (GeneralRcOwnedSlot candidate in candidates)
        {
            int valueTemp = NewTemp();
            Emit(new IrInst.LoadLocal(valueTemp, candidate.Slot));
            EmitHandOverIfSame(fieldTemp, valueTemp, releasable, doneLabel, () => EmitWrappedResultCopy(resultTemp, resultSlot, wrapper));
        }

        Emit(new IrInst.Label(otherLabel));
    }

    private void EmitWrappedResultCopy(int resultTemp, int resultSlot, WrappedResultConstructor wrapper, Func<int, int>? ownContractField = null)
    {
        int copyTemp = NewTemp();
        Emit(new IrInst.AllocAdt(copyTemp, wrapper.Tag, wrapper.Arity, RuntimeManaged: true, Tagless: wrapper.Tagless));
        for (int field = 0; field < wrapper.Arity; field++)
        {
            int valueTemp = NewTemp();
            Emit(new IrInst.GetAdtField(valueTemp, resultTemp, field, wrapper.Tagless));
            int storedTemp = wrapper.StringFields.Contains(field) ? EmitOwnedStringFieldCopy(valueTemp)
                : ownContractField is not null && field == wrapper.ContractField ? ownContractField(valueTemp)
                : valueTemp;
            Emit(new IrInst.SetAdtField(copyTemp, field, storedTemp, wrapper.Tagless));
        }

        Emit(new IrInst.StoreLocal(resultSlot, copyTemp));
    }

    // The first field other than a string that can be the wrapped value; -1 when none is, so a lone
    // string field may still be the wrapped value.
    private int WrappedFieldBesideStrings(ConstructorSymbol constructor, TypeRef.TNamedType named)
    {
        for (int field = 0; field < constructor.Arity; field++)
        {
            TypeRef fieldType = Prune(InstantiateConstructorParameterType(constructor, field, named));
            if (fieldType is not TypeRef.TStr
                && (IsGeneralRcValueType(fieldType) || (IsWrappedOwnFieldType(fieldType) && !DeclinesFunctionFieldType(named))))
            {
                return field;
            }
        }

        return -1;
    }

    // A reference of the copy's own to a string field: retained when counted, copied onto the
    // reference-counted heap when in the arena.
    private int EmitOwnedStringFieldCopy(int valueTemp)
    {
        int ownedSlot = NewLocal();
        string copyLabel = NewLabel("wrapped_string_field_copy");
        string doneLabel = NewLabel("wrapped_string_field_done");
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, valueTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, copyLabel));
        int retainedTemp = NewTemp();
        Emit(new IrInst.RcDup(retainedTemp, valueTemp, RuntimeManaged: true));
        Emit(new IrInst.StoreLocal(ownedSlot, retainedTemp));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(copyLabel));
        int copiedTemp = NewTemp();
        Emit(new IrInst.CopyOutArena(copiedTemp, valueTemp, StaticSizeBytes: -1, RuntimeManaged: true, IrInst.CopyOutPurpose.RcNormalization));
        Emit(new IrInst.StoreLocal(ownedSlot, copiedTemp));
        Emit(new IrInst.Label(doneLabel));
        int ownedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(ownedTemp, ownedSlot));
        return ownedTemp;
    }

    private void EmitSkipUnlessPresent(int valueTemp, string skipLabel)
    {
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int presentTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(presentTemp, valueTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, skipLabel));
    }

    // The constructors of a named result type whose cell can wrap an owned value: exactly one field
    // of a contract type, every other field a scalar.
    private List<WrappedResultConstructor> WrappedResultConstructors(TypeRef resultType)
    {
        List<WrappedResultConstructor> wrappers = [];
        if (!WrappedResultHandOverEnabled || Prune(resultType) is not TypeRef.TNamedType named)
        {
            return wrappers;
        }

        foreach (ConstructorSymbol constructor in named.Symbol.Constructors)
        {
            int contractField = WrappedStringFieldsEnabled ? WrappedFieldBesideStrings(constructor, named) : -1;
            List<int> stringFields = [];
            bool eligible = constructor.Arity > 0;
            for (int field = 0; field < constructor.Arity && eligible; field++)
            {
                TypeRef fieldType = Prune(InstantiateConstructorParameterType(constructor, field, named));
                if (field == contractField)
                {
                    continue;
                }

                if ((IsGeneralRcValueType(fieldType) || (IsWrappedOwnFieldType(fieldType) && !DeclinesFunctionFieldType(named))) && contractField < 0)
                {
                    contractField = field;
                }
                else if (fieldType is TypeRef.TStr && WrappedStringFieldsEnabled)
                {
                    stringFields.Add(field);
                }
                else if (fieldType is not (TypeRef.TInt or TypeRef.TUInt or TypeRef.TFloat or TypeRef.TBool or TypeRef.TRune))
                {
                    eligible = false;
                }
            }

            if (eligible && contractField >= 0)
            {
                wrappers.Add(new WrappedResultConstructor(GetConstructorTag(constructor), constructor.Arity, IsTaglessConstructor(constructor), contractField, [.. stringFields]));
            }
        }

        wrappers.Sort((left, right) => left.Tag.CompareTo(right.Tag));
        return wrappers;
    }

    // The owned slots the result may be as it is: the ones out of the releasable set, stored by
    // this function outside any loop.
    private List<GeneralRcOwnedSlot> WholeResultCandidates(List<GeneralRcOwnedSlot> releasable, bool inLoop)
    {
        if (!WholeResultHandOverEnabled || !TupleResultPartsEnabled || inLoop || _inCoroutineBody)
        {
            return [];
        }

        return [.. _generalRcOwnedSlots.Where(owned => !owned.Predecessor && owned.Loop is null && owned.HandedOwnersOf < 0 && !releasable.Contains(owned))];
    }

    private static bool OwnedClosureCaptureNormalizerEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_OWNEDCLOSURECAPTURENORMALIZER") is null;

    // The closure results of the function being lowered that a callee may have handed over whole
    // into an owned slot, and the let names bound to them.
    private sealed record HandedOverClosureResultSet(HashSet<int> Temps, HashSet<string> Names);

    private readonly Dictionary<List<IrInst>, HandedOverClosureResultSet> _handedOverClosureResultsByBody =
        new(ReferenceEqualityComparer.Instance);

    private HandedOverClosureResultSet HandedOverClosureResults()
    {
        if (!_handedOverClosureResultsByBody.TryGetValue(_inst, out HandedOverClosureResultSet? results))
        {
            results = new HandedOverClosureResultSet([], new HashSet<string>(StringComparer.Ordinal));
            _handedOverClosureResultsByBody[_inst] = results;
        }

        return results;
    }

    // A let binding the closure result a callee may have handed over whole.
    private void NoteHandedOverClosureBinding(int valueTemp, string name)
    {
        if (OwnedClosureCaptureNormalizerEnabled
            && _handedOverClosureResultsByBody.TryGetValue(_inst, out HandedOverClosureResultSet? results)
            && results.Temps.Contains(valueTemp))
        {
            results.Names.Add(name);
        }
    }

    // An arm naming the whole result (`match make(n) with | g -> ..`) binds it as a let does
    // (GRC_NO_MATCHEDCLOSUREBINDING).
    private void NoteMatchedHandedOverClosure(Pattern pattern, int valueTemp, IReadOnlyDictionary<string, TypeRef> bindings)
    {
        if (pattern is Pattern.Var whole
            && bindings.ContainsKey(whole.Name)
            && Environment.GetEnvironmentVariable("GRC_NO_MATCHEDCLOSUREBINDING") is null)
        {
            NoteHandedOverClosureBinding(valueTemp, whole.Name);
        }
    }

    // A closure capture bound to a closure an owned slot may hold: a copy of the capturing closure
    // takes its own reference to it (a retain, or a copy of an arena closure), released by the
    // copy's dropper, so the owned slot can be released behind the copy.
    private bool IsHandedOverClosureCapture(string name, TypeRef type)
        => OwnedClosureCaptureNormalizerEnabled
            && type is TypeRef.TFun
            && _handedOverClosureResultsByBody.TryGetValue(_inst, out HandedOverClosureResultSet? results)
            && results.Names.Contains(name);

    private static bool IntermediateStageClosureRequestEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_INTERMEDIATESTAGECLOSUREREQUEST") is null;

    // The parts the application of argument `index` asks its callee for: the last application asks
    // for the call's result; an earlier one asks only for the closure stage a known callee may hand
    // over whole, which the caller then keeps in an owned slot.
    private int[]? AppliedArgumentTupleResultParts(Expr rootExpr, List<Expr> arguments, int index, TypeRef resultType)
    {
        int argumentCount = arguments.Count;
        if (index == argumentCount - 1)
        {
            return CalleeTupleResultParts(rootExpr, argumentCount, resultType);
        }

        if (!IntermediateStageClosureRequestEnabled || !RequestsWholeClosureResult(resultType))
        {
            return null;
        }

        int[]? parts = TryResolveKnownFunctionLabel(rootExpr, out _)
            ? CalleeTupleResultParts(rootExpr, index + 1, resultType)
            : null;
        return parts ?? (ThreadsEvidenceIntoStages(arguments) || AsksClosureVariableStage(rootExpr, argumentCount, index, resultType) ? [] : null);
    }

    private static bool ThreadedEvidenceStageRequestEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_THREADEDEVIDENCESTAGEREQUEST") is null;

    // A call applying its enclosing function's threaded evidence (`worker(__trait_evidence_0)(u)(x)`)
    // whose callee this lowering cannot follow to its stages: a recursive sibling lowered later, or
    // one read through a closure's capture. Its stages are asked for whole all the same: the stage
    // that normalized a constrained call's closure result keeps that copy in an owned slot and,
    // unasked, returned it to a call taking it as an arena value, leaving it behind on every call.
    // A stage that hands nothing over leaves the mask clear and stays the value it was.
    private static bool ThreadsEvidenceIntoStages(List<Expr> arguments)
        => ThreadedEvidenceStageRequestEnabled
            && arguments.Count > 0
            && arguments[0] is Expr.Var evidence
            && evidence.Name.StartsWith("__trait_evidence_", StringComparison.Ordinal);

    // An intermediate stage the callee handed over whole is kept in an owned slot released at the
    // function's exit, as a closure result is; so is a routed call's stage the callee always gives
    // its caller (RoutedStageClosureIsOwned).
    private int KeepHandedOverStageClosure(Expr rootExpr, List<Expr> arguments, int index, int stageTemp, TypeRef resultType)
    {
        if (index >= arguments.Count - 1)
        {
            return stageTemp;
        }

        TupleResultPartsRequest? request = IntermediateStageClosureRequestEnabled ? TakeWholeClosureResultRequest(stageTemp, resultType) : null;
        return RoutedStageClosureIsOwned(rootExpr, arguments, index)
            ? KeepRoutedStageClosure(stageTemp, resultType)
            : KeepHandedOverClosureResult(stageTemp, resultType, request);
    }

    private static bool WholeClosureResultRequestEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_WHOLECLOSURERESULTREQUEST") is null;

    // A closure result of a known callee that may hand it over whole is asked for: such a callee
    // keeps a reference-counted closure in an owned slot (a constrained call's result, say) and,
    // unasked, leaves it unreleased behind a caller that takes the closure as an arena value.
    private bool RequestsWholeClosureResult(TypeRef resultType)
        => WholeClosureResultRequestEnabled
            && GeneralRcEnabled
            && WholeResultHandOverEnabled
            && !DeclinesClosureRulesInTaskBody
            && Prune(resultType) is TypeRef.TFun;

    // The whole-result request of the call producing a closure result, or a named result a callee
    // may hand an owned value's part of over (OwnedScrutineePart), taken off the pending
    // requests so the arena path does not withdraw it; null when it asked for none.
    private TupleResultPartsRequest? TakeWholeClosureResultRequest(int resultTemp, TypeRef resultType)
        => RequestsWholeClosureResult(resultType) || TakesOwnedPartResult(resultType) || RequestsClosureHolderResult(resultType)
            || TakesWrappedOwnFieldResult(resultType)
            ? TakeTupleResultPartsRequest(resultTemp, withdraw: false)
            : TakeRequestMadeWith(resultTemp, WholeStringTupleParts)
                ?? TakeRequestMadeWith(resultTemp, FreshClosureTupleParts)
                ?? TakeProvisionalWrappedRequest(resultTemp, resultType);

    // A closure the callee handed over whole is the caller's own reference-counted value: kept in
    // an owned slot released at the function's exit (a loop releases the slot's earlier value at
    // its back edge). A closure not handed over stays the arena value it was, and the slot holds
    // nothing.
    private int KeepHandedOverClosureResult(int resultTemp, TypeRef resultType, TupleResultPartsRequest? request, int adoptedFlagTemp = -1)
    {
        _keptCallResultSlot = -1;
        if (request is null)
        {
            return resultTemp;
        }

        if (ReferenceEquals(request.Parts, ProvisionalWrappedOwnFieldParts))
        {
            return KeepProvisionalWrappedResult(resultTemp, resultType, request);
        }

        int maskTemp = EmitHandOverMaskLoad(request.MaskCellTemp);
        int ownedSlot = NewLocal();
        int predecessorSlot = SaveGeneralRcOwnedPredecessor(ownedSlot, RequestsClosureHolderResult(resultType) ? resultType : null);
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreLocal(ownedSlot, zeroTemp));
        string keptLabel = NewLabel("closure_result_not_handed_over");
        int bitTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(bitTemp, WholeResultHandedOverBit));
        int wholeTemp = NewTemp();
        Emit(new IrInst.AndInt(wholeTemp, maskTemp, bitTemp));
        int handedTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(handedTemp, wholeTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(handedTemp, keptLabel));
        EmitSkipIfAdoptedByHeader(adoptedFlagTemp, keptLabel);
        EmitSkipUnlessWrappedConstructor(resultTemp, KeptCallResultConstructors(resultType), keptLabel);
        Emit(new IrInst.StoreLocal(ownedSlot, resultTemp));
        if (AppliesClosureOfOwnedSlot(resultTemp, resultType))
        {
            string handedLabel = NewLabel("closure_result_handed_over");
            Emit(new IrInst.Jump(handedLabel));
            Emit(new IrInst.Label(keptLabel));
            KeepBorrowedClosureResultOfOwnedClosure(resultTemp, ownedSlot);
            Emit(new IrInst.Label(handedLabel));
        }
        else
        {
            Emit(new IrInst.Label(keptLabel));
        }

        _keptCallResultSlot = ownedSlot;
        HandedOverClosureResults().Temps.Add(resultTemp);
        NoteHandedOverClosureResultSlotOf(resultTemp, ownedSlot);
        GeneralRcOwnedSlot owned = RegisterGeneralRcOwnedSlot(ownedSlot, Prune(resultType));
        NoteHandedOverClosureResultSlot(owned);
        NoteKeptCallResultSlot(owned);
        NoteWrappedOwnFieldSlotRequest(owned, resultTemp, request);
        NoteKeptClosureHolderResult(owned, resultTemp, resultType);
        RegisterGeneralRcOwnedPredecessor(predecessorSlot, Prune(resultType), owned.Binders, ownedSlot);
        KeepClosureTuplePartsHandedOver(resultTemp, resultType, request);
        return resultTemp;
    }

    private static bool HeaderAdoptedResultUnkeptEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_HEADERADOPTEDRESULTUNKEPT") is null;

    // A result the call already took owned by the closure header's returns bit is released as that
    // owned result: a slot keeping the handed-over reference too would release it a second time.
    private void EmitSkipIfAdoptedByHeader(int adoptedFlagTemp, string keptLabel)
    {
        if (adoptedFlagTemp < 0 || !HeaderAdoptedResultUnkeptEnabled)
        {
            return;
        }

        int oneTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(oneTemp, 1));
        int notAdoptedTemp = NewTemp();
        Emit(new IrInst.XorInt(notAdoptedTemp, adoptedFlagTemp, oneTemp));
        int notAdoptedBitTemp = NewTemp();
        Emit(new IrInst.AndInt(notAdoptedBitTemp, notAdoptedTemp, oneTemp));
        Emit(new IrInst.JumpIfFalse(notAdoptedBitTemp, keptLabel));
    }

    // After a call that asked for its result's hand-over: falls through to the caller's own copy
    // unless the callee's mask says it handed the whole result over, which jumps to the owned path.
    private void EmitJumpIfWholeResultHandedOver(int maskTemp, string ownedLabel)
    {
        if (maskTemp < 0)
        {
            return;
        }

        int bitTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(bitTemp, WholeResultHandedOverBit));
        int wholeTemp = NewTemp();
        Emit(new IrInst.AndInt(wholeTemp, maskTemp, bitTemp));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int handedTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(handedTemp, wholeTemp, zeroTemp));
        string copyLabel = NewLabel("whole_result_not_handed_over");
        Emit(new IrInst.JumpIfFalse(handedTemp, copyLabel));
        Emit(new IrInst.Jump(ownedLabel));
        Emit(new IrInst.Label(copyLabel));
    }
}
