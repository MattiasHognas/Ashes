namespace Ashes.Semantics;

public sealed partial class Lowering
{
    /// <summary>
    /// One arm of a control-flow join: the store that hands its value to the join slot, and whether
    /// the value is owned on the reference-counted heap (<paramref name="Owned"/>) or joins as one
    /// under a loop parameter's own release (<paramref name="JoinsRuntimeManaged"/>).
    /// </summary>
    private readonly record struct JoinArm(
        IrInst.StoreLocal? Store,
        TypeRef Type,
        bool Owned,
        bool JoinsRuntimeManaged,
        Ashes.Frontend.Expr? Body = null);

    /// <summary>
    /// A join whose arms mix an owned reference-counted value with a value it does not own (an arena
    /// value, or a borrowed reference) is not owned as a whole, so the owned arm's reference is never
    /// released: the caller retains or copies the join's value again. Such arms are normalized in
    /// place instead (retained when reference-counted, copied otherwise), right before their store,
    /// so every arm hands the join a reference of its own. An arm borrowing from a loop parameter
    /// (the parameter, or a part of it) is retained too: the join then owns its value outright, and
    /// the loop's exit releases every parameter. Returns true when the join is owned now.
    /// </summary>
    private bool NormalizeMixedJoinArms(IReadOnlyList<JoinArm> arms, TypeRef resultType)
    {
        TypeRef pruned = ResolveJoinPhantomLayout(Prune(resultType));
        List<JoinArm> reaching = arms.Where(arm => !IsOwnershipNeutralArm(arm)).ToList();
        if (!GeneralRcEnabled
            || (reaching.Count < 2 && !IsSoleConsBesideTailCalls(arms, reaching, pruned) && !JoinsOnlyBorrowedParameters(arms))
            || !reaching.Any(arm => IsReferenceCountedJoinArm(arm) || ConsesOntoOwnedSelfResult(arm, pruned))
            || reaching.All(IsReferenceCountedJoinArm) && !OwnedArmBesideBorrowedParameter(reaching) && !JoinsOnlyBorrowedParameters(arms)
            || reaching.Any(arm => arm.Store is null)
            || CanArenaReset(pruned)
            || ContainsUnresolvedLayoutType(pruned, [])
            || !(CanNormalizeIntoOwnedRuntimeValue(pruned) || IsProducerChainJoin(reaching, pruned) || IsGeneralRcValueType(pruned) || IsNormalizableJoinTuple(pruned) || IsPassthroughScalarJoinTuple(pruned) || IsPassthroughClosureHolderJoin(pruned) || IsNormalizableBytesJoin(pruned) || IsSuccessorClosureHolderJoin(pruned)))
        {
            if ((GeneralRcEnabled
                    ? RetainBorrowedArmsOfCountedJoin(reaching, pruned)
                    : RetainParameterArmsOutsideContract(reaching, pruned))
                || RetainArmsOfBorrowedParameterJoin(arms))
            {
                return true;
            }

            ReleaseSuccessorLetCellsBehindOwnedArms(reaching);
            return false;
        }

        if (reaching.Any(ReturnsFunctionParameter))
        {
            RecordJoinRetainsParameter();
        }

        // A join normalized only for an arm consing onto the recursive result leaves an empty list
        // arm as it is: nil holds no reference.
        bool consingOnly = !reaching.Any(IsReferenceCountedJoinArm);
        foreach (JoinArm arm in reaching)
        {
            if (ConsesOntoOwnedSelfResult(arm, pruned))
            {
                NormalizeJoinArmStoreMovingTail(arm.Store!, (TypeRef.TList)pruned);
            }
            else if (!IsOwnedJoinArm(arm) && !(consingOnly && arm.Body is { } nil && IsEmptyListLiteral(nil)))
            {
                IrInst.StoreLocal store = arm.Store!;
                List<CopiedCellRetain> cellRetains = KeepRetainsOfJoinedArenaCells(store.Source);
                int storeIndex = NormalizeJoinArmStore(store, pruned, Environment.GetEnvironmentVariable("GRC_NO_FRESHARM") is null && arm.Body is { } body && ConstructsFreshCell(body));
                ReleaseRetainsBehindArmCopy(storeIndex, cellRetains);
                RecordJoinCopiedArenaCell(store.Source);
                NoteJoinCopiedCellsReachedThroughLet(store.Source);
                NoteClosureEnvironmentsOfJoinArm(store.Source, pruned);
                EmitSuccessorLetCellExitReleases(storeIndex, arm.Body);
            }
            else if (IsOwnedJoinArm(arm))
            {
                EmitSuccessorLetCellExitReleases(_inst.FindLastIndex(instruction => ReferenceEquals(instruction, arm.Store)), arm.Body);
            }
        }

        return true;
    }

    // A join only one arm of which reaches it, consing onto the function's own result, beside tail
    // self-calls (`if skip then go(n - 1) else f :: go(n - 1)`), where the loop does not build the
    // cell itself: a list of closures, or a head that is the loop's own parameter whole, beside arms
    // whose cells it does build (GRC_NO_SOLECONSOFANYELEMENT for any element but a closure). The
    // arm's cell is the only holder of the counted result it was consed onto. Left as it is, the join
    // around it saw an arm that is a choice, not a cons, and nothing released that result
    // (GRC_NO_SOLECONSBESIDETAILCALLS).
    private bool IsSoleConsBesideTailCalls(IReadOnlyList<JoinArm> arms, List<JoinArm> reaching, TypeRef pruned)
        => Environment.GetEnvironmentVariable("GRC_NO_SOLECONSBESIDETAILCALLS") is null
            && reaching.Count == 1
            && arms.Count > 1
            && pruned is TypeRef.TList list
            && (Prune(list.Element) is TypeRef.TFun || SoleConsOfAnyElementEnabled)
            && ConsesOntoOwnedSelfResult(reaching[0], pruned);

    private static bool SoleConsOfAnyElementEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_SOLECONSOFANYELEMENT") is null;

    // A byte buffer has the string's representation and its copy into a counted buffer: a join of
    // an owned counted buffer (a callee's normalized result) beside a borrowed one is normalized
    // like a string join, so the owned arm's reference is released through the join's owner.
    private static bool IsNormalizableBytesJoin(TypeRef type)
        => Environment.GetEnvironmentVariable("GRC_NO_BYTESJOIN") is null
            && type is TypeRef.TBytes;

    // A tuple of scalars only is placed in the arena like any scalar value, so its joins are left
    // alone, except in a function returning its passthrough parameter: that arm is copied into an
    // owned reference-counted tuple (NormalizeParameterPassthroughBranch), and the promised
    // reference-counted result would otherwise retain it a second time at the return. The arena
    // arms are copied too, so the join is owned on every arm and returned as it is.
    private bool IsPassthroughScalarJoinTuple(TypeRef type)
        => PassthroughScalarJoinTupleEnabled
            && type is TypeRef.TTuple tuple
            && _passthroughParameter is { } parameter
            && Prune(parameter.Type) is TypeRef.TTuple
            && IsPassthroughNormalizableParameterType(tuple);

    // A record holding a closure in such a function (`match ls(i) with | s :: _ -> Fn(call = ..) |
    // [] -> st`) is the same: the arm answering the parameter owns the copy made for it, the other
    // arm's record lies in the arena, and the return retained the join once more
    // (GRC_NO_PASSTHROUGHCLOSUREHOLDERJOIN).
    private bool IsPassthroughClosureHolderJoin(TypeRef type)
        => Environment.GetEnvironmentVariable("GRC_NO_PASSTHROUGHCLOSUREHOLDERJOIN") is null
            && type is TypeRef.TNamedType named
            && _passthroughParameter is { } parameter
            && Prune(parameter.Type) is TypeRef.TNamedType passed
            && ReferenceEquals(passed.Symbol, named.Symbol)
            && RequestsClosureHolderResult(named)
            && IsPassthroughNormalizableParameterType(named);

    private static bool PassthroughScalarJoinTupleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_PASSTHROUGHSCALARJOIN") is null;

    // A tuple join every element of which is a scalar or normalizes into an owned value: an arena
    // arm is copied into an owned tuple that retains each reference-counted element it keeps.
    private bool IsNormalizableJoinTuple(TypeRef type)
        => Environment.GetEnvironmentVariable("GRC_NO_TUPLEJOIN") is null
            && type is TypeRef.TTuple tuple
            && tuple.Elements.Any(element => !CanArenaReset(Prune(element)))
            && tuple.Elements.All(element => CanArenaReset(Prune(element)) || CanNormalizeIntoOwnedRuntimeValue(element));

    // An arm that builds its value itself (a cons, a literal, a constructor application): a
    // reference-counted value it hands on is fresh and its own, so it is kept rather than retained.
    private bool ConstructsFreshCell(Ashes.Frontend.Expr body)
    {
        while (body is Ashes.Frontend.Expr.Let let)
        {
            body = let.Body;
        }

        return body is Ashes.Frontend.Expr.Cons or Ashes.Frontend.Expr.TupleLit or Ashes.Frontend.Expr.ListLit { Elements.Count: > 0 }
            || IsConstructorExpression(body);
    }

    // An arm consing arena cells onto the function's own full recursive call: the call's result is
    // owned under the contract, held by the last cell or by the owned slot keeping it, so the arm's
    // value can own that reference although its first cells are in the arena.
    private bool ConsesOntoOwnedSelfResult(JoinArm arm, TypeRef pruned)
    {
        if (!ConsOntoSelfResultRuleEnabled
            || pruned is not TypeRef.TList list
            || !CanRuntimeManageTcoListElement(list.Element)
            || arm.Store is null
            || IsReferenceCountedJoinArm(arm)
            || arm.Body is not { } body
            || !_loweringFunctionLabels.TryPeek(out string? label))
        {
            return false;
        }

        while (body is Ashes.Frontend.Expr.Let let)
        {
            body = let.Body;
        }

        return IsConsChainOntoSelfCall(body, label);
    }

    // Copies such an arm's arena cells onto the heap and links the recursive result as their tail,
    // taking over the reference the last cell held, or the owned slot keeping it, instead of
    // retaining it.
    private void NormalizeJoinArmStoreMovingTail(IrInst.StoreLocal store, TypeRef.TList list)
    {
        int ownedSlot = ConsChainTailOwnedSlot(store.Source);
        List<IrInst> body = _inst;
        ArmCellHeadSlot? headSlot = TakeArmCellHeadSlot(store.Source);
        ReplaceJoinArmStore(store, source =>
        {
            int copied = EmitRuntimeManagedTcoListDeepCopyByCopy(source, list.Element, shareReferenceCountedSuffix: true, moveSharedSuffix: ownedSlot != -2, takenOverSlot: ownedSlot);
            NoteMovedTailJoinCopy(body, copied);
            _movedTailSourceCells.Add((body, store.Source));
            WriteArmCellHeadSlot(headSlot, store.Source, body);
            return copied;
        });
    }

    // The arena cells such copies were made of, by function body.
    private readonly List<(List<IrInst> Body, int Cell)> _movedTailSourceCells = [];

