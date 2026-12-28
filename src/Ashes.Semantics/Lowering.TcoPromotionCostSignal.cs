using Ashes.Frontend;

namespace Ashes.Semantics;

internal enum TcoPromotionVerdict
{
    Profitable,
    NotProfitable,
}

internal sealed record TcoParamPromotionProfitability(
    string ParamName,
    TcoPromotionVerdict Verdict,
    string Reason);

internal sealed record TcoParamPlacementTrace(
    TcoParamPlacementDecision Current,
    IReadOnlyList<TcoParamPlacementDecision> History);

internal sealed record TcoFunctionPlacementSnapshot(
    string FunctionName,
    string FunctionLabel,
    IReadOnlyList<TcoParamPlacementTrace> Parameters);

internal sealed record TcoPlacementInputs(
    TcoRcEligibility[] Eligibility,
    bool[] RequestedRuntime,
    TcoPlacementReason[] Reasons,
    bool[] DynamicRestricted);

public sealed partial class Lowering
{
    private readonly List<TcoFunctionPlacementSnapshot> _tcoPlacementSnapshots = [];

    /// <summary>
    /// Returns immutable placement traces in parameter-ordinal order. This name-based helper is test
    /// compatibility only; the snapshot itself retains the generated function label.
    /// </summary>
    internal IReadOnlyList<TcoParamPlacementTrace>? GetTcoPlacementDecisions(string functionName)
        => _tcoPlacementSnapshots
            .LastOrDefault(snapshot =>
                string.Equals(snapshot.FunctionName, functionName, StringComparison.Ordinal))
            ?.Parameters;

    internal IReadOnlyList<TcoFunctionPlacementSnapshot> GetTcoPlacementSnapshots()
        => _tcoPlacementSnapshots.ToArray();

    /// <summary>
    /// Compatibility projection for the original promotion-cost tests. Placement snapshots are the
    /// authority; this projection never participates in lowering.
    /// </summary>
    internal IReadOnlyDictionary<string, TcoParamPromotionProfitability>? GetTcoPromotionProfitability(
        string functionName)
    {
        IReadOnlyList<TcoParamPlacementTrace>? traces = GetTcoPlacementDecisions(functionName);
        if (traces is null)
        {
            return null;
        }

        var verdicts = new Dictionary<string, TcoParamPromotionProfitability>(StringComparer.Ordinal);
        foreach (TcoParamPlacementTrace trace in traces)
        {
            if (trace.Current.Profitability is not { } verdict)
            {
                continue;
            }

            verdicts[trace.Current.ParameterName] = new TcoParamPromotionProfitability(
                trace.Current.ParameterName,
                verdict,
                verdict == TcoPromotionVerdict.Profitable
                    ? "no sibling parameter permanently blocks this frame's per-iteration reclaim"
                    : "a sibling parameter permanently fails every reset/RC exemption");
        }

        return verdicts.Count == 0 ? null : verdicts;
    }

    private void RecordTcoPlacementSnapshot(TcoContext tco)
    {
        var traces = new List<TcoParamPlacementTrace>();
        for (int ordinal = 0; ordinal < tco.ParamSlots.Count; ordinal++)
        {
            int slot = tco.ParamSlots[ordinal];
            if (!tco.ParamPlacements.TryGetValue(slot, out TcoParamPlacementState? placement)
                || placement.Current is not { } current)
            {
                continue;
            }

            traces.Add(new TcoParamPlacementTrace(current, placement.History.ToArray()));
        }

        _tcoPlacementSnapshots.Add(new TcoFunctionPlacementSnapshot(
            tco.SelfName,
            tco.SelfLabel,
            traces.ToArray()));
    }

    private TypeRef?[] ResolveTcoParamTypes(
        IReadOnlyDictionary<string, Binding> scope,
        TcoContext tco)
    {
        var parameterTypes = new TypeRef?[tco.ParamSlots.Count];
        for (int ordinal = 0; ordinal < parameterTypes.Length; ordinal++)
        {
            int slot = tco.ParamSlots[ordinal];
            Binding.Local? liveBinding = scope.Values
                .OfType<Binding.Local>()
                .FirstOrDefault(binding => binding.Slot == slot);
            parameterTypes[ordinal] = liveBinding is not null
                ? Prune(liveBinding.T)
                : tco.ParamTypes.TryGetValue(ordinal, out TypeRef? type)
                    ? Prune(type)
                    : null;
        }

        return parameterTypes;
    }

    private void EvaluateTcoParamPlacements(
        TcoContext tco,
        TypeRef?[] parameterTypes,
        TcoPlacementResolutionPoint resolutionPoint,
        bool includeFreshClosures,
        bool applyReuseRestrictions)
    {
        TcoPlacementInputs inputs = BuildTcoPlacementInputs(
            tco,
            parameterTypes,
            includeFreshClosures,
            applyReuseRestrictions);
        for (int ordinal = 0; ordinal < inputs.Eligibility.Length; ordinal++)
        {
            ApplyTcoPlacementDecision(
                tco,
                parameterTypes,
                inputs,
                ordinal,
                resolutionPoint);
        }
    }

