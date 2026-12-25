using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // Calls of a known function whose result is a curry stage's closure with an environment
    // normalizer, by the instruction that defines the call's result.
    private readonly HashSet<IrInst> _normalizableStageClosureResults = new(ReferenceEqualityComparer.Instance);

    // The label of the closure each such call builds.
    private readonly Dictionary<IrInst, string> _stageClosureResultLabels = new(ReferenceEqualityComparer.Instance);

    private static bool StageClosureResultOwnsRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_STAGECLOSURERESULTOWNS") is null;

    private void FinishCallStageClosures(Expr rootExpr, List<int> stageTemps, (int ArgumentCount, TypeRef RootType) call, (int Temp, TypeRef Type) result)
    {
        int emittedBefore = _inst.Count;
        if (!KeepOwningStagesBehindArenaResult(rootExpr, stageTemps, call.RootType, result))
        {
            ReleaseIntermediateStageClosures(rootExpr, stageTemps, result.Type);
        }

        ReleaseLetBoundStageIntermediates(rootExpr, stageTemps, emittedBefore);
        KeepStagesBehindClosureResult(rootExpr, stageTemps, result, emittedBefore);
        NoteNormalizableStageClosureResult(rootExpr, call.ArgumentCount, result.Temp, result.Type);
    }

    // Records a call whose result is the closure a known curry stage builds, when that closure's
    // environment has a normalizer: an RC copy of it then holds references of its own.
    private void NoteNormalizableStageClosureResult(Expr rootExpr, int argumentCount, int resultTemp, TypeRef resultType)
    {
        if (!GeneralRcEnabled
            || !StageClosureResultOwnsRuleEnabled
            || Prune(resultType) is not TypeRef.TFun
            || argumentCount == 0)
        {
            return;
        }

        if (NoteIdentityCallOfStageClosure(rootExpr, argumentCount, resultTemp)
            || !TryResolveKnownFunctionLabel(rootExpr, out string label))
        {
            return;
        }

        for (int i = 0; i < argumentCount; i++)
        {
            if (!_functionReturnedClosureLabels.TryGetValue(label, out string? next))
            {
                return;
            }

            label = next;
        }

        if (DefinitionOf(resultTemp) is not { } definition)
        {
            return;
        }

        if (HasSoundClosureNormalizer(label))
        {
            _normalizableStageClosureResults.Add(definition);
            _stageClosureResultLabels[definition] = label;
        }
        else
        {
            NoteStageClosureResultAwaitingAdmission(definition, label);
        }
    }

    // `same(countOf(xs))` with `same` of the scheme `forall a. a -> a`: its result is its argument,
    // so it is the stage's closure when the argument is.
    private readonly HashSet<IrInst> _identityCallsOfClosures = new(ReferenceEqualityComparer.Instance);

    private bool NoteIdentityCallOfStageClosure(Expr rootExpr, int argumentCount, int resultTemp)
    {
        TypeScheme? scheme = rootExpr is Expr.Var { Name: var name }
            ? Lookup(name) switch
            {
                Binding.Scheme bound => bound.S,
                Binding.EnvScheme bound => bound.S,
                _ => null,
            }
            : null;
        if (!BorrowedStageClosureReadEnabled || argumentCount != 1 || scheme is null || !IsIdentityScheme(scheme))
        {
            return false;
        }

        if (DefinitionOf(resultTemp) is { } definition and (IrInst.CallClosure or IrInst.CallKnown))
        {
            _identityCallsOfClosures.Add(definition);
        }

        return true;
    }

    private static int IdentityCallArgument(IrInst call)
        => call switch
        {
            IrInst.CallClosure closureCall => closureCall.ArgTemp,
            IrInst.CallKnown knownCall => knownCall.ArgTemp,
            _ => -1,
        };

    // A result that reaches owned values of the function, copied so it holds references of its
    // own: a tuple the owned parts move into, or a curry stage's closure. -1 for any other result.
    private int OwnedCopyOfReachingResult(int bodyTemp, TypeRef resultType, TcoContext? loopTco)
    {
        int copyTemp = OwnedCopyOfReachingResultByKind(bodyTemp, resultType, loopTco);
        if (copyTemp >= 0)
        {
            NoteCopiedClosureResult(bodyTemp, resultType, loopTco);
        }

        return copyTemp;
    }

    private int OwnedCopyOfReachingResultByKind(int bodyTemp, TypeRef resultType, TcoContext? loopTco)
    {
        if (MovesOwnedPartsIntoTupleResult(bodyTemp, resultType) || MovesClosureParametersIntoExitTuple(bodyTemp, resultType) || MovesExitTupleOverMatchedParts(bodyTemp, resultType, loopTco))
        {
            OwnTupleExits? exits = TuplesOfExitsBesideCountedOnes(bodyTemp);
            int copyTemp = exits is { OnlyTheResultHoldsCounted: true }
                ? EmitOwnedResultOrCopy(bodyTemp, resultType)
                : EmitRuntimeManagedTcoDeepCopy(bodyTemp, resultType);
            if (_borrowedResultLoop is not null)
            {
                WithdrawClosureRetainsOfCopiedExitTuple(bodyTemp, resultType, exits?.ArenaCells);
            }

            WithdrawExitRetainsOfCopiedResult(bodyTemp, loopTco);
            MarkRuntimeManagedTemp(copyTemp);
            return copyTemp;
        }

        int stageCopyTemp = OwnStageClosureResult(bodyTemp, resultType);
        if (stageCopyTemp >= 0)
        {
            return stageCopyTemp;
        }

        int joinedCopyTemp = OwnJoinedClosureResult(bodyTemp, resultType);
        if (joinedCopyTemp >= 0)
        {
            return joinedCopyTemp;
        }

        int literalCopyTemp = OwnReturnedClosureLiteral(bodyTemp, resultType);
        int admittedCopyTemp = literalCopyTemp >= 0 ? literalCopyTemp : OwnAdmittedClosureResult(bodyTemp, resultType);
        if (admittedCopyTemp >= 0 && literalCopyTemp < 0 && resultType is not TypeRef.TFun)
        {
            NoteCopiedClosureEnvironments(bodyTemp, resultType, loopTco);
            WithdrawExitRetainsOfCopiedResult(bodyTemp, loopTco);
        }

        return admittedCopyTemp >= 0 ? admittedCopyTemp : OwnClosureResultOverLoopParameter(loopTco, bodyTemp, resultType);
    }

    // The same closure as the result of a `let` whose reference-counted owner it reads
    // (`let xs = makeList(n) in sumList(xs)`): the owner's release at the end of the scope freed
    // the list the closure still borrowed. The copy takes its own reference first.
    private (int Temp, TypeRef Type) OwnStageClosureLetResult(string name, (int Temp, TypeRef Type) result)
    {
        if (OwnPartOfLetOwner(name, result) is { } ownPart)
        {
            return ownPart;
        }

        if (Prune(result.Type) is TypeRef.TTuple && IsAdmittedClosureLetResult(name, result))
        {
            return (EmitAdmittedLetResultCopy(result.Temp, Prune(result.Type)), result.Type);
        }

        if (!GeneralRcEnabled
            || !StageClosureResultOwnsRuleEnabled
            || Prune(result.Type) is not TypeRef.TFun
            || LookupOwnedValue(name) is not { RuntimeManaged: true, IsResource: false, IsResourceBearing: false, ReleaseKind: ResourceReleaseKind.None }
            || IsRuntimeManagedResultTemp(result.Temp)
            || !(IsNormalizableStageClosureValue(result.Temp, result.Type) || IsCopyableArenaClosureOfLocalCall(result.Temp)))
        {
            return IsAdmittedClosureLetResult(name, result)
                ? (EmitAdmittedLetResultCopy(result.Temp, Prune(result.Type)), result.Type)
                : result;
        }

        return (EmitStageClosureResultCopy(result.Temp, Prune(result.Type)), result.Type);
    }

    // The admitted result's own reference: a counted value the let did not mark as its fresh result
    // is held by something else (an element of the list the let releases), so it is retained; an
    // arena one is copied, a closure by its normalizer.
    private int EmitAdmittedLetResultCopy(int bodyTemp, TypeRef resultType)
    {
        int madeSlot = resultType is TypeRef.TFun ? RecordClosuresMadeInBranches(bodyTemp) : -1;
        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, bodyTemp));
        string copyLabel = NewLabel("rc_admitted_let_result_copy");
        string doneLabel = NewLabel("rc_admitted_let_result_done");
        int zeroTemp = NewTemp();
        int presentTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.CmpIntNe(presentTemp, bodyTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, doneLabel));
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, bodyTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, copyLabel));
        EmitJumpIfMadeInBranch(madeSlot, bodyTemp, doneLabel);
        int retainedTemp = NewTemp();
        Emit(new IrInst.RcDup(retainedTemp, bodyTemp, RuntimeManaged: true));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(copyLabel));
        int copyTemp = NewTemp();
        if (resultType is TypeRef.TFun)
        {
            Emit(new IrInst.CopyOutClosure(copyTemp, bodyTemp, RuntimeManaged: true, IrInst.CopyOutPurpose.RcNormalization));
        }
        else
        {
            copyTemp = EmitRuntimeManagedTcoDeepCopyByCopy(bodyTemp, resultType, releaseAdtSourceChildren: false, sourceExpression: null);
        }

        Emit(new IrInst.StoreLocal(resultSlot, copyTemp));
        Emit(new IrInst.Label(doneLabel));
        KeepArenaTuplesReadAtTheCopy(bodyTemp);
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        MarkRuntimeManagedTemp(resultTemp, type: resultType);
        if (resultType is TypeRef.TFun)
        {
            _admittedClosureResultCopies.Add(_inst[^1]);
            if (madeSlot >= 0)
            {
                _admittedCopiesOfMadeClosures.Add(_inst[^1]);
            }
        }

        return resultTemp;
    }

    // The reads that yields for a closure: it owns every capture, a text as bytes of its own, so it
    // views no owner of the scopes it leaves (`let r = (let xs = .. in let g = countOf(xs) in if c then
    // mk(n) else g)`), and they release theirs (GRC_NO_ADMITTEDCLOSURELETVIEW).
    private readonly HashSet<IrInst> _admittedClosureResultCopies = new(ReferenceEqualityComparer.Instance);

    private bool IsAdmittedClosureResultCopy(IrInst definition)
        => _admittedClosureResultCopies.Contains(definition)
            && Environment.GetEnvironmentVariable("GRC_NO_ADMITTEDCLOSURELETVIEW") is null;

    // A let's closure result of a type admitted to reference-counted data, whatever built it
    // (`let gs = stages(n)([]) in firstOf(gs)(4)`: a closure a list element's stage built over its
    // own environment): every closure of an admitted type carries the environment-owned-when-copied
    // bit, so a copy holds references of its own and the owner is released at the let's end, as
    // a function's admitted closure result is copied (OwnAdmittedClosureResult). Kept instead, the
    // owner was never released (GRC_NO_ADMITTEDCLOSURELETRESULTCOPY). A tuple result holding
    // closures (`in (firstOf(gs)(4), firstOf(gs)(5))`) is copied the same way, each closure by its
    // normalizer. The owner is looked up before any walk of the type: every let of a chain asks, few
    // have such an owner, and a type of nested tuples doubles with each level.
    private bool IsAdmittedClosureLetResult(string name, (int Temp, TypeRef Type) result)
        => GeneralRcEnabled
            && StageClosureResultOwnsRuleEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_ADMITTEDCLOSURELETRESULTCOPY") is null
            && AdmittedClosureResultCopyEnabled
            && Prune(result.Type) is TypeRef.TFun or TypeRef.TTuple
            && !IsRuntimeManagedResultTemp(result.Temp)
            && LookupOwnedValue(name) is { RuntimeManaged: true, IsResource: false, IsResourceBearing: false, ReleaseKind: ResourceReleaseKind.None, BorrowedByArenaClosure: true }
            && !ContainsUnresolvedLayoutType(result.Type, [])
            && (Prune(result.Type) is TypeRef.TFun function
                ? IsClosureDataAdmissible(function)
                : !ResultCopyHoldsNoClosure(result.Type, []) && IsGeneralRcAdmissible(result.Type));

    // A function returning a curry stage's arena closure that reads an owned value of the function
    // (`sumList(makeList(n))`) left the value unreleased, since the closure borrows it. The closure
    // is copied onto the reference-counted heap instead: its normalizer gives the copy references of
    // its own, released by its dropper, so the owned values are released behind it and the caller
    // owns the closure. A closure that already is reference-counted is returned as it is.
    private int OwnStageClosureResult(int bodyTemp, TypeRef resultType)
    {
        if (!GeneralRcEnabled
            || !StageClosureResultOwnsRuleEnabled
            || resultType is not TypeRef.TFun
            || _generalRcOwnedSlots.Count == 0
            || IsRuntimeManagedResultTemp(bodyTemp)
            || !IsNormalizableStageClosureValue(bodyTemp, resultType)
            || OwnedSlotsOutOfResultReach(bodyTemp, resultType, _generalRcOwnedSlots).Count == _generalRcOwnedSlots.Count)
        {
            return -1;
        }

        return EmitStageClosureResultCopy(bodyTemp, resultType, answersCaller: true);
    }

    // A caller that cannot read from the function's own closure whether its result is counted (it
    // calls the function as a value: `let app f x = f(x)`) asks for the closure and copies one no
    // answer came for, so the copy made here for the caller was held by no one. It is reported as
    // handed over. So is a counted closure an owned slot gave its reference up for. Any other closure
    // that was counted already is left unreported: something else may hold it
    // (GRC_NO_STAGECLOSURECOPYANSWER).
    private void AnswerCallerWithClosureCopy()
    {
        if (_taskClosureResultOwnedSlot >= 0)
        {
            NoteTaskClosureResultOwned();
            return;
        }

        if (Environment.GetEnvironmentVariable("GRC_NO_STAGECLOSURECOPYANSWER") is not null
            || !TupleResultPartsEnabled
            || !WholeResultHandOverEnabled
            || _inCoroutineBody)
        {
            return;
        }

        string skipLabel = NewLabel("rc_stage_closure_result_not_requested");
        EmitJumpUnlessTuplePartsRequested(skipLabel);
        EmitResultHandOverMask(WholeResultHandedOverBit);
        Emit(new IrInst.Label(skipLabel));
        NoteClosureCopyAnswer();
    }

    // A function returning a closure it retained in one branch and a call's own counted closure in
    // another (`if n == 1 then held else make(n)`) returns a reference its caller owns, and a caller
    // naming it releases that reference. One that asks is told the same.
    private void AnswerCallerWithOwnedClosureJoin(int bodyTemp, TypeRef bodyType)
    {
        if (!GeneralRcEnabled || Prune(bodyType) is not TypeRef.TFun || !IsJoinOfOwnedClosures(bodyTemp))
        {
            return;
        }

        string skipLabel = NewLabel("owned_closure_join_not_requested");
        EmitSkipUnlessReferenceCounted(bodyTemp, skipLabel);
        AnswerCallerWithClosureCopy();
        Emit(new IrInst.Label(skipLabel));
    }

    // A closure the function reads and returns as it is (`given (_z) -> own`) is retained for the
    // caller: the caller owns that reference whether it learns so from the function's own closure or
    // by asking (GRC_NO_RETAINEDCLOSURERESULTANSWER).
    private static bool RetainedClosureResultAnswerEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_RETAINEDCLOSURERESULTANSWER") is null;

    // Every value the result can be is a retain or the counted result of a call this function names,
    // whose own request, had it made or passed on one, would have been answered by that call.
    private bool IsJoinOfOwnedClosures(int temp, int depth = 0)
    {
        switch (DefinitionOf(temp))
        {
            // A copy the body made of one branch's closure, or a closure it made counted.
            case { } definition when depth > 0 && (IsFreshOwningClosure(definition) || IsOwnedClosureCopyRead(definition)):
                return true;
            case IrInst.RcDup { RuntimeManaged: true }:
                return (depth > 0 || RetainedClosureResultAnswerEnabled) && !StoredIntoOwnedSlot(temp);
            case IrInst.CallClosure call when call.RuntimeManagedArgumentFlagTemp < 0 || _callsAskingNothing.Contains(call) || PassesArgumentBitAlone(call.RuntimeManagedArgumentFlagTemp):
                return IsRuntimeManagedResultTemp(temp) && !StoredIntoOwnedSlot(temp);
            case IrInst.LoadLocal { Slot: int slot } when depth < 8:
                List<IrInst.StoreLocal> stores = [.. _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == slot)];
                return stores.Count > 0 && stores.TrueForAll(store => IsJoinOfOwnedClosures(store.Source, depth + 1));
            default:
                return false;
        }
    }

    // A call handing over a reference to its argument when the callee takes it (`step(i)(st)` with `st`
    // a counted capture) says nothing else in its word: the lowest bit of the callee's header. It
    // asks for no answer, and the function returning its result has one to give
    // (GRC_NO_ARGUMENTBITASKSNOTHING).
    private bool PassesArgumentBitAlone(int ownershipWordTemp)
        => Environment.GetEnvironmentVariable("GRC_NO_ARGUMENTBITASKSNOTHING") is null
            && DefinitionOf(ownershipWordTemp) is IrInst.AndInt bit
            && DefinitionOf(bit.Right) is IrInst.LoadConstInt { Value: 1 };

    // A closure built by a call recorded above, directly or, when its type is admitted to
    // reference-counted data, through the slot a `match` or `if` joins its arms in, every arm storing
    // such a closure (or the zero of an arm that cannot complete). A joined closure copied onto the
    // reference-counted heap is released by the data holding it only when that data is itself
    // reference-counted, which is what the admission decides.
    private bool IsNormalizableStageClosureValue(int temp, TypeRef? joinType, int depth = 0)
    {
        IrInst? definition = DefinitionOf(temp);
        if (definition is null || depth > (BorrowedStageClosureReadEnabled ? 8 : 4))
        {
            return false;
        }

        if (_normalizableStageClosureResults.Contains(definition))
        {
            return true;
        }

        if (BorrowedStageClosureReadEnabled && definition is IrInst.Borrow borrow)
        {
            return IsNormalizableStageClosureValue(borrow.SourceTemp, joinType, depth);
        }

        if (BorrowedStageClosureReadEnabled && _identityCallsOfClosures.Contains(definition))
        {
            return IsNormalizableStageClosureValue(IdentityCallArgument(definition), joinType, depth);
        }

        if (depth > 0 && IsSelfOwningClosureLiteral(definition))
        {
            return true;
        }

        if (definition is IrInst.LoadMemOffset field)
        {
            return ArenaTupleElementStore(field) is int source && IsNormalizableStageClosureValue(source, joinType, depth + 1);
        }

        if (definition is not IrInst.LoadLocal { Slot: int slot })
        {
            return false;
        }

        bool stored = false;
        foreach (IrInst instruction in _inst)
        {
            if (instruction is not IrInst.StoreLocal store || store.Slot != slot)
            {
                continue;
            }

            stored = true;
            if (DefinitionOf(store.Source) is IrInst.LoadConstInt { Value: 0 })
            {
                continue;
            }

            if (!IsNormalizableStageClosureValue(store.Source, joinType, depth + 1))
            {
                return false;
            }
        }

        return stored && StageClosureJoinAdmitted(joinType);
    }

    // The element a tuple pattern read out of an arena tuple literal (`let p = (countOf(xs), 1) in
    // match p with | (f, _) -> f`): the value the literal's only store at that offset wrote, when the
    // tuple is reached through borrows and slots stored once (GRC_NO_TUPLEPATTERNSTAGECLOSURE).
    private int? ArenaTupleElementStore(IrInst.LoadMemOffset field, HashSet<int>? tupleSlots = null)
    {
        if (!TuplePatternStageClosureEnabled || !BorrowedStageClosureReadEnabled || field.OffsetBytes < 0)
        {
            return null;
        }

        int baseTemp = field.BasePtr;
        for (int step = 0; step < 8; step++)
        {
            switch (DefinitionOf(baseTemp))
            {
                case IrInst.Borrow borrow:
                    baseTemp = borrow.SourceTemp;
                    continue;
                case IrInst.LoadLocal { Slot: int slot }:
                    List<IrInst.StoreLocal> stores = [.. _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == slot)];
                    if (stores.Count != 1)
                    {
                        return null;
                    }

                    tupleSlots?.Add(slot);
                    baseTemp = stores[0].Source;
                    continue;
                case IrInst.Alloc { RuntimeManaged: false }:
                    List<IrInst.StoreMemOffset> writes = [.. _inst.OfType<IrInst.StoreMemOffset>()
                        .Where(store => store.BasePtr == baseTemp && store.OffsetBytes == field.OffsetBytes)];
                    return writes.Count == 1 ? writes[0].Source : null;
                default:
                    return null;
            }
        }

        return null;
    }

    // An arena closure literal of this body beside the stage's closure in a join, or in a tuple
    // literal's element (`if b then f else given (u) -> r + f(u)`): its normalizer copies every
    // capture into a reference the copy owns, so its copy needs nothing the scope releases
    // (GRC_NO_JOINEDCLOSURELITERALCOPY).
    private bool IsSelfOwningClosureLiteral(IrInst definition)
        => JoinedClosureLiteralCopyEnabled
            && BorrowedStageClosureReadEnabled
            && definition is IrInst.MakeClosure { RuntimeManaged: false } make
            && HasSoundClosureNormalizer(make.FuncLabel)
            && IsEnvironmentOwnedWhenCopiedLabel(make.FuncLabel);

    // A closure read out of an arena tuple is no alias of the owners the tuple's closure reads to
    // lifetime placement, which follows a field read only out of a view: an owner's release placed
    // behind the tuple's last use came before the copy, whose normalizer then retained the freed
    // owner (`let p = (pairUp, 1) in match p with | (f, _) -> f`, pairUp reading a let string). The
    // tuple is read again behind the copy, so the release follows it (GRC_NO_TUPLEREADATSTAGECOPY).
    private void KeepArenaTuplesReadAtTheCopy(int bodyTemp)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_TUPLEREADATSTAGECOPY") is not null)
        {
            return;
        }

        HashSet<int> tupleSlots = [];
        CollectArenaTupleSlots(bodyTemp, tupleSlots, 0);
        foreach (int slot in tupleSlots)
        {
            int tupleTemp = NewTemp();
            Emit(new IrInst.LoadLocal(tupleTemp, slot));
            Emit(new IrInst.Borrow(NewTemp(), tupleTemp));
        }
    }

    // The slots holding the arena tuples a stage closure value is read out of, along the reads
    // IsNormalizableStageClosureValue follows.
    private void CollectArenaTupleSlots(int temp, HashSet<int> tupleSlots, int depth)
    {
        IrInst? definition = DefinitionOf(temp);
        if (definition is null || depth > 8)
        {
            return;
        }

        switch (definition)
        {
            case IrInst.Borrow borrow:
                CollectArenaTupleSlots(borrow.SourceTemp, tupleSlots, depth + 1);
                break;
            case IrInst.LoadMemOffset field when ArenaTupleElementStore(field, tupleSlots) is int source:
                CollectArenaTupleSlots(source, tupleSlots, depth + 1);
                break;
            case IrInst.LoadLocal { Slot: int slot }:
                foreach (IrInst.StoreLocal store in _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == slot).ToList())
                {
                    CollectArenaTupleSlots(store.Source, tupleSlots, depth + 1);
                }

                break;
            default:
                if (_identityCallsOfClosures.Contains(definition))
                {
                    CollectArenaTupleSlots(IdentityCallArgument(definition), tupleSlots, depth + 1);
                }

                break;
        }
    }

    private static bool JoinedClosureLiteralCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_JOINEDCLOSURELITERALCOPY") is null;

    private static bool TuplePatternStageClosureEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_TUPLEPATTERNSTAGECLOSURE") is null;

    private int EmitStageClosureResultCopy(int bodyTemp, TypeRef resultType, bool answersCaller = false)
    {
        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, bodyTemp));
        int countedTemp = NewTemp();
        string copyLabel = NewLabel("rc_stage_closure_result_copy");
        string doneLabel = NewLabel("rc_stage_closure_result_done");
        int zeroTemp = NewTemp();
        int presentTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int madeSlot = answersCaller ? -1 : BeginLetStageCopyMadeFlag(zeroTemp);
        Emit(new IrInst.CmpIntNe(presentTemp, bodyTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, doneLabel));
        Emit(new IrInst.IsReferenceCounted(countedTemp, bodyTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, copyLabel));
        bool armFirst = EveryRecordedArmOwnsItsReference(bodyTemp);
        if (armFirst)
        {
            AnswerCallerWithRetainedJoinArm(bodyTemp, answersCaller, doneLabel);
        }

        // Behind the arms that took a reference of their own: a part one of them retained needs no second.
        RetainMatchedPartResult(bodyTemp, answersCaller, doneLabel);
        RetainUnansweredClosureResult(bodyTemp, answersCaller, doneLabel);
        RetainBorrowedClosureStageResult(bodyTemp, answersCaller);
        MoveParkedClosureSlotsHeldByResult(bodyTemp, answersCaller);
        if (!armFirst)
        {
            AnswerCallerWithRetainedJoinArm(bodyTemp, answersCaller);
        }

        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(copyLabel));
        int copyTemp = NewTemp();
        Emit(new IrInst.CopyOutClosure(copyTemp, bodyTemp, RuntimeManaged: true, IrInst.CopyOutPurpose.RcNormalization));
        Emit(new IrInst.StoreLocal(resultSlot, copyTemp));
        if (answersCaller)
        {
            AnswerCallerWithClosureCopy();
        }

        MarkLetStageCopyMade(madeSlot);
        Emit(new IrInst.Label(doneLabel));
        KeepArenaTuplesReadAtTheCopy(bodyTemp);
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        MarkRuntimeManagedTemp(resultTemp, type: resultType);
        _stageClosureResultCopies.Add(_inst[^1]);
        if (answersCaller)
        {
            _stageClosureResultsAnsweredFor.Add(_inst[^1]);
        }

        NoteLetStageCopyMadeFlag(_inst[^1], madeSlot);
        return resultTemp;
    }

    // The reads EmitStageClosureResultCopy yields: a closure retained on the reference-counted heap or
    // copied there by its environment normalizer, which copied every text capture, so it names no
    // bytes of an owner the scope releases.
    private readonly HashSet<IrInst> _stageClosureResultCopies = new(ReferenceEqualityComparer.Instance);

    // Those made at a function's return: the result holds its one reference behind them, taken there or
    // moved out of the first owned slot holding the closure (MoveParkedClosureSlotsHeldByResult).
    private readonly HashSet<IrInst> _stageClosureResultsAnsweredFor = new(ReferenceEqualityComparer.Instance);

    private bool IsStageClosureResultAnsweredFor(int resultTemp)
        => DefinitionOf(resultTemp) is { } definition
            && _stageClosureResultsAnsweredFor.Contains(definition)
            && BorrowedClosureResultAnswerEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_OWNEDCLOSURESLOTMOVEDTORESULT") is null;

    private bool IsViewFreeStageClosureCopy(TypeRef resultType, int resultTemp)
        => BorrowedStageClosureReadEnabled
            && Prune(resultType) is TypeRef.TFun
            && IsRuntimeManagedResultTemp(resultTemp)
            && IsStageClosureCopyRead(resultTemp, 0);

    // The copy itself, or a read of a slot every store of which is such a read (an inner `let`
    // scope keeps its result in a slot across its releases).
    private bool IsStageClosureCopyRead(int temp, int depth)
    {
        IrInst? definition = DefinitionOf(temp);
        if (definition is null || depth > 8)
        {
            return false;
        }

        if (_stageClosureResultCopies.Contains(definition) || IsAdmittedClosureResultCopy(definition))
        {
            return true;
        }

        if (definition is not IrInst.LoadLocal { Slot: int slot })
        {
            return false;
        }

        bool stored = false;
        foreach (IrInst instruction in _inst)
        {
            if (instruction is IrInst.StoreLocal store && store.Slot == slot)
            {
                stored = true;
                if (!IsStageClosureCopyRead(store.Source, depth + 1))
                {
                    return false;
                }
            }
        }

        return stored;
    }

    private bool StageClosureJoinAdmitted(TypeRef? type)
        => StageClosureJoinEnabled && type is not null && IsClosureDataAdmissible(type);

    // A `let` that names the stage's closure is read back through a Borrow of the binding's temp
    // (`let f = countOf(xs) in f`): the same closure (GRC_NO_BORROWEDSTAGECLOSUREREAD).
    private static bool BorrowedStageClosureReadEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_BORROWEDSTAGECLOSUREREAD") is null;

    private static bool StageClosureJoinEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_STAGECLOSUREJOIN") is null;
}