    // A cell consing a loop's own parameter whole (`known :: go(n - 1)(made)`) was built with a
    // reference to it, and the copy takes one of its own while the loop still holds the
    // parameter: the arena cell's was released by nothing (GRC_NO_MOVEDTAILCELLRETAINS).
    private TcoContext? WithdrawMovedTailCellRetains(TcoContext? tco)
    {
        List<int> cells = [.. _movedTailSourceCells.Where(moved => ReferenceEquals(moved.Body, _inst)).Select(moved => moved.Cell)];
        _movedTailSourceCells.RemoveAll(moved => ReferenceEquals(moved.Body, _inst));
        if (tco is null || Environment.GetEnvironmentVariable("GRC_NO_MOVEDTAILCELLRETAINS") is not null)
        {
            return tco;
        }

        foreach (int cell in cells)
        {
            WithdrawLoopParameterRetainsOfCopiedCells(cell, LoopParametersOf(tco));
        }

        return tco;
    }

    // An arm returning one of the function's own parameters as it is: a caller handing a fresh
    // argument to a callee whose result may be that argument transfers its reference to the result,
    // so a join that retained the parameter as well would leave one reference too many.
    private bool ReturnsFunctionParameter(JoinArm arm)
    {
        if (arm.Body is not { } body)
        {
            return false;
        }

        while (body is Ashes.Frontend.Expr.Let let)
        {
            body = let.Body;
        }

        return body is Ashes.Frontend.Expr.Var variable
            && Lookup(variable.Name) switch
            {
                Binding.Local local => local.Slot == 1 && _tcoCtx is null,
                Binding.Env => true,
                _ => false,
            };
    }

    // A join some arms of which never reach it (a tail self-call jumps back) holds whatever the arms
    // that do reach it hand over: reference-counted when every one of them does.
    private bool ReachingArmsAllReferenceCounted(IReadOnlyList<JoinArm> arms)
    {
        if (!GeneralRcEnabled || !arms.Any(IsOwnershipNeutralArm))
        {
            return false;
        }

        List<JoinArm> reaching = arms.Where(arm => !IsOwnershipNeutralArm(arm)).ToList();
        return reaching.Count > 0 && reaching.All(arm => IsReferenceCountedJoinArm(arm) || arm.JoinsRuntimeManaged);
    }

    // A join some arms of which never reach it, every one of the rest handing over a value it just
    // produced (a loop's exit building its result): the join's value is fresh and its own.
    private bool ReachingArmsAllNewlyProduced(IReadOnlyList<JoinArm> arms)
    {
        if (!GeneralRcEnabled || !arms.Any(IsOwnershipNeutralArm))
        {
            return false;
        }

        List<JoinArm> reaching = arms.Where(arm => !IsOwnershipNeutralArm(arm)).ToList();
        return reaching.Count > 0
            && reaching.All(arm => !BorrowsLoopParameter(arm) && arm.Store is { } store && (IsNewlyProducedRcTemp(store.Source) || IsRetainedPatternOwnerArm(arm)));
    }

    private static bool NilBesideFreshJoinRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_NILBESIDEFRESHJOIN") is null;

    // A reference-counted join whose every reaching arm is nil or a cell the arm just built on the
    // reference-counted heap onto the function's own recursive result is fresh: the cell is the
    // join's own, so the function's result takes it over instead of retaining it again. The result
    // the cell links to is then owned once, by the cell, which takes it over from the owned slot
    // keeping it instead of the slot releasing it at the return.
    private bool TryTakeOverNilBesideFreshCells(IReadOnlyList<JoinArm> arms)
    {
        if (!NilBesideFreshJoinRuleEnabled || !GeneralRcEnabled)
        {
            return false;
        }

        List<JoinArm> reaching = arms.Where(arm => !IsOwnershipNeutralArm(arm)).ToList();
        List<(IrInst.StoreLocal Store, int OwnedSlot)> takeOvers = [];
        foreach (JoinArm arm in reaching)
        {
            if (arm.Body is { } nil && IsEmptyListLiteral(nil))
            {
                continue;
            }

            if (!arm.Owned
                || BorrowsLoopParameter(arm)
                || arm.Store is not { } store
                || !IsNewlyProducedRcTemp(store.Source)
                || FreshCellRecursiveTailOwnedSlot(arm.Body, store) is not int ownedSlot)
            {
                return false;
            }

            takeOvers.Add((store, ownedSlot));
        }

        if (takeOvers.Count == 0)
        {
            return false;
        }

        foreach ((IrInst.StoreLocal store, int ownedSlot) in takeOvers)
        {
            int index = _inst.FindLastIndex(instruction => ReferenceEquals(instruction, store));
            int zeroTemp = NewTemp();
            _inst.InsertRange(index + 1, [new IrInst.LoadConstInt(zeroTemp, 0), new IrInst.StoreLocal(ownedSlot, zeroTemp)]);
            ShiftRecordedInstructionIndices(index, 2);
        }

        return true;
    }

    // The owned slot holding the recursive call result an arm's cell links to as its tail: the arm is
    // a cons onto the function's own recursive call, and the cell stores the slot's value as it is.
    private int? FreshCellRecursiveTailOwnedSlot(Ashes.Frontend.Expr? body, IrInst.StoreLocal store)
    {
        while (body is Ashes.Frontend.Expr.Let let)
        {
            body = let.Body;
        }

        if (body is not Ashes.Frontend.Expr.Cons cons || !IsRecursiveProducerTail(cons.Tail))
        {
            return null;
        }

        int index = _inst.FindLastIndex(instruction => ReferenceEquals(instruction, store));
        for (int i = index - 1; i >= 0; i--)
        {
            if (_inst[i] is IrInst.StoreMemOffset { OffsetBytes: 8 } tail && tail.BasePtr == store.Source)
            {
                return DefinitionOf(tail.Source) is IrInst.LoadLocal load && _generalRcOwnedSlots.Any(owned => owned.Slot == load.Slot)
                    ? load.Slot
                    : null;
            }
        }

        return null;
    }

    // An owned arm beside one borrowing a loop parameter: the join is reference-counted on every path
    // but owned on only some, so the borrowing arm takes a reference of its own. A loop parameter the
    // join hands to the next iteration is released as the predecessor at the back edge.
    private bool OwnedArmBesideBorrowedParameter(IReadOnlyList<JoinArm> reaching)
        => Environment.GetEnvironmentVariable("GRC_NO_OWNEDBESIDEBORROWED") is null
            && reaching.Any(IsOwnedJoinArm)
            && reaching.Any(BorrowsLoopParameter);