    private TcoPlacementInputs BuildTcoPlacementInputs(
        TcoContext tco,
        TypeRef?[] parameterTypes,
        bool includeFreshClosures,
        bool applyReuseRestrictions)
    {
        int count = Math.Min(tco.ParamSlots.Count, parameterTypes.Length);
        var eligibility = new TcoRcEligibility[count];
        var requestedRuntime = new bool[count];
        var reasons = new TcoPlacementReason[count];
        var dynamicRestricted = new bool[count];

        for (int ordinal = 0; ordinal < count; ordinal++)
        {
            int slot = tco.ParamSlots[ordinal];
            TcoParamStaticFacts facts = tco.ParamFacts[slot];
            TypeRef? type = parameterTypes[ordinal] is { } candidate ? Prune(candidate) : null;
            eligibility[ordinal] = EvaluateTcoRcEligibility(
                tco,
                facts,
                type,
                includeFreshClosures);

            TcoPlacementReason restriction = GetTcoPlacementRestriction(
                tco,
                facts,
                applyReuseRestrictions);
            reasons[ordinal] = restriction;
            dynamicRestricted[ordinal] = restriction is
                TcoPlacementReason.AsyncBoundary or
                TcoPlacementReason.CoroutineBoundary or
                TcoPlacementReason.DynamicCapabilityBoundary;

            if (!facts.HasVisibleBinding)
            {
                // Positional facts for a shadowed curried parameter are retained for diagnostics,
                // but its synthetic arity slot is never a live loop binding.
                reasons[ordinal] = TcoPlacementReason.ShadowedBinding;
                requestedRuntime[ordinal] = false;
                continue;
            }

            bool alreadyRuntime = tco.IsRuntimeManagedSlot(slot)
                && !(includeFreshClosures && type is TypeRef.TFun && facts.FreshClosureRebuild && SuccessorClosureStaysInArena(tco, ordinal, type));
            bool newlyEligible = restriction == TcoPlacementReason.Eligible
                && eligibility[ordinal].OwnershipShapeEligible
                && eligibility[ordinal].ResolvedLayoutEligible;
            // Eligibility was historically monotone. A later incomplete view cannot demote a
            // parameter; only the explicit profitability decision below can.
            requestedRuntime[ordinal] = alreadyRuntime || newlyEligible;
            if (!newlyEligible && alreadyRuntime)
            {
                reasons[ordinal] = TcoPlacementReason.EarlierPlacementRetained;
            }
        }

        return new TcoPlacementInputs(
            eligibility,
            requestedRuntime,
            reasons,
            dynamicRestricted);
    }

    private void ApplyTcoPlacementDecision(
        TcoContext tco,
        TypeRef?[] parameterTypes,
        TcoPlacementInputs inputs,
        int ordinal,
        TcoPlacementResolutionPoint resolutionPoint)
    {
        int slot = tco.ParamSlots[ordinal];
        TcoParamStaticFacts facts = tco.ParamFacts[slot];
        TcoParamPlacementState placement = tco.ParamPlacements[slot];
        bool wasRuntime =
            placement.Current?.Representation == TcoPlacementRepresentation.RuntimeRc;
        bool runtime = inputs.RequestedRuntime[ordinal];
        (TcoPromotionVerdict? profitability, int? decisiveBlocker) =
            EvaluateTcoPlacementProfitability(
                tco,
                parameterTypes,
                inputs.RequestedRuntime,
                ordinal,
                runtime);
        runtime = runtime && decisiveBlocker is null;

        TcoPlacementReason finalReason = GetFinalTcoPlacementReason(
            inputs,
            ordinal,
            decisiveBlocker);
        TcoPlacementTransitionKind transition = GetTcoPlacementTransition(
            placement,
            wasRuntime,
            runtime,
            finalReason);
        TcoPlacementResolutionPoint? firstPromotedAt =
            placement.Current?.FirstPromotedAt;
        if (runtime && firstPromotedAt is null)
        {
            firstPromotedAt = resolutionPoint;
        }

        TypeRef? type = parameterTypes[ordinal] is { } resolved ? Prune(resolved) : null;
        TypeRef? acceptedType = type is null or TypeRef.TVar ? null : type;
        string? resolvedType = acceptedType is null
            ? placement.Current?.ResolvedType
            : Pretty(acceptedType);
        var decision = new TcoParamPlacementDecision(
            facts.ParameterOrdinal,
            facts.ParamName,
            facts.Slot,
            resolutionPoint,
            runtime ? TcoPlacementRepresentation.RuntimeRc : TcoPlacementRepresentation.Arena,
            finalReason,
            inputs.Eligibility[ordinal],
            resolvedType,
            inputs.DynamicRestricted[ordinal],
            profitability,
            decisiveBlocker,
            transition,
            firstPromotedAt);
        tco.ApplyPlacementDecision(slot, decision, runtime ? acceptedType : null);
        if (!runtime && wasRuntime)
        {
            AssertOnlyClosureLeavesTheHeap(facts, type, resolutionPoint);
            ClearTcoRuntimeManagedActivity(tco, slot);
        }
    }

    private (TcoPromotionVerdict? Verdict, int? BlockingSibling) EvaluateTcoPlacementProfitability(
        TcoContext tco,
        TypeRef?[] parameterTypes,
        bool[] requestedRuntime,
        int ordinal,
        bool runtime)
    {
        if (!runtime)
        {
            return (null, null);
        }

        int? blocker = FindBlockingSiblingForCandidate(
            tco,
            parameterTypes,
            requestedRuntime,
            ordinal);
        return (blocker is null
            ? TcoPromotionVerdict.Profitable
            : TcoPromotionVerdict.NotProfitable, blocker);
    }

    private static void ClearTcoRuntimeManagedActivity(TcoContext tco, int slot)
    {
        tco.RuntimeManagedParamActiveSlots.Remove(slot);
        tco.RuntimeManagedClosureActiveSlots.Remove(slot);
        tco.RuntimeManagedClosureSlotsNeedingEntryInitialization.Remove(slot);
    }

    private static TcoPlacementReason GetFinalTcoPlacementReason(
        TcoPlacementInputs inputs,
        int ordinal,
        int? decisiveBlocker)
    {
        if (decisiveBlocker is not null)
        {
            return TcoPlacementReason.BlockingSiblingNotProfitable;
        }

        TcoPlacementReason reason = inputs.Reasons[ordinal];
        return reason == TcoPlacementReason.Eligible
            && (!inputs.Eligibility[ordinal].OwnershipShapeEligible
                || !inputs.Eligibility[ordinal].ResolvedLayoutEligible)
            ? TcoPlacementReason.NotEligible
            : reason;
    }

    private TcoPlacementReason GetTcoPlacementRestriction(
        TcoContext tco,
        TcoParamStaticFacts facts,
        bool applyReuseRestrictions)
    {
        if (!AllowsAsyncIndependentRcPlacement && !tco.CoroutineLoopFollowsContract)
        {
            return TcoPlacementReason.AsyncBoundary;
        }
        if (_inCoroutineBody && !tco.CoroutineLoopFollowsContract)
        {
            return TcoPlacementReason.CoroutineBoundary;
        }
        if (!AllowsOrdinaryRcPlacement)
        {
            return TcoPlacementReason.DynamicCapabilityBoundary;
        }
        if (!applyReuseRestrictions)
        {
            return TcoPlacementReason.Eligible;
        }
        if (_linearReuseNames.Contains(facts.ParamName))
        {
            return TcoPlacementReason.ReuseAccumulator;
        }
        if (_linearSpecializationAccumulators.Contains(facts.ParamName))
        {
            return TcoPlacementReason.SpecializationReuseAccumulator;
        }
        if (_resetSafeAccumulators.Contains(facts.ParamName))
        {
            return TcoPlacementReason.StableReuseAccumulator;
        }

        return TcoPlacementReason.Eligible;
    }

