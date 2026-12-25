namespace Ashes.Semantics;

/// <summary>
/// A function returning a join one arm of which retained a let's counted closure for it
/// (<c>let h = wrap(g)("w") in let k = single(xs) in if c then h else k</c>, <c>k</c> retained in
/// its arm and released with its let): on that arm the result is a reference the function owns,
/// on the other a closure it copies. A caller naming the function reads from its closure that the
/// result is counted and releases it; one that cannot name it asks, and only the copy answered, so
/// the retained arm's closure was held by no one. The arm records the reference it retained, and
/// the return answers a caller that asked when the result is that reference
/// (<c>GRC_NO_RETAINEDJOINARMANSWER</c>). Not in a loop, where an earlier iteration's record
/// would be read.
/// </summary>
public sealed partial class Lowering
{
    private static bool RetainedJoinArmAnswerEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_RETAINEDJOINARMANSWER") is null;

    // While a loop's exit is answered for: an arm of a join inside an exit arm that retained the
    // closure it returns counts as well.
    private bool _answersLoopExitClosure;

    // A loop whose exit returns a closure it retained out of a counted parameter beside an arena
    // one (`| [] -> match fs with | f :: _ -> f | [] -> given (u) -> "n"`): the parameter is
    // released at the exit, the retained closure is the caller's, and nothing said so, a closure
    // with all it holds per call. An exit's join is stored only on the iteration that returns, so
    // the record is that iteration's (GRC_NO_LOOPEXITRETAINEDCLOSUREARM).
    private void AnswerForClosureRetainedAtLoopExit(string label, int resultTemp, TypeRef resultType, bool inLoop)
    {
        if (!inLoop
            || Environment.GetEnvironmentVariable("GRC_NO_LOOPEXITRETAINEDCLOSUREARM") is not null
            || !TupleResultPartsEnabled
            || !WholeResultHandOverEnabled
            || Prune(resultType) is not TypeRef.TFun)
        {
            return;
        }

        int emitted = _inst.Count;
        _answersLoopExitClosure = true;
        AnswerCallerWithRetainedJoinArm(resultTemp, answersCaller: true);
        _answersLoopExitClosure = false;
        if (_inst.Count != emitted)
        {
            _wholeResultHandOverLabels.Add(label);
            _tupleResultPartLabels.TryAdd(label, []);
        }
    }

    // A mixed join keeps the closure its owned arm made or retained in a slot
    // (KeepOwnedClosureArmsOfMixedJoin, IsRetainedPatternArmReadByJoinOnly). When that join is the
    // loop's result (`| [] -> match fs with | f :: _ -> f | [] -> d` with `d` a parameter of the
    // loop) the slot was released at the exit while the caller still called the closure. The slot
    // gives its value up to the result, and a caller that asks is told the closure is its own
    // (GRC_NO_LOOPCLOSUREPATTERNARMLEFTTOEXIT). The result is one reference: a join inside an arm of
    // another keeps the closure in a slot of its own with a reference of its own, and only the first
    // slot holding the result gives it up. The others are released at the exit, and so is the loop's
    // parameter when it is the same closure (`let w = ls(i) in match w with .. | [] -> st`, which the
    // let retained). A return that copied or retained the result already gave it its reference
    // (GRC_NO_ONEKEPTSLOTFORLOOPRESULT).
    private void GiveMixedJoinSlotsUpToLoopResult(string label, int resultTemp, TypeRef resultType, bool inLoop)
    {
        if (!inLoop
            || Prune(resultType) is not TypeRef.TFun
            || !TupleResultPartsEnabled
            || !WholeResultHandOverEnabled
            || Environment.GetEnvironmentVariable("GRC_NO_LOOPCLOSUREPATTERNARMLEFTTOEXIT") is not null)
        {
            return;
        }

        List<int> slots = [.. _mixedJoinOwnedClosureSlots.Where(kept => ReferenceEquals(kept.Body, _inst)).Select(kept => kept.Slot)];
        bool oneReference = Environment.GetEnvironmentVariable("GRC_NO_ONEKEPTSLOTFORLOOPRESULT") is null;
        if (slots.Count == 0 || (oneReference && IsStageClosureResultAnsweredFor(resultTemp)))
        {
            return;
        }

        string? givenLabel = oneReference ? NewLabel("loop_result_kept_arm_given_up") : null;
        foreach (int slot in slots)
        {
            string otherLabel = NewLabel("loop_result_other_than_kept_arm");
            int heldTemp = NewTemp();
            Emit(new IrInst.LoadLocal(heldTemp, slot));
            EmitSkipUnlessReferenceCounted(heldTemp, otherLabel);
            int sameTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(sameTemp, heldTemp, resultTemp));
            Emit(new IrInst.JumpIfFalse(sameTemp, otherLabel));
            EmitClearSlot(slot);
            if (oneReference)
            {
                NoteResultHoldsItsReference();
            }

            EmitJumpUnlessTuplePartsRequested(givenLabel ?? otherLabel);
            EmitResultHandOverMask(WholeResultHandedOverBit);
            if (givenLabel is not null)
            {
                Emit(new IrInst.Jump(givenLabel));
            }

            Emit(new IrInst.Label(otherLabel));
            _wholeResultHandOverLabels.Add(label);
            _tupleResultPartLabels.TryAdd(label, []);
        }