    // A match some arms of which never reach its join (a tail self-call jumps back), where the rest
    // are all reference-counted but one owns its value (a nested match already normalized) beside one
    // borrowing a loop parameter, is normalized rather than taken as reference-counted as it is: the
    // borrowing arm is retained, so the join owns its value on every path and the function's result
    // keeps it. Taken as it is, the join counted as borrowed and the result retained it again, so the
    // nested join's own reference was never released (`GRC_NO_OWNEDBESIDEBORROWEDREACHING`).
    private bool NormalizesOwnedArmBesideBorrowedReaching(IReadOnlyList<JoinArm> arms, TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_OWNEDBESIDEBORROWEDREACHING") is null
            && ReachingArmsAllReferenceCounted(arms)
            && OwnedArmBesideBorrowedParameter(arms.Where(arm => !IsOwnershipNeutralArm(arm)).ToList())
            && NormalizeMixedJoinArms(arms, resultType);

    // An arm that hands the join a reference-counted value: one it owns, or one a loop parameter owns.
    private bool IsReferenceCountedJoinArm(JoinArm arm)
        => IsOwnedValueArm(arm) || (BorrowsLoopParameter(arm) && !(arm.Store is { } store && IsMixedParameterJoin(store.Source)));

    // An arm whose value the join owns as it is: a reference of its own, not borrowed from a parameter.
    private bool IsOwnedJoinArm(JoinArm arm) => IsOwnedValueArm(arm) && !BorrowsLoopParameter(arm);

    // A nested join already normalized holds its own reference, whatever facts its reload carries.
    private bool IsOwnedValueArm(JoinArm arm)
        => arm.Owned || IsRetainedPatternOwnerArm(arm) || (arm.Store is { } store && IsNormalizedJoinTemp(store.Source));

    // A join every reaching arm of which hands over a reference of its own (a normalized join, a value
    // it just produced, nil, a nullary constructor) owns its value as the normalized joins do.
    private void RecordOwnedUniformJoin(int resultTemp, IReadOnlyList<JoinArm> arms)
    {
        List<JoinArm> reaching = arms.Where(arm => !IsOwnershipNeutralArm(arm)).ToList();
        if (reaching.Count > 0
            && reaching.Any(arm => arm.Store is { } owned && IsNormalizedJoinTemp(owned.Source))
            && reaching.All(arm =>
                (arm.Body is { } nil && IsEmptyListLiteral(nil))
                || IsImmortalNullaryArm(arm)
                || (!BorrowsLoopParameter(arm) && arm.Store is { } store
                    && (IsNormalizedJoinTemp(store.Source) || HandsOverNewlyProducedValue(arm, store)))))
        {
            RecordNormalizedJoinTemp(resultTemp);
        }

        if (reaching.Count > 0 && reaching.All(IsOwnedScopeResultArm))
        {
            RecordOwnedScopeJoinTemp(resultTemp);
        }

        RecordRetainedArmJoin(resultTemp, arms);
    }

    // A match whose arms return a part of the value matched (`byteLength(match pair(n) with | (s, _) ->
    // s)`) takes a reference to the part, and the value matched is released: the join's value is
    // nobody else's, so the read that consumes it releases it as it does any fresh value
    // (GRC_NO_OWNEDUNIFORMJOINFRESH).
    private bool OwnedUniformJoinIsFresh(int resultTemp, IReadOnlyList<JoinArm>? arms)
        => Environment.GetEnvironmentVariable("GRC_NO_OWNEDUNIFORMJOINFRESH") is null
            && arms is not null
            && IsOwnedScopeJoinTemp(resultTemp)
            && arms.Any(arm => arm.Store is { } store && IsRuntimeRetainTemp(store.Source));

    // The joins every reaching arm of which stores a retain it just took, even of a value a loop
    // parameter owns: the join holds a reference of its own, so a loop exit returning one releases
    // every parameter rather than transferring the one it equals.
    private readonly Dictionary<List<IrInst>, HashSet<int>> _retainedArmJoinTempsByBody =
        new(ReferenceEqualityComparer.Instance);

    private void RecordRetainedArmJoin(int resultTemp, IReadOnlyList<JoinArm> arms)
    {
        List<JoinArm> reaching = arms.Where(arm => !IsOwnershipNeutralArm(arm)).ToList();
        if (RetainedArmJoinRuleEnabled
            && reaching.Count > 0
            && reaching.All(arm => arm.Store is { } retained && (IsRuntimeRetainTemp(retained.Source) || HandsOverRetainedOwnerReference(arm, retained.Source))))
        {
            RecordRetainedArmJoinTemp(resultTemp);
        }
    }

    private void RecordRetainedArmJoinTemp(int temp)
    {
        if (!_retainedArmJoinTempsByBody.TryGetValue(_inst, out HashSet<int>? temps))
        {
            temps = [];
            _retainedArmJoinTempsByBody[_inst] = temps;
        }

        temps.Add(temp);
    }

    private bool IsRetainedArmJoinTemp(int temp)
        => _retainedArmJoinTempsByBody.TryGetValue(_inst, out HashSet<int>? temps) && temps.Contains(temp);

    private static bool RetainedArmJoinRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_RETAINEDARMJOIN") is null;

    private static bool NormalizedFreshJoinRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_NORMALIZEDFRESHJOIN") is null;

    // A normalized join every reaching arm of which now hands over a reference of its own: each arm
    // the normalization did not touch already owned one (a value it just produced, a retain it took),
    // and each arm it did was retained or copied right before its store. The join's value is then
    // fresh, so a consuming read releases it as it would have released each arm's value.
    private bool NormalizedArmsAllOwnTheirReference(IReadOnlyList<JoinArm> arms)
        => NormalizedFreshJoinRuleEnabled
            && arms.Where(arm => !IsOwnershipNeutralArm(arm))
                .All(arm => !IsOwnedJoinArm(arm) || IsOwnedScopeResultArm(arm));

    private static bool FreshUniformJoinRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_FRESHUNIFORMJOIN") is null;

    // An owned arm whose value it just produced (a tuple it built) holds a reference no slot of the
    // function owns, so the join takes it over as it takes a normalized join's.
    private bool HandsOverNewlyProducedValue(JoinArm arm, IrInst.StoreLocal store)
        => FreshUniformJoinRuleEnabled && arm.Owned && IsNewlyProducedRcTemp(store.Source);

    // An arm handing the join a reference of its own without borrowing from a loop parameter: nil, a
    // value it just produced on the reference-counted heap, a retain it took of a binding whose scope
    // releases its own reference, or a join that owns its value itself.
    private bool IsOwnedScopeResultArm(JoinArm arm)
        => (arm.Body is { } nil && IsEmptyListLiteral(nil))
            || IsImmortalNullaryArm(arm)
            || (!BorrowsLoopParameter(arm)
                && arm.Store is { } store
                && (IsNormalizedJoinTemp(store.Source)
                    || IsOwnedScopeJoinTemp(store.Source)
                    || IsNewlyProducedRcTemp(store.Source)
                    || IsRuntimeRetainTemp(store.Source)));

    // A nullary constructor built on the reference-counted heap is the immortal cell of its tag
    // (`| [] -> Unknown` beside an arm returning a normalized join): like nil it holds no reference,
    // so it leaves the join owned (GRC_NO_NULLARYBESIDENORMALIZED).
    private bool IsImmortalNullaryArm(JoinArm arm)
        => Environment.GetEnvironmentVariable("GRC_NO_NULLARYBESIDENORMALIZED") is null
            && arm.Store is { } store
            && IsFreshNullaryConstructor(store.Source);

    private bool IsRuntimeRetainTemp(int temp)
        => _tempOwnershipFacts.TryGetValue(temp, out LoweredTempOwnershipFact? fact)
            && fact.Representation == LoweredTempRepresentation.RuntimeRc
            && fact.Producer == LoweredTempProducerKind.RcDup;

    // The joins whose every arm hands over a reference of its own: a scope replacing such a join
    // with its arena copy releases the join (MaterializeScopeResultViews), and a loop exit returning
    // one releases every parameter rather than transferring the one it equals.
    private readonly Dictionary<List<IrInst>, HashSet<int>> _ownedScopeJoinTempsByBody =
        new(ReferenceEqualityComparer.Instance);

    private void RecordOwnedScopeJoinTemp(int temp)
    {
        if (!_ownedScopeJoinTempsByBody.TryGetValue(_inst, out HashSet<int>? temps))
        {
            temps = [];
            _ownedScopeJoinTempsByBody[_inst] = temps;
        }

        temps.Add(temp);
    }

    private bool IsOwnedScopeJoinTemp(int temp)
        => _ownedScopeJoinTempsByBody.TryGetValue(_inst, out HashSet<int>? temps) && temps.Contains(temp);

    // The joins normalized in each function (temps are numbered per function): each holds its own
    // reference, so a loop exit returning one releases every parameter rather than transferring one.
    private readonly Dictionary<List<IrInst>, HashSet<int>> _normalizedJoinTempsByBody =
        new(ReferenceEqualityComparer.Instance);

    private void RecordNormalizedJoinTemp(int temp)
    {
        if (!_normalizedJoinTempsByBody.TryGetValue(_inst, out HashSet<int>? temps))
        {
            temps = [];
            _normalizedJoinTempsByBody[_inst] = temps;
        }

        temps.Add(temp);
    }

    private bool IsNormalizedJoinTemp(int temp)
        => _normalizedJoinTempsByBody.TryGetValue(_inst, out HashSet<int>? temps) && temps.Contains(temp);

    // The values that never reach their join (a tail self-call's back edge jumps away), and joins of
    // nothing else: they decide nothing about the join's ownership.
    private readonly Dictionary<List<IrInst>, HashSet<int>> _ownershipNeutralTempsByBody =
        new(ReferenceEqualityComparer.Instance);

    private void RecordOwnershipNeutralTemp(int temp)
    {
        if (!_ownershipNeutralTempsByBody.TryGetValue(_inst, out HashSet<int>? temps))
        {
            temps = [];
            _ownershipNeutralTempsByBody[_inst] = temps;
        }

        temps.Add(temp);
    }

    private bool IsOwnershipNeutralTemp(int temp)
        => _ownershipNeutralTempsByBody.TryGetValue(_inst, out HashSet<int>? temps) && temps.Contains(temp);

    private bool IsOwnershipNeutralArm(JoinArm arm)
        => Prune(arm.Type) is TypeRef.TNever || (arm.Store is { } store && IsOwnershipNeutralTemp(store.Source));

    // Joins that are reference-counted only through an arm a loop parameter owns (the parameter, or a
    // part of it): the join borrows from the parameter, so it is never taken as an owned arm.
    private readonly Dictionary<List<IrInst>, HashSet<int>> _parameterBorrowingJoinTempsByBody =
        new(ReferenceEqualityComparer.Instance);

    // A branch returning a pattern binding of a loop parameter retains it before the binding's scope
    // releases it: the arm hands the join a reference of its own, not one the parameter owns.
    private readonly Dictionary<List<IrInst>, HashSet<int>> _retainedPatternOwnerArmTempsByBody =
        new(ReferenceEqualityComparer.Instance);

    private void RecordRetainedPatternOwnerArmTemp(int temp)
    {
        if (!_retainedPatternOwnerArmTempsByBody.TryGetValue(_inst, out HashSet<int>? temps))
        {
            temps = [];
            _retainedPatternOwnerArmTempsByBody[_inst] = temps;
        }

        temps.Add(temp);
    }

    private bool IsRetainedPatternOwnerArm(JoinArm arm)
        => arm.Store is { } store
            && ((_retainedPatternOwnerArmTempsByBody.TryGetValue(_inst, out HashSet<int>? temps)
                    && temps.Contains(store.Source))
                || IsResolvedDeferredPatternOwnerArmTemp(store.Source));

    // A branch returning a pattern binding lowered while the binding's type was still unresolved
    // (a generic walk whose element type a later arm fixes) hands the join a reference or a copy of
    // it (TransferDeferredPatternOwnerResult). Whether that is a reference of its own is read when
    // the join is completed, after every arm has been lowered: it is one once the binding's type has
    // resolved to a string, which its owner protects whatever the loop parameter's placement
    // (FinalizePerceusPatternBindingOwners) and whose copy is the one the branch emits. The
    // parameter's own placement is not read here, since it may still be revised before the owner is
    // finalized.
    private readonly Dictionary<List<IrInst>, Dictionary<int, OwnershipInfo>> _deferredPatternOwnerArmTempsByBody =
        new(ReferenceEqualityComparer.Instance);

    private void RecordDeferredPatternOwnerArmTemp(int temp, OwnershipInfo owner)
    {
        if (!_deferredPatternOwnerArmTempsByBody.TryGetValue(_inst, out Dictionary<int, OwnershipInfo>? temps))
        {
            temps = [];
            _deferredPatternOwnerArmTempsByBody[_inst] = temps;
        }

        temps[temp] = owner;
    }

    private bool IsResolvedDeferredPatternOwnerArmTemp(int temp)
        => _deferredPatternOwnerArmTempsByBody.TryGetValue(_inst, out Dictionary<int, OwnershipInfo>? temps)
            && temps.TryGetValue(temp, out OwnershipInfo? owner)
            && owner.Type is { } bindingType
            && Prune(bindingType) is TypeRef.TStr;

    // Nil joins as a reference-counted list too, but it owns nothing and borrows from nothing. A
    // nested join normalized in place borrowed from a parameter before its arms were retained, and
    // holds its own reference since, as does an arm that retained the pattern binding it returns.
    private bool BorrowsLoopParameter(JoinArm arm)
        => (arm.JoinsRuntimeManaged && !(arm.Body is { } body && IsEmptyListLiteral(body)) && !IsRetainedPatternOwnerArm(arm))
            || (arm.Store is { } store
                && !IsNormalizedJoinTemp(store.Source)
                && _parameterBorrowingJoinTempsByBody.TryGetValue(_inst, out HashSet<int>? temps)
                && temps.Contains(store.Source));

    // A join answering a loop parameter on some arm (`if i > 5 then acc else loop(..)`) borrows it, and
    // so does the reload of the join where the scope of a let around it closes. Without the note the
    // enclosing join took the reload for a value of its own beside another exit that had retained
    // the parameter, and the return released the parameter the loop had just answered
    // (GRC_NO_RELOADEDPARAMETERBORROW).
    private void RecordParameterBorrowOfReload(int target, int source)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_RELOADEDPARAMETERBORROW") is null
            && !IsNormalizedJoinTemp(source)
            && _parameterBorrowingJoinTempsByBody.TryGetValue(_inst, out HashSet<int>? temps)
            && temps.Contains(source))
        {
            temps.Add(target);
            if (IsMixedParameterJoin(source))
            {
                AddMixedParameterJoin(target);
            }
        }
    }

    // A join all of whose arms are neutral is neutral itself; one with an arm borrowing from a loop
    // parameter borrows from it too.
    private void RecordNeutralJoin(int resultTemp, IReadOnlyList<JoinArm> arms)
    {
        if (arms.Count > 0 && arms.All(IsOwnershipNeutralArm))
        {
            RecordOwnershipNeutralTemp(resultTemp);
        }

        NoteMixedParameterJoin(resultTemp, arms);
        if (arms.Any(arm => !IsOwnershipNeutralArm(arm) && BorrowsLoopParameter(arm)))
        {
            if (!_parameterBorrowingJoinTempsByBody.TryGetValue(_inst, out HashSet<int>? temps))
            {
                temps = [];
                _parameterBorrowingJoinTempsByBody[_inst] = temps;
            }

            temps.Add(resultTemp);
        }
    }

    // A match arm whose value is a reference-counted cell it built itself.
    private bool IsFreshJoinArm(MatchArmResultOwnership arm, Ashes.Frontend.Expr body)
    {
        if (arm.NewlyProduced)
        {
            return true;
        }

        while (body is Ashes.Frontend.Expr.Let let)
        {
            body = let.Body;
        }

        return arm.RuntimeManaged
            && (body is Ashes.Frontend.Expr.Cons or Ashes.Frontend.Expr.TupleLit or Ashes.Frontend.Expr.ListLit { Elements.Count: > 0 }
                || IsConstructorExpression(body));
    }

    private static bool IsEmptyListLiteral(Ashes.Frontend.Expr expression)
    {
        while (expression is Ashes.Frontend.Expr.Let let)
        {
            expression = let.Body;
        }

        return expression is Ashes.Frontend.Expr.ListLit { Elements.Count: 0 };
    }

    /// <summary>
    /// A constructor that would build an arena cell around a fresh reference-counted value (a call's
    /// owned result stored straight into a field) leaves that value unreleased: the arena cell never
    /// releases what it holds. Such a cell is built on the reference-counted heap instead, owning
    /// the fresh value outright and a reference of its own to every other heap field (retained, or
    /// copied from the arena). Owned bindings and loop-parameter reads keep the retains the
    /// constructor's own preparation gives them. Returns true when the cell is placed there.
    /// </summary>
    private bool PlaceConstructorOwningFreshChild(
        IReadOnlyList<Ashes.Frontend.Expr> arguments,
        List<int> argumentTemps,
        IReadOnlyList<TypeRef> argumentTypes,
        TypeRef.TNamedType resultType)
    {
        if (!GeneralRcEnabled || Environment.GetEnvironmentVariable("GRC_NO_CTORFRESH") is not null)
        {
            return false;
        }

        // A type argument no field of this cell mentions (the error type of an `Ok`) may be
        // unresolved while the cell is built, though the cell's own layout is not: its fresh
        // children go to owned slots, as the contract's types do, and the return decides whether
        // the result is normalized and the slots released.
        if (ContainsUnresolvedLayoutType(resultType, []))
        {
            if (OnlyFieldlessTypeArgumentsUnresolved(resultType, argumentTypes))
            {
                HandFreshConstructorChildrenToOwnedSlots(arguments, argumentTemps, argumentTypes);
            }

            return false;
        }

        // A value of the contract's own types is passed borrowed, and a callee may store it into an
        // arena cell without a reference of its own, relying on the caller's: its cell stays in the
        // arena, and a fresh child's reference goes to an owned slot the function releases (after
        // its result, normalized at the return, has taken a reference of its own).
        if (IsGeneralRcValueType(resultType) || !CanNormalizeIntoOwnedRuntimeValue(resultType))
        {
            HandFreshConstructorChildrenToOwnedSlots(arguments, argumentTemps, argumentTypes, resultType);
            return false;
        }

        bool anyFresh = false;
        for (int i = 0; i < arguments.Count; i++)
        {
            TypeRef fieldType = Prune(argumentTypes[i]);
            if (CanArenaReset(fieldType))
            {
                continue;
            }

            // A fresh value is handed over as it is and a prepared one keeps its own retain; every
            // other heap field is normalized into the cell and must be expressible there.
            bool fresh = IsFreshOwnedConstructorArgument(arguments[i], argumentTemps[i]);
            anyFresh |= fresh || HoldsReferenceTakenForCell(arguments[i], argumentTemps[i]);
            if (!fresh
                && !IsPreparedConstructorArgument(arguments[i], fieldType)
                && (ContainsUnresolvedLayoutType(fieldType, [])
                    || !(CanNormalizeIntoOwnedRuntimeValue(fieldType) || IsGeneralRcValueType(fieldType))))
            {
                return false;
            }
        }

        if (anyFresh)
        {
            NormalizePlacedConstructorFields(arguments, argumentTemps, argumentTypes);
        }

        return anyFresh || KeepMatchedPartsOfLoopResultNestedCell(arguments, argumentTemps, argumentTypes);
    }

    // Whether a heap constructor cell is placed on the reference-counted heap to own the fresh
    // values among its fields.
    private bool PlacesCellOwningFreshChildren(
        IReadOnlyList<Ashes.Frontend.Expr> arguments,
        List<int> argumentTemps,
        IReadOnlyList<TypeRef> argumentTypes,
        TypeRef resultType,
        bool stackAllocate)
        => !stackAllocate
            && resultType is TypeRef.TNamedType placedType
            && (PlaceRecursiveCellOwningFreshChildren(arguments, argumentTemps, argumentTypes, placedType)
                || PlaceConstructorOwningFreshChild(arguments, argumentTemps, argumentTypes, placedType));

    // A stack cell (an immediately destructured constructor) is never released, so a fresh
    // reference-counted field stored in it would have no owner once the match binds it borrowed:
    // such a cell is built on the heap instead, where the match and the cell's drop own the field.
    private bool StackCellWouldHoldFreshCountedField(
        IReadOnlyList<Ashes.Frontend.Expr> arguments,
        List<int> argumentTemps,
        IReadOnlyList<TypeRef> argumentTypes)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_STACKCELLFRESHFIELD") is not null)
        {
            return false;
        }

        for (int i = 0; i < arguments.Count; i++)
        {
            if (!CanArenaReset(Prune(argumentTypes[i]))
                && IsFreshOwnedConstructorArgument(arguments[i], argumentTemps[i]))
            {
                return true;
            }
        }

        return false;
    }

    private static bool RecursiveCellFreshChildRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_RECURSIVECELLFRESHCHILD") is null;

    // A loop parameter read (`Cons(n)(acc)` in `build n acc`) may hold an arena value its caller
    // passed, the arena `Nil` of `build(5)(Nil)` included: a reference-counted cell must not point
    // at it, and the loop's result would be read through a closure call that expects an arena value.
    // Such a cell stays in the arena unless the parameter is known to be reference-counted.
    private bool ReadsLoopParameterOfUnknownPlacement(Ashes.Frontend.Expr argument, TypeRef fieldType)
        => Environment.GetEnvironmentVariable("GRC_NO_RECURSIVECELLLOOPPARAM") is null
            && !(argument is Ashes.Frontend.Expr.Var variable
                && LookupOwnedValue(variable.Name) is { RuntimeManaged: true, IsDropped: false, PerceusPatternOwner: false })
            && TryResolveTcoParameterRead(argument, fieldType, out _) is not null;

    // A cell of a self-recursive variant outside the contract's types (`Node(mk(n))(n + 4)(Leaf)`)
    // whose heap fields are each a call's fresh reference-counted result, an owned reference-counted
    // binding (which the constructor's preparation moves or retains), or a nullary constructor:
    // no normalization at the return can own such a cell, so in the arena it would keep the fresh
    // children past every release. It is built on the reference-counted heap instead, owning each
    // fresh child outright, with each nullary field allocated there beside them. The function's
    // result is then a reference-counted tree its caller releases whole.
    private bool PlaceRecursiveCellOwningFreshChildren(
        IReadOnlyList<Ashes.Frontend.Expr> arguments,
        List<int> argumentTemps,
        IReadOnlyList<TypeRef> argumentTypes,
        TypeRef.TNamedType resultType)
    {
        if (!GeneralRcEnabled
            || !RecursiveCellFreshChildRuleEnabled
            || IsGeneralRcValueType(resultType)
            || !CanRuntimeManageRecursiveCopyAdt(resultType))
        {
            return false;
        }

        bool anyFresh = false;
        List<(int Index, ConstructorSymbol Constructor)> nullaryFields = [];
        for (int i = 0; i < arguments.Count; i++)
        {
            if (CanArenaReset(Prune(argumentTypes[i])))
            {
                continue;
            }

            if (ReadsLoopParameterOfUnknownPlacement(arguments[i], Prune(argumentTypes[i])))
            {
                return false;
            }

            if (IsFreshOwnedConstructorArgument(arguments[i], argumentTemps[i])
                || IsPreparedConstructorArgument(arguments[i], Prune(argumentTypes[i])))
            {
                anyFresh = true;
            }
            else if (IsTopCellFreshAdtConstruction(arguments[i], out ConstructorSymbol? nullary, out _, out _)
                && nullary is { Arity: 0 })
            {
                nullaryFields.Add((i, nullary));
            }
            else
            {
                return false;
            }
        }

        if (!anyFresh)
        {
            return false;
        }

        foreach ((int index, ConstructorSymbol constructor) in nullaryFields)
        {
            int cellTemp = NewTemp();
            Emit(new IrInst.AllocAdt(cellTemp, GetConstructorTag(constructor), 0, RuntimeManaged: true, Tagless: IsTaglessConstructor(constructor)));
            MarkRuntimeManagedTemp(cellTemp);
            argumentTemps[index] = cellTemp;
        }

        return true;
    }

    // The reference a cell placed on the reference-counted heap takes to each heap field that holds
    // none of its own yet: a retain of a counted value, a copy of an arena one.
    private void NormalizePlacedConstructorFields(
        IReadOnlyList<Ashes.Frontend.Expr> arguments,
        List<int> argumentTemps,
        IReadOnlyList<TypeRef> argumentTypes)
    {
        for (int i = 0; i < arguments.Count; i++)
        {
            TypeRef fieldType = Prune(argumentTypes[i]);
            if (CanArenaReset(fieldType)
                || IsFreshOwnedConstructorArgument(arguments[i], argumentTemps[i])
                || IsPreparedConstructorArgument(arguments[i], fieldType)
                || IsRetainTakenForCell(argumentTemps[i]))
            {
                continue;
            }

            int normalizedTemp = EmitRuntimeManagedTcoDeepCopy(WithdrawPatternOwnerMarker(argumentTemps[i]), fieldType);
            MarkRuntimeManagedTemp(normalizedTemp);
            argumentTemps[i] = normalizedTemp;
        }
    }

    // Whether every unresolved type argument of a cell's type is a variable none of its fields'
    // types mention.
    private bool OnlyFieldlessTypeArgumentsUnresolved(TypeRef.TNamedType resultType, IReadOnlyList<TypeRef> argumentTypes)
        => Environment.GetEnvironmentVariable("GRC_NO_CTORFIELDLESS") is null
            && resultType.TypeArgs.All(argument =>
                !ContainsUnresolvedLayoutType(argument, [])
                || (Prune(argument) is TypeRef.TVar variable
                    && !argumentTypes.Any(fieldType => Occurs(variable.Id, fieldType) || ContainsUnresolvedLayoutType(fieldType, []))));

    private void HandFreshConstructorChildrenToOwnedSlots(
        IReadOnlyList<Ashes.Frontend.Expr> arguments,
        IReadOnlyList<int> argumentTemps,
        IReadOnlyList<TypeRef> argumentTypes,
        TypeRef? cellType = null)
    {
        ReplacedCellEntry? replaced = cellType is null ? null : ReplacedCellEntryOf(cellType, arguments);
        for (int i = 0; i < arguments.Count; i++)
        {
            TypeRef fieldType = Prune(argumentTypes[i]);
            if (CanArenaReset(fieldType) || ContainsUnresolvedLayoutType(fieldType, []))
            {
                continue;
            }

            if (IsArenaCellPatternOwnerMarker(argumentTemps[i]) && (IsBorrowedRetainableParameterType(fieldType) || IsClosureFieldOfLoopExitCell(fieldType)))
            {
                HandArenaCellMarkerToOwnedSlot(argumentTemps[i], fieldType);
                NoteLoopExitCellFieldSlot(cellType, _generalRcOwnedSlots[^1]);
                if (Environment.GetEnvironmentVariable("GRC_NO_CTORMARKERSKIP") is null)
                {
                    // The slot releases the promoted retain, so a release of the cell's children
                    // (a successor's copy dropping the source it copied) skips this field too.
                    _ownedSlotConstructorArguments.Add(arguments[i]);
                }

                continue;
            }

            if (!(IsFreshOwnedConstructorArgument(arguments[i], argumentTemps[i])
                || IsArenaCellRetainHandedToSlot(argumentTemps[i])
                || IsRetainedFieldOfReplacedCell(replaced, arguments, i, argumentTemps[i])))
            {
                continue;
            }

            int ownedSlot = NewLocal();
            int predecessorSlot = SaveReplacedCellField(replaced, ownedSlot, fieldType);
            if (_inCoroutineBody && replaced is not null && arguments[i] is Ashes.Frontend.Expr.Var)
            {
                KeepReplacedCellFieldOfTaskLoop(ownedSlot, fieldType, argumentTemps[i], cellType);
            }
            else
            {
                KeepFreshFieldLeftToSuccessor(ownedSlot, predecessorSlot, fieldType, argumentTemps[i], cellType);
            }

            Emit(new IrInst.StoreLocal(ownedSlot, argumentTemps[i]));
            GeneralRcOwnedSlot freshFieldSlot = RegisterGeneralRcOwnedSlot(ownedSlot, fieldType);
            NoteReplacedCellPredecessor(replaced, predecessorSlot, ownedSlot, fieldType);
            NoteLoopExitCellFieldSlot(cellType, freshFieldSlot);
            NoteFreshFieldOwnedSlot(freshFieldSlot, arguments[i]);
            NoteFreshFieldHandOverSlot(freshFieldSlot);
            NoteSlotHeldFieldValue(argumentTemps[i]);
            WithdrawTransferDuplicatedChild(argumentTemps[i]);
            _ownedSlotConstructorArguments.Add(arguments[i]);
        }
    }

    // A pattern owner's duplicate taken for an arena cell is still a marker while the cell is built
    // (the `Some(head)` of a loop that walked a list normalized at its entry); once the owner is
    // placed it becomes a real retain the arena cell holds with nothing to release it. The marker
    // goes to an owned slot that holds zero until SettleHandedOverMarkerSlots sees it promoted.
    private bool IsArenaCellPatternOwnerMarker(int temp)
        => Environment.GetEnvironmentVariable("GRC_NO_CTORMARKERSLOT") is null
            && FindLastInstruction(instruction => instruction switch
            {
                IrInst.RcDup duplicate => duplicate.Target == temp,
                IrInst.LoadLocal load => load.Target == temp,
                _ => false,
            }) is int index and >= 0
            && _inst[index] is IrInst.RcDup { RuntimeManaged: false };

    private void HandArenaCellMarkerToOwnedSlot(int markerTemp, TypeRef fieldType)
    {
        int ownedSlot = NewLocal();
        KeepPromotedMarkerLeftToSuccessor(ownedSlot, fieldType, markerTemp);
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreLocal(ownedSlot, zeroTemp));
        _handedOverMarkerSlots.Add(new HandedOverMarkerSlot(_inst, markerTemp, ownedSlot, zeroTemp));
        RegisterGeneralRcOwnedSlot(ownedSlot, fieldType);
    }

    // A real retain taken for the arena cell (a let-bound owned value the cell keeps) is the arena's
    // to hold with nothing to release it, as a fresh value is: it goes to an owned slot the same way.
    private bool IsArenaCellRetainHandedToSlot(int temp)
        => Environment.GetEnvironmentVariable("GRC_NO_CTORRETAINSLOT") is null && IsRetainTakenForCell(temp);

    // The constructor arguments whose fresh value went to an owned slot rather than to the arena cell
    // storing it: the slot releases the value, so a release of the cell's children skips that field.
    private readonly HashSet<Ashes.Frontend.Expr> _ownedSlotConstructorArguments =
        new(ReferenceEqualityComparer.Instance);

    // A record update builds its cell in the arena, which never releases what it holds: a fresh
    // reference-counted value stored into an updated field goes to an owned slot, as a constructor's does.
    private void HandFreshRecordUpdateChildToOwnedSlot(Ashes.Frontend.Expr update, int temp, TypeRef fieldType, TypeRef.TNamedType recordType)
    {
        // The same records whose constructor hands its fresh children over: any other record's
        // children are owned by the placement that builds it on the reference-counted heap.
        if (GeneralRcEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_RECUPDFRESH") is null
            && !ContainsUnresolvedLayoutType(recordType, [])
            && (IsGeneralRcValueType(recordType) || !CanNormalizeIntoOwnedRuntimeValue(recordType)))
        {
            HandFreshConstructorChildrenToOwnedSlots([update], [temp], [fieldType]);
        }
    }

    // A value produced by the argument expression itself (not read from a binding) that is owned on
    // the reference-counted heap.
    private bool IsFreshOwnedConstructorArgument(Ashes.Frontend.Expr argument, int temp)
    {
        while (argument is Ashes.Frontend.Expr.Let let)
        {
            argument = let.Body;
        }

        return argument is not (Ashes.Frontend.Expr.Var or Ashes.Frontend.Expr.QualifiedVar)
            && IsRuntimeManagedResultTemp(temp)
            && !IsOwnershipNeutralTemp(temp);
    }

    // An argument holding a reference taken for the cell under construction.
    private bool HoldsReferenceTakenForCell(Ashes.Frontend.Expr argument, int temp)
        => IsRetainedTailPatternOwner(argument) || IsRetainTakenForCell(temp);

    // A loop's result built in tail position around a binding matched out of a reference-counted
    // loop parameter: the constructor retains the binding (the loop releases its parameters at the
    // exit), and only a reference-counted cell releases that retain.
    private bool IsRetainedTailPatternOwner(Ashes.Frontend.Expr argument)
        => Environment.GetEnvironmentVariable("GRC_NO_CTORTAILOWNER") is null
            && _tcoCtx is { InTailPosition: true } loop
            && argument is Ashes.Frontend.Expr.Var variable
            && LookupOwnedValue(variable.Name) is { PerceusPatternOwner: true, IsDropped: false } owner
            && loop.IsRuntimeManagedSlot(owner.PerceusRootParameterSlot);

    // A reference the preparation of a constructor argument took for the cell (a real retain of an
    // owned value the cell keeps), outside a loop's successor: an arena cell would hold it with
    // nothing to release it. A successor's back edge, written in place or bound by a `let` the self
    // call passes on, balances the retains its own cells hold.
    // A cell built as the argument of a call inside a successor (`step(tail)(add(Cell(parts))(acc))`)
    // is not one of the successor's cells: the call's result is, holding references of its own to
    // whatever of the cell it keeps. The back edge balances nothing the cell holds, so a retain
    // taken for it places it on the reference-counted heap, where the call takes it over or the
    // caller releases it after the call, as it does outside a loop (GRC_NO_NESTEDCALLCELLRETAIN).
    private bool _loweringCallArgumentInsideSuccessor;

    private bool IsCellOfNestedCallArgument
        => _loweringCallArgumentInsideSuccessor
            && Environment.GetEnvironmentVariable("GRC_NO_NESTEDCALLCELLRETAIN") is null;

    private bool IsRetainTakenForCell(int temp)
        => Environment.GetEnvironmentVariable("GRC_NO_CTORRETAIN") is null
            && !(_tcoCtx is { } loop
                && !IsCellOfNestedCallArgument
                && !IsSuccessorLetCellRetain(temp)
                && (_tcoArgumentDestination is { } destination && ReferenceEquals(destination.Loop, loop)
                    || ReferenceEquals(_arenaSuccessorLetLoop, loop)))
            && FindLastInstruction(instruction => instruction switch
            {
                IrInst.RcDup duplicate => duplicate.Target == temp,
                IrInst.LoadLocal load => load.Target == temp,
                _ => false,
            }) is int index and >= 0
            && _inst[index] is IrInst.RcDup { RuntimeManaged: true };

    // The pattern-owner duplicate an argument took for an arena cell becomes a plain read when the
    // cell is placed on the reference-counted heap instead: the normalization of the value the
    // duplicate read takes the cell's reference, whatever the owner's root parameter is finally
    // placed as. Answers the value to normalize.
    private int WithdrawPatternOwnerMarker(int temp)
    {
        int index = FindLastInstruction(instruction => instruction is IrInst.RcDup duplicate && duplicate.Target == temp);
        if (index < 0 || _inst[index] is not IrInst.RcDup { RuntimeManaged: false } marker)
        {
            return temp;
        }

        TurnOwnerDuplicateIntoBorrow(index, marker);
        return marker.SourceTemp;
    }

    // An argument the constructor's preparation retains itself: an owned reference-counted binding,
    // or a read of a loop parameter.
    private bool IsPreparedConstructorArgument(Ashes.Frontend.Expr argument, TypeRef fieldType)
        => (argument is Ashes.Frontend.Expr.Var variable
                && LookupOwnedValue(variable.Name) is { RuntimeManaged: true, IsDropped: false, PerceusPatternOwner: false })
            || TryResolveTcoParameterRead(argument, fieldType, out _) is not null;

    // A tuple beside an element of unresolved layout (a generic value) stays in the arena, where
    // nothing releases what it holds. An arena tuple never holds the only reference to a
    // reference-counted value: such an element is copied into the arena beside it, a fresh one is
    // released after the copy, and none is retained for the tuple. Returns the elements copied.
    // A tuple kept in the arena by a sibling the reference-counted heap cannot take (a borrowed
    // tuple parameter) is in the same place beside a reference-counted element: that element alone
    // is copied, so the sibling is not.
    private bool[] DemoteElementsBesideAbstractSibling(
        List<LoweredValue> elements,
        bool runtimeManaged,
        List<(int Temp, TypeRef Type)>? deferredReleases = null,
        bool destructuredScrutinee = false,
        Ashes.Frontend.Expr.TupleLit? tuple = null)
    {
        bool[] demoted = new bool[elements.Count];
        if (runtimeManaged
            || !GeneralRcEnabled
            || Environment.GetEnvironmentVariable("GRC_NO_DEMOTE") is not null)
        {
            return demoted;
        }

        bool besideAbstract = elements.Exists(element => ContainsUnresolvedLayoutType(Prune(element.Type), []));
        bool besideArenaOnly = !besideAbstract && DemotesBesideArenaOnlySibling && HoldsReferenceCountedElement(elements);
        if (!besideAbstract && !besideArenaOnly)
        {
            return demoted;
        }

        for (int i = 0; i < elements.Count; i++)
        {
            TypeRef type = Prune(elements[i].Type);
            if ((besideArenaOnly && !IsDemotedBesideArenaOnlySibling(elements[i].Ownership.Representation, destructuredScrutinee))
                || CanArenaReset(type)
                || type is TypeRef.TFun
                || ContainsUnresolvedLayoutType(type, [])
                || !IsGeneralRcAdmissible(type)
                || IsGeneralRcValueType(type))
            {
                continue;
            }

            bool keepsReference = besideArenaOnly && KeepsUnknownElementByReference(elements[i].Ownership.Representation, type);
            int sourceTemp = NeutralizeAggregateDuplicate(elements[i].Temp);
            bool releasesSource = IsNewlyProducedRcTemp(sourceTemp);
            bool defersRelease = releasesSource && deferredReleases is not null && !keepsReference && EmitDeepCopyIsComplete(type);
            int copiedTemp = EmitArenaCopyOfReferenceCounted(sourceTemp, type, releasesSource && !defersRelease, keepsReference: keepsReference);
            HandArenaTupleReferenceToOwnedSlot(copiedTemp, type, keepsReference, tuple, i);
            if (defersRelease)
            {
                deferredReleases!.Add((sourceTemp, type));
            }

            elements[i] = CreateLoweredValue(copiedTemp, type);
            demoted[i] = true;
        }

        return demoted;
    }

    private static bool DemotesBesideArenaOnlySibling
        => Environment.GetEnvironmentVariable("GRC_NO_DEMOTEBESIDEARENA") is null;

    // Beside an arena-only sibling, an element whose representation is not known when the tuple is
    // built (a field read of a counted parameter, or a choice between that read and a literal) may
    // be a borrowed reference-counted value: stored as it is, the tuple outlives the owner that
    // frees it. The tuple takes a reference of its own when the value is reference counted, tested
    // at runtime, and uses an arena value as it is. Nothing releases that reference, but a copy
    // instead costs the value's whole size per tuple, quadratic when the value grows with the loop
    // (GRC_NO_DEMOTEUNKNOWNBESIDEARENA).
    //
    // A string or a byte block is one cell, copied at once and no larger for the loop walking a
    // list: it is copied into the arena, where the tuple owns nothing (GRC_NO_DEMOTEFLATUNKNOWNCOPY).
    //
    // A value of a type with no list and no recursive type has a copy of bounded size, which no
    // loop makes grow: it is copied too (a scrutinee tuple pairing a call result with a
    // `(Bool, Bool)` parameter kept one reference to the parameter per match,
    // GRC_NO_DEMOTEBOUNDEDUNKNOWNCOPY).
    private static bool IsDemotedBesideArenaOnlySibling(LoweredTempRepresentation representation, bool destructuredScrutinee)
        => representation == LoweredTempRepresentation.RuntimeRc
            || (representation == LoweredTempRepresentation.Unknown
                && !destructuredScrutinee
                && Environment.GetEnvironmentVariable("GRC_NO_DEMOTEUNKNOWNBESIDEARENA") is null);

    private bool KeepsUnknownElementByReference(LoweredTempRepresentation representation, TypeRef type)
        => representation == LoweredTempRepresentation.Unknown
            && !(type is TypeRef.TStr or TypeRef.TBytes
                && Environment.GetEnvironmentVariable("GRC_NO_DEMOTEFLATUNKNOWNCOPY") is null)
            && !(Environment.GetEnvironmentVariable("GRC_NO_DEMOTEBOUNDEDUNKNOWNCOPY") is null
                && HasBoundedCopy(type, []));

    // A pattern-owner duplicate turned into a borrow is none from then on. Still listed as one the
    // aggregate holds, it was released behind the aggregate's counted copy, a release without a
    // retain: the pair `y` of `((s + "!", 1), y) :: zip(xr)(yr)` was freed while the list it came
    // from held it (GRC_NO_NEUTRALIZEDOWNERDUP).
    private void TurnOwnerDuplicateIntoBorrow(int index, IrInst.RcDup marker)
    {
        _inst[index] = new IrInst.Borrow(marker.Target, marker.SourceTemp) { Location = marker.Location };
        if (Environment.GetEnvironmentVariable("GRC_NO_NEUTRALIZEDOWNERDUP") is null)
        {
            PatternOwnerAggregateDuplicates.Remove(marker.Target);
        }
    }

    // The duplicate a pattern-owner read took for the aggregate is not needed once the aggregate
    // holds a copy; left as a marker, it could still be upgraded to a retain nothing releases.
    // Returns the value the element was read as.
    private int NeutralizeAggregateDuplicate(int elementTemp)
    {
        int index = _inst.FindLastIndex(instruction => instruction is IrInst.RcDup duplicate && duplicate.Target == elementTemp);
        if (index < 0 || _inst[index] is not IrInst.RcDup { RuntimeManaged: false } marker)
        {
            return elementTemp;
        }

        TurnOwnerDuplicateIntoBorrow(index, marker);
        return marker.SourceTemp;
    }

    // An arena copy of a value that may be reference-counted, releasing the original when the
    // caller owned it; a value already outside the reference-counted heap is used as it is.
    // With an owned flag slot, the source is released behind its copy when the flag is set.
    // A type the deep copy does not copy completely is not copied: the arena holder keeps the
    // counted value with a reference of its own, the caller's when it owned one, a retain otherwise
    // (GRC_NO_ARENACOPYCOMPLETENESS); so is a value the caller asks the holder to keep by reference.
    private int EmitArenaCopyOfReferenceCounted(int sourceTemp, TypeRef type, bool releasesSource, int ownedFlagSlot = -1, bool keepsReference = false)
    {
        _wholeArenaCopyOfCounted = -1;
        if (TryCopyArenaCellOverCountedTail(sourceTemp, type, keepsSource: !releasesSource && ownedFlagSlot < 0 && !keepsReference) is int copiedCell && copiedCell >= 0)
        {
            return copiedCell;
        }

        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, sourceTemp));
        int referenceCountedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(referenceCountedTemp, sourceTemp));
        string doneLabel = NewLabel(MayKeepArenaClosure(type) ? "rc_arena_closure_demote_done" : "rc_arena_demote_done");
        Emit(new IrInst.JumpIfFalse(referenceCountedTemp, doneLabel));
        if (keepsReference
            || (Environment.GetEnvironmentVariable("GRC_NO_ARENACOPYCOMPLETENESS") is null && !EmitDeepCopyIsComplete(type)))
        {
            KeepReferenceCountedValueInArenaHolder(sourceTemp, resultSlot, releasesSource, ownedFlagSlot, doneLabel);
        }
        else
        {
            Emit(new IrInst.StoreLocal(resultSlot, EmitDeepCopy(sourceTemp, type)));
            if (releasesSource)
            {
                EmitRuntimeManagedChildDrop(sourceTemp, type);
            }
            else if (ownedFlagSlot >= 0)
            {
                int flagTemp = NewTemp();
                Emit(new IrInst.LoadLocal(flagTemp, ownedFlagSlot));
                Emit(new IrInst.JumpIfFalse(flagTemp, doneLabel));
                EmitRuntimeManagedChildDrop(sourceTemp, type);
            }
        }

        Emit(new IrInst.Label(doneLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        if (!keepsReference && Prune(type) is TypeRef.TStr)
        {
            NoteFunctionTemp(_arenaTexts, resultTemp);
        }

        _wholeArenaCopyOfCounted = resultTemp;
        return resultTemp;
    }

    // The holder takes over the reference an owning caller hands it (the owned flag says whether it
    // does) and retains the value otherwise.
    private void KeepReferenceCountedValueInArenaHolder(int sourceTemp, int resultSlot, bool releasesSource, int ownedFlagSlot, string doneLabel)
    {
        if (releasesSource)
        {
            return;
        }

        if (ownedFlagSlot >= 0)
        {
            int flagTemp = NewTemp();
            Emit(new IrInst.LoadLocal(flagTemp, ownedFlagSlot));
            string retainLabel = NewLabel("rc_arena_demote_retain");
            Emit(new IrInst.JumpIfFalse(flagTemp, retainLabel));
            Emit(new IrInst.Jump(doneLabel));
            Emit(new IrInst.Label(retainLabel));
        }

        int retainedTemp = NewTemp();
        Emit(new IrInst.RcDup(retainedTemp, sourceTemp, RuntimeManaged: true));
        Emit(new IrInst.StoreLocal(resultSlot, retainedTemp));
    }

    // Whether a tuple is a reference-counted one: it was requested, or it holds a reference-counted
    // element; and every element is manageable, one of the contract's types included, and those are
    // made the tuple's own. An element normalized here already holds the reference the tuple stores.
    private bool PlaceRuntimeManagedTuple(List<LoweredValue> elements, LoweredValueRequest request, out bool[] normalized, IReadOnlyList<Ashes.Frontend.Expr>? sources = null)
    {
        // A constrained value's literal holding a closure its evidence applied stays in the arena:
        // its caller takes the parts the mask names and never the tuple itself.
        bool handsPartsOver = HoldsEvidenceThunkElement(elements) || IsArmTupleBesideArenaTuple(sources);
        bool holdsReferenceCounted = !handsPartsOver && HoldsReferenceCountedElement(elements);
        bool runtimeManaged = (!handsPartsOver && request.EmitsRuntime(LoweredValueRuntimeRepresentation.Tuple))
            || holdsReferenceCounted;
        for (int i = 0; i < elements.Count && runtimeManaged; i++)
        {
            runtimeManaged = IsRuntimeManageableTupleElement(elements[i])
                || (Environment.GetEnvironmentVariable("GRC_NO_TUPLE") is null && IsGeneralRcValueType(elements[i].Type))
                || (holdsReferenceCounted && IsNormalizableSiblingElement(elements[i]))
                || (holdsReferenceCounted && IsEmptyListLiteralElement(elements[i]) && !IsFieldOfArenaConstructor(request, sources));
        }

        normalized = NormalizeGeneralRcTupleElements(elements, runtimeManaged, holdsReferenceCounted, sources);
        return runtimeManaged;
    }

    // An empty list literal holds nothing, whatever its element type. Lowered before the tuple's
    // type reaches it, its element type is still a variable, which kept the tuple in the arena and
    // its reference-counted siblings with a retain nothing releases (GRC_NO_EMPTYLISTTUPLEELEMENT).
    private bool IsEmptyListLiteralElement(LoweredValue element)
        => Environment.GetEnvironmentVariable("GRC_NO_EMPTYLISTTUPLEELEMENT") is null
            && Prune(element.Type) is TypeRef.TList
            && _inst.FindLast(instruction => instruction is IrInst.LoadConstInt load && load.Target == element.Temp)
                is IrInst.LoadConstInt { Value: 0 };

    // Such a tuple as the field of a constructor (`Some((s, []))`), or in a literal that is one
    // (`Some([(s, [])])`): the cell's type is as unresolved as the tuple's, so the cell stays in the
    // arena and neither owns the tuple nor hands it to an owned slot. A loop's back edge copied the
    // cell and released the parts of a tuple written there as an arena one's, freeing the text the
    // counted tuple still held, or left the tuple behind. The tuple stays in the arena with its cell
    // (GRC_NO_EMPTYLISTTUPLEFIELDINARENA).
    private bool IsFieldOfArenaConstructor(LoweredValueRequest request, IReadOnlyList<Ashes.Frontend.Expr>? sources)
        => Environment.GetEnvironmentVariable("GRC_NO_EMPTYLISTTUPLEFIELDINARENA") is null
            && !request.EmitsRuntime(LoweredValueRuntimeRepresentation.Tuple)
            && sources is not null
            && _constructorFieldArgument is { } argument
            && IsTupleOfLiteral(StripOrSelf(argument), sources);

    private static bool IsTupleOfLiteral(Ashes.Frontend.Expr literal, IReadOnlyList<Ashes.Frontend.Expr> elements)
        => literal switch
        {
            Ashes.Frontend.Expr.TupleLit tuple => ReferenceEquals(tuple.Elements, elements)
                || tuple.Elements.Any(element => IsTupleOfLiteral(element, elements)),
            Ashes.Frontend.Expr.ListLit list => list.Elements.Any(element => IsTupleOfLiteral(element, elements)),
            Ashes.Frontend.Expr.Cons cons => IsTupleOfLiteral(cons.Head, elements) || IsTupleOfLiteral(cons.Tail, elements),
            Ashes.Frontend.Expr.If choice => IsTupleOfLiteral(choice.Then, elements) || IsTupleOfLiteral(choice.Else, elements),
            Ashes.Frontend.Expr.Match match => match.Cases.Any(arm => IsTupleOfLiteral(arm.Body, elements)),
            Ashes.Frontend.Expr.Let let => IsTupleOfLiteral(let.Body, elements),
            _ => false,
        };

    // An arena element beside a reference-counted one: copied onto the reference-counted heap, it
    // lets the tuple own both instead of stranding the reference-counted sibling in the arena.
    private bool IsNormalizableSiblingElement(LoweredValue element)
        => Environment.GetEnvironmentVariable("GRC_NO_RCTUPLESIBLING") is null
            && !ContainsUnresolvedLayoutType(Prune(element.Type), [])
            && (CanNormalizeIntoOwnedRuntimeValue(element.Type)
                || (PromotesOverStringSiblings && Prune(element.Type) is TypeRef.TStr or TypeRef.TBytes or TypeRef.TBigInt)
                || (Prune(element.Type) is TypeRef.TList list && CanRuntimeManageTcoListElement(list.Element))
                || IsNormalizerCopiedSiblingVariant(Prune(element.Type))
                || IsAdmittedClosureSibling(Prune(element.Type))
                || IsAdmittedClosureHolderSibling(Prune(element.Type)));

    // An arena cell of a type with a function field (`(Name("k"), names)`, `R` also `Fn(Int -> Int)`),
    // or of one holding such a type, has no complete arena copy, but a complete counted one once its
    // closures are admitted as data: the copy a loop parameter of the type takes at every back
    // edge. Refused as a sibling, it kept the tuple in the arena, and a counted list beside it with
    // a reference nothing released (GRC_NO_CLOSUREHOLDERTUPLESIBLING).
    private bool IsAdmittedClosureHolderSibling(TypeRef type)
        => Environment.GetEnvironmentVariable("GRC_NO_CLOSUREHOLDERTUPLESIBLING") is null
            && type is TypeRef.TNamedType named
            && !EmitDeepCopyIsComplete(named)
            && CanRuntimeManageTcoAdt(named);

    // An arena closure of a type admitted to reference-counted data (`(mk(2), given (u) -> "M")`
    // beside a counted closure): every closure of the type has a complete counted copy, so the
    // tuple copies it and owns both. Kept in the arena, the tuple stored the counted sibling with a
    // reference nothing released (GRC_NO_CLOSURETUPLESIBLING).
    private bool IsAdmittedClosureSibling(TypeRef type)
        => Environment.GetEnvironmentVariable("GRC_NO_CLOSURETUPLESIBLING") is null
            && ClosureTupleElementEnabled
            && type is TypeRef.TFun
            && IsClosureDataAdmissible(type);

    // A recursive variant only the synthesized normalizer copies (a type read out of an arena
    // pattern binding, say): the normalizer retains a reference-counted value and copies an arena
    // one cell by cell, so with a complete deep copy the tuple owns it once and is reference
    // counted, and its own drop releases what it shares with its siblings' owners. Kept in the
    // arena instead, the tuple stores those siblings borrowed or with a retain nothing releases.
    // The copy costs the variant's size per tuple: arena variants that share a subtree each copy
    // it (GRC_NO_NORMALIZERSIBLINGVARIANT).
    private bool IsNormalizerCopiedSiblingVariant(TypeRef type)
        => Environment.GetEnvironmentVariable("GRC_NO_NORMALIZERSIBLINGVARIANT") is null
            && type is TypeRef.TNamedType named
            && NeedsRuntimeManagedAdtNormalizer(named)
            && EmitDeepCopyIsComplete(named);

    // Stage 2 of the arena-aggregate ownership design: an aggregate holding an
    // owned element is promoted over string-like siblings, which are retained or copied like a string.
    private static bool PromotesOverStringSiblings => Environment.GetEnvironmentVariable("GRC_PROMOTE_SIBLINGS") is not null;

    // A tuple's store takes a reference to a reference-counted element. An arena tuple can release
    // nothing, so that reference would outlive the tuple: a function returning its list inside a
    // pair leaked the list at every call. On the reference-counted heap the tuple owns the element
    // and whoever matches on it releases both.
    private bool HoldsReferenceCountedElement(List<LoweredValue> elements)
        => Environment.GetEnvironmentVariable("GRC_NO_RCTUPLE") is null
            && elements.Exists(element =>
                element.Ownership.Representation == LoweredTempRepresentation.RuntimeRc
                && !CanArenaReset(Prune(element.Type))
                && !IsFreshNullaryConstructor(element.Temp));

    // A nullary constructor built on the reference-counted heap is an immortal cell: an arena tuple
    // holding it strands nothing, so it does not make the tuple a reference-counted one. Counted as
    // one, `(LineLeaf, starts)` in a function whose other arm builds an arena tuple left that arm's
    // tuple, and the list it copied in, with a caller that releases neither.
    private bool IsFreshNullaryConstructor(int temp)
        => Environment.GetEnvironmentVariable("GRC_NO_NULLARYTUPLEELEMENT") is null
            && _inst.FindLast(instruction => instruction is IrInst.AllocAdt allocation && allocation.Target == temp)
                is IrInst.AllocAdt { FieldCount: 0, RuntimeManaged: true };

    // A reference-counted tuple owns its children: an element of the contract's types (borrowed, or
    // held by an owned slot the function releases) is retained or copied into it.
    // Returns the elements normalized, which the tuple stores without a further retain.
    private bool[] NormalizeGeneralRcTupleElements(List<LoweredValue> elements, bool runtimeManaged, bool holdsReferenceCounted, IReadOnlyList<Ashes.Frontend.Expr>? sources)
    {
        bool[] normalized = new bool[elements.Count];
        if (!runtimeManaged)
        {
            return normalized;
        }

        for (int i = 0; i < elements.Count; i++)
        {
            if (!IsRuntimeManageableTupleElement(elements[i])
                && (IsGeneralRcValueType(elements[i].Type) || (holdsReferenceCounted && IsNormalizableSiblingElement(elements[i]))))
            {
                Func<int>? savedSharedEnv = _sharedNormalizerEnv;
                _sharedNormalizerEnv = SharedNormalizerSiteEnv(sources is not null && i < sources.Count ? sources[i] : null, elements[i]);
                int normalizedTemp = EmitRuntimeManagedTcoDeepCopy(elements[i].Temp, Prune(elements[i].Type));
                _sharedNormalizerEnv = savedSharedEnv;
                ReleaseNormalizedPatternOwnerDuplicate(elements[i].Temp, elements[i].Type);
                NoteNormalizedElementCells(elements[i].Temp);
                NoteCopiedClosureEnvironments(elements[i].Temp, Prune(elements[i].Type), _tcoCtx);
                ReleaseOwnedJoinsBehindElementCopy(elements[i].Temp);
                MarkRuntimeManagedTemp(normalizedTemp);
                elements[i] = CreateLoweredValue(normalizedTemp, elements[i].Type);
                normalized[i] = NormalizedElementOwnsItsReference;
            }
        }

        return normalized;
    }

    private static bool NormalizedElementOwnsItsReference
        => Environment.GetEnvironmentVariable("GRC_NO_NORMALIZEDELEMENTRETAIN") is null;

    // A normalized if join whose every branch now holds a reference of its own is fresh, as a normalized
    // match join is, so a reading builtin consuming it releases it.
    private static bool NormalizedIfJoinFreshEnabled => Environment.GetEnvironmentVariable("GRC_NO_NORMALIZEDIFFRESH") is null;

    // An if whose every reaching branch hands over a reference of its own (nil beside a branch that
    // leaves by a back edge, say) owns its value as a match join of such arms does, so a loop exit
    // returning it through an enclosing join releases every parameter rather than transferring one.
    private void RecordOwnedScopeIfJoin(int resultTemp, IReadOnlyList<JoinArm> arms)
    {
        List<JoinArm> reaching = arms.Where(arm => !IsOwnershipNeutralArm(arm)).ToList();
        if (Environment.GetEnvironmentVariable("GRC_NO_OWNEDSCOPEIFJOIN") is null
            && reaching.Count > 0
            && reaching.All(IsOwnedScopeResultArm))
        {
            RecordOwnedScopeJoinTemp(resultTemp);
        }
    }

    // An if's join: owned when both branches are, or once a mixed pair is normalized. Returns its arms.
    private JoinArm[] MarkIfJoinResult(
        int resultTemp,
        Ashes.Frontend.Expr.If iff,
        (int Temp, TypeRef Type, IrInst.StoreLocal Store) then,
        (int Temp, TypeRef Type, IrInst.StoreLocal Store) otherwise,
        TypeRef resultType)
    {
        PromoteCapturelessClosureArms([(then.Temp, iff.Then), (otherwise.Temp, iff.Else)], resultType);
        JoinArm[] arms =
        [
            new JoinArm(then.Store, then.Type, IsRuntimeManagedResultTemp(then.Temp), BranchJoinsRuntimeManagedResult(iff.Then, resultType), iff.Then),
            new JoinArm(otherwise.Store, otherwise.Type, IsRuntimeManagedResultTemp(otherwise.Temp), BranchJoinsRuntimeManagedResult(iff.Else, resultType), iff.Else),
        ];
        RecordRetainedArmJoin(resultTemp, arms);
        RecordNeutralJoin(resultTemp, arms);
        RecordOwnedScopeIfJoin(resultTemp, arms);
        RecordDeferredOwnerJoin(resultTemp, arms);
        RecordTaskResultJoinOwnership(iff, resultTemp, arms, resultType);

        if (ReachingArmsAllReferenceCounted(arms))
        {
            RecordControlFlowJoinTemp(resultTemp, resultType, runtimeManaged: true, allBranchesNewlyProduced: ReachingArmsAllNewlyProduced(arms) || NullaryBesideNewlyProducedArms(arms));
            return arms;
        }

        if (DemoteArenaSuccessorJoinArms(IsArenaSuccessorJoin(iff), arms, resultType))
        {
            RecordControlFlowJoinTemp(resultTemp, resultType, runtimeManaged: false);
            return arms;
        }

        if (NormalizeMixedJoinArms(arms, resultType))
        {
            RecordNormalizedJoinTemp(resultTemp);
            RecordControlFlowJoinTemp(resultTemp, resultType, runtimeManaged: true, allBranchesNewlyProduced: NormalizedIfJoinFreshEnabled && NormalizedArmsAllOwnTheirReference(arms));
            return arms;
        }

        if (DemoteOwnedArmsBesideArenaJoin(resultTemp, arms, resultType))
        {
            return arms;
        }

        if (GeneralRcEnabled)
        {
            RecordOwnedUniformJoin(resultTemp, arms);
        }

        MarkUniformRuntimeManagedResult(resultTemp, iff.Then, then.Temp, iff.Else, otherwise.Temp, resultType, NullaryBesideNewlyProducedArms(arms));
        if (!IsRuntimeManagedResultTemp(resultTemp))
        {
            KeepOwnedArmsOfMixedJoin(resultTemp, arms, resultType);
            KeepOwnedClosureArmsOfMixedJoin(resultTemp, arms, resultType, iff);
        }

        return arms;
    }

    // Replaces the arm's store with a normalization of its value followed by the store of the
    // normalized value, emitted into a buffer and spliced where the store was.
    private int NormalizeJoinArmStore(IrInst.StoreLocal store, TypeRef type, bool freshValue = false)
    {
        List<IrInst> body = _inst;
        ArmCellHeadSlot? headSlot = TakeArmCellHeadSlot(store.Source);
        return ReplaceJoinArmStore(store, source =>
        {
            int normalized = freshValue
                ? EmitFreshArmResultCopy(body, source, type)
                : EmitRuntimeManagedTcoDeepCopy(source, type);
            WriteArmCellHeadSlot(headSlot, store.Source, body);
            return normalized;
        });
    }

    private int ReplaceJoinArmStore(IrInst.StoreLocal store, Func<int, int> normalize, bool runtimeManaged = true)
    {
        int index = _inst.FindLastIndex(instruction => ReferenceEquals(instruction, store));
        if (index < 0)
        {
            throw new InvalidOperationException("A control-flow join arm's store is no longer in its function.");
        }

        List<IrInst> function = _inst;
        List<IrInst> buffer = [];
        List<IrInst>? outerFunction = _armStoreFunction;
        _inst = buffer;
        _armStoreFunction = outerFunction ?? function;
        try
        {
            int normalizedTemp = normalize(store.Source);
            if (runtimeManaged)
            {
                MarkRuntimeManagedTemp(normalizedTemp);
            }

            Emit(new IrInst.StoreLocal(store.Slot, normalizedTemp));
        }
        finally
        {
            _inst = function;
            _armStoreFunction = outerFunction;
        }

        _inst.RemoveAt(index);
        _inst.InsertRange(index, buffer);
        CarryArmEnd(store, buffer[^1]);
        ShiftRecordedInstructionIndices(index, buffer.Count - 1);
        if (!_joinNormalizedArmSourcesByBody.TryGetValue(_inst, out HashSet<int>? sources))
        {
            sources = [];
            _joinNormalizedArmSourcesByBody[_inst] = sources;
        }

        sources.Add(store.Source);
        return index + buffer.Count - 1;
    }

    // The arm values each function's join normalization retained or copied: the normalization keeps
    // its source alive as it found it, so a source the loop's string promotion later turned into a
    // fresh reference-counted concatenation would be retained and never released.
    private readonly Dictionary<List<IrInst>, HashSet<int>> _joinNormalizedArmSourcesByBody =
        new(ReferenceEqualityComparer.Instance);

    private bool IsJoinNormalizedArmSource(int temp)
        => Environment.GetEnvironmentVariable("GRC_NO_NORMALIZEDARMCONCAT") is null
            && _joinNormalizedArmSourcesByBody.TryGetValue(_inst, out HashSet<int>? sources)
            && sources.Contains(temp);

    // Positions recorded for a later splice into the function being lowered move with the
    // instructions after the arm's store.
    private void ShiftRecordedInstructionIndices(int index, int delta)
    {
        if (delta == 0)
        {
            return;
        }

        for (int i = 0; i < _patternBindingPlacementSites.Count; i++)
        {
            if (_patternBindingPlacementSites[i].InsertIndex > index)
            {
                _patternBindingPlacementSites[i] = _patternBindingPlacementSites[i] with
                {
                    InsertIndex = _patternBindingPlacementSites[i].InsertIndex + delta,
                };
            }
        }

        if (_callArgumentRetainFrame is { } frame && ReferenceEquals(frame.Body, _inst) && frame.ArgumentStart > index)
        {
            frame.ArgumentStart += delta;
        }
    }

    private static bool NullaryJoinArmRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_NULLARYJOINARM") is null;

    private static bool ScalarConstructorJoinArmRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_SCALARCTORJOINARM") is null;

    /// <summary>
    /// One arm of an if or match join as PromoteConstructorArmsBesideRuntimeManaged sees it: whether
    /// it joins runtime-managed, whether it hands the join an owned reference (a reference-counted
    /// result it does not borrow from a loop parameter), its body and the temp it stores.
    /// </summary>
    private readonly record struct PromotableJoinArm(bool Managed, bool Owned, Ashes.Frontend.Expr Body, int Temp);

    // A join whose arms are reference-counted results beside arms building a constructor
    // (`if c then None else lookup(..)`) is reference-counted as a whole once each such arm builds its
    // cell on the reference-counted heap instead of the arena. A nullary constructor becomes the
    // immortal cell of its tag: it carries nothing but its tag, and every retain and release of it
    // is a no-op. A constructor of inline scalar fields only (`Some(7)`) becomes a fresh counted cell
    // when every other arm hands over an owned reference, so the join owns whichever arm reaches it.
    // Left an arena cell, the join was not reference-counted, and the owned result of the other arm
    // reached the caller as a value nothing released. Returns true when the arms were promoted.
    private bool PromoteConstructorArmsBesideRuntimeManaged(IReadOnlyList<PromotableJoinArm> arms, TypeRef resultType)
    {
        if (!GeneralRcEnabled || !arms.Any(arm => arm.Managed))
        {
            return false;
        }

        bool othersOwned = arms.Any(arm => arm.Owned)
            && arms.All(arm => !arm.Managed || arm.Owned || IsOwnershipNeutralTemp(arm.Temp));
        List<int> allocations = [];
        foreach (PromotableJoinArm arm in arms.Where(arm => !arm.Managed))
        {
            int allocation = NullaryConstructorArmAllocation(arm.Body, arm.Temp);
            if (allocation < 0 && othersOwned)
            {
                allocation = ScalarConstructorArmAllocation(arm.Body, arm.Temp, resultType);
            }

            if (allocation < 0)
            {
                return false;
            }

            allocations.Add(allocation);
        }

        if (allocations.Count == 0)
        {
            return false;
        }

        foreach (int allocation in allocations)
        {
            _inst[allocation] = (IrInst.AllocAdt)_inst[allocation] with { RuntimeManaged = true };
        }

        return true;
    }

    private static Ashes.Frontend.Expr JoinArmValue(Ashes.Frontend.Expr body)
    {
        while (body is Ashes.Frontend.Expr.Let let)
        {
            body = let.Body;
        }

        return body;
    }

    // The index of the arena allocation of the nullary constructor a branch returns as its value, or -1.
    private int NullaryConstructorArmAllocation(Ashes.Frontend.Expr body, int temp)
    {
        if (!NullaryJoinArmRuleEnabled || temp < 0 || !IsConstructorExpression(JoinArmValue(body)))
        {
            return -1;
        }

        int index = _inst.FindLastIndex(instruction => instruction is IrInst.AllocAdt allocation && allocation.Target == temp);
        return index >= 0 && _inst[index] is IrInst.AllocAdt { FieldCount: 0, Tagless: false, RuntimeManaged: false } ? index : -1;
    }

    // The index of the arena allocation of a constructor application a branch returns as its value,
    // every field of which is an inline scalar, or -1: its cell holds no reference to anything.
    private int ScalarConstructorArmAllocation(Ashes.Frontend.Expr body, int temp, TypeRef resultType)
    {
        List<Ashes.Frontend.Expr> arguments = [];
        if (!ScalarConstructorJoinArmRuleEnabled
            || temp < 0
            || Prune(resultType) is not TypeRef.TNamedType named
            || CollectCallArgs(JoinArmValue(body), arguments) is not Ashes.Frontend.Expr.Var root
            || !_constructorSymbols.TryGetValue(root.Name, out ConstructorSymbol? constructor)
            || constructor.Arity == 0
            || arguments.Count != constructor.Arity
            || !named.Symbol.Constructors.Contains(constructor)
            || !Enumerable.Range(0, constructor.Arity).All(index =>
                Prune(InstantiateConstructorParameterType(constructor, index, named))
                    is TypeRef.TInt or TypeRef.TUInt or TypeRef.TFloat or TypeRef.TBool or TypeRef.TRune))
        {
            return -1;
        }

        int index = _inst.FindLastIndex(instruction => instruction is IrInst.AllocAdt allocation && allocation.Target == temp);
        return index >= 0 && _inst[index] is IrInst.AllocAdt { Tagless: false, RuntimeManaged: false } allocation
            && allocation.FieldCount == constructor.Arity
                ? index
                : -1;
    }

    // An arm handing the join an owned reference-counted value: a runtime-managed result that is
    // neither a loop parameter's own value nor borrowed from one, and that reaches the join (a join of
    // tail calls only never does, so `if k == key then Some(v) else find(..)` stays in the arena).
    private bool IsOwnedRuntimeManagedArm(int temp, bool joinsThroughParameter)
        => !joinsThroughParameter
            && temp >= 0
            && !IsOwnershipNeutralTemp(temp)
            && IsRuntimeManagedResultTemp(temp)
            && !(_parameterBorrowingJoinTempsByBody.TryGetValue(_inst, out HashSet<int>? temps) && temps.Contains(temp));

    // PromoteConstructorArmsBesideRuntimeManaged over an if's two branches.
    private bool PromoteConstructorIfArms(Ashes.Frontend.Expr left, int leftTemp, Ashes.Frontend.Expr right, int rightTemp, TypeRef resultType)
    {
        bool leftJoins = BranchJoinsRuntimeManagedResult(left, resultType);
        bool rightJoins = BranchJoinsRuntimeManagedResult(right, resultType);
        return PromoteConstructorArmsBesideRuntimeManaged(
            [
                new PromotableJoinArm(IsRuntimeManagedResultTemp(leftTemp) || leftJoins, IsOwnedRuntimeManagedArm(leftTemp, leftJoins), left, leftTemp),
                new PromotableJoinArm(IsRuntimeManagedResultTemp(rightTemp) || rightJoins, IsOwnedRuntimeManagedArm(rightTemp, rightJoins), right, rightTemp),
            ],
            resultType);
    }

    // PromoteConstructorArmsBesideRuntimeManaged over a match's arms.
    private bool PromoteConstructorMatchArms(
        IReadOnlyList<MatchArmResultOwnership>? arms,
        IReadOnlyList<Ashes.Frontend.MatchCase> cases,
        TypeRef resultType)
        => arms is not null
            && arms.Count == cases.Count
            && PromoteConstructorArmsBesideRuntimeManaged(
                arms.Select((arm, index) =>
                {
                    bool joins = BranchJoinsRuntimeManagedResult(cases[index].Body, resultType);
                    int temp = arm.Store?.Source ?? -1;
                    return new PromotableJoinArm(arm.RuntimeManaged || joins, arm.RuntimeManaged && IsOwnedRuntimeManagedArm(temp, joins), cases[index].Body, temp);
                }).ToList(),
                resultType);
}