    private TcoRcEligibility EvaluateTcoRcEligibility(
        TcoContext tco,
        TcoParamStaticFacts facts,
        TypeRef? parameterType,
        bool includeFreshClosures)
    {
        if (parameterType is null or TypeRef.TVar)
        {
            return new TcoRcEligibility(
                OwnershipShapeEligible: false,
                ResolvedLayoutEligible: false,
                TcoRuntimeManagedKind.None,
                TcoRcEligibilityReason.UnresolvedType);
        }
        if (IsGeneralRcGenericVariantLoopParameter(tco, facts, parameterType))
        {
            return new TcoRcEligibility(true, true, TcoRuntimeManagedKind.Ordinary,
                TcoRcEligibilityReason.GenericVariantLoop);
        }

        if (ArenaKeptParameterEligibility(tco, facts, parameterType) is { } arenaKept)
        {
            return arenaKept;
        }

        if (IsRcEligibleScalarTupleOrAdtType(parameterType)
            && !IsGeneralRcSpecializationAccumulator(tco, facts, parameterType)
            && !IsUnplaceableGeneralRcVariantParameter(tco, facts, parameterType))
        {
            return new TcoRcEligibility(
                OwnershipShapeEligible: true,
                ResolvedLayoutEligible: true,
                TcoRuntimeManagedKind.Ordinary,
                TcoRcEligibilityReason.ScalarTupleOrAdtLayout);
        }

        if (parameterType is TypeRef.TList list)
        {
            return EvaluateTcoListRcEligibility(tco, facts, list);
        }

        // The coroutine loop's freshly rebuilt argument positions are placed on the reference-counted
        // heap when the back-edge reset is on; the helper keeps the arena placement when it is off.
        if (EvaluateTcoCoroutineResetPlacement(tco, parameterType) is { } coroutinePlacement)
        {
            return coroutinePlacement;
        }

        if (parameterType is TypeRef.TFun)
        {
            return EvaluateTcoClosureRcEligibility(tco, facts, parameterType, includeFreshClosures);
        }

        return new TcoRcEligibility(
            OwnershipShapeEligible: false,
            ResolvedLayoutEligible: false,
            TcoRuntimeManagedKind.None,
            TcoRcEligibilityReason.UnsupportedLayout);
    }

    // The placement of a coroutine loop's freshly rebuilt argument positions under the contract.
    // With the back-edge reset on (GRC_NO_ASYNCCOROUTINEBACKEDGERESET switches it off), a closure
    // parameter is placed as a counted closure and a named parameter whose constructors hold heap
    // values — a record or variant with a text, list or closure field — as an ordinary counted
    // aggregate: the counted back edge normalizes each successor onto the heap and releases the
    // value the position held. With it off, a closure parameter stays the arena value it was and
    // null lets the rest of the chain decide.
    private TcoRcEligibility? EvaluateTcoCoroutineResetPlacement(TcoContext tco, TypeRef parameterType)
    {
        if (!tco.CoroutineLoopFollowsContract)
        {
            return null;
        }

        if (!RuleSwitches.ASYNCCOROUTINEBACKEDGERESET)
        {
            return parameterType is TypeRef.TFun ? ClosureParameterKeptInArena : null;
        }

        if (parameterType is TypeRef.TFun)
        {
            return new TcoRcEligibility(true, true, TcoRuntimeManagedKind.Closure, TcoRcEligibilityReason.FreshClosureRebuild);
        }

        if (parameterType is TypeRef.TNamedType adtParameter
            && (adtParameter.Symbol.Constructors.Count == 0
                    // An opaque handle parameter (a task) is placed as an ordinary counted aggregate
                    // too: the back edge normalizes the struct behind the handle, which the arena
                    // reset would otherwise reclaim while the position still names it. A resource
                    // handle stays where the chain places it — a scalar word a reset never touches.
                    ? !BuiltinRegistry.IsResourceTypeName(adtParameter.Symbol.Name)
                    : adtParameter.Symbol.Constructors.Any(constructor =>
                        Enumerable.Range(0, constructor.Arity).Any(index =>
                            !CanArenaReset(Prune(InstantiateConstructorParameterType(constructor, index, adtParameter)))))))
        {
            return new TcoRcEligibility(true, true, TcoRuntimeManagedKind.Ordinary, TcoRcEligibilityReason.ScalarTupleOrAdtLayout);
        }

        return null;
    }

    private static TcoRcEligibility ClosureParameterKeptInArena
        => new(false, true, TcoRuntimeManagedKind.Closure, TcoRcEligibilityReason.FreshClosureNotProven);

    private TcoRcEligibility EvaluateTcoClosureRcEligibility(TcoContext tco, TcoParamStaticFacts facts, TypeRef parameterType, bool includeFreshClosures)
    {
        if (includeFreshClosures && !facts.FreshClosureRebuild && IsCountedClosureCallResultPosition(tco, facts.ParameterOrdinal))
        {
            return new TcoRcEligibility(true, true, TcoRuntimeManagedKind.Closure, TcoRcEligibilityReason.CountedClosureCallResult);
        }

        TcoRcEligibilityReason reason = facts.FreshClosureRebuild
            ? includeFreshClosures
                ? TcoRcEligibilityReason.FreshClosureRebuild
                : TcoRcEligibilityReason.LateClosureDeferred
            : TcoRcEligibilityReason.FreshClosureNotProven;
        return new TcoRcEligibility(
            facts.FreshClosureRebuild && includeFreshClosures && !SuccessorClosureStaysInArena(tco, facts.ParameterOrdinal, parameterType) && !CountedClosurePositionDeclined(tco, facts.ParameterOrdinal),
            ResolvedLayoutEligible: true,
            TcoRuntimeManagedKind.Closure,
            reason);
    }