        if (givenLabel is not null)
        {
            Emit(new IrInst.Label(givenLabel));
        }
    }

    private bool IsRetainedForLoopExit(IrInst.StoreLocal store)
        => _answersLoopExitClosure
            && DefinitionOf(store.Source) is IrInst.RcDup { RuntimeManaged: true }
            && !StoredIntoOwnedSlot(store.Source);

    // The function of a loop called with a closure a let made (`let a = mk(i) in let r = loop(i +
    // 1)(n)(a) in if i % 2 == 0 then r else st`): the let's end takes a reference for the join on every
    // way out, a retain or a copy. The return then retained a parameter it answers once more, or gave
    // the result the reference of the slot holding `r` as well, and one of the two was nobody's. Where
    // every arm on record is such a let's end (EmitAdmittedLetResultCopy), the record is looked at
    // first, and the result needs no other. No other arm proves as much: a let's end that keeps an owned
    // join as it is (EmitOwnedJoinClosureCopy) took no reference, and one an arm retained or made
    // may be the very one a mixed join keeps in its slot (`match op(i) with | Some(x) -> x | None -> st`),
    // which the return releases unless it is moved to the result. So may a closure a branch made, which
    // the let's end takes as it is (GRC_NO_RETAINEDJOINARMFIRST).
    private readonly HashSet<IrInst> _admittedCopiesOfMadeClosures = new(ReferenceEqualityComparer.Instance);

    private bool EveryRecordedArmOwnsItsReference(int resultTemp)
        => Environment.GetEnvironmentVariable("GRC_NO_RETAINEDJOINARMFIRST") is null
            && RetainedJoinArmStores(resultTemp, 0) is { Count: > 0 } recorded
            && recorded.TrueForAll(OwnsReferenceOnEveryWay);

    private bool OwnsReferenceOnEveryWay(IrInst.StoreLocal store)
    {
        IrInst.StoreLocal reached = store;
        for (int depth = 0; depth < 8; depth++)
        {
            switch (DefinitionOf(reached.Source))
            {
                case IrInst.LoadLocal { Slot: int slot } load when !_admittedClosureResultCopies.Contains(load) && SoleStoreReadOnce(slot) is { } only:
                    reached = only;
                    break;
                case { } definition:
                    return _admittedClosureResultCopies.Contains(definition)
                        && (!_admittedCopiesOfMadeClosures.Contains(definition)
                            || !_mixedJoinOwnedClosureSlots.Any(kept => ReferenceEquals(kept.Body, _inst)));
                default:
                    return false;
            }
        }

        return false;
    }

    // Goes on at `answeredLabel`, when given, where the result is the reference an arm took.
    private void AnswerCallerWithRetainedJoinArm(int resultTemp, bool answersCaller, string? answeredLabel = null)
    {
        if (!answersCaller
            || !RetainedJoinArmAnswerEnabled
            || !GeneralRcEnabled
            || (_tcoCtx is not null && !_answersLoopExitClosure)
            || (_inCoroutineBody && _taskClosureResultOwnedSlot < 0)
            || RetainedJoinArmStores(resultTemp, 0) is not { Count: > 0 } retained)
        {
            return;
        }

        int armSlot = NewLocal();
        foreach (IrInst.StoreLocal store in retained)
        {
            int index = _inst.FindLastIndex(instruction => ReferenceEquals(instruction, store));
            _inst.Insert(index + 1, new IrInst.StoreLocal(armSlot, store.Source));
            ShiftRecordedInstructionIndices(index, 1);
        }

        string skipLabel = NewLabel("retained_join_arm_not_returned");
        int armTemp = NewTemp();
        Emit(new IrInst.LoadLocal(armTemp, armSlot));
        EmitSkipUnlessPresent(armTemp, skipLabel);
        int sameTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(sameTemp, armTemp, resultTemp));
        Emit(new IrInst.JumpIfFalse(sameTemp, skipLabel));
        AnswerCallerWithClosureCopy();
        if (answeredLabel is not null)
        {
            Emit(new IrInst.Jump(answeredLabel));
        }

        Emit(new IrInst.Label(skipLabel));
    }

    // A function that copies nothing at its return (a local function without owners of its own,
    // `if n == 0 then given (x) -> .. else let below = .. in given (x) -> below(x)`) returns the arena
    // closure of one arm and the counted one another arm made as they are: a caller that asked
    // copied either, and the counted original was left behind. The return answers for the arm that
    // made it (GRC_NO_MADEARMOFUNCOPIEDJOIN).
    private void AnswerForClosureMadeInOneArm(int resultTemp, TypeRef resultType)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_MADEARMOFUNCOPIEDJOIN") is null
            && TupleResultPartsEnabled
            && WholeResultHandOverEnabled
            && resultType is TypeRef.TFun
            && DefinitionOf(resultTemp) is { } definition
            && !_stageClosureResultCopies.Contains(definition)
            && !_admittedClosureResultCopies.Contains(definition))
        {
            int emitted = _inst.Count;
            AnswerCallerWithRetainedJoinArm(resultTemp, answersCaller: true);
            _madeArmAnswerBody = _inst.Count != emitted ? _inst : null;
        }
    }

    // The join's stores of a reference an arm retained for it and no owned slot holds, when the
    // join has other arms too; the join is read through slots stored once.
    private List<IrInst.StoreLocal>? RetainedJoinArmStores(int temp, int depth)
    {
        if (DefinitionOf(temp) is not IrInst.LoadLocal { Slot: int slot } || depth > 6)
        {
            return null;
        }

        List<IrInst.StoreLocal> stores = [.. _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == slot)];
        if (stores.Count == 1)
        {
            return RetainedJoinArmStores(stores[0].Source, depth + 1);
        }

        List<IrInst.StoreLocal> retained = [.. stores.Where(store =>
            (DefinitionOf(store.Source) is IrInst.RcDup { RuntimeManaged: true } && !StoredIntoOwnedSlot(store.Source)) || IsMadeForTheJoin(store))];
        if (retained.Count == stores.Count)
        {
            return null;
        }

        foreach (IrInst.StoreLocal store in stores.Except(retained).ToList())
        {
            CollectMadeInNestedJoin(store, retained, 0);
        }

        return retained;
    }

    // An arm ending in a join of its own (`if n == 2 then below else given (x) -> x + now`), read
    // by the outer one alone, has its arms searched as well.
    private void CollectMadeInNestedJoin(IrInst.StoreLocal arm, List<IrInst.StoreLocal> made, int depth)
    {
        if (depth > 6
            || IsHeldBeside(arm)
            || DefinitionOf(arm.Source) is not IrInst.LoadLocal { Slot: int slot }
            || StoresReadOnce(slot) is not { Count: > 0 } inner)
        {
            return;
        }

        foreach (IrInst.StoreLocal store in inner)
        {
            if (inner.Count > 1 && (IsMadeForTheJoin(store) || IsRetainedForLoopExit(store)))
            {
                made.Add(store);
            }
            else
            {
                CollectMadeInNestedJoin(store, made, depth + 1);
            }
        }
    }

    // An arm whose closure is a counted one made there (`else let now = over(n - 1)(base) in
    // given (x) -> x + now`) hands the join the closure's only reference, beside an arm whose arena
    // closure is copied: the return took it for counted already and gave no answer, and a caller
    // that asked left it behind, a closure with all it holds for every level. Only a closure nothing
    // but the join reads is one: kept in a let or an aggregate as well, it reaches the join as a
    // retain. The result slot of a `let` scope in between, written once and read once, hands it on
    // (GRC_NO_MADEJOINARMANSWER).
    private bool IsMadeForTheJoin(IrInst.StoreLocal store)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_MADEJOINARMANSWER") is not null)
        {
            return false;
        }

        IrInst.StoreLocal reached = store;
        for (int depth = 0; depth < 8 && !IsHeldBeside(reached); depth++)
        {
            switch (DefinitionOf(reached.Source))
            {
                case IrInst.LoadLocal { Slot: int slot } when SoleStoreReadOnce(slot) is { } only:
                    reached = only;
                    break;
                case { } definition:
                    return IsFreshOwningClosure(definition) || (AdmittedCopyOfMadeArmEnabled && IsOwnedClosureCopyRead(definition));
                default:
                    return false;
            }
        }

        return false;
    }

    // An arm that is a scope of its own copies its closure at the scope's end
    // (EmitAdmittedLetResultCopy, EmitStageClosureResultCopy): `| Ok(f) -> if n < 3 then (let a = shut(f) in given (u) -> a) else
    // given (u) -> read(f)`, where the file's keeper is the scope's. The copy is the arm's only
    // reference, and the return answers for it. A closure one branch of the arm made on the counted
    // heap is that reference already: retained by the copy as well, it was held once too often
    // (GRC_NO_ADMITTEDCOPYOFMADEARM).
    private static bool AdmittedCopyOfMadeArmEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ADMITTEDCOPYOFMADEARM") is null;

    // Records the closures the branches of the value made for it in a slot; -1 when none did.
    private int RecordClosuresMadeInBranches(int temp)
    {
        if (!AdmittedCopyOfMadeArmEnabled
            || UseCountOfTemp(temp) != 0
            || DefinitionOf(temp) is not IrInst.LoadLocal { Slot: int slot }
            || StoresReadOnce(slot) is not { Count: > 1 } branches)
        {
            return -1;
        }

        List<IrInst.StoreLocal> made = [];
        foreach (IrInst.StoreLocal branch in branches)
        {
            if (IsMadeForTheJoin(branch))
            {
                made.Add(branch);
            }
            else
            {
                CollectMadeInNestedJoin(branch, made, 0);
            }
        }

        if (made.Count == 0)
        {
            return -1;
        }

        int madeSlot = NewLocal();
        foreach (IrInst.StoreLocal store in made)
        {
            int index = _inst.FindLastIndex(instruction => ReferenceEquals(instruction, store));
            _inst.Insert(index + 1, new IrInst.StoreLocal(madeSlot, store.Source));
            ShiftRecordedInstructionIndices(index, 1);
        }

        return madeSlot;
    }

    // Jumps when the value is the closure a branch made, and forgets the record: a loop runs this again.
    private void EmitJumpIfMadeInBranch(int madeSlot, int temp, string madeLabel)
    {
        if (madeSlot < 0)
        {
            return;
        }

        int madeTemp = NewTemp();
        Emit(new IrInst.LoadLocal(madeTemp, madeSlot));
        EmitClearSlot(madeSlot);
        int otherTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(otherTemp, madeTemp, temp));
        Emit(new IrInst.JumpIfFalse(otherTemp, madeLabel));
    }

    // Whether something beside this store takes the value too: a cell, a slot or a release.
    private bool IsHeldBeside(IrInst.StoreLocal store)
        => _inst.Exists(instruction => !ReferenceEquals(instruction, store)
            && instruction switch
            {
                IrInst.StoreMemOffset field => field.Source == store.Source,
                IrInst.SetAdtField field => field.Source == store.Source,
                IrInst.StoreLocal other => other.Source == store.Source,
                IrInst.RcDrop drop => drop.SourceTemp == store.Source,
                _ => false,
            });

    private IrInst.StoreLocal? SoleStoreReadOnce(int slot)
        => StoresReadOnce(slot) is [IrInst.StoreLocal only] ? only : null;

    private List<IrInst.StoreLocal>? StoresReadOnce(int slot)
        => _generalRcOwnedSlots.Exists(owned => owned.Slot == slot)
            || _inst.OfType<IrInst.LoadLocal>().Count(load => load.Slot == slot) != 1
                ? null
                : [.. _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == slot)];
}
