using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    /// <summary>
    /// A lambda applied where it is written (`value |> (given (x) -> ...)`) is a known callee: its
    /// body was lowered just before the call, so the call result takes the ownership the body
    /// decided. A body that returns a reference-counted value hands it over owned, exactly as a
    /// named function's does, and the caller releases it; without this the caller treats the
    /// result as an arena value and nothing releases it.
    /// </summary>
    private bool AppliedLambdaResultRuntimeManaged(Expr rootExpr, int argumentCount, TypeRef callResultType)
        => GeneralRcEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_APPLIEDLAMBDA") is null
            && AllowsAsyncIndependentRcPlacement
            && AllowsOrdinaryRcPlacement
            && rootExpr is Expr.Lambda lambda
            && _appliedLambdaLabels.TryGetValue(lambda, out string? label)
            && !CanArenaReset(Prune(callResultType))
            && IsConcretelyRuntimeManageableResultType(callResultType)
            && TryGetCompiledFunctionResultRuntimeManaged(label, argumentCount, out bool runtimeManaged)
            && runtimeManaged;

    /// <summary>
    /// A call through a captured self (`stepLive(base)(rest)` inside a lambda the recursive binding's
    /// body applies) reaches a function whose body is still being lowered, so its result's placement
    /// is not known yet. For a list only the recursive deep copy expresses, the call reads the
    /// callee's returns bit: a reference-counted result is taken over as it is, an arena one is
    /// copied, and the caller owns the result on both paths.
    /// </summary>
    /// <summary>
    /// A loop's own non-tail self call reaches a body still being lowered, whose exit may yet place
    /// its result on the reference-counted heap. For an ADT the runtime can copy into an owned value
    /// but no fixed copy-out covers (a `Maybe(Str)`), the call reads the returns bit: a
    /// reference-counted result is taken over, an arena one is copied, and the caller owns it on both
    /// paths. Unread, the reference-counted result was left in the call's open window and never
    /// released.
    /// </summary>
    private bool LoopSelfCallAdtResultOwnedAtRunTime(Expr rootExpr, int argumentCount, TypeRef resultType)
        => GeneralRcEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_LOOPSELFADTRESULT") is null
            && _tcoCtx is { } tco
            && IsTcoSelfCallRoot(rootExpr, tco)
            && Prune(resultType) is TypeRef.TNamedType named
            && !CanArenaReset(named)
            && !ContainsUnresolvedLayoutType(named, [])
            && !IsGeneralRcValueType(named)
            && CanNormalizeIntoOwnedRuntimeValue(named)
            && !CompiledResultRuntimeManaged(rootExpr, argumentCount);

    /// <summary>
    /// A call through a closure no label resolves (a function parameter, or the closure a function
    /// returns from one of several branches) whose result is an ADT only the runtime-managed deep
    /// copy expresses (a recursive tree): the call cannot ask the callee for an arena result, since
    /// no arena copy exists for the type, so it reads the closure's returns bit instead. A
    /// reference-counted result is taken over, an arena one is copied, and the caller owns it on
    /// both paths. Unread, a callee building the value on the reference-counted heap handed over a
    /// reference nothing released.
    /// </summary>
    private bool UnknownCalleeDeepCopiedAdtResultOwnedAtRunTime(Expr rootExpr, int argumentCount, TypeRef resultType)
        => GeneralRcEnabled
            && rootExpr is not Expr.Lambda
            && !(_tcoCtx is { } tco && IsTcoSelfCallRoot(rootExpr, tco))
            && !FinalStageLabelResolves(rootExpr, argumentCount)
            && IsDeepCopiedOnlyCallResultAdt(resultType);

    // Whether the function the last argument of the call reaches is known: the root's label, followed
    // through the closures each earlier stage returns.
    private bool FinalStageLabelResolves(Expr rootExpr, int argumentCount)
    {
        if (!TryResolveKnownFunctionLabel(rootExpr, out string label))
        {
            return false;
        }

        for (int stage = 1; stage < argumentCount; stage++)
        {
            if (!_functionReturnedClosureLabels.TryGetValue(label, out string? nextLabel))
            {
                return false;
            }

            label = nextLabel;
        }

        return true;
    }

    private bool IsDeepCopiedOnlyCallResultAdt(TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_UNKNOWNCALLEEDEEPADTRESULT") is null
            && Prune(resultType) is TypeRef.TNamedType named
            && !CanArenaReset(named)
            && !ContainsUnresolvedLayoutType(named, [])
            && !IsGeneralRcValueType(named)
            && !CanNormalizeIntoOwnedRuntimeValue(named)
            && !CanNormalizeRuntimeManagedResultIntoArena(named)
            && (CanRuntimeManageTcoAdt(named) || NeedsRuntimeManagedAdtNormalizer(named));

    private bool CapturedSelfListResultOwnedAtRunTime(Expr rootExpr, int argumentCount, TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_CAPTUREDSELFRESULT") is null
            && Prune(resultType) is TypeRef.TList list
            && !CanArenaReset(Prune(list.Element))
            && CanEmitRuntimeManagedListElementDeepCopy(list.Element)
            && CallReachesBodyBeingLowered(rootExpr, argumentCount, resultType);

    // The tuple counterpart: a call through a captured self or a group sibling still being lowered
    // whose result is a tuple only the recursive deep copy expresses (`(Bool, List(Str))`). The
    // callee's returns bit says whether it built the tuple on the reference-counted heap and hands it
    // over owned; taken unread, a join of the result beside a fresh tuple retained it a second time.
    private bool CapturedSelfTupleResultOwnedAtRunTime(Expr rootExpr, int argumentCount, TypeRef resultType)
        => IsRunTimeOwnedTupleResult(resultType)
            && CallReachesBodyBeingLowered(rootExpr, argumentCount, resultType);

    private static bool CapturedSelfTupleResultRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_CAPTUREDSELFTUPLERESULT") is null;

    // A tuple result the conditional normalization takes over when reference-counted and deep-copies
    // when in the arena. A tuple of scalars only holds no heap part and is placed in the arena like
    // any scalar value: its readers take it as an arena value and release nothing, so a heap copy of
    // it would never be released.
    private bool IsRunTimeOwnedTupleResult(TypeRef resultType)
        => CapturedSelfTupleResultRuleEnabled
            && Prune(resultType) is TypeRef.TTuple tuple
            && !CanArenaReset(tuple)
            && (!ScalarTupleResultSkipEnabled || tuple.Elements.Any(element => !CanArenaReset(Prune(element))))
            && CanEmitRuntimeManagedListElementDeepCopy(tuple);

    private static bool ScalarTupleResultSkipEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_SCALARTUPLERESULTSKIP") is null;

    // Whether the function the call's last argument reaches, through a captured self, its own name or
    // a group sibling, is still being lowered or not compiled yet, so its result's placement is read
    // from the returns bit at run time.
    private bool CallReachesBodyBeingLowered(Expr rootExpr, int argumentCount, TypeRef resultType)
    {
        if (!GeneralRcEnabled
            || rootExpr is not Expr.Var callee
            || Lookup(callee.Name) is not (Binding.Env or Binding.EnvScheme or Binding.Self)
            || Lookup(callee.Name) is Binding.Self && !DirectSelfListResultOwnedAtRunTime(rootExpr, resultType)
            || ContainsUnresolvedLayoutType(resultType, [])
            || !TryResolveKnownFunctionLabel(rootExpr, out string label))
        {
            return false;
        }

        for (int index = 1; index < argumentCount; index++)
        {
            if (!_functionReturnedClosureLabels.TryGetValue(label, out string? nextLabel))
            {
                return IsUncompiledGroupSibling(label);
            }

            label = nextLabel;
        }

        return _loweringFunctionLabels.Contains(label, StringComparer.Ordinal) || IsUncompiledGroupSibling(label);
    }

    // A function's non-tail call to itself by its own name (`append(fresh)(collect(rest))`) reaches
    // the same body still being lowered, so it reads the returns bit like a call through a captured
    // self. Taken unread, a reference-counted result handed to a further call was never released.
    // A loop's tail self-call never comes here: it is the back edge. A loop's non-tail self-call with
    // a list result reads the bit as well (GRC_NO_LOOPSELFLISTRESULT); unread, the list such a call
    // handed to `append` kept a reference nobody released.
    private bool DirectSelfListResultOwnedAtRunTime(Expr rootExpr, TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_DIRECTSELFRESULT") is null
            && (!(_tcoCtx is { } tco && IsTcoSelfCallRoot(rootExpr, tco))
                || (LoopSelfListResultRuleEnabled && Prune(resultType) is TypeRef.TList));

    private static bool LoopSelfListResultRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_LOOPSELFLISTRESULT") is null;

    // A sibling of a recursive group whose body is lowered after this call's (`applied` called from
    // `derive` in `let recursive derive ... and applied ...`) has no compiled placement or curried
    // stages yet either, so its result is read at run time the same way: taken unread, an owned
    // reference-counted result piped into the next call was never released.
    private bool IsUncompiledGroupSibling(string label)
        => Environment.GetEnvironmentVariable("GRC_NO_UNCOMPILEDSIBLINGRESULT") is null
            && !_bodyRuntimeManagedByLabel.ContainsKey(label);

    private (int Temp, TypeRef Type) LowerConsTailValue(
        Expr.Cons cons,
        LoweredValueRequest tailRequest,
        ref LoweredValue head,
        ref LoweredValueRequest request)
    {
        (int tailTemp, TypeRef tailType) = LowerExpr(cons.Tail, tailRequest).AsPair();
        (head, request) = OwnHeadOfCellOverFreshTail(cons, head, tailTemp, tailType, request);
        request = KeepCellOverUncopyableAccumulatorInArena(head, request);
        return (tailTemp, tailType);
    }

    /// <summary>
    /// A cons onto a fresh reference-counted tail (a call's owned result, `entry :: build(n)`) builds
    /// a reference-counted cell, the list counterpart of a constructor owning a fresh child: an arena
    /// cell never releases what it holds, so the tail would be left with no owner once the cell's
    /// normalization takes a reference of its own. The cell takes the tail over, and the head takes
    /// a reference of its own when it is reference-counted or a copy when it lies in the arena.
    /// </summary>
    private (LoweredValue Head, LoweredValueRequest Request) OwnHeadOfCellOverFreshTail(
        Expr.Cons cons,
        LoweredValue head,
        int tailTemp,
        TypeRef tailType,
        LoweredValueRequest request)
    {
        TypeRef headType = Prune(head.Type);
        if (!GeneralRcEnabled
            || Environment.GetEnvironmentVariable("GRC_NO_FRESHTAILCELL") is not null
            || !CanTestRepresentation
            || request.EmitsRuntime(LoweredValueRuntimeRepresentation.List)
            || !IsFreshTailExpression(cons.Tail)
            || !IsNewlyProducedRcTemp(tailTemp)
            || IsBackEdgeCopiedCell(cons)
            || ContainsUnresolvedLayoutType(tailType, [])
            || ContainsUnresolvedLayoutType(headType, [])
            || !(CanArenaReset(headType) || IsRuntimeManagedResultTemp(head.Temp) || CanNormalizeIntoOwnedRuntimeValue(headType)
                || FreshTailCellCopiesTupleHead(headType)))
        {
            return (head, request);
        }

        if (!CanArenaReset(headType) && !CellTakesOverFreshHead(head.Temp) && !FreshTailCellTakesOverLetReference(cons, head.Temp))
        {
            int ownedHeadTemp = EmitRuntimeManagedTcoDeepCopy(head.Temp, headType);
            ReleaseDuplicatesOfCopiedFreshTailTupleHead(head.Temp, ownedHeadTemp, headType);
            MarkRuntimeManagedTemp(ownedHeadTemp);
            head = CreateLoweredValue(ownedHeadTemp, head.Type);
        }

        return (head, request.AddRuntime(true, LoweredValueRuntimeRepresentation.List));
    }

    // A tuple head the recursive deep copy expresses (`(keyOf(span), alias, depth) :: enumerateChild(inner)(depth)`)
    // is copied into the counted cell like any other head: left to an arena cell, the fresh tail the
    // call handed over had no owner once the cell's normalization took a reference of its own
    // (GRC_NO_FRESHTAILTUPLEHEAD).
    private bool FreshTailCellCopiesTupleHead(TypeRef headType)
        => Environment.GetEnvironmentVariable("GRC_NO_FRESHTAILTUPLEHEAD") is null
            && headType is TypeRef.TTuple
            && CanEmitRuntimeManagedListElementDeepCopy(headType);

    // The counted copy of an arena tuple literal takes references of its own to the elements, and the
    // arena tuple is garbage once the cell stores the copy: the duplicates its pattern owners took for
    // its elements (`(local, name) :: append(entries)(self(rest))` over a matched `name`) are released
    // behind the copy, as a producer cell releases them (GRC_NO_FRESHTAILHEADTUPLEDUP).
    private void ReleaseDuplicatesOfCopiedFreshTailTupleHead(int headTemp, int ownedHeadTemp, TypeRef headType)
    {
        if (headType is TypeRef.TTuple
            && ownedHeadTemp != headTemp
            && Environment.GetEnvironmentVariable("GRC_NO_FRESHTAILHEADTUPLEDUP") is null)
        {
            ReleaseNormalizedHeadTupleDuplicates(headTemp);
        }
    }

    // A head produced right there on the reference-counted heap (`Ashes.Byte.allocate(n) :: make(n)`)
    // has no other owner: the cell takes it over as it takes the tail, where a reference of the
    // cell's own left the produced one with nothing to release it (GRC_NO_FRESHTAILCELLFRESHHEAD).
    private bool CellTakesOverFreshHead(int headTemp)
        => Environment.GetEnvironmentVariable("GRC_NO_FRESHTAILCELLFRESHHEAD") is null
            && IsNewlyProducedRcTemp(headTemp)
            && !IsNotedFunctionTemp(_freshHeadsOwnedBySlot, headTemp);

    /// <summary>
    /// A tail whose value can be a fresh reference-counted list: a call's owned result, or a cons
    /// cell that itself took over such a tail (`x :: y :: build(n)`), which the outer cell takes over
    /// in turn instead of leaving it to an arena cell.
    /// </summary>
    private static bool IsFreshTailExpression(Expr tail)
        => tail is Expr.Call
            || (tail is Expr.Cons && Environment.GetEnvironmentVariable("GRC_NO_FRESHCONSTAILCELL") is null);

    private void LinkLambdaLabel(string label, Expr.Lambda lambda)
    {
        LinkCurryStage(label, lambda);
        LinkStageAfterEvidenceStage(label, lambda);
        _curriedParameterCounts[label] = DescribeTcoLambdaChain(lambda).Item1.Count;
        NoteSelfFunctionLabel(label, lambda);
        _appliedLambdaLabels[lambda] = label;
        _literalsByLabel[label] = lambda;
        NoteAppliedInPlaceLambda(label, lambda);
    }
}