    private TcoRcEligibility EvaluateTcoListRcEligibility(TcoContext tco, TcoParamStaticFacts facts, TypeRef.TList list)
    {
        bool generalAccumulator = IsGeneralRcAccumulatorList(tco, facts, list) || IsWalkedOrRefilledList(tco, facts, list);
        bool layoutEligible = (CanRuntimeManageTcoListElement(list.Element)
                || (IsGeneralRcTcoListElement(list.Element) && facts.AffineConsList && !facts.ConsumedListTail)
                || IsGeneralTupleScrutineeTail(tco, facts, list)
                || generalAccumulator)
            && IsBytesProvenanceEligibleTcoListElement(facts, list.Element);
        bool consumedTail = facts.ConsumedListTail
            && (!CanArenaReset(Prune(list.Element)) || IsTupleScrutineeTailBesideHeapParameter(tco, facts.ParameterOrdinal))
            && !IsBorrowableInspectOnlyList(tco, facts.ParameterOrdinal, list);
        bool freshRebuiltList = facts.FreshRebuiltList || IsHandedOnFreshScalarList(tco, facts, list) || IsHandedOverList(tco, facts, list);
        TcoRcEligibilityReason reason = freshRebuiltList
            ? TcoRcEligibilityReason.FreshListRebuild
            : facts.AffineConsList
                ? TcoRcEligibilityReason.AffineConsList
                : consumedTail
                    ? TcoRcEligibilityReason.ConsumedListTail
                    : layoutEligible
                        ? TcoRcEligibilityReason.MissingListOwnershipShape
                        : TcoRcEligibilityReason.UnsupportedListElementLayout;
        return new TcoRcEligibility(
            freshRebuiltList || facts.AffineConsList || consumedTail || generalAccumulator || IsCoroutineLoopRebuiltList(tco, facts, list),
            layoutEligible,
            TcoRuntimeManagedKind.List,
            reason);
    }

    // A list of the contract's values that the loop rebuilds with a different shape at different
    // self-calls (a call's owned result in one arm, the parameter itself in another) is an
    // accumulator all the same. Its successor is normalized at the back edge like any other list of
    // these values, and only a parameter placed on the reference-counted heap releases its
    // predecessor and lets the iteration release the owned value the successor was built from. The
    // shape analysis must have classified every self-call at this position, so a tail-modulo-cons
    // function is excluded. A list of any other heap element is one when a self-call passes a
    // choice between the parameter and a cons onto it: its cells are built for a successor that is
    // copied at the back edge, and left in the arena it would keep the consed heads past the owners
    // the back edge releases. The facts walk classifies a self-call in the tail of a cons as a back
    // edge too, so a tail-modulo-cons function's choice accumulator (`seen` handed on in one arm and
    // `head :: seen` in the arm that conses onto the result) is one as well
    // (GRC_NO_TMCCHOICEACCUMULATOR turns it off).
    private bool IsGeneralRcAccumulatorList(TcoContext tco, TcoParamStaticFacts facts, TypeRef.TList list)
        => GeneralRcEnabled
            && RuleSwitches.MIXEDLIST
            && !facts.ConsumedListTail
            && !facts.LoopInvariant
            && ((!tco.TmcShapePresent
                    && IsCallResultAccumulatorElement(list.Element)
                    && GetTcoParameterOrdinals(tco.OwnershipFunction, static structural => structural.AccumulatorRebuild)
                        .Contains(facts.ParameterOrdinal))
                || ((!tco.TmcShapePresent || RuleSwitches.TMCCHOICEACCUMULATOR)
                    && IsChoiceAccumulatorElement(list.Element)
                    && GetTcoParameterOrdinals(tco.OwnershipFunction, static structural => structural.ChoiceAccumulatorRebuild)
                        .Contains(facts.ParameterOrdinal)));

    // A list the loop walks by its consumed tail and refills with a call's result (a worklist's
    // front queue refilled from its back queue). Left in the arena, a refill borrows the heads of
    // whatever value the call was given, often a part of an earlier iteration's owned result, and
    // that result could then never be released. Placed on the reference-counted heap, the refill
    // is taken or copied at the back edge and the walk retains the tail it moves on to. Only a list
    // of inline values (a worklist of block indices), whose heads need no protection, or of strings
    // or of lists of strings (a worklist of paths): a head of either matched out of the list is
    // protected wherever it escapes, where a head of any other heap type returned from the loop
    // would be released with the list. A loop that also conses onto its own result
    // (`if c then go(None :: found) else f(found) :: go(found)`) takes the placement when the cells
    // of its result own what they hold, which a head stored in one is then retained for
    // (GRC_NO_TMCREFILLEDLIST).
    private bool IsWalkedOrRefilledList(TcoContext tco, TcoParamStaticFacts facts, TypeRef.TList list)
        => GeneralRcEnabled
            && RuleSwitches.WALKREFILL
            && (!tco.TmcShapePresent || (RuleSwitches.TMCREFILLEDLIST && TmcResultOwnsWhatItHoldsBySelfCall(tco)))
            && !facts.ConsumedListTail
            && !facts.LoopInvariant
            && (IsWalkedOrRefilledPart(Prune(list.Element)) || IsWalkedOrRefilledTupleElement(Prune(list.Element)))
            && !HeadCapturedByClosure(tco, facts.ParameterOrdinal)
            && GetTcoParameterOrdinals(tco.OwnershipFunction, static structural => structural.WalkedOrRefilled)
                .Contains(facts.ParameterOrdinal);

    // A list of scalars the loop hands on at some self-calls and rebuilds fresh at the others (one
    // arm replaces it with a helper's result, another passes it through). Left in the arena, each
    // rebuild that comes back reference-counted, a tail-modulo-cons helper's result, becomes the
    // next iteration's parameter and is never released. Placed on the reference-counted heap it is
    // taken or copied at the back edge and its predecessor released. Only scalar elements: a
    // rebuild of a list whose elements hold heap values shares those values with the handed-on
    // list, and the back edge would release them with the predecessor.
    private bool IsHandedOnFreshScalarList(TcoContext tco, TcoParamStaticFacts facts, TypeRef.TList list)
        => RuleSwitches.HANDEDONFRESHLIST
            && !tco.TmcShapePresent
            && CanArenaReset(Prune(list.Element))
            && GetTcoParameterOrdinals(tco.OwnershipFunction, static structural => structural.FreshOrHandedOnListRebuild)
                .Contains(facts.ParameterOrdinal);

