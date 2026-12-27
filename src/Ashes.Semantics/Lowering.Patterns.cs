using System.Diagnostics;
using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private (int, TypeRef) LowerMatch(
        Expr.Match match,
        LoweredValueRequest request)
    {
        // The matched value is NOT in tail position
        var savedTailPos = _tcoCtx?.InTailPosition ?? false;
        if (_tcoCtx is not null) _tcoCtx.InTailPosition = false;

        var (valueTemp, valueType) = LowerMatchScrutinee(match);

        RecordBorrowedScrutinee(match, valueTemp, valueType);
        NoteMatchScrutineeBinders(match, valueTemp);
        MarkDestructuredResourceScrutineeMoved(match, valueType);
        var resultType = NewTypeVar();
        var resultSlot = NewLocal();
        var endLabel = NewLabel("match_end");
        var noMatchLabel = NewLabel("match_none");

        Debug.Assert(match.Cases.Count > 0, "Parser should ensure match has at least one case.");

        IReadOnlyList<MatchCase> diagnosticCases = ExpandPatternAlternatives(match.Cases);
        ValidateSingleAdtMatch(diagnosticCases);
        ValidateReachableMatchArms(diagnosticCases);
        var hasAnyTuplePattern = diagnosticCases.Any(c => c.Pattern is Pattern.Tuple);

        // Drop a trailing run of cases already proven unreachable by the cases
        // before them, before anything below emits IR, publishes a reuse token, or even considers
        // this match for reuse-scrutinee eligibility, for any of them — after the diagnostics
        // above, which must still see and report on the original, unreachable-arm-and-all case
        // list exactly as before (this is a pure lowering/codegen optimization, invisible to
        // diagnostics: it only ever fires on a prefix already proven exhaustive, so the
        // exhaustiveness diagnostic below sees the same "nothing missing" verdict either way).
        match = BindResourceKeepers(match with { Cases = TrimProvablyUnreachableTrailingCases(match.Cases, valueType) }, valueType);

        // In-place reuse (#2): if we're matching a linear (uniquely-owned, deep-copied-at-entry)
        // accumulator, its deconstructed node becomes a reuse token for same-arity constructions in
        // arms that don't reference the accumulator again (so its cell is dead).
        (string? reuseScrutineeName, TypeRef.TNamedType? runtimeReuseType) =
            GetMatchReuseScrutinee(match, valueType, savedTailPos);
        RunTimeCountedArms? runTimeCountedArms = RegisterRunTimeCountedArms(match, valueTemp, savedTailPos, request);
        List<MatchArmResultOwnership>? runtimeManagedResultArms = WithCountedReuseScrutinee(valueType, () => LowerMatchArms(
            match, valueTemp, valueType, resultType, resultSlot,
            endLabel,
            noMatchLabel,
            savedTailPos,
            reuseScrutineeName,
            runtimeReuseType,
            ShouldNormalizeStaticStringMatchJoin(match, request),
            WithCountedMatchArmClosures(match, valueTemp, savedTailPos, WithReconcilableFreshStringJoinRequest(match, request))));

        Emit(new IrInst.Label(noMatchLabel));
        EmitMatchExhaustivenessDiagnostics(match, diagnosticCases, valueType, hasAnyTuplePattern);

        int defaultTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(defaultTemp, 0));
        Emit(new IrInst.StoreLocal(resultSlot, defaultTemp));
        Emit(new IrInst.Label(endLabel));

        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        // Arms counted at run time build their capture-free closures by the same request.
        runtimeManagedResultArms = runTimeCountedArms is null ? PromoteCapturelessClosureMatchArms(runtimeManagedResultArms, match.Cases, resultType) : runtimeManagedResultArms;
        return KeepRunTimeCountedArmResult(runTimeCountedArms, JudgedAsLoopAnswer(savedTailPos, () => CompleteMatchResult(resultTemp, resultType, runtimeManagedResultArms, match.Cases)));
    }

    /// <summary>
    /// Destructuring a resource-bearing binding consumes it: any nested resource moves to the
    /// arm's pattern bindings, which take over its cleanup. Marks the binding moved so its own
    /// recursive drop is skipped — otherwise the same resource would be closed twice (once by the
    /// extracted binding, once by the aggregate's recursive Drop).
    /// A match whose arms only read what they take out borrows instead, and the binding keeps its
    /// cleanup.
    /// </summary>
    private void MarkDestructuredResourceScrutineeMoved(Expr.Match match, TypeRef valueType)
    {
        SettleHandedOverScrutineeType(match, valueType);
        NoteHolderCaptureTypes(match, valueType);
        Expr scrutinee = match.Value;
        ReportMatchOfConsumedResourceValue(scrutinee);
        if (TakesResourceFieldLeavingItOpen(scrutinee))
        {
            _unclosedResourceScrutinees.Add(scrutinee);
        }
        else if (ArmsBorrowOwnedResourceValue(match, valueType))
        {
            _borrowedResourceScrutinees.Add(scrutinee);
        }
        else if (ArmsCloseNothingOfValue(match, valueType))
        {
            _unclosedResourceScrutinees.Add(scrutinee);
        }
        else if (scrutinee is Expr.Var scrutineeVar
            && LookupOwnedValue(scrutineeVar.Name) is { IsDropped: false } scrutineeInfo
            && (scrutineeInfo.IsResource || scrutineeInfo.IsResourceBearing))
        {
            scrutineeInfo.ReleaseKind = ResourceReleaseKind.Moved;
        }
        else if (scrutinee is Expr.Var releasedVar)
        {
            NoteLaterRelease(LookupOwnedValue(releasedVar.Name));
        }
    }

    private (int Temp, TypeRef Type) CompleteMatchResult(
        int resultTemp,
        TypeRef resultType,
        IReadOnlyList<MatchArmResultOwnership>? runtimeManagedResultArms,
        IReadOnlyList<MatchCase> cases)
    {
        TypeRef prunedResultType = Prune(resultType);
        List<JoinArm>? joinArms = MarkRuntimeManagedMatchResult(
            resultTemp,
            prunedResultType,
            runtimeManagedResultArms,
            cases);
        if (joinArms is not null && !IsRuntimeManagedResultTemp(resultTemp))
        {
            KeepOwnedClosureArmsOfMixedJoin(resultTemp, joinArms, prunedResultType);
        }

        return (DemoteScalarTupleJoin(resultTemp, joinArms, prunedResultType), prunedResultType);
    }

    private List<JoinArm>? MarkRuntimeManagedMatchResult(
        int resultTemp,
        TypeRef resultType,
        IReadOnlyList<MatchArmResultOwnership>? runtimeManagedResultArms,
        IReadOnlyList<MatchCase> cases)
    {
        bool uniform = runtimeManagedResultArms is not null
            && runtimeManagedResultArms.Count == cases.Count
            && runtimeManagedResultArms.Select((arm, index) =>
                arm.RuntimeManaged || BranchJoinsRuntimeManagedResult(cases[index].Body, resultType))
                .All(value => value)
            || PromoteConstructorMatchArms(runtimeManagedResultArms, cases, resultType);
        List<JoinArm>? joinArms = runtimeManagedResultArms is not null && runtimeManagedResultArms.Count == cases.Count
            ? runtimeManagedResultArms.Select((arm, index) => new JoinArm(
                arm.Store,
                arm.Type ?? resultType,
                arm.RuntimeManaged,
                BranchJoinsRuntimeManagedResult(cases[index].Body, resultType),
                cases[index].Body)).ToList()
            : null;
        bool besideBorrowed = joinArms is not null && RecordMatchJoinArms(resultTemp, resultType, cases, joinArms, ref uniform);
        bool retainedBesideFresh = joinArms is not null && !besideBorrowed && RetainedOwnerBesideFreshArms(joinArms);
        uniform |= retainedBesideFresh;

        if (!uniform && !besideBorrowed && joinArms is not null && DemoteArenaSuccessorJoinArms(IsArenaSuccessorMatch(cases), joinArms, resultType))
        {
            RecordControlFlowJoinTemp(resultTemp, resultType, runtimeManaged: false);
            return joinArms;
        }

        bool normalized = besideBorrowed
            || (joinArms is not null && (!uniform || JoinsOnlyBorrowedParameters(joinArms)) && NormalizeMixedJoinArms(joinArms, resultType));
        if (!uniform && !normalized && joinArms is not null && (DemoteOwnedArmsBesideArenaJoin(resultTemp, joinArms, resultType) || DemoteOwnedArmsBesideArenaJoinUnderPendingPost(resultTemp, joinArms, resultType)))
        {
            return joinArms;
        }

        if (normalized)
        {
            RecordNormalizedJoinTemp(resultTemp);
        }
        else if (joinArms is not null && GeneralRcEnabled)
        {
            RecordOwnedUniformJoin(resultTemp, joinArms);
        }

        bool runtimeManaged = uniform || normalized;
        // An arm returning a runtime-managed TCO parameter is RC but OWNED (the parameter's own drop
        // machinery releases it), so it must not count toward the all-fresh join property.
        bool allNewlyProduced = (runtimeManagedResultArms is not null
            && runtimeManagedResultArms.Count == cases.Count
            && runtimeManagedResultArms.All(arm => arm.NewlyProduced))
            || retainedBesideFresh
            || (joinArms is not null && ReachingArmsAllNewlyProduced(joinArms))
            || (uniform && OwnedUniformJoinIsFresh(resultTemp, joinArms))
            || (normalized && NormalizedArmsAllOwnTheirReference(joinArms!))
            || (uniform && joinArms is not null && (TryTakeOverNilBesideFreshCells(joinArms) || NullaryBesideNewlyProducedArms(joinArms)))
            || (uniform && runtimeManagedResultArms is not null && NilBesideNewlyProducedArms(cases, runtimeManagedResultArms));
        RecordControlFlowJoinTemp(resultTemp, resultType, runtimeManaged, allNewlyProduced);
        if (!runtimeManaged && joinArms is not null)
        {
            KeepOwnedArmsOfMixedJoin(resultTemp, joinArms, resultType);
        }

        return joinArms;
    }

    // Records a match join's arms and settles whether the join is reference-counted as it is
    // (`uniform`). Returns true when its arms were normalized instead, an owned arm beside one
    // borrowing a loop parameter among the arms that reach the join.
    private bool RecordMatchJoinArms(int resultTemp, TypeRef resultType, IReadOnlyList<MatchCase> cases, List<JoinArm> joinArms, ref bool uniform)
    {
        RecordNeutralJoin(resultTemp, joinArms);
        if (CompletedTaskResultMatchOf(cases) is { } resultJoin)
        {
            RecordTaskResultJoinOwnership(resultJoin, resultTemp, joinArms, resultType);
        }

        uniform &= !OwnedArmBesideBorrowedParameter(joinArms.Where(arm => !IsOwnershipNeutralArm(arm)).ToList());
        bool besideBorrowed = !uniform && NormalizesOwnedArmBesideBorrowedReaching(joinArms, resultType);
        uniform |= !besideBorrowed && ReachingArmsAllReferenceCounted(joinArms);
        return besideBorrowed;
    }

    // A match whose every arm is the empty list or a value the arm just produced (`| [] -> []` beside
    // an arm returning a retained pattern binding): nil holds no reference, so the join is fresh and
    // its own (`GRC_NO_NILBESIDENEWLYPRODUCED`).
    private static bool NilBesideNewlyProducedArms(IReadOnlyList<MatchCase> cases, IReadOnlyList<MatchArmResultOwnership> arms)
        => RuleSwitches.NILBESIDENEWLYPRODUCED
            && arms.Count == cases.Count
            && arms.Any(arm => arm.NewlyProduced)
            && Enumerable.Range(0, arms.Count).All(index => arms[index].NewlyProduced || IsEmptyListLiteral(cases[index].Body));

    private List<MatchArmResultOwnership>? LowerMatchArms(
        Expr.Match match,
        int valueTemp,
        TypeRef valueType,
        TypeRef resultType,
        int resultSlot,
        string endLabel,
        string noMatchLabel,
        bool savedTailPos,
        string? reuseScrutineeName,
        TypeRef.TNamedType? runtimeReuseType,
        bool normalizeStaticStringArms,
        LoweredValueRequest request)
    {
        List<MatchArmResultOwnership>? runtimeManagedResultArms = [];
        _runtimeManagedMatchResultArms.Push(runtimeManagedResultArms);
        _matchArmResources.Push(BeginResourceBranches(match));
        if (TryPlanTagSwitch(match.Cases, out var switchPlan))
        {
            LowerMatchArmsViaTagSwitch(match.Value, match.Cases, switchPlan, valueTemp, valueType, resultType, resultSlot, endLabel, noMatchLabel, savedTailPos, reuseScrutineeName, runtimeReuseType, normalizeStaticStringArms, request);
        }
        else if (TryPlanTagGroupSwitch(match.Cases, out var groups, out var defaultCaseIndex))
        {
            LowerMatchArmsViaTagGroupSwitch(match, groups, defaultCaseIndex, valueTemp, valueType, resultType, resultSlot, endLabel, noMatchLabel, savedTailPos, reuseScrutineeName, runtimeReuseType, normalizeStaticStringArms, request);
        }
        else
        {
            LowerMatchArmsLinear(match, valueTemp, valueType, resultType, resultSlot, endLabel, noMatchLabel, savedTailPos, reuseScrutineeName, runtimeReuseType, normalizeStaticStringArms, request);
        }
        _matchArmResources.Pop().Join();
        _runtimeManagedMatchResultArms.Pop();
        return runtimeManagedResultArms;
    }

    // An `if` lowered under a request for a runtime-managed string normalizes a literal branch
    // beside a fresh branch exactly as a match normalizes its arms: a join of a static literal and a
    // reference-counted value is an arena join, and the copy-out that later normalizes it orphans
    // the fresh branch's reference-counted value.
    private bool ShouldNormalizeStaticStringIfBranches(Expr.If conditional, LoweredValueRequest request)
        => request.EmitsRuntime(LoweredValueRuntimeRepresentation.String)
            && IsReconcilableFreshStringJoin(conditional);

    // A reconcilable join asks its branches for a runtime-managed string whatever its consumer
    // asked for: the fresh branch then produces its value on the reference-counted heap and the
    // literal branches copy theirs, so the join is uniformly runtime-managed wherever it flows (an
    // inlined callee body under a loop's back-edge request included). A consumer that wanted an
    // arena value reads the runtime-managed result through the ordinary temp ownership facts.
    private LoweredValueRequest WithReconcilableFreshStringJoinRequest(Expr join, LoweredValueRequest request)
        => AllowsAsyncIndependentRcPlacement
            && AllowsOrdinaryRcPlacement
            && !request.EmitsRuntime(LoweredValueRuntimeRepresentation.String)
            && IsReconcilableFreshStringJoin(join)
                ? request.AddRuntime(true, LoweredValueRuntimeRepresentation.String)
                : request;

    // A control-flow join an escaping runtime-managed string request reconciles: every branch is a
    // literal (copied to the reference-counted heap inside its branch), a fresh producer, or a
    // value that never reaches the join, and at least one branch is fresh. Deciding the request on
    // the whole join keeps a nested fresh branch from taking the representation alone, which would
    // leave the literal beside it as an arena value in a mixed join.
    private bool IsReconcilableFreshStringJoin(Expr body)
        => body switch
        {
            Expr.If conditional => IsRuntimeManagedStringMatchArm(conditional.Then, out bool thenFresh)
                && IsRuntimeManagedStringMatchArm(conditional.Else, out bool elseFresh)
                && (thenFresh || elseFresh),
            Expr.Match match => ShouldNormalizeStaticStringMatchArms(match.Cases),
            _ => false,
        };

    // A literal string branch takes a reference-counted copy of the constant; a static constructor
    // branch is built in the arena as usual and deep-copied to the reference-counted heap, its
    // literal string children included. Any other branch has no static form to normalize.
    private (int Temp, TypeRef Type)? TryLowerStaticStringNormalizedBranch(Expr body, LoweredValueRequest request)
    {
        if (body is Expr.StrLit literal)
        {
            var (sourceTemp, sourceType) = LowerStr(literal);
            int resultTemp = NewTemp();
            Emit(new IrInst.CopyOutArena(
                resultTemp,
                sourceTemp,
                -1,
                RuntimeManaged: true,
                IrInst.CopyOutPurpose.RcNormalization));
            MarkRuntimeManagedTemp(resultTemp);
            return (resultTemp, sourceType);
        }

        if (IsStaticConstructorArm(body, out TypeRef.TNamedType? staticType) && staticType is not null)
        {
            var (arenaTemp, arenaType) = LowerExpr(body, request).AsPair();
            return (IsSettledLoopHeadBranch(body) ? arenaTemp : EmitRuntimeManagedTcoDeepCopy(arenaTemp, staticType), arenaType);
        }

        return null;
    }

    // A match normalizes its literal arms beside a fresh one only where the join is kept on the
    // reference-counted heap: its consumer asked for a runtime-managed string, or the function may
    // place ordinary values there and so releases the join's owner. A function that may run under
    // a live handler post keeps its string joins in the arena, and a literal copied to the heap
    // there would have no owner to release it.
    private bool ShouldNormalizeStaticStringMatchJoin(Expr.Match match, LoweredValueRequest request)
        => (request.EmitsRuntime(LoweredValueRuntimeRepresentation.String)
                || (AllowsAsyncIndependentRcPlacement && AllowsOrdinaryRcPlacement))
            && ShouldNormalizeStaticStringMatchArms(match.Cases);

    private bool ShouldNormalizeStaticStringMatchArms(IReadOnlyList<MatchCase> cases)
    {
        bool hasFreshStringResult = false;
        foreach (MatchCase matchCase in cases)
        {
            if (matchCase.Guard is not null
                || !IsRuntimeManagedStringMatchArm(matchCase.Body, out bool fresh))
            {
                return false;
            }

            hasFreshStringResult |= fresh;
        }

        return hasFreshStringResult;
    }

    // A literal string is runtime-managed but not fresh, a fresh producer is both, a `let` chain is
    // what its body is when that body is fresh, an `if` is what both its branches are, a tail
    // self-call (which never reaches the join) is runtime-managed but not fresh, and a returned
    // pattern owner of a runtime-managed loop parameter is fresh: the branch retains its reference
    // (TransferDirectRuntimeManagedBranchResult), so the literal arms beside it must be normalized
    // for the join to be uniformly runtime-managed and the retained reference to be released. A
    // returned loop parameter is fresh for the same reason, one step earlier: the reference it
    // hands over is the parameter's own.
    private bool IsRuntimeManagedStringMatchArm(Expr expression, out bool fresh)
    {
        if (expression is Expr.StrLit || IsStaticConstructorArm(expression, out _))
        {
            fresh = false;
            return true;
        }

        if (IsRuntimeRcStringProducer(expression)
            || IsRetainedPatternOwnerTerminal(expression)
            || IsRuntimeManagedLoopParameterTerminal(expression))
        {
            fresh = true;
            return true;
        }

        if (expression is Expr.Let let)
        {
            return IsRuntimeManagedStringMatchArm(let.Body, out fresh) && fresh;
        }

        if (expression is Expr.If conditional)
        {
            bool thenManaged = IsRuntimeManagedStringMatchArm(conditional.Then, out bool thenFresh);
            bool elseManaged = IsRuntimeManagedStringMatchArm(conditional.Else, out bool elseFresh);
            fresh = thenFresh || elseFresh;
            return thenManaged && elseManaged;
        }

        if (IsSelfRecursiveTailFunnelArm(expression))
        {
            fresh = false;
            return true;
        }

        fresh = false;
        return false;
    }

    /// <summary>
    /// A constructor application whose every argument is a literal or another such application: a
    /// value that owns nothing, allocated in the arena, and copied to the reference-counted heap
    /// beside a retained sibling arm the way a literal string arm is, so the join stays uniformly
    /// runtime-managed. Only a type the runtime-managed deep copy handles qualifies.
    /// </summary>
    private bool IsStaticConstructorArm(Expr expression, out TypeRef.TNamedType? type)
    {
        type = null;
        if (!IsTopCellFreshAdtConstruction(
                expression,
                out ConstructorSymbol? constructor,
                out List<Expr>? arguments,
                out TypeRef.TNamedType? resultType)
            || constructor is null
            || arguments is null
            || resultType is null
            || !CanRuntimeManageTcoAdt(resultType))
        {
            return false;
        }

        foreach (Expr argument in arguments)
        {
            if (!IsStaticConstructorArgument(argument))
            {
                return false;
            }
        }

        type = resultType;
        return true;
    }

    private bool IsStaticConstructorArgument(Expr argument)
        => argument is Expr.StrLit
            or Expr.IntLit
            or Expr.BigIntLit
            or Expr.UIntLit
            or Expr.FloatLit
            or Expr.RuneLit
            or Expr.BoolLit
            || IsStaticConstructorArm(argument, out _);

    /// <summary>
    /// A bare read of a pattern binding extracted from a runtime-managed loop parameter whose
    /// ownership fact requires a protective duplicate: returned from a branch, the read is retained
    /// for the result (TransferDirectRuntimeManagedBranchResult), so at an escaping position it
    /// carries a runtime-managed value that constructs nothing and never conflicts with a fresh
    /// sibling. Every fact recorded under the name must agree, so a shadowed name proves nothing.
    /// </summary>
    private bool IsRetainedPatternOwnerTerminal(Expr expression)
    {
        if (expression is not Expr.Var variable || _tcoCtx is not { } tco)
        {
            return false;
        }

        bool found = false;
        foreach (PatternBindingOwnershipFact fact in tco.PatternBindingOwnershipFacts)
        {
            if (!string.Equals(fact.BindingName, variable.Name, StringComparison.Ordinal))
            {
                continue;
            }

            if (!fact.RequiresProtectiveDup
                || fact.RootParameterOrdinal < 0
                || fact.RootParameterOrdinal >= tco.ParamSlots.Count
                || !tco.IsRuntimeManagedSlot(tco.ParamSlots[fact.RootParameterOrdinal]))
            {
                return false;
            }

            found = true;
        }

        return found;
    }

    /// <summary>
    /// A bare read of a runtime-managed loop parameter. Returned from a branch, that read is the
    /// parameter's own reference, which the loop exit hands over instead of releasing — but the
    /// exit only emits that hand-over guard when the whole join is runtime-managed. A literal arm
    /// beside such a branch must therefore be normalized too, or the join is an arena value, the
    /// guard is skipped, and the exit releases the very string the loop returns. A parameter whose
    /// name a later parameter in the same chain reuses is not visible here and proves nothing.
    /// </summary>
    private bool IsRuntimeManagedLoopParameterTerminal(Expr expression)
    {
        if (expression is not Expr.Var variable || _tcoCtx is not { } tco)
        {
            return false;
        }

        for (int ordinal = 0; ordinal < tco.ParamNames.Count && ordinal < tco.ParamSlots.Count; ordinal++)
        {
            if (!string.Equals(tco.ParamNames[ordinal], variable.Name, StringComparison.Ordinal))
            {
                continue;
            }

            return tco.IsVisibleParameterOrdinal(ordinal)
                && tco.IsRuntimeManagedSlot(tco.ParamSlots[ordinal]);
        }

        return false;
    }

    private (string? Name, TypeRef.TNamedType? RuntimeType) GetMatchReuseScrutinee(
        Expr.Match match,
        TypeRef valueType,
        bool matchIsInTailPosition)
    {
        if (match.Value is Expr.Var variable && _linearReuseNames.Contains(variable.Name)
            && !IsArenaReuseUnsafeForRuntimeManagedChildren(variable, match))
        {
            return (variable.Name, null);
        }

        if (!TryGetRuntimeManagedReuseScrutinee(
                match,
                valueType,
                matchIsInTailPosition,
                out string runtimeScrutineeName,
                out TypeRef.TNamedType runtimeType))
        {
            return (null, null);
        }

        LookupOwnedValue(runtimeScrutineeName)!.ReleaseKind = ResourceReleaseKind.Moved;
        return (runtimeScrutineeName, runtimeType);
    }

    /// <summary>
    /// Proves the first source-level runtime reuse boundary. The scrutinee must be a live
    /// runtime-managed copy-only, nested-record, or supported self-recursive ADT, and the guard-free
    /// match must exhaustively consume it. Runtime-managed payload bindings may be dead or
    /// transferred exactly once into the compatible rebuild. A same-sized constructor may consume
    /// the token; otherwise the
    /// arm releases a non-null token with constructor-specialized cleanup after evaluating its body.
    /// </summary>
    private bool TryGetRuntimeManagedReuseScrutinee(
        Expr.Match match,
        TypeRef valueType,
        bool matchIsInTailPosition,
        out string scrutineeName,
        out TypeRef.TNamedType runtimeType)
    {
        scrutineeName = string.Empty;
        runtimeType = null!;
        if (match.Value is not Expr.Var variable
            || LookupOwnedValue(variable.Name) is not
            {
                RuntimeManaged: true,
                IsDropped: false,
                Type: TypeRef.TNamedType ownedType,
            }
            || Prune(valueType) is not TypeRef.TNamedType matchedType
            || !string.Equals(ownedType.Symbol.Name, matchedType.Symbol.Name, StringComparison.Ordinal)
            || (!CanRuntimeManageCopyAdt(matchedType)
                && !CanRuntimeManageAdt(matchedType)
                && !CanRuntimeManageOwnedChildAdt(matchedType)
                && !CanRuntimeManageRecursiveCopyAdt(matchedType))
            || match.Cases.Count != matchedType.Symbol.Constructors.Count)
        {
            return false;
        }

        var matchedConstructors = new HashSet<string>(StringComparer.Ordinal);
        bool hasReusableArm = false;
        foreach (MatchCase matchCase in match.Cases)
        {
            if (matchCase.Guard is not null
                || ExprReferencesName(matchCase.Body, variable.Name, shadowed: false)
                || !TryGetConstructorSymbol(matchCase.Pattern, out ConstructorSymbol matchedConstructor)
                || !string.Equals(matchedConstructor.ParentType, matchedType.Symbol.Name, StringComparison.Ordinal)
                || !matchedConstructors.Add(matchedConstructor.Name))
            {
                return false;
            }

            bool armConsumesToken = TryFindRuntimeReuseConstructorArguments(
                matchCase.Body,
                matchedConstructor.Arity,
                matchedType,
                out _);
            if (matchIsInTailPosition && !armConsumesToken)
            {
                return false;
            }

            hasReusableArm |= armConsumesToken;
        }

        if (!hasReusableArm
            || (!CanRuntimeManageCopyAdt(matchedType)
                && !RuntimeReusePointerFieldsAreSafe(match.Cases, matchedType)))
        {
            return false;
        }

        scrutineeName = variable.Name;
        runtimeType = matchedType;
        return true;
    }

    // Arena in-place reuse of a TCO accumulator's ADT cell is unsound when the ADT carries
    // runtime-managed (pointer-bearing) children: the cell is arena-managed but its children are RC,
    // so the back-edge deferred drop (TcoBackEdgeDropRuntimeManagedArgCore) releases the previous
    // value by re-reading THIS cell's fields — which the arena AllocReusing has already overwritten
    // with the new children, freeing the live new children (observed: a shared-tail child loses cells
    // across iterations). Keeping the old cell intact (a fresh rebuild) lets the deferred drop
    // release the real old value. The runtime-managed reuse path (CanCopyOutAdt / TryGetRuntimeManaged
    // ReuseScrutinee) manages its children explicitly and is unaffected.
    // Arena in-place reuse of a TCO-parameter ADT cell is unsound when the ADT carries any heap child
    // (a field that is not an inline copy scalar — List/String/Bytes/BigInt/Tuple/nested ADT). Such a
    // child is RC-normalized at runtime even when the ADT as a whole is flat-copy-out-able (e.g.
    // `S(List(Int))`, whose Int-element list still becomes an RC list). The back-edge arena reset then
    // frees the reused shell before it is stored as the next iteration's parameter — a use-after-free
    // (fannkuch's `S(perm, count)` enumeration segfaulted; a shared-tail RC child also lost cells,
    // b70b88a). Declining arena reuse routes the reconstruction through the runtime-managed (RC) reuse
    // path (or a fresh RC build), which survives the reset. The scrutinee's inferred type is often an
    // unresolved type variable here (inference is interleaved with lowering), so the ADT constructor
    // is taken from the match pattern rather than from the value type.
    private bool IsArenaReuseUnsafeForRuntimeManagedChildren(Expr.Var scrutinee, Expr.Match match)
        => Lookup(scrutinee.Name) is Binding.Local local
            && _tcoCtx?.ParamSlots.Contains(local.Slot) == true
            && match.Cases.Count > 0
            && TryGetConstructorSymbol(match.Cases[0].Pattern, out ConstructorSymbol constructor)
            && ConstructorHasHeapField(constructor);

    private bool ConstructorHasHeapField(ConstructorSymbol constructor)
    {
        foreach (TypeRef fieldType in constructor.ParameterTypes)
        {
            if (!CanArenaReset(Prune(fieldType)))
            {
                return true;
            }
        }

        return false;
    }

    private bool TryFindRuntimeReuseConstructorArguments(
        Expr body,
        int fieldCount,
        TypeRef.TNamedType matchedType,
        out IReadOnlyList<Expr> arguments)
    {
        if (TryDescribeConstructorExpression(
                body,
                out ConstructorSymbol? constructor,
                out List<Expr>? constructorArguments,
                out TypeRef.TNamedType? resultType)
            && constructor is not null
            && constructorArguments is not null
            && resultType is not null
            && constructor.Arity == fieldCount
            && ReferenceEquals(resultType.Symbol, matchedType.Symbol)
            && (CanRuntimeManageCopyAdt(resultType)
                || CanRuntimeManageAdt(resultType)
                || CanRuntimeManageOwnedChildAdt(resultType)
                || CanRuntimeManageRecursiveCopyAdt(resultType)))
        {
            arguments = constructorArguments;
            return true;
        }

        if (body is Expr.Let let
            && (TryFindRuntimeReuseConstructorArguments(
                    let.Value,
                    fieldCount,
                    matchedType,
                    out arguments)
                || TryFindRuntimeReuseConstructorArguments(
                    let.Body,
                    fieldCount,
                    matchedType,
                    out arguments)))
        {
            return true;
        }

        arguments = [];
        return false;
    }

    private bool RuntimeReusePointerFieldsAreSafe(
        IReadOnlyList<MatchCase> cases,
        TypeRef.TNamedType matchedType)
    {
        foreach (MatchCase matchCase in cases)
        {
            if (!RuntimeReusePointerFieldsAreSafe(matchCase, matchedType))
            {
                return false;
            }
        }

        return true;
    }

    private bool RuntimeReusePointerFieldsAreSafe(
        MatchCase matchCase,
        TypeRef.TNamedType matchedType)
    {
        if (matchCase.Pattern is not Pattern.Constructor pattern
            || !TryGetConstructorSymbol(pattern, out ConstructorSymbol constructor))
        {
            return true;
        }

        TryFindRuntimeReuseConstructorArguments(
            matchCase.Body,
            constructor.Arity,
            matchedType,
            out IReadOnlyList<Expr> rebuildArguments);

        HashSet<string> transferableBindings = new(StringComparer.Ordinal);
        for (int i = 0; i < Math.Min(pattern.Patterns.Count, constructor.Arity); i++)
        {
            TypeRef fieldType = Prune(InstantiateConstructorParameterType(
                constructor,
                i,
                matchedType));
            if (CanArenaReset(fieldType)
                || fieldType is not TypeRef.TNamedType)
            {
                continue;
            }

            if (pattern.Patterns[i] is not Pattern.Var binding
                || _constructorSymbols.ContainsKey(binding.Name))
            {
                if (MatchCaseReferencesAnyBinding(
                    matchCase,
                    PatternBindings(pattern.Patterns[i])))
                {
                    return false;
                }

                continue;
            }

            int references = CountNameOccurrences(matchCase.Body, binding.Name);
            int transfers = rebuildArguments.Count(argument => argument is Expr.Var variable
                && string.Equals(variable.Name, binding.Name, StringComparison.Ordinal));
            if (references != transfers || transfers > 1)
            {
                return false;
            }

            transferableBindings.Add(binding.Name);
        }

        return RuntimeReuseRebuildPointerFieldsAreSafe(
            constructor,
            rebuildArguments,
            matchedType,
            transferableBindings);
    }

    private bool RuntimeReuseRebuildPointerFieldsAreSafe(
        ConstructorSymbol constructor,
        IReadOnlyList<Expr> rebuildArguments,
        TypeRef.TNamedType matchedType,
        IReadOnlySet<string> transferableBindings)
    {
        for (int i = 0; i < Math.Min(rebuildArguments.Count, constructor.Arity); i++)
        {
            TypeRef fieldType = Prune(InstantiateConstructorParameterType(
                constructor,
                i,
                matchedType));
            if (CanArenaReset(fieldType)
                || (CanRuntimeManageRecursiveCopyAdt(matchedType)
                    && IsFreshConstructorTree(rebuildArguments[i], matchedType.Symbol))
                || ((CanRuntimeManageAdt(matchedType)
                        || CanRuntimeManageOwnedChildAdt(matchedType))
                    && rebuildArguments[i] is Expr.RecordLit)
                || (rebuildArguments[i] is Expr.Var variable
                    && transferableBindings.Contains(variable.Name)))
            {
                continue;
            }

            return false;
        }

        return true;
    }

    /// <summary>
    /// Lowers match arms as a linear chain of per-arm pattern tests, each falling through to the
    /// next arm on failure. This is the general path that handles guards, literals, tuples, cons
    /// patterns, and nested refinements.
    /// </summary>
    private void LowerMatchArmsLinear(
        Expr.Match match,
        int valueTemp,
        TypeRef valueType,
        TypeRef resultType,
        int resultSlot,
        string endLabel,
        string noMatchLabel,
        bool savedTailPos,
        string? reuseScrutineeName,
        TypeRef.TNamedType? runtimeReuseType,
        bool normalizeStaticStringArms,
        LoweredValueRequest request)
    {
        for (int i = 0; i < match.Cases.Count; i++)
        {
            var caseFailLabel = i == match.Cases.Count - 1 ? noMatchLabel : NewLabel("match_next");
            var armCleanupLabel = NewLabel("match_arm_cleanup");
            _scopes.Push(_scopes.Peek());
            // Save the arena watermark before pattern matching and body evaluation
            // so allocations in guard expressions and the arm body are covered.
            EmitArenaWatermark();
            var (armCursorSlot, armEndSlot) = _arenaWatermarks.Peek();
            PushOwnershipScope();

            EmitLinearArmPatternAndGuard(match, i, valueTemp, valueType, armCleanupLabel);

            ArmReuseContext reuseContext = PublishLinearArmReuseToken(
                match,
                i,
                valueTemp,
                reuseScrutineeName,
                runtimeReuseType);

            LowerMatchArmBodyIntoResult(match.Cases, i, resultType, resultSlot, endLabel, savedTailPos, reuseContext, normalizeStaticStringArms, request);

            EmitLinearArmCleanupPath(armCleanupLabel, armCursorSlot, armEndSlot, caseFailLabel);

            _scopes.Pop();
            if (i < match.Cases.Count - 1)
            {
                Emit(new IrInst.Label(caseFailLabel));
            }
        }
    }

    /// <summary>
    /// Infers and emits one linear arm's pattern tests and bindings, then evaluates its guard
    /// (if any), jumping to the arm cleanup label when the pattern or guard fails.
    /// </summary>
    private void EmitLinearArmPatternAndGuard(Expr.Match match, int i, int valueTemp, TypeRef valueType, string armCleanupLabel)
    {
        var patternBindings = new Dictionary<string, TypeRef>(StringComparer.Ordinal);
        var patternType = InferPatternType(match.Cases[i].Pattern, patternBindings);
        NoteResolvedMatchBinders(valueTemp, patternBindings.Keys);
        NoteMatchedHandedOverClosure(match.Cases[i].Pattern, valueTemp, patternBindings);
        var hasTupleArityMismatch = ValidateTuplePatternArity(Prune(valueType), match.Cases[i].Pattern);
        if (hasTupleArityMismatch)
        {
            RegisterPatternVariableBindings(patternBindings);
        }
        else
        {
            Unify(valueType, patternType);
            EmitPattern(
                match.Cases[i].Pattern,
                valueTemp,
                armCleanupLabel,
                patternBindings,
                new Dictionary<string, int>(StringComparer.Ordinal));
        }

        // Track owned bindings created by pattern matching
        TrackOwnedBindingsInPattern(patternBindings, match.Value, match.Cases[i].Body);

        // If the case has a guard, evaluate it and jump to cleanup label if false
        if (match.Cases[i].Guard is { } guard)
        {
            if (_tcoCtx is not null) _tcoCtx.InTailPosition = false;
            var (guardTemp, guardType) = LowerExpr(guard);
            Unify(guardType, new TypeRef.TBool());
            Emit(new IrInst.JumpIfFalse(guardTemp, armCleanupLabel));
        }

        TrackRuntimeManagedMatchScrutinee(match.Value, valueTemp, valueType, patternBindings, match.Cases[i].Pattern);
    }

    /// <summary>
    /// Publishes one linear arm's dead accumulator node as a reuse token when eligible.
    /// Returns the reuse-token count before publishing so the caller can drop any token
    /// the arm body didn't consume.
    /// </summary>
    private sealed record ArmReuseContext(int TokensBefore, IReadOnlyList<string> AddedLinearNames);

    private ArmReuseContext PublishLinearArmReuseToken(
        Expr.Match match,
        int i,
        int valueTemp,
        string? reuseScrutineeName,
        TypeRef.TNamedType? runtimeReuseType)
    {
        // In-place reuse (#2): publish the dead accumulator node as a reuse token for a same-arity
        // constructor in this arm's body. Only when the body doesn't reference the accumulator
        // again and there is no guard re-test below (payload fields are bound into temps above).
        int reuseTokensBefore = _reuseTokens.Count;
        var addedLinearNames = new List<string>();
        // A constructor pattern's matched cell is a reuse token. Includes nullary cells (e.g.
        // Leaf), whose bare pattern parses as Pattern.Var of a known nullary constructor.
        int? reuseArity = match.Cases[i].Pattern switch
        {
            Pattern.Constructor reuseCtorPat => reuseCtorPat.Patterns.Count,
            Pattern.Var pv when _constructorSymbols.TryGetValue(pv.Name, out var nc) && nc.Arity == 0 => 0,
            Pattern.Cons => 2,
            _ => null,
        };
        if (reuseScrutineeName is not null
            && reuseArity is int reuseArityVal
            && !ExprReferencesName(match.Cases[i].Body, reuseScrutineeName))
        {
            RuntimeReuseCleanup? runtimeCleanup = runtimeReuseType is not null
                && TryGetConstructorSymbol(match.Cases[i].Pattern, out ConstructorSymbol runtimeConstructor)
                    ? CreateRuntimeReuseCleanup(
                        runtimeReuseType,
                        runtimeConstructor,
                        match.Cases[i].Pattern)
                    : null;
            PublishLinearArmDeadCellToken(match.Cases[i], valueTemp, reuseArityVal, runtimeCleanup, reuseScrutineeName);
            if (match.Cases[i].Pattern is Pattern.Cons { Head: Pattern.Var head }
                && _linearReuseNames.Add(head.Name))
            {
                // A list specialization starts from a deep-unique spine. Its head owns a unique
                // pointer-bearing value as well, so a nested match may reuse that child cell before
                // the enclosing cons rebuild consumes the list-cell token.
                addedLinearNames.Add(head.Name);
            }
        }

        return new ArmReuseContext(reuseTokensBefore, addedLinearNames);
    }

    private void RecordReuseTokenUniquenessDecision(
        Pattern pattern,
        string sourceName,
        int valueTemp,
        bool runtimeManaged)
    {
        _reuseDecisions.Add(
            new ReuseDecision(
                _activeFunctionOrigin
                    ?? throw new InvalidOperationException(
                        "A reuse token must belong to an active function."),
                ReuseDecisionKind.RuntimeUniquenessCheck,
                ReuseDecisionMechanism.ReuseToken,
                runtimeManaged
                    ? ReuseDecisionOutcome.Required
                    : ReuseDecisionOutcome.Omitted,
                runtimeManaged
                    ? ReuseDecisionReason.RuntimeManagedReuseCandidate
                    : ReuseDecisionReason.StaticallyUniqueReuseCandidate,
                new ReuseDecisionCandidate(
                    ReuseCandidateKind.Value,
                    sourceName,
                    Temp: valueTemp),
                RelatedGeneratedLabel: null,
                ResolveSourceLocation(AstSpans.GetOrDefault(pattern))));
    }

    /// <summary>
    /// Lowers one arm's body, unifies its type with the match result type, and stores the value
    /// into the result slot before jumping to the match end label. Shared by the linear and
    /// tag-switch arm lowerings.
    /// </summary>
    private void LowerMatchArmBodyIntoResult(
        IReadOnlyList<MatchCase> cases,
        int i,
        TypeRef resultType,
        int resultSlot,
        string endLabel,
        bool savedTailPos,
        ArmReuseContext reuseContext,
        bool normalizeStaticStringArms,
        LoweredValueRequest request)
    {
        ResourceBranches resources = _matchArmResources.Peek();
        resources.BeginArmBody();
        // Each case body IS in tail position (if the match itself is)
        if (_tcoCtx is not null) _tcoCtx.InTailPosition = savedTailPos;
        var armCredits = BeginExclusiveBranch(cases.Where((_, j) => j != i).Select(c => c.Body));
        EnterGeneralRcBranch(endLabel, i);
        ReleaseLetBoundLiteralRetainsUnreadInBranch(cases[i].Body, cases.Where((_, j) => j != i).Select(c => c.Body));
        List<Expr> registeredArmResultBranches = [];
        if (ArmResultCopyCandidate(savedTailPos, request) && _ownershipScopes.Count > 0)
        {
            RegisterArmResultBranches(cases[i].Body, _ownershipScopes.Peek(), registeredArmResultBranches);
        }

        var (bodyTemp, bodyType) = NotingMatchArmBody(() => WithMatchArmResultClosures(cases[i].Body, () => LowerMatchArmExpressionWithReuseContext(
            cases[i].Body, reuseContext.TokensBefore, normalizeStaticStringArms, request)));
        UnregisterArmResultBranches(registeredArmResultBranches);
        LeaveGeneralRcBranch();
        foreach (string name in reuseContext.AddedLinearNames)
        {
            _linearReuseNames.Remove(name);
        }
        EndExclusiveBranch(armCredits);
        if (_tcoCtx is not null) _tcoCtx.InTailPosition = false;

        ReleaseUnconsumedReuseTokens(reuseContext.TokensBefore);

        using (PushDiagnosticContext($"in match arm {i + 1}"))
        {
            using (PushDiagnosticCode(DiagnosticCodes.MatchBranchTypeMismatch))
            {
                Unify(resultType, bodyType);
            }
        }
        bodyTemp = NormalizeParameterPassthroughBranch(cases[i].Body, bodyTemp);
        bodyTemp = TransferDirectRuntimeManagedBranchResult(cases[i].Body, bodyTemp, savedTailPos, matchArm: true);
        bodyTemp = OwnPartOfArmOwner(NormalizeArmResultBorrowingArmOwner(cases[i].Body, bodyTemp, bodyType, savedTailPos, request, endLabel, i), bodyType);
        Emit(new IrInst.StoreLocal(resultSlot, bodyTemp));
        IrInst.StoreLocal armStore = (IrInst.StoreLocal)_inst[^1];
        NoteOwnersReadThroughLetsOfArm(cases[i].Body, bodyTemp, bodyType);
        KeepOwnersReadByArmResult(bodyTemp, bodyType);
        KeepArmOwnersBorrowedByResultClosure((bodyTemp, bodyType));
        int armFinalTemp = PopOwnershipScope(bodyType, bodyTemp);
        if (armFinalTemp != bodyTemp)
        {
            // Copy-out occurred: update the result slot with the freshly allocated copy.
            Emit(new IrInst.StoreLocal(resultSlot, armFinalTemp));
            armStore = (IrInst.StoreLocal)_inst[^1];
        }
        if (_runtimeManagedMatchResultArms.TryPeek(out List<MatchArmResultOwnership>? runtimeManagedArms)
            && runtimeManagedArms is not null)
        {
            runtimeManagedArms.Add(new MatchArmResultOwnership(
                IsRuntimeManagedResultTemp(armFinalTemp),
                IsNewlyProducedRcTemp(armFinalTemp),
                armStore,
                bodyType));
        }
        EmitArmEnd(armStore, new IrInst.Jump(endLabel), resources);
        resources.EndBranch();
    }

    // An arm whose result is an arena aggregate built from parts of a reference-counted owner the
    // arm's own scope releases at its exit (`| (moduleName, local) -> Qualified(moduleName)(local)`
    // over a fresh tuple, the match an argument of a call) would hand the join cells that point
    // into the released owner. Outside a transferring context nothing retains those parts, so the
    // result is copied onto the reference-counted heap first, with references of its own to every
    // reference-counted part, as an `if` branch borrowing a live owner is
    // (NormalizeBranchResultBorrowingRuntimeOwner). A transferring or tail arm retains the parts
    // itself. An arm whose result is an `if` or a nested `match` decides the same per branch, against
    // the owners of every enclosing arm it stands as the result of. The copy is kept in an owned slot
    // released at the function's exit, as a call result is (LowerGeneralRcCallResult), so the
    // consuming call or let leaves nothing behind.
    private static bool ArmResultOwnerCopyEnabled
        => RuleSwitches.ARMRESULTOWNERCOPY;

    // The result-position branches of the arms being lowered (through `let` bodies, `if` branches
    // and nested `match` arms), each with the scopes of the arms whose result it is.
    private readonly Dictionary<Expr, List<Dictionary<string, OwnershipInfo>>> _armResultBranchScopes =
        new(ReferenceEqualityComparer.Instance);

    private static bool ArmResultCopyCandidate(bool tailPosition, LoweredValueRequest request)
        => ArmResultOwnerCopyEnabled && !tailPosition && !request.TransfersRuntimeManagedChildren;

    // Registers the branches standing as the arm body's result under the arm's scope, appending
    // each one registered to `registered` for the unregistration after the arm.
    private void RegisterArmResultBranches(Expr body, Dictionary<string, OwnershipInfo> armScope, List<Expr> registered)
    {
        Expr result = body;
        while (result is Expr.Let let)
        {
            result = let.Body;
        }

        switch (result)
        {
            case Expr.If conditional:
                RegisterArmResultBranch(conditional.Then, armScope, registered);
                RegisterArmResultBranch(conditional.Else, armScope, registered);
                break;
            case Expr.Match match:
                foreach (MatchCase matchCase in match.Cases)
                {
                    RegisterArmResultBranch(matchCase.Body, armScope, registered);
                }

                break;
        }
    }

    private void RegisterArmResultBranch(Expr branch, Dictionary<string, OwnershipInfo> armScope, List<Expr> registered)
    {
        if (!_armResultBranchScopes.TryGetValue(branch, out List<Dictionary<string, OwnershipInfo>>? scopes))
        {
            scopes = [];
            _armResultBranchScopes[branch] = scopes;
        }

        scopes.Add(armScope);
        registered.Add(branch);
        RegisterArmResultBranches(branch, armScope, registered);
    }

    private void UnregisterArmResultBranches(List<Expr> registered)
    {
        foreach (Expr branch in registered)
        {
            if (_armResultBranchScopes.TryGetValue(branch, out List<Dictionary<string, OwnershipInfo>>? scopes))
            {
                scopes.RemoveAt(scopes.Count - 1);
                if (scopes.Count == 0)
                {
                    _armResultBranchScopes.Remove(branch);
                }
            }
        }
    }

    // Whether the aggregate a branch or arm returns borrows an owner of one of the given scopes.
    private bool BorrowsOwnerOfScopes(Expr result, IEnumerable<Dictionary<string, OwnershipInfo>> scopes)
        => CollectBorrowedRuntimeOwners(result) is { Count: > 0 } owners
            && scopes.Any(scope => owners.Exists(owner => scope.Values.Any(scoped => ReferenceEquals(scoped, owner))));

    // The copy, kept in an owned slot the function releases at its exit (a loop releases the slot's
    // earlier value at its back edge), handed on without a runtime-managed fact. Only a value of the
    // contract's types, as a call result is (LowerGeneralRcCallResult): the function's return
    // retains or normalizes such a value before its owned slots are released
    // (FinishGeneralRcFunctionResult), so a copy that is also the function's result outlives the
    // slot. Any other copy is handed on owned, as the consumer takes a fresh value.
    private int KeepArmResultCopyOwned(int copyTemp, TypeRef type)
    {
        if (copyTemp < 0
            || !GeneralRcEnabled
            || !IsRuntimeManagedResultTemp(copyTemp)
            || !IsGeneralRcValueType(Prune(type)))
        {
            return copyTemp;
        }

        int ownedSlot = NewLocal();
        int predecessorSlot = SaveGeneralRcOwnedPredecessor(ownedSlot);
        Emit(new IrInst.StoreLocal(ownedSlot, copyTemp));
        GeneralRcOwnedSlot owned = RegisterGeneralRcOwnedSlot(ownedSlot, Prune(type));
        RegisterGeneralRcOwnedPredecessor(predecessorSlot, Prune(type), owned.Binders, ownedSlot);
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, ownedSlot));
        return resultTemp;
    }

    // The arm form: the arm's own scope, and the scopes of the arms whose result this arm's match is.
    private int NormalizeArmResultBorrowingArmOwner(Expr body, int bodyTemp, TypeRef bodyType, bool tailPosition, LoweredValueRequest request, string endLabel, int arm)
    {
        if (!ArmResultCopyCandidate(tailPosition, request)
            || IsRuntimeManagedResultTemp(bodyTemp)
            || CanArenaReset(Prune(bodyType))
            || _ownershipScopes.Count == 0)
        {
            return bodyTemp;
        }

        List<Dictionary<string, OwnershipInfo>> scopes = [_ownershipScopes.Peek()];
        if (_armResultBranchScopes.TryGetValue(body, out List<Dictionary<string, OwnershipInfo>>? outer))
        {
            scopes.AddRange(outer);
        }

        Expr result = ResultThroughLetAliases(body);
        if (!BorrowsOwnerOfScopes(result, scopes))
        {
            return bodyTemp;
        }

        int copyTemp = CopyArenaResultBorrowingArmOwner(bodyTemp);
        if (copyTemp == bodyTemp)
        {
            NoteOwnersReadByArmResult(result, bodyType, scopes);
        }

        EnterGeneralRcBranch(endLabel, arm);
        int keptTemp = KeepArmResultCopyOwned(copyTemp, bodyType);
        LeaveGeneralRcBranch();
        return keptTemp;
    }

    // The `if` branch form: a branch standing as an arm's result that returns an arena aggregate
    // borrowing that arm's owners is copied and kept the same way.
    private int NormalizeIfBranchBorrowingArmOwner(Expr branch, Expr result, int branchTemp)
    {
        if (!ArmResultOwnerCopyEnabled
            || IsRuntimeManagedResultTemp(branchTemp)
            || !_armResultBranchScopes.TryGetValue(branch, out List<Dictionary<string, OwnershipInfo>>? scopes)
            || !_tempOwnershipFacts.TryGetValue(branchTemp, out LoweredTempOwnershipFact? fact)
            || fact.Type is not { } type
            || CanArenaReset(Prune(type))
            || !BorrowsOwnerOfScopes(result, scopes))
        {
            return branchTemp;
        }

        int copyTemp = CopyArenaResultBorrowingArmOwner(branchTemp);
        if (copyTemp == branchTemp)
        {
            NoteOwnersReadByArmResult(result, type, scopes);
        }

        return KeepArmResultCopyOwned(copyTemp, type);
    }

    // The copy takes a reference to every counted part. An arena cell over a part of the loop's
    // parameter beside one of the arm's (`match st with | Ls(_, g) -> Ls(js)(g)` in the arm that
    // bound `js`) took one of its own to `g`, and nothing releases an arena cell's: it is given back
    // behind the copy (GRC_NO_ARMRESULTCELLRETAINS).
    private int CopyArenaResultBorrowingArmOwner(int resultTemp)
    {
        int copyTemp = NormalizeBranchResultBorrowingRuntimeOwner(resultTemp);
        if (RuleSwitches.ARMRESULTCELLRETAINS)
        {
            ReleaseRetainsOfCopiedArenaCell(resultTemp, copyTemp);
        }

        return copyTemp;
    }

    private (int Temp, TypeRef Type) LowerMatchArmExpressionWithReuseContext(
        Expr body,
        int reuseTokensBefore,
        bool normalizeStaticStringArm,
        LoweredValueRequest request)
    {
        IrFunctionOrigin? savedReuseArmOrigin = _activeReuseArmOrigin;
        if (_reuseTokens.Count > reuseTokensBefore)
        {
            _activeReuseArmOrigin = _activeFunctionOrigin;
        }

        try
        {
            return LowerMatchArmExpression(
                body,
                reuseTokensBefore,
                normalizeStaticStringArm,
                request);
        }
        finally
        {
            _activeReuseArmOrigin = savedReuseArmOrigin;
        }
    }

    private (int Temp, TypeRef Type) LowerMatchArmExpression(
        Expr body,
        int reuseTokensBefore,
        bool normalizeStaticStringArm,
        LoweredValueRequest request)
    {
        TypeRef.TNamedType? runtimeReuseType = _reuseTokens
            .Skip(reuseTokensBefore)
            .Select(token => token.RuntimeCleanup?.Type)
            .FirstOrDefault(type => type is not null);
        request = request.WithRuntimeAdtContext(
            childBindings: null,
            reuseType: runtimeReuseType);
        if (normalizeStaticStringArm && TryLowerStaticStringNormalizedBranch(body, request) is { } normalized)
        {
            return normalized;
        }

        return LowerExpr(body, request).AsPair();
    }

    private void ReleaseUnconsumedReuseTokens(int reuseTokensBefore)
    {
        for (int i = reuseTokensBefore; i < _reuseTokens.Count; i++)
        {
            ReuseToken token = _reuseTokens[i];
            if (token.Counted)
            {
                ReleaseUnconsumedCountedToken(token);
            }

            if (token.RuntimeCleanup is not { } cleanup)
            {
                RecordReuseTokenDisposition(
                    token,
                    ReuseDecisionOutcome.Discarded,
                    ReuseDecisionReason.UnconsumedArenaTokenDiscarded);
                continue;
            }

            int zeroTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(zeroTemp, 0));
            int hasTokenTemp = NewTemp();
            Emit(new IrInst.CmpIntNe(hasTokenTemp, token.Temp, zeroTemp));
            string releasedLabel = NewLabel("reuse_token_released");
            Emit(new IrInst.JumpIfFalse(hasTokenTemp, releasedLabel));
            EmitKnownConstructorRuntimeManagedAdtDrop(
                token.Temp,
                cleanup.Type,
                cleanup.Constructor,
                knownUnique: true);
            Emit(new IrInst.Label(releasedLabel));
            RecordReuseTokenDisposition(
                token,
                ReuseDecisionOutcome.Released,
                ReuseDecisionReason.UnconsumedRuntimeTokenReleased);
        }

        if (_reuseTokens.Count > reuseTokensBefore)
        {
            _reuseTokens.RemoveRange(reuseTokensBefore, _reuseTokens.Count - reuseTokensBefore);
        }
    }

    /// <summary>
    /// Emits a linear arm's cleanup path (Label → RestoreArenaState → ReclaimArenaChunks → Jump):
    /// when pattern/guard fails, restore the arena watermark to reclaim any heap
    /// allocations made during pattern matching or guard evaluation. This is always
    /// safe on the failure path because no result escapes from a failed arm — all
    /// allocations between the watermark and the current cursor are unreachable garbage.
    /// </summary>
    private void EmitLinearArmCleanupPath(string armCleanupLabel, int armCursorSlot, int armEndSlot, string caseFailLabel)
    {
        int armCleanupPreRestoreEndSlot = NewLocal();
        Emit(new IrInst.Label(armCleanupLabel));
        // A guard expression can perform a one-shot capability operation; its pending post must
        // survive the failed-arm cleanup.
        var armCleanupSkipLabel = BeginLivePostsGuard();
        Emit(new IrInst.RestoreArenaState(armCursorSlot, armEndSlot, armCleanupPreRestoreEndSlot));
        Emit(new IrInst.ReclaimArenaChunks(armEndSlot, armCleanupPreRestoreEndSlot));
        EndLivePostsGuard(armCleanupSkipLabel);
        Emit(new IrInst.Jump(caseFailLabel));
    }

    /// <summary>
    /// Emits the non-exhaustiveness diagnostics for a match. Runs regardless of whether the arms
    /// were lowered linearly or as a tag switch — exhaustiveness checking is independent of the
    /// dispatch strategy.
    /// </summary>
    private void EmitMatchExhaustivenessDiagnostics(
        Expr.Match match,
        IReadOnlyList<MatchCase> diagnosticCases,
        TypeRef valueType,
        bool hasAnyTuplePattern)
    {
        var prunedValueType = Prune(valueType);
        var missingAdtConstructors = GetMissingAdtConstructors(prunedValueType, diagnosticCases);
        var missingListCases = GetMissingListCases(prunedValueType, diagnosticCases);
        var hasConstructorPatterns = HasConstructorPattern(diagnosticCases);
        var hasTuplePatternArm = prunedValueType is TypeRef.TTuple && hasAnyTuplePattern;
        bool reportedNonExhaustive = false;
        var matchPos = match.Pos ?? 0;
        if (missingAdtConstructors is not null)
        {
            if (missingAdtConstructors.Count > 0)
            {
                if (TryBuildMissingResultDiagnostic(prunedValueType, missingAdtConstructors, out var resultDiagnostic))
                {
                    _diag.Error(matchPos, resultDiagnostic);
                }
                else
                {
                    _diag.Error(matchPos, FormatMissingConstructorsDiagnostic(missingAdtConstructors));
                }

                reportedNonExhaustive = true;
            }
        }
        else if (missingListCases is not null)
        {
            foreach (var missingCase in missingListCases)
            {
                _diag.Error(matchPos, $"Non-exhaustive match expression. Missing case: {missingCase}.");
                reportedNonExhaustive = true;
            }
        }
        else if (!hasTuplePatternArm && !hasConstructorPatterns && !IsDefinitelyExhaustive(diagnosticCases) && !IsBoolExhaustive(diagnosticCases))
        {
            _diag.Error(matchPos, "Non-exhaustive match expression.");
            reportedNonExhaustive = true;
        }

        if (!reportedNonExhaustive &&
            TryGetMissingPattern(prunedValueType, diagnosticCases.Where(c => c.Guard is null).Select(c => c.Pattern).ToList(), out var missingPattern))
        {
            _diag.Error(matchPos, $"Non-exhaustive match expression. Missing case: {FormatPattern(missingPattern)}.");
        }
    }

    /// <summary>
    /// Determines whether a match can be lowered to a single tag switch (decision-tree dispatch)
    /// instead of a linear chain of tag comparisons. Eligible when there are more than four arms,
    /// every arm is a guard-free constructor pattern (including nullary constructors) over the same
    /// ADT, all constructor tags are distinct, and every payload sub-pattern is trivial
    /// (a wildcard or a plain variable binding) so field extraction can never fail.
    /// </summary>
    private bool TryPlanTagSwitch(IReadOnlyList<MatchCase> cases, out List<(ConstructorSymbol Ctor, long Tag)> plan)
    {
        const int LinearThreshold = 4;
        plan = null!;
        if (cases.Count <= LinearThreshold)
        {
            return false;
        }

        var result = new List<(ConstructorSymbol, long)>(cases.Count);
        var seenTags = new HashSet<int>();
        string? adtName = null;

        foreach (var matchCase in cases)
        {
            if (matchCase.Guard is not null)
            {
                return false;
            }

            if (!TryGetConstructorSymbol(matchCase.Pattern, out var ctor))
            {
                return false;
            }

            if (matchCase.Pattern is Pattern.Constructor ctorPattern)
            {
                if (ctorPattern.Patterns.Count != ctor.Arity || !ctorPattern.Patterns.All(IsTrivialSubPattern))
                {
                    return false;
                }
            }

            adtName ??= ctor.ParentType;
            if (!string.Equals(adtName, ctor.ParentType, StringComparison.Ordinal))
            {
                return false;
            }

            int tag = GetConstructorTag(ctor);
            if (!seenTags.Add(tag))
            {
                return false;
            }

            result.Add((ctor, tag));
        }

        plan = result;
        return true;
    }

    /// <summary>
    /// A sub-pattern that can never fail and binds at most one variable, so it is safe to extract
    /// behind a tag switch without a fallback path. A variable that names a nullary constructor is
    /// itself a constructor test and is therefore not trivial.
    /// </summary>
    private bool IsTrivialSubPattern(Pattern pattern)
    {
        if (pattern is Pattern.Wildcard)
        {
            return true;
        }

        return pattern is Pattern.Var v &&
            !(_constructorSymbols.TryGetValue(v.Name, out var ctor) && ctor.Arity == 0);
    }

    /// <summary>
    /// Lowers match arms as a single tag switch: read the ADT tag once, dispatch directly to the
    /// matching arm, and bind that constructor's fields without re-testing the tag. Sub-patterns
    /// are guaranteed trivial by <see cref="TryPlanTagSwitch"/>, so no per-arm failure path is
    /// needed; the switch default handles the (diagnosed) non-exhaustive case.
    /// </summary>
    private void LowerMatchArmsViaTagSwitch(
        Expr matchValue,
        IReadOnlyList<MatchCase> cases,
        List<(ConstructorSymbol Ctor, long Tag)> plan,
        int valueTemp,
        TypeRef valueType,
        TypeRef resultType,
        int resultSlot,
        string endLabel,
        string noMatchLabel,
        bool savedTailPos,
        string? reuseScrutineeName = null,
        TypeRef.TNamedType? runtimeReuseType = null,
        bool normalizeStaticStringArms = false,
        LoweredValueRequest request = default)
    {
        var armLabels = new string[cases.Count];
        var switchCases = new List<(long Tag, string Label)>(cases.Count);
        for (int i = 0; i < cases.Count; i++)
        {
            armLabels[i] = NewLabel("match_arm");
            switchCases.Add((plan[i].Tag, armLabels[i]));
        }

        // A single-constructor (tagless) scrutinee has nothing to switch on: its one arm is the
        // only possible shape, so control falls straight into that arm's label below.
        if (!IsSoleTaglessCase(cases))
        {
            int tagTemp = NewTemp();
            Emit(new IrInst.GetAdtTag(tagTemp, valueTemp));
            Emit(new IrInst.SwitchTag(tagTemp, switchCases, noMatchLabel));
        }

        for (int i = 0; i < cases.Count; i++)
        {
            Emit(new IrInst.Label(armLabels[i]));

            _scopes.Push(_scopes.Peek());
            EmitArenaWatermark();
            PushOwnershipScope();

            EmitTagSwitchArmPattern(matchValue, cases, i, plan[i].Ctor, valueTemp, valueType, noMatchLabel);

            ArmReuseContext reuseContext = PublishTagSwitchArmReuseToken(
                cases,
                i,
                plan[i].Ctor,
                valueTemp,
                reuseScrutineeName,
                runtimeReuseType);

            LowerMatchArmBodyIntoResult(cases, i, resultType, resultSlot, endLabel, savedTailPos, reuseContext, normalizeStaticStringArms, request);

            _scopes.Pop();
        }
    }

    // Tag-group switch
    // A generalization of TryPlanTagSwitch/LowerMatchArmsViaTagSwitch for a match with a nested or
    // repeated-tag sub-pattern (the exact shape that previously fell all the way back to fully
    // linear lowering, e.g. `Leaf -> 0 | Node(Leaf,_,Leaf) -> 1 | Node(l,_,r) -> 2`): cases are
    // grouped by their outer constructor tag (in first-seen order), sharing one GetAdtTag/SwitchTag
    // test across every case with that tag — including more than one case per tag, unlike
    // TryPlanTagSwitch — while a tag group with more than one case, or a single non-trivial case,
    // falls back to linear per-case testing *within that group only*, reusing the exact same
    // per-arm pattern-testing/binding/reuse-token machinery LowerMatchArmsLinear already uses for
    // the whole match (EmitLinearArmPatternAndGuard/PublishLinearArmReuseToken/
    // LowerMatchArmBodyIntoResult/EmitLinearArmCleanupPath, unmodified) — this pass only decides
    // *grouping*, never re-implements pattern testing or RC/reuse bookkeeping itself. Cases are
    // never reordered or duplicated across groups: each original case is lowered at exactly one
    // site, in its original relative order, matching the reuse machinery's existing one-arm-one-
    // emission-site assumption exactly. Column reordering, multi-level column selection beyond one
    // outer tag, and guard interaction within a group are explicitly out of scope for now.
    private sealed record TagGroup(ConstructorSymbol Ctor, long Tag)
    {
        public List<int> CaseIndices { get; } = [];

        // True only while this group has exactly one case and that case's own sub-pattern is
        // fully trivial — the exact shape TryPlanTagSwitch's dedicated per-arm fast path already
        // handles with no redundant tag re-test. Set false the moment a second case joins, or the
        // first case turns out non-trivial; never reset back to true afterward.
        public bool IsTrivialSingleCase { get; set; } = true;
    }

    private bool TryPlanTagGroupSwitch(IReadOnlyList<MatchCase> cases, out List<TagGroup> groups, out int? defaultCaseIndex)
    {
        groups = null!;
        defaultCaseIndex = null;
        if (cases.Count == 0)
        {
            return false;
        }

        var orderedGroups = new List<TagGroup>();
        var groupByTag = new Dictionary<long, TagGroup>();
        string? adtName = null;
        bool anyGroupNeedsLinearFallback = false;

        for (int i = 0; i < cases.Count; i++)
        {
            var matchCase = cases[i];
            if (matchCase.Guard is not null)
            {
                return false;
            }

            if (!TryGetConstructorSymbol(matchCase.Pattern, out var ctor))
            {
                // Not a resolvable constructor pattern — only safe as a single trailing default
                // (a bare wildcard/var matches any tag); anything else, or one appearing before
                // the end, declines to the existing, fully-conservative linear fallback.
                if (i != cases.Count - 1 || matchCase.Pattern is not (Pattern.Wildcard or Pattern.Var))
                {
                    return false;
                }

                defaultCaseIndex = i;
                break;
            }

            adtName ??= ctor.ParentType;
            if (!string.Equals(adtName, ctor.ParentType, StringComparison.Ordinal))
            {
                return false;
            }

            if (!AddCaseToTagGroup(matchCase, i, ctor, orderedGroups, groupByTag))
            {
                anyGroupNeedsLinearFallback = true;
            }
        }

        if (!anyGroupNeedsLinearFallback)
        {
            // Every group has exactly one, fully-trivial case: exactly the shape TryPlanTagSwitch
            // already handles (and, when it applies, more efficiently, via its dedicated fast
            // per-arm path with no redundant tag re-test) — let that existing path take it.
            return false;
        }

        groups = orderedGroups;
        return true;
    }

    /// <summary>
    /// Adds one case to its tag's group (creating the group on first sight, in first-seen order),
    /// and returns whether this tag's group must fall back to linear per-case testing: either it
    /// now has more than one case (the whole point of this pass over TryPlanTagSwitch, which only
    /// ever allows one case per tag), or this case's own sub-pattern is not fully trivial.
    /// </summary>
    private bool AddCaseToTagGroup(
        MatchCase matchCase, int caseIndex, ConstructorSymbol ctor,
        List<TagGroup> orderedGroups, Dictionary<long, TagGroup> groupByTag)
    {
        long tag = GetConstructorTag(ctor);
        bool isFirstCaseForTag = !groupByTag.TryGetValue(tag, out var group);
        if (isFirstCaseForTag)
        {
            group = new TagGroup(ctor, tag);
            groupByTag[tag] = group;
            orderedGroups.Add(group);
        }

        bool caseIsTrivial = matchCase.Pattern is not Pattern.Constructor ctorPattern
            || (ctorPattern.Patterns.Count == ctor.Arity && ctorPattern.Patterns.All(IsTrivialSubPattern));
        bool isTrivialSingleCaseSoFar = isFirstCaseForTag && caseIsTrivial;

        group!.CaseIndices.Add(caseIndex);
        group.IsTrivialSingleCase = isTrivialSingleCaseSoFar;
        return isTrivialSingleCaseSoFar;
    }

    private void LowerMatchArmsViaTagGroupSwitch(
        Expr.Match match,
        List<TagGroup> groups,
        int? defaultCaseIndex,
        int valueTemp,
        TypeRef valueType,
        TypeRef resultType,
        int resultSlot,
        string endLabel,
        string noMatchLabel,
        bool savedTailPos,
        string? reuseScrutineeName,
        TypeRef.TNamedType? runtimeReuseType,
        bool normalizeStaticStringArms,
        LoweredValueRequest request)
    {
        var groupLabels = new string[groups.Count];
        var switchCases = new List<(long Tag, string Label)>(groups.Count);
        for (int g = 0; g < groups.Count; g++)
        {
            groupLabels[g] = NewLabel("match_group");
            switchCases.Add((groups[g].Tag, groupLabels[g]));
        }

        string defaultLabel = defaultCaseIndex is not null ? NewLabel("match_group_default") : noMatchLabel;

        // A single-constructor (tagless) scrutinee has exactly one group and nothing to switch
        // on: control falls straight into that group's label below. Its per-case sub-pattern
        // tests still run inside the group, and can still fall through to the default arm.
        if (!(groups.Count == 1 && IsTaglessConstructor(groups[0].Ctor)))
        {
            int tagTemp = NewTemp();
            Emit(new IrInst.GetAdtTag(tagTemp, valueTemp));
            Emit(new IrInst.SwitchTag(tagTemp, switchCases, defaultLabel));
        }

        // A group's last case failing its own sub-pattern test (the tag matched, but a nested
        // literal, tuple or constructor did not) does not mean nothing matches: a trailing
        // wildcard/variable case still covers it, exactly as in the linear lowering, so the
        // group falls through to that default arm. Only without a default is it a real no-match.
        string groupFailLabel = defaultLabel;

        for (int g = 0; g < groups.Count; g++)
        {
            Emit(new IrInst.Label(groupLabels[g]));
            if (groups[g].IsTrivialSingleCase)
            {
                // No other case shares this tag and this one case's own sub-pattern is fully
                // trivial: the switch above already proved the tag, so this can use the exact
                // same no-redundant-retest fast path TryPlanTagSwitch's own per-arm emission
                // uses, instead of LowerTagGroupCasesLinearly's general per-case pattern test
                // (which would otherwise re-test this same, already-known tag for no reason).
                LowerTrivialSingleCaseGroupArm(
                    match, groups[g].CaseIndices[0], groups[g].Ctor, valueTemp, valueType, resultType, resultSlot,
                    endLabel, groupFailLabel, savedTailPos, reuseScrutineeName, runtimeReuseType,
                    normalizeStaticStringArms, request);
            }
            else
            {
                LowerTagGroupCasesLinearly(
                    match, groups[g].CaseIndices, valueTemp, valueType, resultType, resultSlot, endLabel, groupFailLabel,
                    savedTailPos, reuseScrutineeName, runtimeReuseType, normalizeStaticStringArms, request);
            }
        }

        if (defaultCaseIndex is int defaultIndex)
        {
            Emit(new IrInst.Label(defaultLabel));
            LowerTagGroupCasesLinearly(
                match, [defaultIndex], valueTemp, valueType, resultType, resultSlot, endLabel, noMatchLabel,
                savedTailPos, reuseScrutineeName, runtimeReuseType, normalizeStaticStringArms, request);
        }
    }

    /// <summary>
    /// Lowers a single case whose tag was already proven by the outer switch and whose own
    /// sub-pattern is fully trivial, reusing the exact same no-redundant-retest per-arm emission
    /// <see cref="LowerMatchArmsViaTagSwitch"/> uses (EmitTagSwitchArmPattern/
    /// PublishTagSwitchArmReuseToken), unmodified.
    /// </summary>
    private void LowerTrivialSingleCaseGroupArm(
        Expr.Match match,
        int i,
        ConstructorSymbol ctor,
        int valueTemp,
        TypeRef valueType,
        TypeRef resultType,
        int resultSlot,
        string endLabel,
        string noMatchLabel,
        bool savedTailPos,
        string? reuseScrutineeName,
        TypeRef.TNamedType? runtimeReuseType,
        bool normalizeStaticStringArms,
        LoweredValueRequest request)
    {
        _scopes.Push(_scopes.Peek());
        EmitArenaWatermark();
        PushOwnershipScope();

        EmitTagSwitchArmPattern(match.Value, match.Cases, i, ctor, valueTemp, valueType, noMatchLabel);

        ArmReuseContext reuseContext = PublishTagSwitchArmReuseToken(
            match.Cases, i, ctor, valueTemp, reuseScrutineeName, runtimeReuseType);

        LowerMatchArmBodyIntoResult(match.Cases, i, resultType, resultSlot, endLabel, savedTailPos, reuseContext, normalizeStaticStringArms, request);

        _scopes.Pop();
    }

    /// <summary>
    /// Lowers a subset of a match's cases (in their original relative order) as a linear chain,
    /// reusing the exact per-arm testing/binding/reuse-token/cleanup machinery
    /// <see cref="LowerMatchArmsLinear"/> uses for the whole match unmodified — the only
    /// difference is the fail target for the group's last case, which falls through to the
    /// group switch's own default (or the match's overall not-exhaustive path) rather than
    /// testing every other arm of the whole match.
    /// </summary>
    private void LowerTagGroupCasesLinearly(
        Expr.Match match,
        IReadOnlyList<int> caseIndices,
        int valueTemp,
        TypeRef valueType,
        TypeRef resultType,
        int resultSlot,
        string endLabel,
        string noMatchLabel,
        bool savedTailPos,
        string? reuseScrutineeName,
        TypeRef.TNamedType? runtimeReuseType,
        bool normalizeStaticStringArms,
        LoweredValueRequest request)
    {
        for (int k = 0; k < caseIndices.Count; k++)
        {
            int i = caseIndices[k];
            var caseFailLabel = k == caseIndices.Count - 1 ? noMatchLabel : NewLabel("match_group_next");
            var armCleanupLabel = NewLabel("match_arm_cleanup");
            _scopes.Push(_scopes.Peek());
            EmitArenaWatermark();
            var (armCursorSlot, armEndSlot) = _arenaWatermarks.Peek();
            PushOwnershipScope();

            EmitLinearArmPatternAndGuard(match, i, valueTemp, valueType, armCleanupLabel);

            ArmReuseContext reuseContext = PublishLinearArmReuseToken(
                match, i, valueTemp, reuseScrutineeName, runtimeReuseType);

            LowerMatchArmBodyIntoResult(match.Cases, i, resultType, resultSlot, endLabel, savedTailPos, reuseContext, normalizeStaticStringArms, request);

            EmitLinearArmCleanupPath(armCleanupLabel, armCursorSlot, armEndSlot, caseFailLabel);

            _scopes.Pop();
            if (k < caseIndices.Count - 1)
            {
                Emit(new IrInst.Label(caseFailLabel));
            }
        }
    }

    /// <summary>
    /// Infers one tag-switch arm's pattern type and binds its payload fields into the arm scope.
    /// </summary>
    private void EmitTagSwitchArmPattern(Expr matchValue, IReadOnlyList<MatchCase> cases, int i, ConstructorSymbol ctor, int valueTemp, TypeRef valueType, string noMatchLabel)
    {
        var patternBindings = new Dictionary<string, TypeRef>(StringComparer.Ordinal);
        var patternType = InferPatternType(cases[i].Pattern, patternBindings);
        NoteResolvedMatchBinders(valueTemp, patternBindings.Keys);
        Unify(valueType, patternType);

        // The tag is already matched by the switch; only extract and bind payload fields.
        if (cases[i].Pattern is Pattern.Constructor ctorPattern)
        {
            EmitConstructorFieldBindings(ctor, ctorPattern, valueTemp, noMatchLabel, patternBindings);
        }

        TrackOwnedBindingsInPattern(patternBindings, matchValue, cases[i].Body);
        TrackRuntimeManagedMatchScrutinee(matchValue, valueTemp, valueType, patternBindings, cases[i].Pattern);
    }

    private void TrackRuntimeManagedMatchScrutinee(
        Expr matchValue,
        int valueTemp,
        TypeRef valueType,
        IReadOnlyDictionary<string, TypeRef> patternBindings,
        Pattern armPattern)
    {
        // Task/coroutine bodies still use scheduler-owned arenas. Until cross-thread RC publication
        // exists, their match payloads must stay on that path instead of entering local RC transfer.
        //
        // Dynamic capability dispatch is the other exclusion: a pending one-shot post's closure (see
        // Lowering.Capabilities.cs's LivePostsIndex) must survive until its handle folds it, and while
        // one is pending an escaping scope's arena copy-out is skipped rather than performed (see
        // TryEmitScopeCopyOut/LowerCallCopyOutResult), leaving the value as a raw arena pointer instead
        // of the RC-managed representation this tracking assumes. That skip is only ever reachable once
        // some `handle` has installed a frame, so a program with no `handle` anywhere can never take it
        // — the current function's live-handler effect, not a whole-program capability or handler
        // count, is the right test here.
        if (!AllowsAsyncIndependentRcPlacement || !AllowsOrdinaryRcPlacement)
        {
            return;
        }

        NoteTupleBinderParameterSlots(matchValue, armPattern, ScrutineeIsReferenceCountedTuple(matchValue, valueTemp));
        TrackPerceusPatternBindingOwners(patternBindings, armPattern, ScrutineeIsReferenceCountedTuple(matchValue, valueTemp));

        (string? ownerName, HashSet<string>? independentlyTrackedFieldNames) =
            TrackRuntimeManagedMatchScrutineeOwner(matchValue, valueTemp, valueType, patternBindings, armPattern);

        if (ownerName is null)
        {
            return;
        }

        foreach ((string bindingName, TypeRef bindingType) in patternBindings)
        {
            if (independentlyTrackedFieldNames?.Contains(bindingName) == true)
            {
                continue;
            }

            bool hasIndependentPatternOwner = _ownershipScopes.Count > 0
                && _ownershipScopes.Peek().TryGetValue(bindingName, out OwnershipInfo? bindingOwner)
                && bindingOwner.PerceusPatternOwner;
            if (!CanArenaReset(Prune(bindingType)) && !hasIndependentPatternOwner)
            {
                LeaveClosurePartToItsOwner(bindingName, ownerName);
                SetScopedOwnershipAlias(bindingName, ownerName);
                NoteMatchedPart(bindingName, ownerName);
            }
        }
    }

    // A closure bound out of a reference-counted value (`match make(n) with (Action(f), ns) -> ns`)
    // is reference-counted itself and released with that value. The cleanup the scope's exit gives a
    // closure of its own does nothing to a counted one but read it, and the value's release is placed
    // after its last use, ahead of that exit: the cleanup then read a released closure
    // (GRC_NO_MATCHEDCLOSUREPARTCLEANUP).
    private void LeaveClosurePartToItsOwner(string bindingName, string ownerName)
    {
        if (RuleSwitches.MATCHEDCLOSUREPARTCLEANUP
            && _ownershipScopes.Peek().TryGetValue(bindingName, out OwnershipInfo? part)
            && part is { RuntimeManaged: false, IsDropped: false, PerceusPatternOwner: false }
            && IsFunctionOwnership(part)
            && LookupOwnedValue(ownerName) is { RuntimeManaged: true })
        {
            part.ReleaseKind = ResourceReleaseKind.Moved;
        }
    }

    private static bool PerformScrutineeOwnerRuleEnabled =>
        RuleSwitches.PERFORMSCRUTINEE;

    /// <summary>
    /// A match directly on a perform result, in a function that may run under a live handler post,
    /// lowers as a `let` binding of the result scoped over the match. The perform site adopts the
    /// arm's result into an owned reference-counted value on both of its branches, but such a
    /// function gives a match scrutinee no owner (a pending post can leave a scope's result as a
    /// raw arena pointer), so the result was never released. The binding owns it instead and
    /// releases it after the match, while the arms read its parts as views copied out of their
    /// scopes as the function's other values are.
    /// </summary>
    private (int, TypeRef) LowerMatchOrPerformScrutineeBinding(Expr.Match match, LoweredValueRequest request)
    {
        if (ResourceChoiceLet(match) is { } boundChoice)
        {
            return LowerExpr(boundChoice, request).AsPair();
        }

        if (!PerformScrutineeOwnerRuleEnabled
            || !IsPerformScrutinee(match.Value)
            || !AllowsAsyncIndependentRcPlacement
            || AllowsOrdinaryRcPlacement)
        {
            (int Temp, TypeRef Type) lowered = LowerMatch(match, request);
            SettleMatchScopedTakenOver(match, lowered.Type);
            return lowered;
        }

        string name = $"$perform_scrutinee_{_nextCapabilitySiteId}";
        Expr.Let binding = new(name, match.Value, match with { Value = new Expr.Var(name) });
        return LowerExpr(binding, request).AsPair();
    }

    // A perform written with the keyword, or the operation call alone (`match Op.op(x) with`), which
    // lowers to the same perform site (GRC_NO_OPERATIONCALLSCRUTINEE).
    private bool IsPerformScrutinee(Expr value)
    {
        if (value is Expr.Perform)
        {
            return true;
        }

        if (!RuleSwitches.OPERATIONCALLSCRUTINEE || value is not Expr.Call)
        {
            return false;
        }

        List<Expr> arguments = [];
        return CollectCallArgs(value, arguments) is Expr.QualifiedVar operation
            && _capabilitySymbols.ContainsKey(operation.Module)
            && arguments.Count > 0;
    }

    /// <summary>
    /// Establishes (or resolves) the single owner whose drop is responsible for a match scrutinee,
    /// returning its tracking name together with the names of any fields that got their own
    /// independent ownership tracking (see <see cref="TrackIndependentlyOwnedMatchFields"/>) and so
    /// must not also be aliased to it by the caller. A scrutinee that is itself an existing owned
    /// variable resolves to that variable's own owner unchanged. Other runtime-managed expressions
    /// produce an owned reference but may share their wrapper, so field transfers check uniqueness.
    /// </summary>
    private (string? OwnerName, HashSet<string>? IndependentlyTrackedFieldNames) TrackRuntimeManagedMatchScrutineeOwner(
        Expr matchValue,
        int valueTemp,
        TypeRef valueType,
        IReadOnlyDictionary<string, TypeRef> patternBindings,
        Pattern armPattern)
    {
        if (matchValue is Expr.Var variable
            && LookupOwnedValue(variable.Name) is { RuntimeManaged: true })
        {
            return (ResolveOwnershipAlias(variable.Name), null);
        }

        if (matchValue is Expr.Var || !IsRuntimeManagedResultTemp(valueTemp))
        {
            return (null, null);
        }

        TypeRef ownedType = Prune(valueType);
        string? typeName = GetOwnedTypeName(ownedType);
        if (typeName is null)
        {
            return (null, null);
        }

        if (TryTrackWholeRuntimeManagedMatchBinding(armPattern, ownedType, typeName) is { } wholeOwner)
        {
            return (wholeOwner, new HashSet<string>(StringComparer.Ordinal) { wholeOwner });
        }

        string ownerName = $"$match_rc_{valueTemp}";
        int ownerSlot = NewLocal();
        Emit(new IrInst.StoreLocal(ownerSlot, valueTemp));

        // A runtime-managed scrutinee owns its fields. Every one of its top-level
        // fields bound directly by a plain name (not `_`, and not a nested sub-pattern one level
        // further in) is extracted by EmitConstructorFieldBindings via a bare GetAdtField — never
        // duplicated. For a unique wrapper, ownership of that field can move from this
        // wrapper to its binding; shared wrappers require an independent field retain first.
        // This wrapper's own eventual drop must never recurse into the transferred field:
        // doing so, on top of whatever that field's own independent tracking later does with it, would
        // release the same allocation twice. Give each such field its own independent tracking (instead
        // of only ever aliasing its name to this wrapper's), and record its index so this wrapper's own
        // drop skips it only on the initial unique/transfer branch. The initially shared branch
        // retains the wrapper's original field responsibility even if other owners leave before
        // cleanup. Nested sub-patterns and wildcard fields stay on the existing aliasing path.
        (HashSet<int>? excludedFieldIndices, HashSet<string>? trackedNames, ConstructorSymbol? matchedCtor) =
            TrackIndependentlyOwnedMatchFields(valueTemp, ownedType, armPattern, patternBindings, out int transferFlagSlot);

        TrackOwnedValue(
            ownerName,
            ownerSlot,
            typeName,
            isResource: false,
            definitionSpan: null,
            ownedType,
            runtimeManaged: true,
            runtimeConstructor: excludedFieldIndices is not null ? matchedCtor : null,
            excludedDropFieldIndices: excludedFieldIndices,
            excludedDropFieldsTransferFlagSlot: transferFlagSlot);

        return (ownerName, excludedFieldIndices is not null ? trackedNames : null);
    }

    /// <summary>
    /// A plain variable pattern owns its entire fresh scrutinee. Reuse that binding's emitted slot
    /// instead of creating a second owner slot for the same single reference; an unused synthetic
    /// slot would otherwise be dropped immediately and leave the real binding dangling.
    /// </summary>
    private string? TryTrackWholeRuntimeManagedMatchBinding(
        Pattern armPattern,
        TypeRef ownedType,
        string typeName)
    {
        if (armPattern is not Pattern.Var wholeBinding
            || Lookup(wholeBinding.Name) is not Binding.Local wholeLocal)
        {
            return null;
        }

        TrackOwnedValue(
            wholeBinding.Name,
            wholeLocal.Slot,
            typeName,
            isResource: false,
            wholeLocal.DefinitionSpan,
            ownedType,
            runtimeManaged: true);
        return wholeBinding.Name;
    }

    /// <summary>
    /// For an owned runtime-managed match scrutinee, finds every top-level constructor field that this
    /// arm's pattern binds directly to a plain name (not a nested sub-pattern, not a wildcard) whose
    /// own type is not arena-resettable, retains it when the wrapper is shared, and gives it an ownership
    /// entry (overwriting whatever placeholder <see cref="TrackOwnedBindingsInPattern"/> already
    /// registered for it), and returns the set of field indices this represents so the caller can
    /// exclude them from the wrapper's own recursive drop. Returns a null field-index set (and leaves
    /// every binding on the ordinary aliasing path) when the pattern is not a single top-level
    /// constructor pattern matching the scrutinee's own arity, so any nested or otherwise unusual shape
    /// is left entirely on the pre-existing, more conservative behavior.
    /// </summary>
    private (HashSet<int>? FieldIndices, HashSet<string>? FieldNames, ConstructorSymbol? Constructor) TrackIndependentlyOwnedMatchFields(
        int scrutineeTemp,
        TypeRef ownedType,
        Pattern armPattern,
        IReadOnlyDictionary<string, TypeRef> patternBindings,
        out int transferFlagSlot)
    {
        transferFlagSlot = -1;
        if (ownedType is not TypeRef.TNamedType
            || armPattern is not Pattern.Constructor ctorPattern
            || !TryResolveConstructorSymbol(
                ctorPattern.Name,
                GetSpan(ctorPattern),
                out ConstructorSymbol? matchedCtor)
            || ctorPattern.Patterns.Count != matchedCtor.Arity)
        {
            return (null, null, null);
        }

        HashSet<int>? fieldIndices = null;
        HashSet<string>? fieldNames = null;
        for (int i = 0; i < ctorPattern.Patterns.Count; i++)
        {
            if (ctorPattern.Patterns[i] is not Pattern.Var { Name: var fieldName }
                || string.Equals(fieldName, "_", StringComparison.Ordinal)
                || !patternBindings.TryGetValue(fieldName, out TypeRef? fieldTypeOrNull)
                || Lookup(fieldName) is not Binding.Local fieldLocal)
            {
                continue;
            }

            TypeRef prunedFieldType = Prune(fieldTypeOrNull);
            if (CanArenaReset(prunedFieldType))
            {
                continue;
            }

            string? fieldOwnedTypeName = GetOwnedTypeName(prunedFieldType);
            if (fieldOwnedTypeName is null || GetResourceTypeName(prunedFieldType) is not null)
            {
                // Resources have their own deterministic-cleanup lifecycle (CleanupResource, moved/
                // closed diagnostics) entirely separate from RC drop bookkeeping; leave a resource-typed
                // field on the pre-existing aliasing path rather than folding it into this mechanism.
                continue;
            }

            EnsureMatchFieldTransferFlag(scrutineeTemp, ref transferFlagSlot);
            RetainSharedMatchField(transferFlagSlot, fieldLocal.Slot, prunedFieldType);

            TrackOwnedValue(
                fieldName,
                fieldLocal.Slot,
                fieldOwnedTypeName,
                isResource: false,
                fieldLocal.DefinitionSpan,
                prunedFieldType,
                runtimeManaged: true);

            fieldIndices ??= [];
            fieldIndices.Add(i);
            fieldNames ??= [];
            fieldNames.Add(fieldName);
        }

        return (fieldIndices, fieldNames, fieldIndices is not null ? matchedCtor : null);
    }

    // An owned call result may still share its wrapper with its caller. Only a unique wrapper
    // transfers its field reference; a shared wrapper keeps that reference and the binding
    // needs an independent one before its eventual drop or move.
    private void EnsureMatchFieldTransferFlag(int scrutineeTemp, ref int transferFlagSlot)
    {
        if (transferFlagSlot >= 0 || !RuleSwitches.SHAREDMATCHFIELD)
        {
            return;
        }

        transferFlagSlot = NewLocal();
        int uniqueTemp = NewTemp();
        Emit(new IrInst.RcIsUnique(uniqueTemp, scrutineeTemp));
        Emit(new IrInst.StoreLocal(transferFlagSlot, uniqueTemp));
    }

    private void RetainSharedMatchField(int transferFlagSlot, int fieldSlot, TypeRef fieldType)
    {
        if (transferFlagSlot < 0)
        {
            return;
        }

        int uniqueTemp = NewTemp();
        Emit(new IrInst.LoadLocal(uniqueTemp, transferFlagSlot));
        string sharedLabel = NewLabel("rc_match_field_shared");
        string doneLabel = NewLabel("rc_match_field_owned");
        Emit(new IrInst.JumpIfFalse(uniqueTemp, sharedLabel));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(sharedLabel));
        int fieldTemp = NewTemp();
        Emit(new IrInst.LoadLocal(fieldTemp, fieldSlot));
        int ownedTemp = EmitRuntimeManagedTcoParamCopy(fieldTemp, fieldType);
        Emit(new IrInst.StoreLocal(fieldSlot, ownedTemp));
        Emit(new IrInst.Label(doneLabel));
    }

    /// <summary>
    /// Joins canonical pattern ownership to exact emitted slots. An escaping or embedded binding gets
    /// an ordinary scope owner immediately, so moves and lexical cleanup use the same machinery as all
    /// other owned values. Its physical RC representation is selected only after the root TCO
    /// parameter's type and placement have settled.
    /// </summary>
    private void TrackPerceusPatternBindingOwners(
        IReadOnlyDictionary<string, TypeRef> patternBindings,
        Pattern armPattern,
        bool heldByReferenceCountedTuple)
    {
        if (_tcoCtx is not { } tco)
        {
            return;
        }

        foreach (Pattern binder in PatternOwnershipBinders(armPattern))
        {
            string binderName = PatternBinderName(binder);
            if (!patternBindings.TryGetValue(binderName, out TypeRef? bindingType)
                || !tco.TryGetPatternBinding(
                    binder,
                    out int localSlot,
                    out PatternBindingOwnershipFact? ownership)
                || ownership is null
                || ownership.RootParameterOrdinal < 0
                || ownership.RootParameterOrdinal >= tco.ParamSlots.Count)
            {
                continue;
            }

            PatternBindingPlacementSite site = new(
                localSlot,
                tco.ParamSlots[ownership.RootParameterOrdinal],
                _inst.Count,
                bindingType,
                ownership,
                heldByReferenceCountedTuple);
            _patternBindingPlacementSites.Add(site);

            if (!ownership.RequiresProtectiveDup)
            {
                continue;
            }

            TypeRef prunedType = Prune(bindingType);
            TrackOwnedValue(
                binderName,
                localSlot,
                GetOwnedTypeName(prunedType) ?? "PatternBinding",
                isResource: false,
                GetSpan(binder),
                bindingType,
                perceusPatternOwner: true,
                perceusRootParameterSlot: tco.ParamSlots[ownership.RootParameterOrdinal]);
            site.Owner = LookupOwnedValue(binderName);
        }
    }

    // A tuple literal matched on the reference-counted heap holds its own reference-counted copy of
    // each element: a binder under it descends from that copy, not from an arena-placed parameter
    // it was normalized from, and the copy is released with the tuple at the end of the arm.
    private bool ScrutineeIsReferenceCountedTuple(Expr matchValue, int valueTemp)
        => matchValue is Expr.TupleLit
            && RuleSwitches.TUPLEROOTCOPY
            && IsRuntimeManagedResultTemp(valueTemp);

    // `matchArm` is true for a match arm, whose own ownership scope is the innermost one while its
    // result is transferred, and false for an `if` branch, which opens no scope of its own.
    private int TransferDirectRuntimeManagedMatchResult(Expr body, int bodyTemp, bool matchArm, bool tailPosition)
    {
        Expr result = ResultThroughLetAliases(body);
        if (result is Expr.Var variable
            && LookupOwnedValue(variable.Name) is { IsDropped: false } owner)
        {
            return TransferVariableRuntimeManagedMatchResult(variable, bodyTemp, owner, matchArm, tailPosition);
        }

        return bodyTemp;
    }

    // Whether the owner belongs to the innermost ownership scope: while a match arm's result is
    // transferred, the scope of the arm's own pattern bindings.
    private bool OwnedByInnermostScope(OwnershipInfo owner)
    {
        if (_ownershipScopes.Count == 0)
        {
            return false;
        }

        foreach (OwnershipInfo scoped in _ownershipScopes.Peek().Values)
        {
            if (ReferenceEquals(scoped, owner))
            {
                return true;
            }
        }

        return false;
    }

    // Whether a branch returning an owner (or a child of one) may release that owner where it
    // returns: see TransferOwnerBindingResult.
    private bool BranchMovesOwner(OwnershipInfo owner, bool matchArm, bool tailPosition)
        => tailPosition || (matchArm && OwnedByInnermostScope(owner));

    private static bool TailBranchKeepsOwnerEnabled =>
        RuleSwitches.TAILBRANCHKEEPSOWNER;

    // A branch returning the owner binding itself. The owner's one reference moves into the join
    // when nothing can read the binding after it: an arm returning an owner its own pattern bound,
    // whose scope ends with the arm. Otherwise the owner was bound before the match or `if` and is
    // released by its own scope after the join, so the branch takes a reference of its own and the
    // owner stays live. That holds in a loop's tail position too: moving it there released it only
    // on the returning branch, and its sibling exits, which never read it, left it unreleased.
    private int TransferOwnerBindingResult(int bodyTemp, OwnershipInfo owner, bool matchArm, bool tailPosition)
    {
        if (!owner.RuntimeManaged)
        {
            return bodyTemp;
        }

        int duplicatedTemp = DeclinedBranchClosureType(owner, matchArm) is { } declined
            ? EmitArenaClosureCaptureCopy(bodyTemp, declined)
            : DuplicateRuntimeManagedMatchResult(bodyTemp, owner);
        if (!BranchMovesOwner(owner, matchArm, tailPosition && !TailBranchKeepsOwnerEnabled))
        {
            return duplicatedTemp;
        }

        Emit(new IrInst.RcDrop(
            bodyTemp,
            owner.TypeName,
            owner.Slot,
            RuntimeManaged: true,
            MayBeEmpty: owner.Type is TypeRef.TList));
        owner.ReleaseKind = ResourceReleaseKind.AutoDropped;
        return duplicatedTemp;
    }

    private int TransferVariableRuntimeManagedMatchResult(
        Expr.Var variable,
        int bodyTemp,
        OwnershipInfo owner,
        bool matchArm,
        bool tailPosition)
    {
        // EmitRuntimeManagedParentFieldTransfer is only for an extracted child whose protective
        // parent must still be released. Treating the root as its own child drops the unique cell
        // and leaves the match join holding a dangling pointer.
        Binding? resultBinding = Lookup(variable.Name);
        int resultSlot = resultBinding switch
        {
            Binding.Local local => local.Slot,
            Binding.Scheme scheme => scheme.Slot,
            _ => -1,
        };
        if (resultSlot == owner.Slot)
        {
            return TransferOwnerBindingResult(bodyTemp, owner, matchArm, tailPosition);
        }

        // A captured binding is owned by the current closure environment, not by the outer
        // function's local slot retained in ownership provenance. Returning it from a match arm
        // must retain the captured value; attempting the ordinary local-parent transfer would
        // emit the enclosing frame's slot number into this lifted function.
        if (Lookup(variable.Name) is Binding.Env or Binding.EnvScheme)
        {
            if (!owner.RuntimeManaged)
            {
                return bodyTemp;
            }

            // Through the shared retain, which is null-tolerant for a list: the empty list IS the null
            // representation, so a plain retain of a captured empty list returned from an arm
            // dereferences null. Every sibling retain here already went through it.
            return DuplicateRuntimeManagedMatchResult(bodyTemp, owner);
        }

        if (owner.PerceusPatternOwner)
        {
            int duplicatedTemp = NewTemp();
            Emit(new IrInst.RcDup(duplicatedTemp, bodyTemp));
            return duplicatedTemp;
        }

        if (!owner.RuntimeManaged)
        {
            return bodyTemp;
        }

        // A child of an owner bound before the `if` or match, in tail position or not: the branch
        // retains the child and leaves the parent to its own scope. Releasing the parent here made it
        // the parent's only release, which lifetime placement then moved onto the sibling branches'
        // first instruction, ahead of a sibling's own borrowed read of the child
        // (`if c then x :: pieces else pieces`).
        if (!BranchMovesOwner(owner, matchArm, tailPosition: false))
        {
            return RetainReturnedChild(bodyTemp, resultBinding?.Type);
        }

        return EmitRuntimeManagedParentFieldTransfer(owner, bodyTemp, resultBinding?.Type);
    }

    private int RetainReturnedChild(int childTemp, TypeRef? childType)
    {
        int duplicatedTemp = NewTemp();
        Emit(new IrInst.RcDup(
            duplicatedTemp,
            childTemp,
            RuntimeManaged: true,
            MayBeEmpty: childType is not null && MayUseEmptyListRepresentation(childType)));
        MarkRuntimeManagedTemp(duplicatedTemp);
        return duplicatedTemp;
    }

    private int DuplicateRuntimeManagedMatchResult(int bodyTemp, OwnershipInfo owner)
    {
        int duplicatedTemp = NewTemp();
        Emit(new IrInst.RcDup(
            duplicatedTemp,
            bodyTemp,
            RuntimeManaged: true,
            MayBeEmpty: owner.Type is TypeRef.TList));
        return duplicatedTemp;
    }

    /// <summary>
    /// Publishes one tag-switch arm's dead accumulator node as a reuse token when eligible.
    /// Returns the reuse-token count before publishing so the caller can drop any token the
    /// arm body didn't consume.
    /// </summary>
    private ArmReuseContext PublishTagSwitchArmReuseToken(
        IReadOnlyList<MatchCase> cases,
        int i,
        ConstructorSymbol ctor,
        int valueTemp,
        string? reuseScrutineeName,
        TypeRef.TNamedType? runtimeReuseType)
    {
        // In-place reuse (#2): make this arm's dead accumulator node available as a reuse token
        // for a same-arity constructor in the body. Only when the body doesn't reference the
        // accumulator again (cell is dead) — payload fields are already bound into temps above.
        int reuseTokensBefore = _reuseTokens.Count;
        // Every arm here matched a constructor by tag (ctor is authoritative — a bare nullary
        // pattern like `Leaf` parses as Pattern.Var, so don't gate on Pattern.Constructor).
        // Nullary cells (Arity 0, e.g. Leaf) are reusable too, which keeps a recursive rebuild's
        // whole result below the watermark.
        if (reuseScrutineeName is not null
            && !ExprReferencesName(cases[i].Body, reuseScrutineeName))
        {
            RuntimeReuseCleanup? runtimeCleanup = runtimeReuseType is null
                ? null
                : CreateRuntimeReuseCleanup(
                    runtimeReuseType,
                    ctor,
                    cases[i].Pattern);
            bool counted = runtimeCleanup is null && InCountedReuseSpecialization;
            int tokenTemp;
            if (counted)
            {
                tokenTemp = EmitCountedSpecializationToken(valueTemp, cases[i].Pattern, cases[i].Body, ctor.Arity);
            }
            else
            {
                tokenTemp = NewTemp();
                Emit(new IrInst.DropReuse(
                    tokenTemp,
                    valueTemp,
                    ctor.Arity,
                    runtimeCleanup is not null));
            }

            ReuseToken token = new(
                tokenTemp,
                valueTemp,
                ctor.Arity,
                runtimeCleanup,
                reuseScrutineeName,
                ResolveSourceLocation(AstSpans.GetOrDefault(cases[i].Pattern)),
                Tagless: IsTaglessConstructor(ctor),
                Counted: counted);
            _reuseTokens.Add(token);
            RecordReuseTokenProduction(token);
            RecordReuseTokenFieldBindings(tokenTemp, cases[i].Pattern, cases[i].Body);
        }

        return new ArmReuseContext(reuseTokensBefore, []);
    }

    /// <summary>
    /// Turns one linear arm's dead matched cell into a reuse token: emits the <see cref="IrInst.DropReuse"/>,
    /// registers the token (with the cell's layout — list cell, tagged or tagless constructor — so
    /// only a same-layout constructor can consume it), and records the reuse diagnostics.
    /// </summary>
    private void PublishLinearArmDeadCellToken(
        MatchCase matchCase,
        int valueTemp,
        int reuseArity,
        RuntimeReuseCleanup? runtimeCleanup,
        string reuseScrutineeName)
    {
        bool runtimeManaged = runtimeCleanup is not null;
        bool counted = !runtimeManaged && InCountedReuseSpecialization && matchCase.Pattern is not Pattern.Cons;
        int tokenTemp;
        if (counted)
        {
            tokenTemp = EmitCountedSpecializationToken(valueTemp, matchCase.Pattern, matchCase.Body, reuseArity);
        }
        else
        {
            tokenTemp = NewTemp();
            Emit(new IrInst.DropReuse(
                tokenTemp,
                valueTemp,
                reuseArity,
                runtimeManaged));
        }

        ReuseToken token = new(
            tokenTemp,
            valueTemp,
            reuseArity,
            runtimeCleanup,
            reuseScrutineeName,
            ResolveSourceLocation(AstSpans.GetOrDefault(matchCase.Pattern)),
            ListCell: matchCase.Pattern is Pattern.Cons,
            Tagless: TryGetConstructorSymbol(matchCase.Pattern, out ConstructorSymbol tokenConstructor)
                && IsTaglessConstructor(tokenConstructor),
            Counted: counted);
        _reuseTokens.Add(token);
        RecordReuseTokenProduction(token);
        RecordReuseTokenUniquenessDecision(
            matchCase.Pattern,
            reuseScrutineeName,
            valueTemp,
            runtimeManaged);
        RecordReuseTokenFieldBindings(tokenTemp, matchCase.Pattern, matchCase.Body);
    }

    private RuntimeReuseCleanup CreateRuntimeReuseCleanup(
        TypeRef.TNamedType runtimeType,
        ConstructorSymbol constructor,
        Pattern pattern)
    {
        var transferableFields = new Dictionary<string, int>(StringComparer.Ordinal);
        if (pattern is Pattern.Constructor constructorPattern)
        {
            List<OrdinaryHeapLayoutChild> children =
                GetOwnedOrdinaryHeapChildren(runtimeType, constructor);
            foreach (OrdinaryHeapLayoutChild child in children)
            {
                if (child.Index < constructorPattern.Patterns.Count
                    && child.Type is TypeRef.TNamedType
                    && constructorPattern.Patterns[child.Index] is Pattern.Var binding
                    && !_constructorSymbols.ContainsKey(binding.Name))
                {
                    transferableFields[binding.Name] = child.Index;
                }
            }
        }

        return new RuntimeReuseCleanup(runtimeType, constructor, transferableFields);
    }

    private bool ValidateTuplePatternArity(TypeRef valueType, Pattern pattern)
    {
        if (valueType is not TypeRef.TTuple tupleType || pattern is not Pattern.Tuple tuplePattern)
        {
            return false;
        }

        if (tupleType.Elements.Count == tuplePattern.Elements.Count)
        {
            return false;
        }

        ReportDiagnostic(GetSpan(pattern), $"Tuple pattern arity mismatch: expected {tupleType.Elements.Count} element(s) but got {tuplePattern.Elements.Count}.");
        return true;
    }

    private void RegisterPatternVariableBindings(IReadOnlyDictionary<string, TypeRef> bindingTypes)
    {
        foreach (var (name, type) in bindingTypes)
        {
            int slot = NewLocal();
            SetCurrentScopeBinding(name, new Binding.Local(slot, Prune(type)));
        }
    }

    private (int Temp, TypeRef Type) LowerEmptyList()
    {
        int t = NewTemp();
        Emit(new IrInst.LoadConstInt(t, 0));
        return (t, new TypeRef.TList(NewTypeVar()));
    }

    private (int Temp, TypeRef Type) LowerConsCell(
        int headTemp,
        int tailTemp,
        TypeRef headType,
        TypeRef tailType,
        SourceLocation? location,
        LoweredValueRequest request,
        bool ownTail = false)
    {
        var listType = new TypeRef.TList(headType);
        Unify(tailType, listType);

        bool runtimeManaged =
            request.EmitsRuntime(LoweredValueRuntimeRepresentation.List)
            && IsRuntimeManageableListElement(headType, headTemp);
        // A reference-counted cell never points at arena memory: a literal's later cells are placed
        // by their own heads, so a tail left in the arena (a static string's cell) is copied in.
        if (ownTail && runtimeManaged)
        {
            tailTemp = EmitReferenceCountedListTail(tailTemp, listType);
        }

        int nodeTemp = NewTemp();
        bool reusedCell = EmitListCellAllocation(nodeTemp, runtimeManaged, location, HeadIsFreshArenaAggregate(headTemp, headType));
        Emit(new IrInst.StoreMemOffset(nodeTemp, HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListHeadIndex), headTemp));
        Emit(new IrInst.StoreMemOffset(nodeTemp, HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex), tailTemp));
        if (!reusedCell && runtimeManaged && request.RuntimeTcoListTailSlot is not null)
        {
            MarkRuntimeManagedTemp(nodeTemp);
        }
        return (nodeTemp, Prune(listType));
    }

    private bool EmitListCellAllocation(
        int nodeTemp,
        bool runtimeManaged,
        SourceLocation? location,
        bool freshArenaHead)
    {
        // A list cell satisfied by any reuse token is an in-place arena reuse: `runtimeManaged` governs
        // only the fresh allocation, and the bookkeeping keys off which branch ran.
        ReuseTokenMatch tokenMatch = freshArenaHead
            ? new ReuseTokenMatch(null, CandidateCompared: false)
            : TryConsumeReuseToken(
                2,
                runtimeManaged,
                listCell: true,
                tagless: false,
                targetConstructor: "::",
                location);
        if (tokenMatch.Token is { } reuseToken)
        {
            Debug.Assert(
                reuseToken.RuntimeCleanup is null,
                "Runtime-managed list reuse requires list-specific child cleanup.");
            Emit(new IrInst.AllocReusing(
                nodeTemp,
                0,
                2,
                reuseToken.Temp,
                RuntimeManaged: false,
                ListCell: true));
            _reuseResultTemps.Add(nodeTemp);
            RecordReuseTokenDisposition(
                reuseToken,
                ReuseDecisionOutcome.Consumed,
                ReuseDecisionReason.CompatibleTokenConsumed,
                nodeTemp,
                "::",
                location);
            return true;
        }

        Emit(new IrInst.Alloc(nodeTemp, HeapLayouts.List.FixedAllocationSizeBytes, runtimeManaged));
        if (ShouldRecordReuseFallback(tokenMatch))
        {
            RecordReuseFallbackAllocation(
                null,
                nodeTemp,
                "::",
                location,
                ReuseDecisionOutcome.Allocated,
                ReuseFallbackReason(tokenMatch),
                runtimeManaged
                    ? ReuseFallbackAllocationKind.RuntimeRc
                    : ReuseFallbackAllocationKind.Arena,
                fieldCount: 2,
                listCell: true,
                runtimeManaged);
        }
        return false;
    }

    // A head this frame just built in the arena (a tuple or record literal) lives in the frame's
    // window, which the arm's reset reclaims; a reused cell lives where its token's cell lived,
    // outside that window, and the window's copy-out never sees it. Such a cell takes no token.
    private bool HeadIsFreshArenaAggregate(int headTemp, TypeRef headType)
        => RuleSwitches.FRESHHEADREUSE
            && !CanArenaReset(Prune(headType))
            && IsArenaCellConstruction(headTemp);

    private bool IsRuntimeManageableListElement(TypeRef type, int temp)
    {
        TypeRef elementType = Prune(type);
        return CanArenaReset(elementType)
            || IsRuntimeManagedResultTemp(temp)
                && (elementType is TypeRef.TTuple or TypeRef.TStr or TypeRef.TBytes or TypeRef.TBigInt
                    or TypeRef.TList or TypeRef.TNamedType
                    || elementType is TypeRef.TFun && ClosureListHeadRuleEnabled && IsClosureDataAdmissible(elementType));
    }

    private TypeRef InferPatternType(Pattern pattern, Dictionary<string, TypeRef> bindings)
    {
        if (pattern is Pattern.Record or Pattern.As or Pattern.Or)
        {
            return InferExtendedPatternType(pattern, bindings);
        }

        switch (pattern)
        {
            case Pattern.EmptyList:
                return new TypeRef.TList(NewTypeVar());

            case Pattern.Wildcard:
                return NewTypeVar();

            case Pattern.Var v:
                // Check if this identifier is a known nullary constructor
                if (TryResolveConstructorSymbol(v.Name, GetSpan(v), out var nullaryCtor)
                    && nullaryCtor.Arity == 0)
                {
                    return InstantiateAdtType(nullaryCtor);
                }
                if (bindings.ContainsKey(v.Name))
                {
                    ReportDiagnostic(GetSpan(pattern), $"Duplicate binding '{v.Name}' in pattern.");
                    return bindings[v.Name];
                }
                var varType = NewTypeVar();
                bindings[v.Name] = varType;
                RecordHoverType(GetSpan(v), v.Name, varType);
                return varType;

            case Pattern.Cons c:
                var headType = InferPatternType(c.Head, bindings);
                var tailType = InferPatternType(c.Tail, bindings);
                var listType = new TypeRef.TList(headType);
                Unify(tailType, listType);
                return listType;

            case Pattern.Tuple tuple:
                return new TypeRef.TTuple(tuple.Elements.Select(p => InferPatternType(p, bindings)).ToList());

            case Pattern.Constructor ctor:
                return InferConstructorPatternType(ctor, bindings);

            case Pattern.IntLit:
                return new TypeRef.TInt();

            case Pattern.StrLit:
                return new TypeRef.TStr();

            case Pattern.RuneLit:
                return new TypeRef.TRune();

            case Pattern.BoolLit:
                return new TypeRef.TBool();

            default:
                throw new NotSupportedException(pattern.GetType().Name);
        }
    }

    private TypeRef InferExtendedPatternType(Pattern pattern, Dictionary<string, TypeRef> bindings)
    {
        if (pattern is Pattern.Record record)
        {
            return InferRecordPatternType(record, bindings);
        }

        if (pattern is Pattern.Or orPattern)
        {
            return InferOrPatternType(orPattern, bindings);
        }

        var asPattern = (Pattern.As)pattern;
        TypeRef innerType = InferPatternType(asPattern.Inner, bindings);
        if (bindings.ContainsKey(asPattern.Name))
        {
            ReportDiagnostic(GetSpan(asPattern), $"Duplicate binding '{asPattern.Name}' in pattern.");
        }
        else
        {
            bindings[asPattern.Name] = innerType;
            RecordHoverType(AstSpans.GetAsPatternNameOrDefault(asPattern), asPattern.Name, innerType);
        }

        if (IsResourceBearing(Prune(innerType))
            && PatternBindings(asPattern.Inner).Any(name =>
                bindings.TryGetValue(name, out TypeRef? type) && IsResourceBearing(Prune(type))))
        {
            ReportDiagnostic(GetSpan(asPattern), $"Resource-bearing pattern alias '{asPattern.Name}' cannot coexist with a nested resource-bearing binding.");
        }

        return innerType;
    }

    private TypeRef InferRecordPatternType(Pattern.Record pattern, Dictionary<string, TypeRef> bindings)
    {
        if (!TryResolveConstructorSymbol(pattern.TypeName, GetSpan(pattern), out ConstructorSymbol? constructor)
            || constructor.DeclaringSyntax.FieldNames.Count == 0)
        {
            ReportDiagnostic(GetSpan(pattern), $"Unknown record type '{pattern.TypeName}' in pattern.");
            foreach ((string _, Pattern fieldPattern) in pattern.Fields)
            {
                InferPatternType(fieldPattern, bindings);
            }

            return NewTypeVar();
        }

        TypeRef.TNamedType resultType = InstantiateAdtType(constructor);
        IReadOnlyList<string> fieldNames = constructor.DeclaringSyntax.FieldNames;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach ((string fieldName, Pattern fieldPattern) in pattern.Fields)
        {
            if (!seen.Add(fieldName))
            {
                ReportDiagnostic(GetSpan(fieldPattern), $"Duplicate field '{fieldName}' in record pattern for '{pattern.TypeName}'.");
            }

            int fieldIndex = FindFieldIndex(fieldNames, fieldName);
            TypeRef patternType = InferPatternType(fieldPattern, bindings);
            if (fieldIndex < 0)
            {
                ReportDiagnostic(GetSpan(fieldPattern), $"Record type '{pattern.TypeName}' has no field '{fieldName}'.");
                continue;
            }

            Unify(InstantiateConstructorParameterType(constructor, fieldIndex, resultType), patternType);
        }

        return resultType;
    }

    private TypeRef InferOrPatternType(Pattern.Or pattern, Dictionary<string, TypeRef> bindings)
    {
        TypeRef resultType = NewTypeVar();
        var outerNames = new HashSet<string>(bindings.Keys, StringComparer.Ordinal);
        Dictionary<string, TypeRef>? expectedBindings = null;
        var allIntroducedBindings = new Dictionary<string, TypeRef>(StringComparer.Ordinal);

        foreach (Pattern alternative in pattern.Alternatives)
        {
            var alternativeBindings = new Dictionary<string, TypeRef>(bindings, StringComparer.Ordinal);
            TypeRef alternativeType = InferPatternType(alternative, alternativeBindings);
            Unify(resultType, alternativeType);

            var introduced = alternativeBindings
                .Where(binding => !outerNames.Contains(binding.Key))
                .ToDictionary(binding => binding.Key, binding => binding.Value, StringComparer.Ordinal);
            foreach ((string name, TypeRef type) in introduced)
            {
                allIntroducedBindings.TryAdd(name, type);
            }
            if (expectedBindings is null)
            {
                expectedBindings = introduced;
                continue;
            }

            if (!expectedBindings.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(introduced.Keys))
            {
                ReportDiagnostic(
                    GetSpan(alternative),
                    "Every alternative of an or-pattern must bind exactly the same names.");
                continue;
            }

            foreach ((string name, TypeRef type) in introduced)
            {
                Unify(expectedBindings[name], type);
            }
        }

        foreach ((string name, TypeRef type) in allIntroducedBindings)
        {
            bindings[name] = type;
        }

        return resultType;
    }

    private TypeRef InferConstructorPatternType(
        Pattern.Constructor pattern,
        Dictionary<string, TypeRef> bindings)
    {
        string name = pattern.Name;
        IReadOnlyList<Pattern> patterns = pattern.Patterns;
        if (!TryResolveConstructorSymbol(name, GetSpan(pattern), out var ctor))
        {
            var span = patterns.Count > 0
                ? TextSpan.FromBounds(GetSpan(patterns[0]).Start, GetSpan(patterns[^1]).End)
                : TextSpan.FromBounds(0, 1);
            ReportDiagnostic(span, $"Unknown constructor '{name}' in pattern.{BuildUnknownConstructorHint(name)}");
            foreach (var p in patterns)
            {
                InferPatternType(p, bindings);
            }
            return NewTypeVar();
        }

        if (patterns.Count != ctor.Arity)
        {
            var span = patterns.Count > 0 ? TextSpan.FromBounds(GetSpan(patterns[0]).Start, GetSpan(patterns[^1]).End) : GetSpan(ctor.DeclaringSyntax);
            ReportDiagnostic(span, $"Constructor '{name}' expects {ctor.Arity} argument(s) but pattern has {patterns.Count}. Expected shape: {FormatConstructorShape(ctor)}.");
            foreach (var p in patterns)
            {
                InferPatternType(p, bindings);
            }
            return new TypeRef.TNever();
        }

        var resultType = InstantiateAdtType(ctor);

        // Infer types for sub-patterns (bind variables into the branch scope)
        for (int i = 0; i < patterns.Count; i++)
        {
            var patternType = InferPatternType(patterns[i], bindings);
            var parameterType = InstantiateConstructorParameterType(ctor, i, resultType);
            Unify(parameterType, patternType);
        }

        return resultType;
    }

    /// <summary>
    /// Emits tests and bindings for a pattern. Any mismatch jumps to
    /// <paramref name="failLabel"/>, letting the enclosing match arm perform
    /// guard failure and arena cleanup in one place.
    /// </summary>
    private void EmitPattern(
        Pattern pattern,
        int valueTemp,
        string failLabel,
        IReadOnlyDictionary<string, TypeRef> bindingTypes,
        Dictionary<string, int>? bindingSlots = null)
    {
        if (TryEmitExtendedPattern(pattern, valueTemp, failLabel, bindingTypes, bindingSlots))
        {
            return;
        }

        switch (pattern)
        {
            case Pattern.EmptyList:
                EmitRequireZero(valueTemp, failLabel);
                return;
            case Pattern.Wildcard:
                return;
            case Pattern.Var v:
                EmitVarPattern(v, valueTemp, failLabel, bindingTypes, bindingSlots);
                return;
            case Pattern.Cons c:
                EmitRequireNonZero(valueTemp, failLabel);
                int headTemp = NewTemp();
                int tailTemp = NewTemp();
                Emit(new IrInst.LoadMemOffset(headTemp, valueTemp, HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListHeadIndex)));
                Emit(new IrInst.LoadMemOffset(tailTemp, valueTemp, HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex)));
                PropagateExtractedBytesProvenance(valueTemp, headTemp, c.Head, bindingTypes);
                EmitPattern(c.Head, headTemp, failLabel, bindingTypes, bindingSlots);
                EmitPattern(c.Tail, tailTemp, failLabel, bindingTypes, bindingSlots);
                return;
            case Pattern.Tuple tuple:
                for (int i = 0; i < tuple.Elements.Count; i++)
                {
                    int elemTemp = NewTemp();
                    Emit(new IrInst.LoadMemOffset(elemTemp, valueTemp, i * 8));
                    PropagateExtractedBytesProvenance(
                        valueTemp, elemTemp, tuple.Elements[i], bindingTypes);
                    EmitPattern(tuple.Elements[i], elemTemp, failLabel, bindingTypes, bindingSlots);
                }
                return;

            case Pattern.Constructor ctor:
                EmitConstructorPattern(ctor, valueTemp, failLabel, bindingTypes, bindingSlots);
                return;

            case Pattern.IntLit intLit:
                EmitRequireIntEqual(valueTemp, intLit.Value, failLabel);
                return;

            case Pattern.StrLit strLit:
                EmitRequireStrEqual(valueTemp, strLit.Value, failLabel);
                return;

            case Pattern.RuneLit runeLit:
                EmitRequireIntEqual(valueTemp, runeLit.Value, failLabel);
                return;

            case Pattern.BoolLit boolLit:
                EmitRequireBoolEqual(valueTemp, boolLit.Value, failLabel);
                return;

            default:
                throw new NotSupportedException(pattern.GetType().Name);
        }
    }

    private bool TryEmitExtendedPattern(
        Pattern pattern,
        int valueTemp,
        string failLabel,
        IReadOnlyDictionary<string, TypeRef> bindingTypes,
        Dictionary<string, int>? bindingSlots)
    {
        if (pattern is Pattern.Record record)
        {
            EmitRecordPattern(record, valueTemp, failLabel, bindingTypes, bindingSlots);
            return true;
        }

        if (pattern is Pattern.As asPattern)
        {
            EmitPatternBinding(asPattern.Name, valueTemp, bindingTypes, bindingSlots, asPattern);
            EmitPattern(asPattern.Inner, valueTemp, failLabel, bindingTypes, bindingSlots);
            return true;
        }

        if (pattern is not Pattern.Or orPattern)
        {
            return false;
        }

        string successLabel = NewLabel("pattern_or_success");
        for (int i = 0; i < orPattern.Alternatives.Count; i++)
        {
            bool last = i == orPattern.Alternatives.Count - 1;
            string alternativeFailLabel = last ? failLabel : NewLabel("pattern_or_next");
            EmitPattern(orPattern.Alternatives[i], valueTemp, alternativeFailLabel, bindingTypes, bindingSlots);
            Emit(new IrInst.Jump(successLabel));
            if (!last)
            {
                Emit(new IrInst.Label(alternativeFailLabel));
            }
        }

        Emit(new IrInst.Label(successLabel));
        return true;
    }

    /// <summary>
    /// Emits a variable pattern: a variable naming a known nullary constructor is a tag test,
    /// any other variable binds the matched value into a fresh local.
    /// </summary>
    private void EmitVarPattern(
        Pattern.Var v,
        int valueTemp,
        string failLabel,
        IReadOnlyDictionary<string, TypeRef> bindingTypes,
        Dictionary<string, int>? bindingSlots)
    {
        // If this is a known nullary constructor, emit a tag check instead of binding
        if (TryResolveConstructorSymbol(v.Name, GetSpan(v), out var nullaryCtor)
            && nullaryCtor.Arity == 0)
        {
            EmitRequireNonZero(valueTemp, failLabel);
            EmitRequireTagMatch(valueTemp, nullaryCtor, failLabel);
            return;
        }
        EmitPatternBinding(v.Name, valueTemp, bindingTypes, bindingSlots, v);
    }

    private void EmitPatternBinding(
        string name,
        int valueTemp,
        IReadOnlyDictionary<string, TypeRef> bindingTypes,
        Dictionary<string, int>? bindingSlots,
        Pattern binder)
    {
        int slot;
        if (bindingSlots is not null && bindingSlots.TryGetValue(name, out int existingSlot))
        {
            slot = existingSlot;
        }
        else
        {
            slot = NewLocal();
            bindingSlots?[name] = slot;
        }

        Emit(new IrInst.StoreLocal(slot, valueTemp));
        RecordLoopParameterPartSlot(slot, valueTemp);
        RecordFunctionParameterPartSlot(slot, valueTemp);
        RecordLocalBytesProvenance(slot, valueTemp);
        RecordLocalDebugInfo(slot, name, bindingTypes[name]);
        SetCurrentScopeBinding(name, new Binding.Local(slot, Prune(bindingTypes[name])));
        if (binder is Pattern.Var or Pattern.As)
        {
            _tcoCtx?.RegisterPatternBindingSlot(binder, slot);
        }

        // A task taken out of a list, record or tuple by the pattern is kept like one a `let` names:
        // each `spawn` of it takes references of its own, and the frame the binding holds gives its
        // captures back at the binding's scope exit when it was only ever copied.
        KeepSpawnedTaskPattern(name, slot, valueTemp, bindingTypes[name]);
    }

    private void EmitConstructorPattern(
        Pattern.Constructor ctor,
        int valueTemp,
        string failLabel,
        IReadOnlyDictionary<string, TypeRef> bindingTypes,
        Dictionary<string, int>? bindingSlots)
    {
        if (!TryResolveConstructorSymbol(ctor.Name, GetSpan(ctor), out var ctorSym))
        {
            // Unknown constructor — already diagnosed in InferPatternType
            return;
        }

        if (ctorSym.ParentType is { } parentType && _typeSymbols[parentType].IsZeroCost)
        {
            EmitPattern(ctor.Patterns[0], valueTemp, failLabel, bindingTypes, bindingSlots);
            return;
        }

        // Ordinary ADT constructors are tagged heap allocations: [ctorTag, ...payloads].
        // Check ptr != null, then check the tag matches this constructor.
        EmitRequireNonZero(valueTemp, failLabel);
        EmitRequireTagMatch(valueTemp, ctorSym, failLabel);

        EmitConstructorFieldBindings(ctorSym, ctor, valueTemp, failLabel, bindingTypes, bindingSlots);
    }

    /// <summary>
    /// Extracts each constructor payload field and binds its sub-pattern, without emitting the
    /// null/tag check. Shared by the linear pattern path (after its own tag check) and the
    /// tag-switch path (where the switch has already dispatched on the tag).
    /// </summary>
    private void EmitConstructorFieldBindings(
        ConstructorSymbol ctorSym,
        Pattern.Constructor ctor,
        int valueTemp,
        string failLabel,
        IReadOnlyDictionary<string, TypeRef> bindingTypes,
        Dictionary<string, int>? bindingSlots = null)
    {
        if (ctorSym.ParentType is { } parentType && _typeSymbols[parentType].IsZeroCost)
        {
            EmitPattern(ctor.Patterns[0], valueTemp, failLabel, bindingTypes, bindingSlots);
            return;
        }

        for (int i = 0; i < ctorSym.Arity && i < ctor.Patterns.Count; i++)
        {
            // Extract payload at each field index and bind sub-patterns.
            int payloadTemp = NewTemp();
            Emit(new IrInst.GetAdtField(payloadTemp, valueTemp, i, IsTaglessConstructor(ctorSym)));
            PropagateExtractedBytesProvenance(
                valueTemp,
                payloadTemp,
                ctor.Patterns[i],
                bindingTypes);
            EmitPattern(ctor.Patterns[i], payloadTemp, failLabel, bindingTypes, bindingSlots);
        }
    }

    private void EmitRecordPattern(
        Pattern.Record record,
        int valueTemp,
        string failLabel,
        IReadOnlyDictionary<string, TypeRef> bindingTypes,
        Dictionary<string, int>? bindingSlots)
    {
        if (!TryResolveConstructorSymbol(record.TypeName, GetSpan(record), out ConstructorSymbol? constructor)
            || constructor.DeclaringSyntax.FieldNames.Count == 0)
        {
            return;
        }

        EmitRequireNonZero(valueTemp, failLabel);
        EmitRequireTagMatch(valueTemp, constructor, failLabel);
        foreach ((string fieldName, Pattern fieldPattern) in record.Fields)
        {
            int fieldIndex = FindFieldIndex(constructor.DeclaringSyntax.FieldNames, fieldName);
            if (fieldIndex < 0)
            {
                continue;
            }

            int fieldTemp = NewTemp();
            Emit(new IrInst.GetAdtField(fieldTemp, valueTemp, fieldIndex, IsTaglessConstructor(constructor)));
            PropagateExtractedBytesProvenance(valueTemp, fieldTemp, fieldPattern, bindingTypes);
            EmitPattern(fieldPattern, fieldTemp, failLabel, bindingTypes, bindingSlots);
        }
    }

    private void PropagateExtractedBytesProvenance(
        int aggregateTemp,
        int fieldTemp,
        Pattern fieldPattern,
        IReadOnlyDictionary<string, TypeRef> bindingTypes)
    {
        if (!_tempOwnershipFacts.TryGetValue(
                aggregateTemp,
                out LoweredTempOwnershipFact? aggregateFact)
            || aggregateFact.BytesProvenance
                == BuiltinRegistry.BytesOwnershipProvenance.Unknown
            || !PatternContainsBytesBinding(fieldPattern, bindingTypes))
        {
            return;
        }

        RecordUnknownBorrowedTemp(fieldTemp, location: null);
        RefineTempBytesProvenance(fieldTemp, aggregateFact.BytesProvenance);
    }

    private bool PatternContainsBytesBinding(
        Pattern pattern,
        IReadOnlyDictionary<string, TypeRef> bindingTypes)
    {
        return pattern switch
        {
            Pattern.Var variable => bindingTypes.TryGetValue(
                    variable.Name,
                    out TypeRef? type)
                && Prune(type) is TypeRef.TBytes,
            Pattern.Cons cons => PatternContainsBytesBinding(cons.Head, bindingTypes)
                || PatternContainsBytesBinding(cons.Tail, bindingTypes),
            Pattern.Tuple tuple => tuple.Elements.Any(element =>
                PatternContainsBytesBinding(element, bindingTypes)),
            Pattern.Constructor constructor => constructor.Patterns.Any(child =>
                PatternContainsBytesBinding(child, bindingTypes)),
            _ => false,
        };
    }

    private void EmitRequireTagMatch(int ptrTemp, ConstructorSymbol constructor, string failLabel)
    {
        // A tagless cell is always its type's one constructor: there is no tag to test.
        if (IsTaglessConstructor(constructor))
        {
            return;
        }

        int expectedTag = GetConstructorTag(constructor);
        int tagTemp = NewTemp();
        int eqTemp = NewTemp();
        int expectedTagTemp = NewTemp();
        Emit(new IrInst.GetAdtTag(tagTemp, ptrTemp));
        Emit(new IrInst.LoadConstInt(expectedTagTemp, expectedTag));
        Emit(new IrInst.CmpIntEq(eqTemp, tagTemp, expectedTagTemp));
        Emit(new IrInst.JumpIfFalse(eqTemp, failLabel));
    }

    private void EmitRequireZero(int valueTemp, string failLabel)
    {
        int zeroTemp = NewTemp();
        int eqTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.CmpIntEq(eqTemp, valueTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(eqTemp, failLabel));
    }

    private void EmitRequireNonZero(int valueTemp, string failLabel)
    {
        int zeroTemp = NewTemp();
        int neTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.CmpIntNe(neTemp, valueTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(neTemp, failLabel));
    }

    private void EmitRequireIntEqual(int valueTemp, long expected, string failLabel)
    {
        int expectedTemp = NewTemp();
        int cmpTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(expectedTemp, expected));
        Emit(new IrInst.CmpIntEq(cmpTemp, valueTemp, expectedTemp));
        Emit(new IrInst.JumpIfFalse(cmpTemp, failLabel));
    }

    private void EmitRequireStrEqual(int valueTemp, string expected, string failLabel)
    {
        var label = InternString(expected);
        int expectedTemp = NewTemp();
        int cmpTemp = NewTemp();
        Emit(new IrInst.LoadConstStr(expectedTemp, label));
        Emit(new IrInst.CmpStrEq(cmpTemp, valueTemp, expectedTemp));
        Emit(new IrInst.JumpIfFalse(cmpTemp, failLabel));
    }

    private void EmitRequireBoolEqual(int valueTemp, bool expected, string failLabel)
    {
        // Booleans are represented as integers (0 = false, 1 = true).
        int expectedTemp = NewTemp();
        int cmpTemp = NewTemp();
        Emit(new IrInst.LoadConstBool(expectedTemp, expected));
        Emit(new IrInst.CmpIntEq(cmpTemp, valueTemp, expectedTemp));
        Emit(new IrInst.JumpIfFalse(cmpTemp, failLabel));
    }

    private static IEnumerable<string> PatternBindings(Pattern p)
    {
        if (p is Pattern.Var variable)
        {
            yield return variable.Name;
            yield break;
        }

        foreach (Pattern child in PatternBindingChildren(p))
        {
            foreach (string name in PatternBindings(child))
            {
                yield return name;
            }
        }

        if (p is Pattern.As asPattern)
        {
            yield return asPattern.Name;
        }
    }

    // The binding nodes of a pattern: its variables and its `as` aliases, the two shapes that name a
    // matched value and so can own it.
    private static IEnumerable<Pattern> PatternOwnershipBinders(Pattern pattern)
    {
        if (pattern is Pattern.Var)
        {
            yield return pattern;
            yield break;
        }

        if (pattern is Pattern.As)
        {
            yield return pattern;
        }

        foreach (Pattern child in PatternBindingChildren(pattern))
        {
            foreach (Pattern binder in PatternOwnershipBinders(child))
            {
                yield return binder;
            }
        }
    }

    private static IEnumerable<Pattern> PatternBindingChildren(Pattern pattern)
    {
        return pattern switch
        {
            Pattern.Cons cons => [cons.Head, cons.Tail],
            Pattern.Tuple tuple => tuple.Elements,
            Pattern.Constructor constructor => constructor.Patterns,
            Pattern.Record record => record.Fields.Select(field => field.Pattern),
            Pattern.As asPattern => [asPattern.Inner],
            Pattern.Or { Alternatives.Count: > 0 } orPattern => [orPattern.Alternatives[0]],
            _ => []
        };
    }

    /// <summary>
    /// Formats a non-exhaustive-match diagnostic listing missing constructor names.
    /// When the list is long (more than 5 entries), only the first few names are shown
    /// followed by a "... and N more" suffix so the message stays readable for large ADTs
    /// such as the 50+ variant IrInst type.
    /// </summary>
    private static string FormatMissingConstructorsDiagnostic(IReadOnlyList<string> missing)
    {
        const int DisplayLimit = 5;
        const int TruncateShowCount = 3;
        bool hasHiddenConstructors = missing.Any(name =>
            name.StartsWith(ProjectSupport.PrivateConstructorPrefix, StringComparison.Ordinal));
        string[] visibleMissing = missing
            .Where(name => !name.StartsWith(ProjectSupport.PrivateConstructorPrefix, StringComparison.Ordinal))
            .ToArray();
        if (visibleMissing.Length == 0)
        {
            return "Non-exhaustive match expression. Abstract or partially exported types require a catch-all pattern.";
        }

        IEnumerable<string> shown = visibleMissing.Length <= DisplayLimit
            ? visibleMissing
            : visibleMissing.Take(TruncateShowCount);

        var listed = string.Join(", ", shown.Select(name => $"'{name}'"));

        if (visibleMissing.Length > DisplayLimit)
        {
            int remainder = visibleMissing.Length - TruncateShowCount;
            listed += $", ... and {remainder} more";
        }

        if (hasHiddenConstructors)
        {
            listed += ", plus hidden constructor case(s) requiring a catch-all pattern";
        }

        return $"Non-exhaustive match expression. Missing constructor(s): {listed}.";
    }

    private bool IsDefinitelyExhaustive(IEnumerable<MatchCase> cases)
    {
        bool hasEmptyList = false;
        bool hasCons = false;

        foreach (var matchCase in cases)
        {
            if (IsCatchAllPattern(matchCase.Pattern) && matchCase.Guard is null)
            {
                return true;
            }

            switch (matchCase.Pattern)
            {
                case Pattern.EmptyList:
                    hasEmptyList = true;
                    break;
                case Pattern.Cons:
                    hasCons = true;
                    break;
            }
        }

        return hasEmptyList && hasCons;
    }

    /// <summary>
    /// Checks whether boolean patterns cover both true and false.
    /// </summary>
    private static bool IsBoolExhaustive(IReadOnlyList<MatchCase> cases)
    {
        bool hasTrue = false;
        bool hasFalse = false;

        foreach (var matchCase in cases)
        {
            if (matchCase.Guard is not null)
            {
                continue;
            }

            if (matchCase.Pattern is Pattern.BoolLit b)
            {
                if (b.Value) hasTrue = true;
                else hasFalse = true;
            }
            else if (matchCase.Pattern is Pattern.Wildcard or Pattern.Var)
            {
                return true;
            }
        }

        return hasTrue && hasFalse;
    }

    private bool IsCatchAllPattern(Pattern p)
    {
        if (p is Pattern.Wildcard)
        {
            return true;
        }

        if (p is Pattern.Tuple tuple)
        {
            return tuple.Elements.All(IsCatchAllPattern);
        }

        if (p is Pattern.As asPattern)
        {
            return IsCatchAllPattern(asPattern.Inner);
        }

        if (p is Pattern.Or orPattern)
        {
            return orPattern.Alternatives.Any(IsCatchAllPattern);
        }

        return p is Pattern.Var v
            && (!TryResolveConstructorSymbol(v.Name, GetSpan(v), out var ctor) || ctor.Arity != 0);
    }

    private IReadOnlyList<string>? GetMissingAdtConstructors(TypeRef valueType, IReadOnlyList<MatchCase> cases)
    {
        if (valueType is not TypeRef.TNamedType namedType)
        {
            return null;
        }

        if (cases.Any(c => IsCatchAllPattern(c.Pattern) && c.Guard is null))
        {
            return [];
        }

        var seenConstructors = new HashSet<string>(StringComparer.Ordinal);
        foreach (var matchCase in cases)
        {
            if (matchCase.Guard is not null)
            {
                continue;
            }

            if (TryGetConstructorSymbol(matchCase.Pattern, out var ctor) &&
                string.Equals(ctor.ParentType, namedType.Symbol.Name, StringComparison.Ordinal))
            {
                seenConstructors.Add(ctor.Name);
            }
        }

        return namedType.Symbol.Constructors
            .Select(c => c.Name)
            .Where(name => !seenConstructors.Contains(name))
            .ToList();
    }

    private IReadOnlyList<string>? GetMissingListCases(TypeRef valueType, IReadOnlyList<MatchCase> cases)
    {
        if (valueType is not TypeRef.TList)
        {
            return null;
        }

        if (cases.Any(c => IsCatchAllPattern(c.Pattern) && c.Guard is null))
        {
            return [];
        }

        bool hasEmptyList = false;
        bool hasCons = false;

        foreach (var matchCase in cases)
        {
            switch (matchCase.Pattern)
            {
                case Pattern.EmptyList:
                    hasEmptyList = true;
                    break;
                case Pattern.Cons:
                    hasCons = true;
                    break;
            }
        }

        List<string> missingCases = [];
        if (!hasEmptyList)
        {
            missingCases.Add("[]");
        }

        if (!hasCons)
        {
            missingCases.Add("x :: xs");
        }

        return missingCases;
    }

    private bool TryGetConstructorSymbol(Pattern p, out ConstructorSymbol ctor)
    {
        ctor = default!;
        if (p is Pattern.Constructor ctorPattern
            && TryResolveConstructorSymbol(
                ctorPattern.Name,
                GetSpan(ctorPattern),
                out var ctorPatternSymbol))
        {
            ctor = ctorPatternSymbol;
            return true;
        }

        if (p is Pattern.Var v
            && TryResolveConstructorSymbol(v.Name, GetSpan(v), out var varPatternSymbol)
            && varPatternSymbol.Arity == 0)
        {
            ctor = varPatternSymbol;
            return true;
        }

        return false;
    }

    private bool HasConstructorPattern(IEnumerable<MatchCase> cases)
    {
        foreach (var matchCase in cases)
        {
            if (matchCase.Pattern is Pattern.Constructor)
            {
                return true;
            }

            if (TryGetConstructorSymbol(matchCase.Pattern, out _))
            {
                return true;
            }
        }

        return false;
    }

    // Dead-arm elimination
    // Trims a trailing run of cases already proven unreachable by the guard-free cases before
    // them, using the same per-field-position coverage engine EmitMatchExhaustivenessDiagnostics
    // uses for its "Missing case" diagnostic (TryGetMissingPattern/TryGetMissingPatternCore) —
    // never a top-level-constructor-tag-only check, which is unsound here (`Ok(true) | Ok(false)
    // | Error(_)` looks fully covered by tag alone after just two arms, even though
    // Ok(true)/Ok(false) don't overlap). A prefix growing one case at a time is checked for
    // exhaustiveness; the first exhaustive prefix found means every later case can never be
    // reached and is dropped before any lowering happens for it — no IR, no reuse-token publish,
    // nothing.
    //
    // The coverage engine is exact only for the pattern shapes IsExactCoveragePattern admits. For
    // anything else it is a deliberate under-approximation of what is missing (fine for a
    // diagnostic, which must never report a false "Missing case"): it checks each constructor
    // argument position independently, so `(true, false) | (false, true)` looks complete although
    // `(true, true)` is not matched, and a record pattern contributes no field constraints at all,
    // so `None | Some(R { f = None })` looks complete although `Some(R { f = Some(_) })` is not
    // matched. Trimming on such a verdict deletes a live arm, so a prefix stops being eligible the
    // moment a non-exact pattern enters it.
    private IReadOnlyList<MatchCase> TrimProvablyUnreachableTrailingCases(IReadOnlyList<MatchCase> cases, TypeRef valueType)
    {
        if (cases.Count <= 1 || cases.Any(c => c.Guard is not null))
        {
            return cases;
        }

        var patterns = cases.Select(c => c.Pattern).ToList();
        if (patterns.Any(ContainsUnknownConstructorPattern))
        {
            // TryGetMissingPattern itself treats an unresolvable constructor name as "nothing
            // provably missing" (it can't analyze past it) — correct for a diagnostic (the
            // unknown-constructor error is reported separately, elsewhere), but that same "false"
            // would be indistinguishable from genuine exhaustiveness here. Decline outright rather
            // than risk mistaking "couldn't analyze" for "proven exhaustive".
            return cases;
        }

        // The scrutinee's type can still be an unresolved type variable here
        // (e.g. a function's own parameter, whose type is only pinned down by unifying it against
        // its patterns — ordinarily done arm-by-arm during LowerMatchArms below, which has not run
        // yet at this point). Establish it the exact same way arm-by-arm lowering would anyway —
        // unify the scrutinee against every guard-free pattern's own inferred type, one at a time
        // — before deciding anything. Unify is idempotent (a type already resolved to itself is a
        // same-representative no-op), so redoing the identical unification again during real arm
        // lowering below changes nothing; this only *moves earlier* work that would happen
        // regardless, never adds a new constraint a correct program wouldn't already require.
        var scratchBindings = new Dictionary<string, TypeRef>(StringComparer.Ordinal);
        foreach (Pattern pattern in patterns)
        {
            scratchBindings.Clear();
            Unify(valueType, InferPatternType(pattern, scratchBindings));
        }

        // Require the now-established type to be a concrete domain this coverage engine
        // recognizes before attempting a trim, rather than letting TryGetMissingPatternCore's own
        // null-tolerant fallback paper over a type that, even after the unification above, is
        // still unresolved (e.g. every pattern here is itself a bare wildcard/var).
        if (Prune(valueType) is not (TypeRef.TNamedType or TypeRef.TBool or TypeRef.TList))
        {
            return cases;
        }

        for (int prefixLength = 1; prefixLength < cases.Count; prefixLength++)
        {
            if (!IsExactCoveragePattern(patterns[prefixLength - 1]))
            {
                return cases;
            }

            if (!TryGetMissingPattern(valueType, patterns.Take(prefixLength).ToList(), out _))
            {
                return cases.Take(prefixLength).ToList();
            }
        }

        return cases;
    }

    /// <summary>
    /// Whether the coverage engine's verdict over a prefix containing <paramref name="pattern"/>
    /// is exact rather than an under-approximation: a catch-all, a bool literal, or a
    /// constructor/cons/tuple whose every child is a catch-all (so coverage reduces to the
    /// constructor set, which the engine enumerates completely). Record patterns, int/string/rune
    /// literals, and any nested non-catch-all structure decline, since their field positions are
    /// analyzed independently of one another or not at all.
    /// </summary>
    private bool IsExactCoveragePattern(Pattern pattern)
    {
        switch (pattern)
        {
            case Pattern.BoolLit or Pattern.EmptyList:
                return true;
            case Pattern.Cons cons:
                return IsCatchAllPattern(cons.Head) && IsCatchAllPattern(cons.Tail);
            case Pattern.Tuple tuple:
                return tuple.Elements.All(IsCatchAllPattern);
            case Pattern.Constructor ctor:
                return ctor.Patterns.All(IsCatchAllPattern);
            case Pattern.As asPattern:
                return IsExactCoveragePattern(asPattern.Inner);
            case Pattern.Or orPattern:
                return orPattern.Alternatives.All(IsExactCoveragePattern);
            default:
                return IsCatchAllPattern(pattern) || TryGetConstructorSymbol(pattern, out _);
        }
    }

    private bool TryGetMissingPattern(TypeRef valueType, IReadOnlyList<Pattern> patterns, out Pattern missingPattern)
    {
        missingPattern = new Pattern.Wildcard();
        if (patterns.Any(ContainsUnknownConstructorPattern))
        {
            return false;
        }

        return TryGetMissingPatternCore(valueType, patterns, out missingPattern);
    }

    private bool TryGetMissingPatternCore(TypeRef? valueType, IReadOnlyList<Pattern> patterns, out Pattern missingPattern)
    {
        missingPattern = new Pattern.Wildcard();

        if (patterns.Any(IsCatchAllPattern))
        {
            return false;
        }

        valueType = valueType is null ? null : Prune(valueType);

        if (TryGetMissingListPattern(valueType, patterns, out missingPattern))
        {
            return true;
        }

        if (TryGetMissingTuplePattern(valueType, patterns, out missingPattern))
        {
            return true;
        }

        if (TryGetMissingAdtPattern(valueType, patterns, out missingPattern))
        {
            return true;
        }

        if (TryGetMissingBoolPattern(valueType, patterns, out missingPattern))
        {
            return true;
        }

        // Int and string literal patterns have infinite domains — if there are only
        // literal patterns and no catch-all, the match is non-exhaustive.
        if (TryGetMissingLiteralPattern(patterns, out missingPattern))
        {
            return true;
        }

        return false;
    }

    private bool TryGetMissingListPattern(TypeRef? valueType, IReadOnlyList<Pattern> patterns, out Pattern missingPattern)
    {
        missingPattern = new Pattern.Wildcard();
        var isListDomain = valueType is TypeRef.TList || patterns.Any(p => p is Pattern.EmptyList or Pattern.Cons);
        if (!isListDomain)
        {
            return false;
        }

        var consPatterns = patterns.OfType<Pattern.Cons>().ToList();
        if (!patterns.Any(p => p is Pattern.EmptyList))
        {
            missingPattern = new Pattern.EmptyList();
            return true;
        }

        if (consPatterns.Count == 0)
        {
            missingPattern = new Pattern.Cons(new Pattern.Wildcard(), new Pattern.Wildcard());
            return true;
        }

        var listTypeContext = valueType as TypeRef.TList;
        if (TryGetMissingPatternCore(
            listTypeContext?.Element,
            consPatterns.Select(c => c.Head).ToList(),
            out var missingHead))
        {
            missingPattern = new Pattern.Cons(missingHead, new Pattern.Wildcard());
            return true;
        }

        if (TryGetMissingPatternCore(
            // The tail of a cons pattern is itself a list.
            listTypeContext,
            consPatterns.Select(c => c.Tail).ToList(),
            out var missingTail))
        {
            missingPattern = new Pattern.Cons(new Pattern.Wildcard(), missingTail);
            return true;
        }

        return false;
    }

    private bool TryGetMissingTuplePattern(TypeRef? valueType, IReadOnlyList<Pattern> patterns, out Pattern missingPattern)
    {
        missingPattern = new Pattern.Wildcard();

        int? tupleArity = valueType is TypeRef.TTuple tupleType
            ? tupleType.Elements.Count
            : patterns.OfType<Pattern.Tuple>().Select(t => (int?)t.Elements.Count).FirstOrDefault();
        if (tupleArity is null)
        {
            return false;
        }

        var tuplePatterns = patterns
            .OfType<Pattern.Tuple>()
            .Where(t => t.Elements.Count == tupleArity.Value)
            .ToList();
        if (tuplePatterns.Count == 0)
        {
            missingPattern = new Pattern.Tuple(Enumerable.Repeat<Pattern>(new Pattern.Wildcard(), tupleArity.Value).ToList());
            return true;
        }

        // Conservative approximation: report the first tuple element dimension with a missing subpattern
        // and use wildcards for the remaining dimensions.
        for (int i = 0; i < tupleArity.Value; i++)
        {
            TypeRef? elementType = valueType is TypeRef.TTuple tupleValueType ? tupleValueType.Elements[i] : null;
            if (TryGetMissingPatternCore(elementType, tuplePatterns.Select(t => t.Elements[i]).ToList(), out var missingElement))
            {
                var elements = Enumerable.Repeat<Pattern>(new Pattern.Wildcard(), tupleArity.Value).ToArray();
                elements[i] = missingElement;
                missingPattern = new Pattern.Tuple(elements);
                return true;
            }
        }

        return false;
    }

    private bool TryGetMissingAdtPattern(TypeRef? valueType, IReadOnlyList<Pattern> patterns, out Pattern missingPattern)
    {
        missingPattern = new Pattern.Wildcard();

        var constructors = GetAdtConstructorsForPatterns(valueType, patterns);
        if (constructors is null)
        {
            return false;
        }

        Dictionary<string, List<Pattern>> patternsByName = GroupPatternsByConstructorName(patterns);
        foreach (var ctor in constructors)
        {
            List<Pattern> ctorPatterns = PatternsForConstructor(patternsByName, ctor);
            if (ctorPatterns.Count == 0)
            {
                missingPattern = CreateMissingConstructorPattern(ctor, -1, null);
                return true;
            }

            if (ctor.Arity == 0)
            {
                continue;
            }

            // A constructor pattern whose sub-pattern count differs from the arity is rejected by
            // the pattern's own arity diagnostic; only well-formed patterns take part in the
            // per-field walk, and a constructor named solely by malformed ones has no fields to walk.
            var ctorWithArgs = ctorPatterns
                .OfType<Pattern.Constructor>()
                .Where(c => c.Patterns.Count == ctor.Arity)
                .ToList();
            if (ctorWithArgs.Count == 0)
            {
                continue;
            }

            for (int i = 0; i < ctor.Arity; i++)
            {
                if (TryGetMissingPatternCore(
                    null,
                    ctorWithArgs.Select(c => c.Patterns[i]).ToList(),
                    out var missingField))
                {
                    missingPattern = CreateMissingConstructorPattern(ctor, i, missingField);
                    return true;
                }
            }
        }

        return false;
    }

    private IReadOnlyList<ConstructorSymbol>? GetAdtConstructorsForPatterns(TypeRef? valueType, IReadOnlyList<Pattern> patterns)
    {
        if (valueType is TypeRef.TNamedType namedType)
        {
            return namedType.Symbol.Constructors;
        }

        var constructorSymbols = patterns
            .Select(p => TryGetConstructorSymbol(p, out var ctor) ? ctor : null)
            .OfType<ConstructorSymbol>()
            .ToList();
        if (constructorSymbols.Count == 0)
        {
            return null;
        }

        var adtName = constructorSymbols[0].ParentType;
        if (constructorSymbols.Any(c => !string.Equals(c.ParentType, adtName, StringComparison.Ordinal)))
        {
            return null;
        }

        return _typeSymbols[adtName].Constructors;
    }

    private bool TryGetMissingBoolPattern(TypeRef? valueType, IReadOnlyList<Pattern> patterns, out Pattern missingPattern)
    {
        missingPattern = new Pattern.Wildcard();

        // Only apply when value type is Bool or patterns contain boolean literals
        bool isBoolType = valueType is TypeRef.TBool;
        bool hasBoolPatterns = patterns.Any(p => p is Pattern.BoolLit);
        if (!isBoolType && !hasBoolPatterns)
        {
            return false;
        }

        bool hasTrue = false;
        bool hasFalse = false;

        foreach (var p in patterns)
        {
            if (IsCatchAllPattern(p)) return false;
            if (p is Pattern.BoolLit b)
            {
                if (b.Value) hasTrue = true;
                else hasFalse = true;
            }
        }

        if (!hasTrue)
        {
            missingPattern = new Pattern.BoolLit(true);
            return true;
        }

        if (!hasFalse)
        {
            missingPattern = new Pattern.BoolLit(false);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Detects non-exhaustive matches over integer or string literal patterns.
    /// Since int and string domains are infinite, any set of literal patterns
    /// without a catch-all is non-exhaustive. Reports a wildcard as the missing case.
    /// </summary>
    private static bool TryGetMissingLiteralPattern(IReadOnlyList<Pattern> patterns, out Pattern missingPattern)
    {
        missingPattern = new Pattern.Wildcard();
        if (patterns.Any(p => p is Pattern.IntLit or Pattern.StrLit or Pattern.RuneLit))
        {
            // Already checked for catch-all in the caller — reaching here means
            // there are literal patterns without a catch-all, which is non-exhaustive.
            return true;
        }

        return false;
    }

    // Buckets the constructor and bare-name patterns by the name they spell, in source order, so
    // each constructor's candidates come from one lookup rather than a scan of every pattern.
    private static Dictionary<string, List<Pattern>> GroupPatternsByConstructorName(IReadOnlyList<Pattern> patterns)
    {
        var byName = new Dictionary<string, List<Pattern>>(StringComparer.Ordinal);
        foreach (Pattern pattern in patterns)
        {
            string? name = pattern switch
            {
                Pattern.Constructor ctorPattern => ctorPattern.Name,
                Pattern.Var varPattern => varPattern.Name,
                _ => null,
            };
            if (name is null)
            {
                continue;
            }

            if (!byName.TryGetValue(name, out List<Pattern>? bucket))
            {
                bucket = [];
                byName[name] = bucket;
            }

            bucket.Add(pattern);
        }

        return byName;
    }

    // The patterns IsPatternForConstructor accepts for ctor: every constructor pattern of its name,
    // plus the bare-name patterns when the constructor is nullary.
    private static List<Pattern> PatternsForConstructor(Dictionary<string, List<Pattern>> patternsByName, ConstructorSymbol ctor)
    {
        if (!patternsByName.TryGetValue(ctor.Name, out List<Pattern>? bucket))
        {
            return [];
        }

        if (ctor.Arity == 0)
        {
            return bucket;
        }

        var constructorsOnly = new List<Pattern>(bucket.Count);
        foreach (Pattern pattern in bucket)
        {
            if (pattern is Pattern.Constructor)
            {
                constructorsOnly.Add(pattern);
            }
        }

        return constructorsOnly;
    }

    private bool IsPatternForConstructor(Pattern pattern, ConstructorSymbol ctor)
    {
        if (pattern is Pattern.Constructor ctorPattern)
        {
            return string.Equals(ctorPattern.Name, ctor.Name, StringComparison.Ordinal);
        }

        return pattern is Pattern.Var varPattern &&
               ctor.Arity == 0 &&
               string.Equals(varPattern.Name, ctor.Name, StringComparison.Ordinal);
    }

    private Pattern CreateMissingConstructorPattern(ConstructorSymbol ctor, int missingFieldIndex, Pattern? missingFieldPattern)
    {
        if (ctor.Arity == 0)
        {
            return new Pattern.Var(ctor.Name);
        }

        var args = Enumerable.Repeat<Pattern>(new Pattern.Wildcard(), ctor.Arity).ToArray();
        if (missingFieldIndex >= 0 && missingFieldIndex < args.Length && missingFieldPattern is not null)
        {
            args[missingFieldIndex] = missingFieldPattern;
        }

        return new Pattern.Constructor(ctor.Name, args);
    }

    private bool ContainsUnknownConstructorPattern(Pattern pattern)
    {
        switch (pattern)
        {
            case Pattern.Constructor ctor:
                return !_constructorSymbols.ContainsKey(ctor.Name) || ctor.Patterns.Any(ContainsUnknownConstructorPattern);
            case Pattern.Cons cons:
                return ContainsUnknownConstructorPattern(cons.Head) || ContainsUnknownConstructorPattern(cons.Tail);
            case Pattern.Tuple tuple:
                return tuple.Elements.Any(ContainsUnknownConstructorPattern);
            default:
                return false;
        }
    }

    private static string FormatPattern(Pattern pattern)
    {
        return pattern switch
        {
            Pattern.EmptyList => "[]",
            Pattern.Wildcard => "_",
            Pattern.Var v => v.Name,
            Pattern.Cons cons => $"{FormatPattern(cons.Head)} :: {FormatPattern(cons.Tail)}",
            Pattern.Tuple tuple => $"({string.Join(", ", tuple.Elements.Select(FormatPattern))})",
            Pattern.Constructor ctor => ctor.Patterns.Count == 0
                ? ctor.Name
                : $"{ctor.Name}({string.Join(", ", ctor.Patterns.Select(FormatPattern))})",
            Pattern.IntLit intLit => intLit.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Pattern.StrLit strLit => $"\"{strLit.Value}\"",
            Pattern.RuneLit runeLit => $"U+{runeLit.Value:X}",
            Pattern.BoolLit boolLit => boolLit.Value ? "true" : "false",
            _ => "_"
        };
    }

    private string? TryGetConstructorAdtName(Pattern p)
    {
        if (TryGetConstructorSymbol(p, out var ctor))
        {
            return ctor.ParentType;
        }

        return null;
    }

    private IReadOnlyList<MatchCase> ExpandPatternAlternatives(IReadOnlyList<MatchCase> cases)
    {
        var expanded = new List<MatchCase>();
        foreach (MatchCase matchCase in cases)
        {
            foreach (Pattern pattern in ExpandPatternAlternatives(matchCase.Pattern))
            {
                expanded.Add(new MatchCase(pattern, matchCase.Body, matchCase.Guard));
            }
        }

        return expanded;
    }

    private IReadOnlyList<Pattern> ExpandPatternAlternatives(Pattern pattern)
    {
        switch (pattern)
        {
            case Pattern.Or orPattern:
                return orPattern.Alternatives.SelectMany(ExpandPatternAlternatives).ToList();
            case Pattern.As asPattern:
                return ExpandPatternAlternatives(asPattern.Inner);
            case Pattern.Cons cons:
                return CombinePatternChildren([cons.Head, cons.Tail])
                    .Select(children => CopyPatternSpan(pattern, new Pattern.Cons(children[0], children[1])))
                    .ToList();
            case Pattern.Tuple tuple:
                return CombinePatternChildren(tuple.Elements)
                    .Select(children => CopyPatternSpan(pattern, new Pattern.Tuple(children)))
                    .ToList();
            case Pattern.Constructor constructor:
                return CombinePatternChildren(constructor.Patterns)
                    .Select(children => CopyPatternSpan(pattern, new Pattern.Constructor(constructor.Name, children)))
                    .ToList();
            case Pattern.Record record:
                return ExpandRecordPatternAlternatives(record);
            default:
                return [pattern];
        }
    }

    private IReadOnlyList<Pattern> ExpandRecordPatternAlternatives(Pattern.Record record)
    {
        if (!TryResolveConstructorSymbol(record.TypeName, GetSpan(record), out ConstructorSymbol? constructor)
            || constructor.DeclaringSyntax.FieldNames.Count == 0)
        {
            return [record];
        }

        var fields = Enumerable.Repeat<Pattern>(new Pattern.Wildcard(), constructor.Arity).ToArray();
        foreach ((string fieldName, Pattern fieldPattern) in record.Fields)
        {
            int index = FindFieldIndex(constructor.DeclaringSyntax.FieldNames, fieldName);
            if (index >= 0)
            {
                fields[index] = fieldPattern;
            }
        }

        return CombinePatternChildren(fields)
            .Select(children => CopyPatternSpan(record, new Pattern.Constructor(record.TypeName, children)))
            .ToList();
    }

    private IReadOnlyList<IReadOnlyList<Pattern>> CombinePatternChildren(IReadOnlyList<Pattern> children)
    {
        var combinations = new List<IReadOnlyList<Pattern>> { Array.Empty<Pattern>() };
        foreach (Pattern child in children)
        {
            IReadOnlyList<Pattern> alternatives = ExpandPatternAlternatives(child);
            combinations = combinations
                .SelectMany(prefix => alternatives.Select(alternative =>
                    (IReadOnlyList<Pattern>)[.. prefix, alternative]))
                .ToList();
        }

        return combinations;
    }

    private static TPattern CopyPatternSpan<TPattern>(Pattern source, TPattern target)
        where TPattern : Pattern
    {
        AstSpans.Set(target, GetSpan(source));
        return target;
    }

    private static int FindFieldIndex(IReadOnlyList<string> fieldNames, string fieldName)
    {
        for (int i = 0; i < fieldNames.Count; i++)
        {
            if (string.Equals(fieldNames[i], fieldName, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    private void ValidateSingleAdtMatch(IReadOnlyList<MatchCase> cases)
    {
        var adtNames = cases
            .Select(c => TryGetConstructorAdtName(c.Pattern))
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (adtNames.Count > 1)
        {
            ReportDiagnostic(GetSpan(cases[0].Pattern), $"Constructor patterns from different ADTs ({string.Join(", ", adtNames.Select(n => $"'{n}'"))}) cannot appear in the same match expression.");
        }
    }

    private void ValidateReachableMatchArms(IReadOnlyList<MatchCase> cases)
    {
        var seenConstructors = new HashSet<string>(StringComparer.Ordinal);
        var seenIntLiterals = new HashSet<long>();
        var seenStrLiterals = new HashSet<string>(StringComparer.Ordinal);
        var seenBoolTrue = false;
        var seenBoolFalse = false;
        var hasCatchAll = false;
        var seenCompositePatterns = new HashSet<string>(StringComparer.Ordinal);

        foreach (var matchCase in cases)
        {
            if (hasCatchAll)
            {
                ReportDiagnostic(GetSpan(matchCase.Pattern), "Unreachable match arm: a catch-all pattern was already matched earlier.");
                continue;
            }

            if (IsCatchAllPattern(matchCase.Pattern) && matchCase.Guard is null)
            {
                hasCatchAll = true;
                continue;
            }

            if (matchCase.Guard is not null)
            {
                continue;
            }

            if (matchCase.Pattern is Pattern.Constructor or Pattern.Cons or Pattern.Tuple)
            {
                string patternKey = FormatPattern(matchCase.Pattern);
                if (!seenCompositePatterns.Add(patternKey))
                {
                    ReportDiagnostic(GetSpan(matchCase.Pattern), $"Unreachable match arm: pattern {patternKey} is already matched earlier.");
                    continue;
                }
            }

            if (ValidateLiteralArmReachability(matchCase, seenIntLiterals, seenStrLiterals, ref seenBoolTrue, ref seenBoolFalse))
            {
                continue;
            }

            if (!TryGetConstructorSymbol(matchCase.Pattern, out var ctor))
            {
                continue;
            }

            // Payload constructors may need multiple arms for nested refinements (e.g. Some([]), Some(_ :: _)).
            // We still track all constructors in seenConstructors so that truly duplicate payload arms
            // can be detected after inspecting their nested patterns.
            var isNewConstructor = seenConstructors.Add(ctor.Name);
            if (ctor.Arity == 0 && !isNewConstructor)
            {
                ReportDiagnostic(GetSpan(matchCase.Pattern), $"Unreachable match arm: constructor {ctor.Name} is already matched earlier.");
            }
        }
    }

    /// <summary>
    /// Checks one arm's literal pattern (int, string, or bool) for reachability against the
    /// literals matched by earlier arms and records it as seen. Returns true when the arm was
    /// a literal pattern (and has been fully handled), false otherwise.
    /// </summary>
    private bool ValidateLiteralArmReachability(MatchCase matchCase, HashSet<long> seenIntLiterals, HashSet<string> seenStrLiterals, ref bool seenBoolTrue, ref bool seenBoolFalse)
    {
        switch (matchCase.Pattern)
        {
            case Pattern.IntLit intLit:
                if (!seenIntLiterals.Add(intLit.Value))
                {
                    ReportDiagnostic(GetSpan(matchCase.Pattern), $"Unreachable match arm: integer literal {intLit.Value} is already matched earlier.");
                }
                return true;
            case Pattern.StrLit strLit:
                if (!seenStrLiterals.Add(strLit.Value))
                {
                    ReportDiagnostic(GetSpan(matchCase.Pattern), $"Unreachable match arm: string literal \"{strLit.Value}\" is already matched earlier.");
                }
                return true;
            case Pattern.RuneLit runeLit:
                if (!seenIntLiterals.Add(runeLit.Value))
                {
                    ReportDiagnostic(GetSpan(matchCase.Pattern), $"Unreachable match arm: rune literal U+{runeLit.Value:X} is already matched earlier.");
                }
                return true;
            case Pattern.BoolLit boolLit:
                if (boolLit.Value && seenBoolTrue)
                {
                    ReportDiagnostic(GetSpan(matchCase.Pattern), "Unreachable match arm: 'true' is already matched earlier.");
                }
                else if (!boolLit.Value && seenBoolFalse)
                {
                    ReportDiagnostic(GetSpan(matchCase.Pattern), "Unreachable match arm: 'false' is already matched earlier.");
                }
                if (boolLit.Value) seenBoolTrue = true;
                else seenBoolFalse = true;
                return true;
            default:
                return false;
        }
    }

    private string FormatConstructorShape(ConstructorSymbol ctor)
    {
        if (ctor.Arity == 0)
        {
            return ctor.Name;
        }

        return $"{ctor.Name}({string.Join(", ", ctor.ParameterTypes.Select(FormatConstructorParameterType))})";
    }

    private TypeRef InstantiateConstructorParameterType(ConstructorSymbol ctor, int parameterIndex, TypeRef.TNamedType resultType)
    {
        var typeSym = _typeSymbols[ctor.ParentType];
        var typeParameterMap = CreateTypeParameterMap(typeSym, resultType.TypeArgs);
        return SubstituteTypeParameters(ctor.ParameterTypes[parameterIndex], typeParameterMap);
    }

    private static TypeRef SubstituteTypeParameters(TypeRef type, IReadOnlyDictionary<string, TypeRef> typeParameterMap)
    {
        return type switch
        {
            TypeRef.TTypeParam tp when typeParameterMap.TryGetValue(tp.Symbol.Name, out var replacement) => replacement,
            TypeRef.TList list => new TypeRef.TList(SubstituteTypeParameters(list.Element, typeParameterMap)),
            TypeRef.TPtr pointer => new TypeRef.TPtr(SubstituteTypeParameters(pointer.Pointee, typeParameterMap)),
            TypeRef.TTuple tuple => new TypeRef.TTuple(tuple.Elements.Select(element => SubstituteTypeParameters(element, typeParameterMap)).ToList()),
            TypeRef.TFun funType => new TypeRef.TFun(
                SubstituteTypeParameters(funType.Arg, typeParameterMap),
                SubstituteTypeParameters(funType.Ret, typeParameterMap)),
            TypeRef.TNamedType named => new TypeRef.TNamedType(
                named.Symbol,
                named.TypeArgs.Select(typeArg => SubstituteTypeParameters(typeArg, typeParameterMap)).ToList()),
            _ => type
        };
    }

    private static string FormatConstructorParameterType(TypeRef type)
    {
        return type switch
        {
            TypeRef.TInt => "Int",
            TypeRef.TUInt { Bits: 8 } => "u8",
            TypeRef.TUInt { Bits: 16 } => "u16",
            TypeRef.TUInt { Bits: 32 } => "u32",
            TypeRef.TUInt { Bits: 64 } => "u64",
            TypeRef.TUInt u => $"u{u.Bits}",
            TypeRef.TFloat => "Float",
            TypeRef.TBigInt => "BigInt",
            TypeRef.TStr => "Str",
            TypeRef.TBool => "Bool",
            TypeRef.TNever => "Never",
            TypeRef.TTypeParam tp => tp.Symbol.Name,
            TypeRef.TList list => $"List<{FormatConstructorParameterType(list.Element)}>",
            TypeRef.TTuple tuple => $"({string.Join(", ", tuple.Elements.Select(FormatConstructorParameterType))})",
            TypeRef.TFun funType => $"{FormatConstructorParameterType(funType.Arg)} -> {FormatConstructorParameterType(funType.Ret)}",
            TypeRef.TNamedType named when named.TypeArgs.Count == 0 => named.Symbol.Name,
            TypeRef.TNamedType named => $"{named.Symbol.Name}<{string.Join(", ", named.TypeArgs.Select(FormatConstructorParameterType))}>",
            _ => type.GetType().Name
        };
    }

    /// <summary>
    /// Returns a dummy (int 0) temp with type <see cref="TypeRef.TNever"/>.
    /// Used as a sentinel return value after emitting a diagnostic so that
    /// downstream code can detect and suppress cascading type errors.
    /// </summary>
    private (int Temp, TypeRef Type) ReturnNeverWithDummyTemp()
    {
        int t = NewTemp();
        Emit(new IrInst.LoadConstInt(t, 0));
        return (t, new TypeRef.TNever());
    }

    private string BuildUnknownConstructorHint(string name)
    {
        if (_constructorSymbols.Count == 0)
        {
            return "";
        }

        // Only suggest constructors within a reasonable edit-distance threshold
        // to avoid surfacing very dissimilar names as suggestions.
        int threshold = Math.Max(3, name.Length / 2);
        var candidates = _constructorSymbols.Keys
            .Select(k => (Name: k, Dist: EditDistance(name, k)))
            .Where(x => x.Dist <= threshold)
            .OrderBy(x => x.Dist)
            .Take(3)
            .Select(x => x.Name)
            .ToList();

        if (candidates.Count == 0)
        {
            return "";
        }

        return $" Did you mean: {string.Join(", ", candidates)}?";
    }

    private static string BuildUnknownVariableHint(string name)
    {
        foreach (var moduleName in BuiltinRegistry.StandardModuleNames)
        {
            if (!BuiltinRegistry.TryGetModule(moduleName, out var module))
            {
                continue;
            }

            if (module.Members.ContainsKey(name))
            {
                return $" Did you mean '{moduleName}.{name}'?";
            }
        }

        return "";
    }

    /// <summary>
    /// Computes the Levenshtein edit distance between two strings.
    /// Used to rank constructor name suggestions for diagnostic hints.
    /// </summary>
    private static int EditDistance(string a, string b)
    {
        int m = a.Length, n = b.Length;
        var d = new int[m + 1, n + 1];
        for (int i = 0; i <= m; i++)
        {
            d[i, 0] = i;
        }

        for (int j = 0; j <= n; j++)
        {
            d[0, j] = j;
        }

        for (int i = 1; i <= m; i++)
        {
            for (int j = 1; j <= n; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
            }
        }

        return d[m, n];
    }

    /// <summary>Records a just-published reuse token's variable-bound fields: field index →
    /// (local slot, total references in the arm body). See the in-place-overwrite guard fields in Lowering.cs.</summary>
    private void RecordReuseTokenFieldBindings(int tokenTemp, Pattern pattern, Expr armBody)
    {
        if (pattern is not Pattern.Constructor ctorPattern)
        {
            return;
        }

        Dictionary<int, (int Slot, int TotalRefs)>? fields = null;
        for (int i = 0; i < ctorPattern.Patterns.Count; i++)
        {
            if (ctorPattern.Patterns[i] is Pattern.Var fieldVar
                && !_constructorSymbols.ContainsKey(fieldVar.Name)
                && _scopes.Peek().TryGetValue(fieldVar.Name, out var binding)
                && binding is Binding.Local local)
            {
                fields ??= new Dictionary<int, (int, int)>();
                fields[i] = (local.Slot, CountNameOccurrences(armBody, fieldVar.Name));
                // Reset (not TryAdd): at token issuance no arm reference has been lowered yet.
                // The same slot id recurs when the function is lowered again (e.g. once normally
                // and once as a reuse specialization); a stale count from the earlier lowering
                // would inflate SEEN and wrongly authorize the in-place overwrite.
                _reuseBindingSeenBySlot[local.Slot] = 0;
                _reuseTrackedSlotNames[local.Slot] = fieldVar.Name;
            }
        }

        if (fields is not null)
        {
            _reuseTokenFieldBindings[tokenTemp] = fields;
        }
    }
}