    // A list of general reference-counted values walked by its tail out of a tuple scrutinee built
    // on the reference-counted heap is copied into that tuple, and its tail is retained for the next
    // iteration; the parameter takes the consumed-tail placement so the back edge releases it.
    private bool IsGeneralTupleScrutineeTail(TcoContext tco, TcoParamStaticFacts facts, TypeRef.TList list)
        => RuleSwitches.GENERALTUPLETAIL
            && facts.ConsumedListTail
            && (IsGeneralRcTcoListElement(list.Element) || IsRuntimeCopyAdtElement(list.Element))
            && IsTupleScrutineeTailBesideHeapParameter(tco, facts.ParameterOrdinal);

    private bool IsRuntimeCopyAdtElement(TypeRef element)
        => Prune(element) is TypeRef.TNamedType named && IsRuntimeCopyAdtLayout(named);

    // A list of inline elements walked by its tail stays in the arena while its scrutinee does. A
    // tuple scrutinee that also holds a parameter owning heap parts (`match (pending, state)`) is
    // built on the reference-counted heap: the list is normalized into it and the tail bound out of
    // it is retained for the next iteration, so the list takes the consumed-tail placement, whose
    // back edge releases the list each iteration was given.
    private bool IsTupleScrutineeTailBesideHeapParameter(TcoContext tco, int ordinal)
    {
        if (!RuleSwitches.INLINETUPLETAIL
            || tco.Body is not { } body
            || ordinal >= tco.ParamNames.Count)
        {
            return false;
        }

        foreach (Expr? node in EnumerateFlowNodes(body))
        {
            if (node is null)
            {
                return false;
            }

            if (node is Expr.Match { Value: Expr.TupleLit tuple } match
                && TupleScrutineeTailPosition(match, tuple, tco.ParamNames[ordinal]) is { } position
                && TupleHoldsHeapParameterBeside(tco, tuple, position))
            {
                return true;
            }
        }

        return false;
    }

    // The position at which the tuple holds the parameter and some arm binds that position's cons tail.
    private static int? TupleScrutineeTailPosition(Expr.Match match, Expr.TupleLit tuple, string parameter)
    {
        for (int i = 0; i < tuple.Elements.Count; i++)
        {
            if (tuple.Elements[i] is Expr.Var { Name: var name }
                && string.Equals(name, parameter, StringComparison.Ordinal)
                && match.Cases.Any(matchCase => matchCase.Pattern is Pattern.Tuple parts
                    && parts.Elements.Count == tuple.Elements.Count
                    && TupleScrutineeTailBinder(parts.Elements[i]) is not null))
            {
                return i;
            }
        }

        return null;
    }

    private bool TupleHoldsHeapParameterBeside(TcoContext tco, Expr.TupleLit tuple, int position)
    {
        for (int i = 0; i < tuple.Elements.Count; i++)
        {
            if (i != position
                && tuple.Elements[i] is Expr.Var { Name: var name }
                && tco.ParamNames.IndexOf(name) is var partner and >= 0
                && tco.ParamTypes.TryGetValue(partner, out TypeRef? type)
                && !CanArenaReset(Prune(type)))
            {
                return true;
            }
        }

        return false;
    }

    // A record head matched out of the placed list (a stack of records pushed and popped) takes a
    // reference of its own wherever it escapes, the protective owner of a pattern binding whose root
    // parameter is reference-counted, so a monomorphic record can be walked and refilled the same
    // way. A head a closure captures is excluded for every element kind (HeadCapturedByClosure).
    private bool IsWalkedOrRefilledRecordElement(TypeRef element)
    {
        if (!RuleSwitches.WALKREFILLRECORDS
            || element is not TypeRef.TNamedType record
            || !IsRuntimeRecordAdtLayout(record, new HashSet<TypeSymbol>()))
        {
            return false;
        }

        return true;
    }

    // Any other variant the contract admits and a counted list can hold (`Jobs(List(Str)) | Fn(Int ->
    // Int)`): the loop's result is copied with references of its own when it is one of the
    // contract's, and a head or a part matched out of the list is protected wherever it escapes
    // (GRC_NO_WALKREFILLCONTRACTVARIANTS).
    private bool IsWalkedOrRefilledContractVariantElement(TypeRef element)
        => RuleSwitches.WALKREFILLCONTRACTVARIANTS
            && element is TypeRef.TNamedType named
            && !BuiltinRegistry.IsResourceTypeName(named.Symbol.Name)
            && !IsResourceBearing(named)
            && !ContainsUnresolvedLayoutType(named, [])
            && CanRuntimeManageTcoListElement(named)
            && IsGeneralRcAdmissible(named);

    // A variant whose every constructor field is a string or a scalar (a worklist of tagged
    // paths, `SourceRoot(Str) | SourceEntry(Str)`): its graph ends at strings, and a popped head
    // or a string matched out of it that escapes gets the protective owner a pattern binding of a
    // reference-counted root takes, as for a string or record head (GRC_NO_WALKREFILLSTRINGVARIANTS
    // turns it off).
    private bool IsWalkedOrRefilledStringVariantElement(TypeRef element)
    {
        if (!RuleSwitches.WALKREFILLSTRINGVARIANTS
            || element is not TypeRef.TNamedType named
            || named.Symbol.Constructors.Count == 0
            || BuiltinRegistry.IsResourceTypeName(named.Symbol.Name)
            || IsResourceBearing(named))
        {
            return false;
        }

        bool holdsString = false;
        foreach (ConstructorSymbol constructor in named.Symbol.Constructors)
        {
            for (int index = 0; index < constructor.Arity; index++)
            {
                TypeRef fieldType = Prune(InstantiateConstructorParameterType(constructor, index, named));
                if (fieldType is TypeRef.TStr)
                {
                    holdsString = true;
                }
                else if (!CanArenaReset(fieldType))
                {
                    return false;
                }
            }
        }

        return holdsString;
    }

    // A head matched out of the list that a closure captures: the closure's environment borrows the
    // binding, whose protective owner is released at the end of its arm, so a closure handed on to
    // the next iteration would read a head the back edge freed with its cell. Such a list stays in
    // the arena, where its heads outlive the loop.
    private static bool HeadCapturedByClosure(TcoContext tco, int ordinal)
    {
        if (!RuleSwitches.WALKREFILLCAPTUREDHEAD)
        {
            return false;
        }

        foreach (PatternBindingOwnershipFact binding in tco.PatternBindingOwnershipFacts)
        {
            if (binding.RootParameterOrdinal == ordinal
                && (binding.Uses & (PatternBindingOwnershipUse.CapturedByClosure | PatternBindingOwnershipUse.ConservativeUnknown)) != PatternBindingOwnershipUse.None)
            {
                return true;
            }
        }

        return false;
    }

    private bool IsWalkedOrRefilledElement(TypeRef element)
        => element is TypeRef.TStr
            || (RuleSwitches.WALKREFILLSCALARS && CanArenaReset(element))
            || (RuleSwitches.WALKREFILLPATHS
                && element is TypeRef.TList inner
                && Prune(inner.Element) is TypeRef.TStr)
            || (RuleSwitches.WALKREFILLSCALARLISTS
                && element is TypeRef.TList scalars
                && CanArenaReset(Prune(scalars.Element)));

    // An accumulator one self-call replaces with a call's result: a list of the contract's values,
    // or of any other heap element whose graph is bounded (no list). Left in the arena, the call's
    // result is built over values the iteration owns (an earlier helper's result), which then have
    // no owner left to release them. A list inside an element may be handed on to an arena sibling
    // parameter, which would keep it past the predecessor the back edge releases.
    private bool IsCallResultAccumulatorElement(TypeRef element)
        => IsGeneralRcValueType(element)
            || (RuleSwitches.HEAPACCUMULATOR
                && !CanArenaReset(Prune(element))
                && CanRuntimeManageTcoListElement(element)
                && (HasBoundedCopy(element, []) || UnboundedAccumulatorEnabled));

    private static bool UnboundedAccumulatorEnabled =>
        RuleSwitches.UNBOUNDEDACCUMULATOR;

    private bool IsChoiceAccumulatorElement(TypeRef element)
        => RuleSwitches.BRANCHACCUMULATOR
            && (IsGeneralRcValueType(element)
                || (!CanArenaReset(Prune(element)) && CanRuntimeManageTcoListElement(element)));

    // Under the general contract the cells of a list holding Bytes are reference-counted whatever its
    // placement (a view is materialized or stays uncounted inside the cell), so a list kept in the
    // arena because one of its heads has no proven provenance would hold counted cells that nothing
    // releases: the loop's exit retains its result and leaves the parameter's list to the arena.
    private bool IsBytesProvenanceEligibleTcoListElement(
        TcoParamStaticFacts facts,
        TypeRef elementType)
    {
        return (GeneralRcEnabled && RuleSwitches.UNGATEDBYTESLIST)
            || !ContainsBytesLayout(elementType, new HashSet<TypeSymbol>())
            || facts.BytesProvenanceSafeListRebuild;
    }

    private int? FindBlockingSiblingForCandidate(
        TcoContext tco,
        TypeRef?[] parameterTypes,
        bool[] requestedRuntime,
        int candidateOrdinal)
    {
        // Under the general contract reference-counted cells reach a list accumulator whatever its
        // placement: one kept in the arena for a sibling's sake holds them without releasing them, so
        // profitability no longer demotes a list, nor a value of the contract's own types threaded
        // through the loop (a state each iteration rebuilds): kept in the arena, its owned
        // successors are never released. A sibling that could hold the candidate itself (or a part
        // of it) still blocks: it would keep that part without a reference of its own.
        TypeRef? unblockedAccumulator = GeneralRcEnabled
            && candidateOrdinal < parameterTypes.Length
            && candidateOrdinal < tco.ParamSlots.Count
            && !tco.ParamFacts[tco.ParamSlots[candidateOrdinal]].ConsumedListTail
            && parameterTypes[candidateOrdinal] is { } candidateType
            && (Prune(candidateType) is TypeRef.TList { Element: var element } && IsUnblockedListAccumulatorElement(element)
                || (tco.SelfCallParameterFlow is not null && IsGeneralRcValueType(Prune(candidateType)))
                || (tco.SelfCallParameterFlow is not null && ScalarFieldAccumulatorUnblockEnabled && IsScalarFieldVariant(Prune(candidateType)))
                || (IsCountedStringPositionType(Prune(candidateType)) && SelfCallPassesCallResultAt(tco, parameterTypes, requestedRuntime, candidateOrdinal)))
                ? Prune(candidateType)
                : null;
        Dictionary<int, HashSet<int>>? variantFlow = unblockedAccumulator is null
            ? CopiedVariantAccumulatorFlow(tco, parameterTypes, candidateOrdinal)
            : null;

        int count = Math.Min(parameterTypes.Length, tco.ParamSlots.Count);
        for (int ordinal = 0; ordinal < count; ordinal++)
        {
            if (ordinal != candidateOrdinal
                && IsPermanentlyBlockingTcoParam(
                    tco,
                    parameterTypes,
                    requestedRuntime,
                    ordinal)
                && (variantFlow is not null
                    ? variantFlow.TryGetValue(ordinal, out HashSet<int>? sources) && sources.Contains(candidateOrdinal)
                    : unblockedAccumulator is null
                        || SiblingMayReceiveAccumulator(tco, parameterTypes[ordinal]!, ordinal, candidateOrdinal, unblockedAccumulator)))
            {
                return ordinal;
            }
        }

        return null;
    }

    // A variant with a fixed copy-out threaded through the loop (an optional setup a loop computes
    // once and hands on) is built on the reference-counted heap by its producers: kept in the arena
    // for a sibling's sake, the arena cell a successor builds retains the counted parts it holds and
    // nothing releases them. With the body's parameter flow followed, only a sibling the flow says
    // may receive the value or a part of it still blocks it; the flow of a variant with such a
    // sibling is not returned.
    private Dictionary<int, HashSet<int>>? CopiedVariantAccumulatorFlow(
        TcoContext tco,
        TypeRef?[] parameterTypes,
        int candidateOrdinal)
        => GeneralRcEnabled
            && RuleSwitches.COPIEDVARIANTACCUMULATOR
            && candidateOrdinal < parameterTypes.Length
            && candidateOrdinal < tco.ParamSlots.Count
            && parameterTypes[candidateOrdinal] is { } candidateType
            && Prune(candidateType) is TypeRef.TNamedType
            && tco.SelfCallParameterFlow is { } flow
                ? flow
                : null;

    // A value whose fields are all scalars (a record of flags folded over a program) owns no heap
    // part, and its producers hand it back on the reference-counted heap: kept in the arena for a
    // sibling's sake, each iteration's value was never released. Only a sibling that may receive the
    // value itself still blocks it.
    private static bool ScalarFieldAccumulatorUnblockEnabled =>
        RuleSwitches.SCALARFIELDACCUMULATOR;

    // A string parameter some self-call hands a call's result: under the general contract that
    // result is an owned string on the reference-counted heap, and a slot kept in the arena for a
    // sibling's sake overwrites it at the next back edge without releasing it. Mutual recursion
    // merged into one dispatch loop is the common shape: the member with fewer parameters fills the
    // slot with its padding value. A string some self-call hands on to another parameter position
    // is counted only together with that position: a sibling kept in the arena would hold it
    // without a reference of its own once the back edge releases the predecessor. So the decision
    // is made for every string position at once (CountedStringPositions), never one by one.
    private bool SelfCallPassesCallResultAt(TcoContext tco, TypeRef?[] parameterTypes, bool[] requestedRuntime, int ordinal)
    {
        if (!RuleSwitches.STRCALLRESULTACCUMULATOR
            || tco.SelfCallParameterFlow is not { } flow
            || tco.Body is not { } body)
        {
            return false;
        }

        if (!StringFlowSetEnabled)
        {
            return !flow.Any(entry => entry.Key != ordinal && entry.Value.Contains(ordinal))
                && SelfCallPassesForeignCallResult(tco, body, ordinal)
                && !LambdaMayCaptureParameter(tco, body, ordinal);
        }

        return CountedStringPositions(tco, parameterTypes, requestedRuntime, flow, body).Contains(ordinal);
    }

    private static bool StringFlowSetEnabled =>
        RuleSwitches.STRFLOWSET;

    // The string positions counted together: the greatest set of positions each asking for runtime
    // placement, captured by no lambda, received by no sibling that blocks it, and every position
    // receiving one of them a member too; of it, the groups linked by the flow that some self-call
    // hands a call's result. A member's own decision reads the same set, so a receiving sibling
    // is never left in the arena beside a counted string it holds.
    private HashSet<int> CountedStringPositions(
        TcoContext tco,
        TypeRef?[] parameterTypes,
        bool[] requestedRuntime,
        Dictionary<int, HashSet<int>> flow,
        Expr body)
    {
        int count = Math.Min(Math.Min(parameterTypes.Length, tco.ParamSlots.Count), requestedRuntime.Length);
        HashSet<int> members = [];
        for (int ordinal = 0; ordinal < count; ordinal++)
        {
            if (parameterTypes[ordinal] is { } type
                && IsCountedStringPositionType(Prune(type))
                && requestedRuntime[ordinal]
                && !LambdaMayCaptureParameter(tco, body, ordinal)
                && !HasStringBlockingSibling(tco, parameterTypes, requestedRuntime, ordinal, Prune(type), count))
            {
                members.Add(ordinal);
            }
        }

        bool removed = true;
        while (removed)
        {
            removed = members.RemoveWhere(member => flow.Any(entry =>
                entry.Key != member && entry.Value.Contains(member) && !members.Contains(entry.Key))) > 0;
        }

        HashSet<int> counted = [];
        foreach (int member in members)
        {
            if (counted.Contains(member))
            {
                continue;
            }

            HashSet<int> group = FlowLinkedGroup(flow, members, member);
            if (group.Any(position => SelfCallPassesForeignCallResult(tco, body, position)))
            {
                counted.UnionWith(group);
            }
        }

        return counted;
    }

    // Bytes are one counted cell without parts, as a string is: `gwalk(rest)(f(1))` over a list of
    // functions left in the arena overwrote the bytes `f` answered at each back edge.
    private static bool IsCountedStringPositionType(TypeRef type)
        => type is TypeRef.TStr
            || (type is TypeRef.TBytes
                && RuleSwitches.BYTESCALLRESULTACCUMULATOR);

    private bool HasStringBlockingSibling(TcoContext tco, TypeRef?[] parameterTypes, bool[] requestedRuntime, int ordinal, TypeRef stringType, int count)
    {
        for (int sibling = 0; sibling < count; sibling++)
        {
            if (sibling != ordinal
                && IsPermanentlyBlockingTcoParam(tco, parameterTypes, requestedRuntime, sibling)
                && SiblingMayReceiveAccumulator(tco, parameterTypes[sibling]!, sibling, ordinal, stringType))
            {
                return true;
            }
        }

        return false;
    }

    // The members reachable from one along the flow in either direction.
    private static HashSet<int> FlowLinkedGroup(Dictionary<int, HashSet<int>> flow, HashSet<int> members, int start)
    {
        HashSet<int> group = [start];
        Stack<int> pending = new([start]);
        while (pending.Count > 0)
        {
            int current = pending.Pop();
            foreach (int other in members)
            {
                bool linked = (flow.TryGetValue(other, out HashSet<int>? intoOther) && intoOther.Contains(current))
                    || (flow.TryGetValue(current, out HashSet<int>? intoCurrent) && intoCurrent.Contains(other));
                if (linked && group.Add(other))
                {
                    pending.Push(other);
                }
            }
        }

        return group;
    }

    private static bool SelfCallPassesForeignCallResult(TcoContext tco, Expr body, int ordinal)
    {
        foreach (Expr? node in EnumerateFlowNodes(body))
        {
            if (node is not null
                && TryUnwindSelfCall(node, tco.SelfName, tco.ParamNames.Count, out List<Expr> arguments)
                && ordinal < arguments.Count
                && IsForeignCallResult(arguments[ordinal], tco.SelfName))
            {
                return true;
            }
        }

        return false;
    }

    // A closure the body builds over the parameter (or a name bound from it) is kept in the arena
    // and holds the string without a reference of its own, so the loop's exit may not release it;
    // such a parameter keeps its arena placement. A closure over the parameter itself, or over a
    // name bound to it alone, stores an arena copy of the counted string
    // (ArenaClosureLoopParameterCopyType); one over any other name bound from it still holds that
    // name's string uncopied.
    private static bool LambdaMayCaptureParameter(TcoContext tco, Expr body, int ordinal)
    {
        if (ordinal >= tco.ParamNames.Count)
        {
            return true;
        }

        HashSet<string> names = CollectDerivedNames(body, [tco.ParamNames[ordinal]], tco.ParamNames, tco.FlowPolicy);
        if (ArenaClosureLoopParameterCopyEnabled)
        {
            names.Remove(tco.ParamNames[ordinal]);
            names.ExceptWith(LoopParameterAliasNames(body, tco.ParamNames[ordinal]));
        }

        foreach (Expr? node in EnumerateFlowNodes(body))
        {
            if (node is not Expr.Lambda lambda)
            {
                continue;
            }

            foreach (Expr? inner in EnumerateFlowNodes(lambda.Body))
            {
                if (inner is null || (inner is Expr.Var { Name: var name } && names.Contains(name)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsForeignCallResult(Expr argument, string selfName)
    {
        Expr root = argument;
        while (root is Expr.Call call)
        {
            root = call.Func;
        }

        return argument is Expr.Call
            && !(root is Expr.Var { Name: var name } && string.Equals(name, selfName, StringComparison.Ordinal));
    }

    // A list accumulator a sibling blocks only when it may receive part of it. One of strings, or of
    // any element that owns heap parts, has its cells built on the reference-counted heap whatever its
    // placement. One of inline elements kept in the arena has the type of a list field of the contract
    // values the iteration owns, so the back edge could release none of them.
    private bool IsUnblockedListAccumulatorElement(TypeRef element)
        => Prune(element) is TypeRef.TStr
            || (RuleSwitches.HEAPLISTUNBLOCK && !CanArenaReset(Prune(element)))
            || (RuleSwitches.INLINELISTUNBLOCK && CanArenaReset(Prune(element)));

    // Whether a self-call may pass the accumulator, or a part of it, in the sibling's position: from
    // the body's parameter flow when it was followed, from the sibling's type otherwise.
    private bool SiblingMayReceiveAccumulator(
        TcoContext tco,
        TypeRef siblingType,
        int siblingOrdinal,
        int accumulatorOrdinal,
        TypeRef accumulatorType)
        => (TypeMayContainArgumentType(siblingType, accumulatorType, new HashSet<string>(StringComparer.Ordinal), instantiated: false)
                || SiblingMayReceiveAccumulatorPart(siblingType, accumulatorType))
            && (AccumulatorFlowFor(tco, accumulatorType) is not { } flow
                || (flow.TryGetValue(siblingOrdinal, out HashSet<int>? sources) && sources.Contains(accumulatorOrdinal)));

    // A sibling whose value may be a part of the accumulator (a list one of its elements holds,
    // matched out of it and handed on) receives that part without a reference of its own when it
    // is kept in the arena, and the back edge releases the accumulator it came from.
    private bool SiblingMayReceiveAccumulatorPart(TypeRef siblingType, TypeRef accumulatorType)
        => RuleSwitches.ACCUMULATORPARTSIBLING
            && !CanArenaReset(Prune(siblingType))
            && Prune(accumulatorType) is TypeRef.TList { Element: var element }
            && TypeMayContainArgumentType(element, siblingType, new HashSet<string>(StringComparer.Ordinal), instantiated: false);

    // A list of strings reaches a sibling only through its spine: a string head matched out of it
    // is retained wherever it is kept, so the sibling holding one keeps a reference of its own. A
    // list of inline values does too: a head matched out of it is a copy.
    private Dictionary<int, HashSet<int>>? AccumulatorFlowFor(TcoContext tco, TypeRef accumulatorType)
        => RuleSwitches.SPINEFLOW
            && accumulatorType is TypeRef.TList { Element: var element }
            && (Prune(element) is TypeRef.TStr
                || (RuleSwitches.INLINESPINEFLOW && CanArenaReset(Prune(element))))
            && tco.SelfCallSpineFlow is { } spine
                ? spine
                : tco.SelfCallParameterFlow;

    private bool IsPermanentlyBlockingTcoParam(
        TcoContext tco,
        TypeRef?[] parameterTypes,
        bool[] requestedRuntime,
        int ordinal)
    {
        if (ordinal >= tco.ParamSlots.Count
            || parameterTypes[ordinal] is not { } candidate)
        {
            return false;
        }

        int slot = tco.ParamSlots[ordinal];
        TcoParamStaticFacts facts = tco.ParamFacts[slot];
        TypeRef type = Prune(candidate);
        return facts.HasVisibleBinding
            && !IsUnreadAsyncLoopParameter(tco, slot)
            && type is not TypeRef.TFun
            && !CanArenaReset(type)
            && !IsResourceHandleType(type)
            && !facts.LoopInvariant
            && !(type is TypeRef.TList list
                && facts.ConsumedListTail
                && (CanArenaReset(Prune(list.Element))
                    || IsBorrowableInspectOnlyList(tco, ordinal, list)))
            && !requestedRuntime[ordinal];
    }

    private static TcoPlacementTransitionKind GetTcoPlacementTransition(
        TcoParamPlacementState placement,
        bool wasRuntime,
        bool isRuntime,
        TcoPlacementReason reason)
    {
        if (placement.Current is null)
        {
            return TcoPlacementTransitionKind.Initial;
        }
        if (!wasRuntime && isRuntime)
        {
            return placement.History.Any(decision =>
                decision.Representation == TcoPlacementRepresentation.RuntimeRc)
                ? TcoPlacementTransitionKind.RePromotedAfterResolution
                : TcoPlacementTransitionKind.PromotedAfterResolution;
        }
        if (wasRuntime && !isRuntime
            && reason == TcoPlacementReason.BlockingSiblingNotProfitable)
        {
            return TcoPlacementTransitionKind.DemotedByFrameProfitability;
        }

        return TcoPlacementTransitionKind.Retained;
    }
}
