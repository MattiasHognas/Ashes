using System.Diagnostics;
using Ashes.Frontend;

namespace Ashes.Semantics;

internal enum TcoPlacementResolutionPoint
{
    ProvisionalLoopEntry,
    ResolvedBackEdge,
    PostBodyRefresh,
}

internal enum TcoPlacementRepresentation
{
    Arena,
    RuntimeRc,
}

internal enum TcoRuntimeManagedKind
{
    None,
    Ordinary,
    List,
    Closure,
}

internal enum TcoRcEligibilityReason
{
    UnresolvedType,
    ScalarTupleOrAdtLayout,
    GenericVariantLoop,
    FreshListRebuild,
    AffineConsList,
    ConsumedListTail,
    FreshClosureRebuild,
    LateClosureDeferred,
    UnsupportedListElementLayout,
    MissingListOwnershipShape,
    FreshClosureNotProven,
    UnsupportedLayout,
    ClosureRecordString,
    ArenaAggregateList,
    NonRegularAggregate,
    CountedClosureCallResult,
}

internal enum TcoPlacementReason
{
    Eligible,
    ShadowedBinding,
    AsyncBoundary,
    CoroutineBoundary,
    DynamicCapabilityBoundary,
    ReuseAccumulator,
    SpecializationReuseAccumulator,
    StableReuseAccumulator,
    BlockingSiblingNotProfitable,
    EarlierPlacementRetained,
    NotEligible,
}

internal enum TcoPlacementTransitionKind
{
    Initial,
    PromotedAfterResolution,
    RePromotedAfterResolution,
    DemotedByFrameProfitability,
    Retained,
}

internal sealed record TcoRcEligibility(
    bool OwnershipShapeEligible,
    bool ResolvedLayoutEligible,
    TcoRuntimeManagedKind RuntimeKind,
    TcoRcEligibilityReason Reason);

/// <summary>
/// Immutable snapshot of a TCO placement decision. Parameter names are diagnostic metadata;
/// ordinal and local slot carry binding identity.
/// </summary>
internal sealed record TcoParamPlacementDecision(
    int ParameterOrdinal,
    string ParameterName,
    int Slot,
    TcoPlacementResolutionPoint ResolutionPoint,
    TcoPlacementRepresentation Representation,
    TcoPlacementReason Reason,
    TcoRcEligibility Eligibility,
    string? ResolvedType,
    bool DynamicBoundaryRestricted,
    TcoPromotionVerdict? Profitability,
    int? BlockingSiblingOrdinal,
    TcoPlacementTransitionKind Transition,
    TcoPlacementResolutionPoint? FirstPromotedAt);

public sealed partial class Lowering
{
    private sealed class DiagnosticContextScope(List<string> diagnosticContext) : IDisposable
    {
        public void Dispose()
        {
            diagnosticContext.RemoveAt(diagnosticContext.Count - 1);
        }
    }

    private sealed class DiagnosticSpanScope(Stack<TextSpan> diagnosticSpans) : IDisposable
    {
        public void Dispose()
        {
            diagnosticSpans.Pop();
        }
    }

    private sealed class UnificationDiagnosticSuppressionScope(Lowering lowering) : IDisposable
    {
        public void Dispose()
        {
            lowering._suppressedUnificationDiagnostics--;
        }
    }

    private sealed class DiagnosticCodeScope(Stack<string> diagnosticCodes) : IDisposable
    {
        public void Dispose()
        {
            diagnosticCodes.Pop();
        }
    }

    // One TCO loop parameter's immutable binding identity and ownership/usage-shape facts.
    // Representation is evaluated separately as types resolve.
    private sealed class TcoParamStaticFacts
    {
        public required int ParameterOrdinal { get; init; }
        public required string ParamName { get; init; }
        public required int Slot { get; init; }
        // A later same-named parameter in the curried chain shadows this binding completely. Its
        // positional facts remain available for diagnostics, but runtime placement must not touch
        // the synthetic slot retained for back-edge arity.
        public required bool HasVisibleBinding { get; init; }

        // Param passed as its own unchanged Var at EVERY tail self-call — loop-invariant, so it
        // never holds a value allocated inside the loop and always points below the arena watermark.
        // A plain per-iteration reset therefore leaves it valid, even when it is a heap type (e.g. a
        // Bytes threaded unchanged through a fold).
        public bool LoopInvariant { get; init; }

        // Param whose argument is an arena-self-contained whole-list rebuild at every tail
        // self-call. This is not reference freshness: a helper result may retain an input tail but
        // still be independent of the helper's callee arena. Such parameters may use whole-spine
        // runtime-RC normalization; cons-growing/shared-spine params must use the separate
        // ownership-transfer path instead.
        public bool FreshRebuiltList { get; init; }
        public bool AffineConsList { get; init; }
        public bool ConsumedListTail { get; init; }

        // True when ConsumedListTail also holds AND the recursive body only INSPECTS the param: every
        // head and tail bound from it is used solely as a match scrutinee (heads destructured into
        // inline-copy scalar fields) or re-passed in the same tail position of the self-call, never
        // returned, stored into a constructed value, or handed to another function in an owning
        // position. Such a list can be BORROWED from the caller's graph — no per-entry RC
        // normalization/dup/drop — because nothing derived from it escapes the traversal (the
        // pointer-bearing analogue of the inline-element borrowed cursor). Gated additionally on an
        // all-inline-copy-field record element type at the runtime-managed decision site.
        public bool BorrowInspectOnly { get; init; }
        // Every exact self-call edge directly constructs a closure (or selects between direct
        // constructions). Resolved TFun layout and per-edge capture safety remain separate gates.
        public bool FreshClosureRebuild { get; init; }
        public bool BytesProvenanceSafeListRebuild { get; init; }

        // Canonical ownership summary proves the param affine across the loop. Resolved string
        // lowering combines this with the loop watermark to license ConcatStrTip reservation growth.
        public bool AffineSelfAppendOnly { get; init; }

    }

    // Mutable orchestration state is deliberately separate from the immutable facts. Current and
    // historical decisions are immutable values; RuntimeManagedType is the accepted codegen type.
    private sealed class TcoParamPlacementState
    {
        public TcoParamPlacementDecision? Current { get; set; }
        public TypeRef? RuntimeManagedType { get; set; }
        public bool EverRuntimeManagedList { get; set; }
        public bool EverRuntimeManagedClosure { get; set; }
        public List<TcoParamPlacementDecision> History { get; } = [];
    }

    /// <summary>
    /// Suppresses tail position while an ordinary call's root and arguments are lowered. Returning
    /// early still restores the enclosing TCO state through <see cref="Dispose"/>.
    /// </summary>
    private readonly struct TcoTailPositionScope : IDisposable
    {
        private readonly TcoContext? _context;
        private readonly bool _savedTailPosition;

        public TcoTailPositionScope(TcoContext? context)
        {
            _context = context;
            _savedTailPosition = context?.InTailPosition ?? false;
            if (context is not null)
            {
                context.InTailPosition = false;
            }
        }

        public void Restore()
        {
            if (_context is not null)
            {
                _context.InTailPosition = _savedTailPosition;
            }
        }

        public void Dispose() => Restore();
    }

    // TCO (tail call optimization) state
    private sealed class TcoContext
    {
        public string SelfName { get; init; }
        public string SelfLabel { get; set; } = "";
        public int? SelfSlot { get; set; }
        public FuncKey? OwnershipFunction { get; init; }
        public string BodyLabel { get; set; } = "";

        // The loop, and the lambda depth, the recursive function was bound in.
        public TcoContext? EnclosingLoop { get; set; }
        public int EnclosingDepth { get; set; } = -1;
        public int ParamCount { get; init; }
        public List<string> ParamNames { get; init; }
        public Dictionary<int, string> ParamLabels { get; } = [];
        public Dictionary<int, TypeRef> ParamTypes { get; } = [];
        public Dictionary<int, SourceLocation?> ParamLocations { get; } = [];
        public List<int> ParamSlots { get; init; } = [];

        // The labels marking each `Ashes.IO.exit` in the loop body, where the parameters the loop owns
        // are released once their representation is settled at the function's end.
        public List<string> ProcessExitLabels { get; } = [];

        // Immutable ownership facts and mutable placement orchestration use the same positional slot
        // identity but are separate authorities.
        public Dictionary<int, TcoParamStaticFacts> ParamFacts { get; } = [];

        // For each parameter ordinal, the parameters a self-call may pass there whole or in part;
        // null when the body's flow was not followed.
        public Dictionary<int, HashSet<int>>? SelfCallParameterFlow { get; set; }

        // The same flow followed through a list's spine alone: a head a cons pattern binds out of a
        // parameter is not one of its parts here, only the tails and the whole values.
        public Dictionary<int, HashSet<int>>? SelfCallSpineFlow { get; set; }

        // The loop's body, the innermost lambda body of the recursive binding, read by the
        // back-edge rules that follow the names a self call passes.
        public Expr? Body { get; set; }

        // The call policy the flow was computed under, for the rules that follow names later.
        public FlowCallPolicy FlowPolicy { get; set; } = FlowCallPolicy.All;
        public Dictionary<int, TcoParamPlacementState> ParamPlacements { get; } = [];

        // Preserves the exact legacy enumeration order of the two now-collapsed per-slot membership
        // sets this replaces (the old RuntimeManagedParamSlots/RuntimeManagedClosureParamSlots
        // HashSet<int> fields), because a handful of codegen passes iterate "every currently
        // runtime-managed parameter" and allocate a fresh local slot or emit an instruction per one
        // visited — changing that order would not change program behavior, but could change the exact
        // sequence of locals/instructions the backend emits. Kept as private, order-preserving backing
        // state rather than folded into ParamFacts' own (fixed, ParamSlots-order) iteration order.
        private readonly HashSet<int> _runtimeManagedOrder = [];
        private readonly HashSet<int> _runtimeManagedClosureOrder = [];

        public IEnumerable<int> RuntimeManagedSlotsInOrder => _runtimeManagedOrder;
        public IEnumerable<int> RuntimeManagedClosureSlotsInOrder => _runtimeManagedClosureOrder;
        public int RuntimeManagedSlotCount => _runtimeManagedOrder.Count;

        public bool IsRuntimeManagedSlot(int slot) =>
            ParamPlacements.TryGetValue(slot, out TcoParamPlacementState? placement)
                && placement.Current?.Representation == TcoPlacementRepresentation.RuntimeRc;

        public bool IsRuntimeManagedListSlot(int slot) =>
            ParamPlacements.TryGetValue(slot, out TcoParamPlacementState? placement)
                && placement.EverRuntimeManagedList;

        public bool IsRuntimeManagedClosureSlot(int slot) =>
            ParamPlacements.TryGetValue(slot, out TcoParamPlacementState? placement)
                && placement.EverRuntimeManagedClosure;

        // Every pattern binding the loop body extracts from a parameter, with the ownership its
        // uses add up to; recorded before the body is lowered, so a syntactic walk over the body
        // can ask about a binder by name.
        public IEnumerable<PatternBindingOwnershipFact> PatternBindingOwnershipFacts =>
            _patternBindingOwnershipByBinder.Values;

        public TypeRef GetRuntimeManagedType(int slot) =>
            ParamPlacements.TryGetValue(slot, out TcoParamPlacementState? placement)
                && placement.RuntimeManagedType is { } type
                ? type
                : throw new InvalidOperationException($"TCO slot {slot} has no accepted runtime-managed type.");

        // Applies one explicit placement decision while preserving the old order-sensitive,
        // monotone List/Closure-kind behavior.
        public void ApplyPlacementDecision(int slot, TcoParamPlacementDecision decision, TypeRef? acceptedType)
        {
            if (!ParamPlacements.TryGetValue(slot, out TcoParamPlacementState? placement))
            {
                return;
            }

            bool wasRuntimeManaged =
                placement.Current?.Representation == TcoPlacementRepresentation.RuntimeRc;
            bool isRuntimeManaged =
                decision.Representation == TcoPlacementRepresentation.RuntimeRc;
            if (!wasRuntimeManaged && isRuntimeManaged)
            {
                _runtimeManagedOrder.Add(slot);
            }
            else if (wasRuntimeManaged && !isRuntimeManaged)
            {
                _runtimeManagedOrder.Remove(slot);
                _runtimeManagedClosureOrder.Remove(slot);
            }

            if (isRuntimeManaged && acceptedType is { } type)
            {
                placement.RuntimeManagedType = type;
                if (type is TypeRef.TList)
                {
                    placement.EverRuntimeManagedList = true;
                }
                else if (type is TypeRef.TFun)
                {
                    if (!placement.EverRuntimeManagedClosure)
                    {
                        _runtimeManagedClosureOrder.Add(slot);
                    }

                    placement.EverRuntimeManagedClosure = true;
                }
            }
            else if (!isRuntimeManaged)
            {
                placement.RuntimeManagedType = null;
                placement.EverRuntimeManagedList = false;
                placement.EverRuntimeManagedClosure = false;
            }

            placement.Current = decision;
            placement.History.Add(decision);
        }

        public Dictionary<int, int> RuntimeManagedParamActiveSlots { get; } = [];
        public Dictionary<int, int> RuntimeManagedClosureActiveSlots { get; } = [];

        // Positions rebuilt as a closure literal that captures a fresh-closure parameter.
        public IReadOnlySet<int> ChainedFreshClosureOrdinals { get; init; } = new HashSet<int>();
        // Closure placement may become concrete only after the loop body has been lowered. Those
        // active locals are allocated during the post-body refresh and initialized retroactively at
        // the same one-time entry insertion point as the other TCO ownership setup.
        public HashSet<int> RuntimeManagedClosureSlotsNeedingEntryInitialization { get; } = [];

        // Synthetic slots of parameters no expression in the body reads: nothing captured them, so
        // they hold no argument at entry, only the successors the back edge stores.
        public HashSet<int> UnreadParamSlots { get; } = [];

        public bool TryGetRuntimeManagedActiveSlot(int slot, out int activeSlot)
        {
            activeSlot = -1;
            if (!IsRuntimeManagedSlot(slot))
            {
                return false;
            }

            return IsRuntimeManagedClosureSlot(slot)
                ? RuntimeManagedClosureActiveSlots.TryGetValue(slot, out activeSlot)
                : RuntimeManagedParamActiveSlots.TryGetValue(slot, out activeSlot);
        }

        public bool InTailPosition { get; set; }

        // Tail-modulo-constructor state. TmcShapePresent is the syntactic verdict from
        // HasTmcConsSelfCalls, known before the body is lowered so the loop entry can reserve the two
        // slots; TmcActivated records that a cons actually took the transformed path, which is what
        // makes the function's return close the spine. DestSlot holds the cell whose tail field is
        // still nil and must receive the next cell (0 before the first one); ResultSlot holds the first
        // cell, which becomes the function's result.
        public bool TmcShapePresent { get; set; }
        public bool TmcActivated { get; set; }

        // The local holding the loop's table of counted copies of arena cells, once a copy asked for
        // one, and the ordinals of the parameters those copies read their cells from
        // (Lowering.SharedNormalizer.cs).
        public int SharedNormalizerSlot { get; set; } = -1;
        public HashSet<int> SharedNormalizerRoots { get; } = [];
        public (int ClosedResult, int Base)? TmcExitTransfer { get; set; }
        public int TmcDestSlot { get; set; } = -1;
        public int TmcResultSlot { get; set; } = -1;

        // The innermost loop lambda's result type. The untransformed cons lowers its tail expression
        // under an expected list type, which is what unifies the recursive call's result with the cons
        // it feeds; a transformed cons never lowers that expression, so it restores the same fact
        // directly against this type instead. Dropping it leaves a recursive producer's result under-
        // constrained, which changes how the enclosing function generalizes and can leave a caller
        // unable to discharge a trait constraint that used to resolve.
        public TypeRef? ResultType { get; set; }

        // The type of the last full self call lowered in the body, which is the function's result type.
        public TypeRef? SelfCallResultType { get; set; }

        // Pre-slot facts stashed at construction time (before ParamSlots is known) and consumed once
        // by BuildParamStaticFacts below. Loop invariance, whole-list rebuild, direct closure rebuild,
        // growing-cons, and consumed-tail shape are ordinal-keyed because they come from the
        // binding-identity-aware ownership summary. No other consumer reads these transport fields.
        private readonly IReadOnlySet<int> _loopInvariantParamOrdinals;
        private readonly IReadOnlySet<int> _freshRebuiltListParamOrdinals;
        private readonly IReadOnlySet<int> _freshClosureRebuildParamOrdinals;
        private readonly IReadOnlySet<int> _bytesProvenanceSafeListRebuildParamOrdinals;
        private readonly IReadOnlySet<int> _affineConsListParamOrdinals;
        private readonly IReadOnlySet<int> _consumedListTailParamOrdinals;
        private readonly IReadOnlySet<int> _borrowInspectOnlyParamOrdinals;
        private readonly IReadOnlySet<int> _affineSelfAppendOnlyParamOrdinals;

        // Reservation locals are allocated deterministically in parameter order after static facts
        // have been joined to their distinct slots.
        public IEnumerable<int> AffineSelfAppendParamSlots => ParamSlots.Where(
            slot => ParamFacts.GetValueOrDefault(slot)?.AffineSelfAppendOnly == true);

        public bool IsVisibleParameterOrdinal(int ordinal)
        {
            if (ordinal < 0 || ordinal >= ParamNames.Count)
            {
                return false;
            }

            string name = ParamNames[ordinal];
            for (int later = ordinal + 1; later < ParamNames.Count; later++)
            {
                if (string.Equals(ParamNames[later], name, System.StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        private readonly IReadOnlyDictionary<Pattern, PatternBindingOwnershipFact>
            _patternBindingOwnershipByBinder;
        private readonly Dictionary<int, PatternBindingOwnershipFact> _patternBindingOwnershipBySlot = [];
        private readonly Dictionary<Pattern, int> _patternBindingSlots = new(
            ReferenceEqualityComparer.Instance);

        private static readonly IReadOnlyList<PatternBindingOwnershipFact> EmptyPatternBindingOwnership = [];
        private static readonly IReadOnlySet<int> EmptyParameterOrdinals = new HashSet<int>();

        public void RegisterPatternBindingSlot(Pattern binder, int slot)
        {
            if (_patternBindingOwnershipByBinder.TryGetValue(
                binder,
                out PatternBindingOwnershipFact? ownership))
            {
                _patternBindingOwnershipBySlot[slot] = ownership;
                _patternBindingSlots[binder] = slot;
            }
        }

        public bool TryGetPatternBinding(
            Pattern binder,
            out int slot,
            out PatternBindingOwnershipFact? ownership)
        {
            if (_patternBindingSlots.TryGetValue(binder, out slot)
                && _patternBindingOwnershipByBinder.TryGetValue(binder, out ownership))
            {
                return true;
            }

            slot = -1;
            ownership = null;
            return false;
        }

        public bool TryGetPatternBindingOwnership(
            int slot,
            out PatternBindingOwnershipFact? ownership)
        {
            return _patternBindingOwnershipBySlot.TryGetValue(slot, out ownership);
        }

        // Used by the two call sites that build a TcoContext without first running the Collect*
        // family over a real recursive body — a synthesized mutual-recursion dispatch lambda (whose
        // own body gets scanned once IT is lowered through the ordinary path, same as any other
        // recursive binding) and an async helper coroutine's restart loop (whose classifier-A/D
        // passes never run at all — see the _usesAsync/_inCoroutineBody gate on
        // LowerLambdaCoreIdentifyRuntimeManagedTcoParams). Every static fact defaults to false, the
        // same conservative default the empty-collection initializers give both sites.
        public TcoContext(string selfName, int paramCount, List<string> paramNames)
            : this(
                selfName,
                paramCount,
                paramNames,
                EmptyParameterOrdinals,
                EmptyParameterOrdinals,
                EmptyParameterOrdinals,
                EmptyParameterOrdinals,
                EmptyParameterOrdinals,
                EmptyParameterOrdinals,
                EmptyParameterOrdinals,
                EmptyParameterOrdinals,
                EmptyPatternBindingOwnership)
        {
        }

        public TcoContext(
            string selfName,
            int paramCount,
            List<string> paramNames,
            IReadOnlySet<int> loopInvariantParamOrdinals,
            IReadOnlySet<int> freshRebuiltListParamOrdinals,
            IReadOnlySet<int> freshClosureRebuildParamOrdinals,
            IReadOnlySet<int> bytesProvenanceSafeListRebuildParamOrdinals,
            IReadOnlySet<int> affineConsListParamOrdinals,
            IReadOnlySet<int> consumedListTailParamOrdinals,
            IReadOnlySet<int> borrowInspectOnlyParamOrdinals,
            IReadOnlySet<int> affineSelfAppendOnlyParamOrdinals,
            IReadOnlyList<PatternBindingOwnershipFact> patternBindingOwnership)
        {
            SelfName = selfName;
            ParamCount = paramCount;
            ParamNames = paramNames;
            _loopInvariantParamOrdinals = loopInvariantParamOrdinals;
            _freshRebuiltListParamOrdinals = freshRebuiltListParamOrdinals;
            _freshClosureRebuildParamOrdinals = freshClosureRebuildParamOrdinals;
            _bytesProvenanceSafeListRebuildParamOrdinals =
                bytesProvenanceSafeListRebuildParamOrdinals;
            _affineConsListParamOrdinals = affineConsListParamOrdinals;
            _consumedListTailParamOrdinals = consumedListTailParamOrdinals;
            _borrowInspectOnlyParamOrdinals = borrowInspectOnlyParamOrdinals;
            _affineSelfAppendOnlyParamOrdinals = affineSelfAppendOnlyParamOrdinals;
            var ownershipByBinder = new Dictionary<Pattern, PatternBindingOwnershipFact>(
                ReferenceEqualityComparer.Instance);
            foreach (PatternBindingOwnershipFact fact in patternBindingOwnership)
            {
                ownershipByBinder[fact.Binder] = fact;
            }

            _patternBindingOwnershipByBinder = ownershipByBinder;
        }

        // Joins each parameter ordinal to the distinct slot established by
        // LowerLambdaCoreBindTcoParamSlots and to the raw ordinal facts stashed at construction.
        // Called exactly once, right after ParamSlots is built.
        public void BuildParamStaticFacts()
        {
            ParamFacts.Clear();
            ParamPlacements.Clear();
            int count = ParamNames.Count < ParamSlots.Count ? ParamNames.Count : ParamSlots.Count;
            for (int i = 0; i < count; i++)
            {
                string name = ParamNames[i];
                int slot = ParamSlots[i];
                ParamFacts[slot] = new TcoParamStaticFacts
                {
                    ParameterOrdinal = i,
                    ParamName = name,
                    Slot = slot,
                    HasVisibleBinding = IsVisibleParameterOrdinal(i),
                    LoopInvariant = _loopInvariantParamOrdinals.Contains(i),
                    FreshRebuiltList = _freshRebuiltListParamOrdinals.Contains(i),
                    FreshClosureRebuild = _freshClosureRebuildParamOrdinals.Contains(i),
                    BytesProvenanceSafeListRebuild =
                        _bytesProvenanceSafeListRebuildParamOrdinals.Contains(i),
                    AffineConsList = _affineConsListParamOrdinals.Contains(i),
                    ConsumedListTail = _consumedListTailParamOrdinals.Contains(i),
                    BorrowInspectOnly = _borrowInspectOnlyParamOrdinals.Contains(i),
                    AffineSelfAppendOnly = _affineSelfAppendOnlyParamOrdinals.Contains(i),
                };
                ParamPlacements[slot] = new TcoParamPlacementState();
            }
        }

        // True only while we are still descending the recursive binding's curried lambda chain
        // (given a -> given b -> body). The chain's innermost lambda owns the tail-call loop label; a
        // nested let-bound lambda inside the body is a separate frame and must not be mistaken for it.
        public bool DescendingChain { get; set; } = true;

        // Arena watermark for per-iteration reset in TCO loops.
        // Saved right after the loop body label; restored before jumping back
        // when all tail-call arguments are copy types (no heap pointers escape).
        public int ArenaCursorSlot { get; set; } = -1;
        public int ArenaEndSlot { get; set; } = -1;

        // Fixed loop-ENTRY arena watermark, saved ONCE before the loop label (not re-saved per
        // iteration like ArenaCursorSlot). When every threaded accumulator is a non-sharing whole-value
        // type (copy type, resource handle, String, or BigInt) — never a cons-list, whose shared tail
        // must stay below an ADVANCING watermark — the back-edge resets to this fixed mark instead. The
        // per-iteration mark advances past the accumulator each iteration, stranding the previous
        // iteration's whole-value copy below itself forever (the O(N^2) growing-accumulator leak); the
        // fixed mark reclaims that old copy and re-materializes the new one at the same spot, so a
        // growing String/BigInt accumulator stays O(current size) instead of O(sum of sizes).
        public int FixedCursorSlot { get; set; } = -1;
        public int FixedEndSlot { get; set; } = -1;

        // Per affine param: the reservation start/end local slots (zeroed at loop entry, written by
        // ConcatStrTip's fallback, zeroed again by the compaction that reclaims the reservation).
        public Dictionary<int, (int Start, int End)> AffineResvSlots { get; } = [];

        // Live accumulator size (cursor - W) recorded after the last fixed-watermark compaction,
        // zero-initialized at loop entry. The back-edge skips the whole copy-out + reset while the
        // arena has grown less than 2x this size (+ slack) since W — so a growing accumulator is
        // copied only when the garbage since the last compaction is at least as large as the live
        // data, making the total copy work LINEAR in bytes allocated (the doubling amortization)
        // instead of one full copy per iteration (O(N^2) time), while memory stays O(live).
        public int CompactionSizeSlot { get; set; } = -1;

        // Stack pointer saved at the loop body label; restored at each back-edge so per-iteration dynamic
        // stack allocations in the loop body are freed instead of accumulating until the stack overflows.
        public int StackPtrSlot { get; set; } = -1;

        // Per parameter ordinal: the local holding the owner a back edge kept for the arena closure
        // it handed to that parameter (-1 for none), the names the body derives from the parameter,
        // whether an exit may return such a name, and the owner whose release the slot repeats
        // (Lowering.LoopKeptStageClosureOwnerSlot.cs).
        public int[] KeptOwnerSlots { get; set; } = [];
        public HashSet<string>[] KeptOwnerDerivedNames { get; set; } = [];
        public bool[] KeptOwnerExitMayReturn { get; set; } = [];
        public bool[] KeptOwnerExitReturnsParameter { get; set; } = [];
        public int KeptOwnerExitResult { get; set; } = -1;
        public List<(IReadOnlyList<string> Names, HashSet<string> Uses)> KeptOwnerBinders { get; set; } = [];
        public OwnershipInfo?[] KeptOwnerPlans { get; set; } = [];

        // True for the restart loop of an async tail-recursive helper coroutine: the back-edge's arena
        // save/restore/reclaim are emitted with their CoroutineLoop flag set, so the backend can gate
        // them (no-op on the legacy driver; runtime LoopResetOk check under the scheduler). Stack
        // restore stays disabled in this mode — a stack pointer saved before a suspend belongs to a
        // dead C frame.
        public bool CoroutineLoopReset { get; set; }

        // True for such a loop lowered under the ownership contract: its parameters are placed and
        // released as an ordinary loop's are.
        public bool CoroutineLoopFollowsContract { get; set; }

        // Ownership-scope stack depth at the loop body start. Scopes pushed above this during the
        // iteration hold iteration-local resources that must be closed at the back-edge (else the
        // per-arm Drop becomes dead code after the jump and the resource leaks each iteration).
        public int OwnershipDepthAtEntry { get; set; } = -1;
    }

    private enum IntrinsicKind
    {
        Print,
        Write,
        WriteBytes,
        WriteLine,
        WriteError,
        WriteErrorLine,
        Exit,
        WriteBuffered,
        WriteBufferedLine,
        FlushStdout,
        ReadLine,
        FileReadText,
        FileReadAllBytes,
        FileMmap,
        FileOpen,
        FileReadChunk,
        FileReadLine,
        FileClose,
        InternalDeepCopy,
        ParallelBoth,
        ParallelWithWorkers,
        FileWriteText,
        FileExists,
        FileReplace,
        FileMakeExecutable,
        DirectoryEntries,
        DirectoryCreateAll,
        DirectoryRemoveTree,
        EnvironmentCurrentDirectory,
        EnvironmentExecutableDirectory,
        EnvironmentTemporaryDirectory,
        EnvironmentCacheDirectory,
        EnvironmentGet,
        TextUncons,
        TextUnconsText,
        RuneToText,
        RuneToInt,
        RuneFromInt,
        RuneIsAsciiLetter,
        RuneIsAsciiDigit,
        RuneIsAsciiWhiteSpace,
        TextParseInt,
        TextFromInt,
        TextFromFloat,
        TextFormatFloat,
        TextToHex,
        TextAsciiUpper,
        TextAsciiLower,
        RegexCompile,
        RegexCompileError,
        RegexFind,
        RegexCaptures,
        RegexSubstitute,
        BigIntFromInt,
        BigIntToString,
        BigIntToInt,
        BigIntFromString,
        BigIntAdd,
        BigIntSub,
        BigIntMul,
        BigIntDiv,
        BigIntMod,
        BigIntCompare,
        HttpGet,
        HttpPost,
        NetTcpConnect,
        NetTcpSend,
        NetTcpReceive,
        NetTcpClose,
        NetTcpListen,
        NetTcpAccept,
        NetForkWorkers,
        NetSetDrainTimeout,
        NetTlsConnect,
        NetTlsSend,
        NetTlsReceive,
        NetTlsClose,
        NetTlsServerHandshake,
        Panic,
        AsyncRun,
        AsyncTask,
        AsyncFromResult,
        AsyncSleep,
        AsyncAll,
        AsyncSpawn,
        AsyncRace,
        AsyncScope,
        AsyncFork,
        AsyncJoin,
        BytesEmpty,
        FfiCopyBytes,
        BytesSingleton,
        BytesLength,
        BytesGet,
        BytesIndexOf,
        BytesCompare,
        BytesScanHash,
        BytesSubText,
        BytesSubView,
        BytesAppend,
        BytesAppendByte,
        BytesAllocate,
        BytesCopyRange,
        BytesSet,
        BytesSetU16Le,
        BytesSetU32Le,
        BytesSetU64Le,
        BytesFromList,
        BytesFromText,
        BytesHash,
        BytesU16Le,
        BytesU32Le,
        BytesU64Le,
        BytesGetU16Le,
        BytesGetU32Le,
        BytesGetU64Le,
        UIntToInt,
        UIntFromInt,
        UIntFromInt64,
        MathToFloat,
        MathSqrt,
        MathFloor,
        MathCeil,
        MathRound,
        MathTrunc,
        MathFloorToInt,
        MathRoundToInt,
        MathTruncToInt,
        MathSin,
        MathCos,
        MathTan,
        MathAsin,
        MathAcos,
        MathAtan,
        MathSinh,
        MathCosh,
        MathTanh,
        MathExp,
        MathExpm1,
        MathLn,
        MathLog2,
        MathLog10,
        MathLog1p,
        MathCbrt,
        MathPowF,
        MathAtan2,
        MathHypot,
        MathFmod,
        FileWriteBytes,
        ReadExact,
        ConsoleEnableRaw,
        ConsoleRestore,
        ConsolePoll,
        ConsoleMonotonicMillis,
        TextByteLength,
        SpawnProcess,
        ProcessWriteStdin,
        ProcessReadStdoutLine,
        ProcessReadStderrLine,
        ProcessWaitForExit,
        ProcessKill
    }

    private enum PreludeValueKind
    {
        Args
    }


    private readonly record struct LetLiteralKey(string Name, TextSpan NameSpan, TextSpan ValueSpan);

    // Binding kinds: local slot or captured env index
    private abstract record Binding(TypeRef Type)
    {
        public virtual TextSpan? DefinitionSpan => null;
        public CoroutineHelperShape CoroutineHelper { get; init; }
        public int CoroutineHelperArity => CoroutineHelper.Arity;

        // The `let` of a lambda literal this binding, or the binding it was captured from, was made for.
        public LetLiteralKey? BoundLet { get; init; }

        // The number of arguments after which the function this binding names returns a closure
        // nothing else holds; -1 when that is not proven.
        public int FreshClosureArity { get; init; } = -1;

        public sealed record Local(int Slot, TypeRef T, TextSpan? Span = null) : Binding(T)
        {
            public override TextSpan? DefinitionSpan => Span;
        }

        public sealed record Env(int Index, TypeRef T, TextSpan? Span = null) : Binding(T)
        {
            public override TextSpan? DefinitionSpan => Span;
        }

        public sealed record EnvScheme(int Index, TypeScheme S, TextSpan? Span = null) : Binding(S.Body)
        {
            public override TextSpan? DefinitionSpan => Span;
        }

        public sealed record Self(
            string FuncLabel,
            TypeRef T,
            int EnvSizeBytes,
            TextSpan? Span = null,
            IReadOnlyList<TraitConstraint>? Requirements = null,
            int EnvSlot = 0) : Binding(T)
        {
            public override TextSpan? DefinitionSpan => Span;
        }

        public sealed record Intrinsic(IntrinsicKind Kind, TypeScheme S) : Binding(S.Body);
        public sealed record ExternalFunction(IrExternalFunction Function, TypeRef T) : Binding(T);
        public sealed record PreludeValue(PreludeValueKind Kind, TypeScheme S) : Binding(S.Body);

        public sealed record Scheme(int Slot, TypeScheme S, TextSpan? Span = null) : Binding(S.Body)
        {
            public override TextSpan? DefinitionSpan => Span;
        }
    }

    // --- Ownership tracking ---
    // Why a resource binding stopped being usable. Single source of truth for release state; the
    // OwnershipInfo.IsDropped flag is derived from it. Drives diagnostic selection (ASH006 vs ASH008).
    private enum ResourceReleaseKind
    {
        // Still live and this scope's responsibility.
        None,

        // Released by an explicit close/release call — a later use is use-after-close (ASH006).
        Closed,

        // Ownership transferred (passed to a function/handler/spawn, stored in an aggregate, consumed
        // by a match, or captured by an escaping closure) — a later use is use-after-move (ASH008).
        Moved,

        // Released by a compiler-inserted drop at scope exit or a TCO back-edge. No user-visible
        // transfer point; a later use (should not occur by construction) reports use-after-close.
        AutoDropped,
    }

    // Tracks owned bindings and their drop/borrow state.
    // Key: binding name, Value: ownership info (slot, type name, whether dropped, active borrows).
    // Copy types (Int, Float, Bool) are never tracked.
    // Owned types (String, List, ADTs, Closures, resource types) are tracked.
    private sealed class OwnershipInfo(
        int slot,
        string typeName,
        bool isResource,
        TextSpan? definitionSpan,
        TypeRef? type = null,
        bool isResourceBearing = false,
        bool runtimeManaged = false,
        ConstructorSymbol? runtimeConstructor = null,
        bool runtimeDeepUnique = false,
        IReadOnlySet<int>? excludedDropFieldIndices = null,
        bool perceusPatternOwner = false,
        int perceusRootParameterSlot = -1,
        int frameDepth = 0)
    {
        public int Slot { get; } = slot;

        /// <summary>
        /// The lambda nesting depth whose frame <see cref="Slot"/> belongs to. Local slots are frame-local,
        /// so an owner recorded in an enclosing function is not droppable here: a capture read inside a
        /// lambda borrows the value, and aliasing it would aim the release at a slot this frame does not
        /// have.
        /// </summary>
        public int FrameDepth { get; } = frameDepth;
        public string TypeName { get; } = typeName;
        public bool IsResource { get; } = isResource;
        public TextSpan? DefinitionSpan { get; } = definitionSpan;

        /// <summary>The binding's pruned type, used for type-directed recursive resource drop.</summary>
        public TypeRef? Type { get; } = type;

        /// <summary>
        /// True if the type is, or transitively contains, a resource type (e.g. Result(_, FileHandle)).
        /// Such an aggregate, if still owned at scope exit, is dropped by walking it for nested resources.
        /// </summary>
        public bool IsResourceBearing { get; } = isResourceBearing;

        public bool RuntimeManaged { get; } = runtimeManaged;

        /// <summary>
        /// True when stable pattern-binding ownership gave this local an independent semantic owner.
        /// Its physical RC representation is resolved after the enclosing TCO parameter types settle.
        /// </summary>
        public bool PerceusPatternOwner { get; } = perceusPatternOwner;

        /// <summary>The TCO root parameter whose finalized placement decides whether this pattern
        /// owner's protective duplicate is a real RC retain or an arena identity marker.</summary>
        public int PerceusRootParameterSlot { get; } = perceusRootParameterSlot;

        /// <summary>
        /// Statically known constructor for a directly-bound runtime-managed ADT value. Allows its
        /// root drop to bypass generic tag dispatch; null means the constructor is not proven.
        /// </summary>
        public ConstructorSymbol? RuntimeConstructor { get; } = runtimeConstructor;

        /// <summary>
        /// True while this binding owns a fully fresh runtime-managed tree or list spine. Explicit
        /// sharing clears the fact before drop generation.
        /// </summary>
        public bool RuntimeDeepUnique { get; set; } = runtimeDeepUnique;

        /// <summary>
        /// The live runtime-managed owners an arena aggregate bound here borrows a child of (a
        /// tuple, record, constructor, or list literal storing a read of such an owner, or of a
        /// binding that borrows one). A transfer of this binding retains each of them, exactly as
        /// the literal itself would have been retained had it been written at the transfer site.
        /// </summary>
        public List<OwnershipInfo>? BorrowedRuntimeOwners { get; set; }

        /// <summary>
        /// The runtime-managed owner this pattern binding is a part of a field of
        /// (<c>match r.tags with | _ :: t -> ..</c>): the owner's release takes the part with it, so a
        /// transfer of the binding retains it as a transfer of the field would.
        /// </summary>
        public OwnershipInfo? PartOfOwner { get; set; }

        /// <summary>
        /// The references an arena cell bound here retained of loop parameters, which
        /// the drop of this binding releases (a move hands them on with the cell).
        /// </summary>
        public List<(int Temp, TypeRef Type)>? ArenaCellRetains { get; set; }

        /// <summary>
        /// The arena cell retains of a binding a closure captured: released only at a back edge
        /// whose every capturing closure is copied into its reference-counted successor.
        /// </summary>
        public List<(int Temp, TypeRef Type)>? ParkedArenaCellRetains { get; set; }

        /// <summary>Environment fills of the binding not yet matched by their closure's creation.</summary>
        public int PendingArenaCellCaptures { get; set; }

        /// <summary>The closures (label, closure temp, creating body) capturing the binding.</summary>
        public List<(string Label, int ClosureTemp, List<IrInst> Body)>? ArenaCellCapturingClosures { get; set; }

        /// <summary>A capture no closure creation accounts for: the cell keeps its retains.</summary>
        public bool ArenaCellRetainsKeptForever { get; set; }

        /// <summary>The let-bound arena cells this binding's arena cell stores.</summary>
        public List<OwnershipInfo>? InnerArenaCellOwners { get; set; }

        /// <summary>
        /// Constructor field indices transferred to independent bindings. This value's recursive
        /// drop excludes them when <see cref="ExcludedDropFieldsTransferFlagSlot"/> is negative or
        /// its stored flag is true. A false flag keeps the wrapper's original child references.
        /// The exclusions are necessary because a
        /// pattern match already extracted those specific fields into their own independently tracked
        /// bindings — <see cref="EmitConstructorFieldBindings"/> extracts a field by loading its stored
        /// pointer without duplicating it, so the moment a field gets its own binding and its own
        /// <see cref="OwnershipInfo"/> entry, ownership of that one field has already transferred away
        /// from this value; recursing into it here as well, on top of whatever that field's own binding
        /// later does with it, would double-release the same allocation. Null or empty means every
        /// runtime-managed field is still this value's own responsibility, exactly as for any other
        /// tracked value.
        /// </summary>
        public IReadOnlySet<int>? ExcludedDropFieldIndices { get; } = excludedDropFieldIndices;

        /// <summary>
        /// Local flag recording whether the match transferred fields from a unique wrapper.
        /// A false flag means fields were independently retained and the wrapper still owns its
        /// original children, even if it becomes unique before cleanup. Negative means unconditional
        /// exclusions, used by ownership transfers that need no dynamic distinction.
        /// </summary>
        public int ExcludedDropFieldsTransferFlagSlot { get; init; } = -1;

        /// <summary>
        /// True once this resource (or resource-bearing) binding has been captured by a closure. The
        /// closure may escape the owning scope directly, nested in an aggregate, or through a chain of
        /// other closures — routes the type cannot reveal (the escaping value's type hides the
        /// resource). Rather than prove non-escape, the scope transfers ownership to the closure at
        /// exit instead of closing the resource underneath a value that still references it (which
        /// would be a use-after-close). The direct-result-closure case is handled earlier by
        /// <see cref="SkipDropsForResourcesEscapingViaResult"/> and keeps its deterministic dropper.
        /// </summary>
        public bool CapturedByClosure { get; set; }

        /// <summary>
        /// The expression a closure binding is in scope of (a `let` body, a match arm), whose value
        /// may hold the closure.
        /// </summary>
        public Expr? ScopeBody { get; set; }

        /// <summary>
        /// True for a closure a match arm read out of a value that has a name of its own, which goes
        /// on holding it after the arm.
        /// </summary>
        public bool HeldByNamedValue { get; set; }

        /// <summary>
        /// True for a closure binding whose value is proven to be a closure nothing else holds, so the
        /// end of the binding may close the resources the closure took with it.
        /// </summary>
        public bool ProvenLastClosureHolder { get; set; }

        /// <summary>
        /// True once an arena closure may read this reference-counted value: a closure literal captured
        /// it without taking it over, or a call returned a closure-bearing value it was an argument of.
        /// </summary>
        public bool BorrowedByArenaClosure { get; set; }

        /// <summary>
        /// Why this owned value stopped being usable by this binding, and the single source of truth
        /// for whether it has been released. Distinguishes an explicit <c>close</c>
        /// (<see cref="ResourceReleaseKind.Closed"/>) from an ownership transfer
        /// (<see cref="ResourceReleaseKind.Moved"/>) and a compiler scope-exit drop
        /// (<see cref="ResourceReleaseKind.AutoDropped"/>), so a subsequent use is reported as
        /// use-after-close (ASH006) or use-after-move (ASH008) as appropriate. Only the reason is
        /// resource-specific; the derived <see cref="IsDropped"/> flag applies to every owned value.
        /// </summary>
        public ResourceReleaseKind ReleaseKind
        {
            get => _releaseKind;
            set
            {
                bool handedOn = _releaseKind == ResourceReleaseKind.None && value == ResourceReleaseKind.Moved;
                _releaseKind = value;
                ReleasedOnSomePaths &= value != ResourceReleaseKind.None;
                if (handedOn)
                {
                    HandedOn?.Invoke();
                }
            }
        }

        /// <summary>
        /// Puts a release back that a branch made and that was undone for its siblings. Nothing is
        /// handed on here: that happened in the branch.
        /// </summary>
        public void PutBackRelease(ResourceReleaseKind releaseKind, bool onSomePaths)
        {
            _releaseKind = releaseKind;
            ReleasedOnSomePaths = onSomePaths;
        }

        /// <summary>
        /// True for a released resource that some branch did not release: <see cref="OwnedFlagSlot"/>
        /// holds one where it is still the scope's to close.
        /// </summary>
        public bool ReleasedOnSomePaths { get; private set; }

        /// <summary>
        /// The local telling whether this scope still owns the resource, or -1.
        /// </summary>
        public int OwnedFlagSlot { get; set; } = -1;

        private ResourceReleaseKind _releaseKind;

        /// <summary>
        /// The function whose code closed this resource, or gave it to something that closes it, so
        /// that another close in that function is certainly a second one. Null for a move into a call
        /// that is not proven to close it.
        /// </summary>
        public object? CertainlyReleasedIn { get; set; }

        /// <summary>
        /// True when that release may have been of another resource, being the one of a binding chosen
        /// between several, or did not happen on every path.
        /// </summary>
        public bool ReleasedPerhaps { get; set; }

        /// <summary>
        /// True when the only release so far is the one of a binding chosen between this resource and
        /// others.
        /// </summary>
        public bool ReleasedThroughChoice { get; set; }

        /// <summary>
        /// True when a branch gave the resource to a call that is not proven to close or keep it.
        /// </summary>
        public bool ReleasedUnproven { get; set; }

        /// <summary>
        /// The name of the keeper bound beside a resource that a function literal captures: a
        /// reference-counted cell whose last release closes the resource.
        /// </summary>
        public string? KeeperName { get; set; }

        /// <summary>
        /// Run where the value is handed on to another owner, which a keeper must learn of.
        /// </summary>
        public Action? HandedOn { get; set; }

        /// <summary>
        /// The release a pattern owner's placed protective duplicate is balanced by, set once the
        /// duplicate is placed. A drop emitted after that (a TCO back edge expanded late) takes this
        /// form rather than the unplaced marker.
        /// </summary>
        public IrInst.RcDrop? PlacedPatternOwnerRelease { get; set; }

        /// <summary>
        /// True when the scope's result can carry a view of this value's bytes: something a callee
        /// read out of it and handed back without copying. The scope exit then copies its result
        /// before releasing this value, and the release stays where lowering put it — after that
        /// copy — instead of being moved to the last place the value itself was read.
        /// </summary>
        public bool ResultMayViewValue { get; set; }

        /// <summary>
        /// True when the scope's result may be an arena cell over a counted part of this value (a
        /// tail or an element matched out of it), whatever the part's type: the scope exit copies
        /// such a result as it does one viewing the value's bytes.
        /// </summary>
        public bool ResultMayHoldPart { get; set; }

        /// <summary>
        /// True when only some paths store the value (a branch of the scope's value): the slot
        /// holds zero on the others and the release skips it.
        /// </summary>
        public bool MayBeAbsent { get; set; }

        /// <summary>
        /// The closure literals that are every result of the scope this value's view may escape
        /// through, when the scope returns a closure: each copies its text captures into its
        /// environment, so the scope exit can release this value instead of keeping it alive.
        /// </summary>
        public List<Expr.Lambda>? ViewCopyingClosures { get; set; }

        /// <summary>
        /// True once this value has been released by any means (closed, moved, or scope-exit dropped).
        /// Derived from <see cref="ReleaseKind"/> — there is no independent dropped flag to keep in
        /// sync. A live value is <see cref="ResourceReleaseKind.None"/>.
        /// </summary>
        public bool IsDropped => ReleaseKind != ResourceReleaseKind.None;

        /// <summary>
        /// Number of live borrows of this value. The compiler infers borrows when
        /// an owned value is used without consuming ownership. By scope structure,
        /// all borrows are consumed before the owning scope exits and emits Drop —
        /// this count is informational for future optimization passes.
        /// </summary>
        public int ActiveBorrows { get; set; }
    }

    private sealed record RuntimeReuseCleanup(
        TypeRef.TNamedType Type,
        ConstructorSymbol Constructor,
        IReadOnlyDictionary<string, int> TransferableFields);

    private sealed record ReuseToken(
        int Temp,
        int SourceValueTemp,
        int FieldCount,
        RuntimeReuseCleanup? RuntimeCleanup,
        string? SourceName,
        SourceLocation? Location,
        bool ListCell = false,
        bool Tagless = false,
        bool Counted = false)
    {
        public bool RuntimeManaged => RuntimeCleanup is not null;
    }

    private readonly record struct ReuseTokenMatch(
        ReuseToken? Token,
        bool CandidateCompared);

    /// <summary>
    /// Describes the kind of arena copy-out to emit for a given result type.
    /// </summary>
    private enum CopyOutKind
    {
        /// <summary>Not eligible for copy-out.</summary>
        None,
        /// <summary>Shallow memcpy of a fixed or dynamic-size object (String, ADT, single cons cell).</summary>
        Shallow,
        /// <summary>Deep cons-chain walk for lists.</summary>
        List,
        /// <summary>TCO-specific: copy one cons cell + copy/deep-copy its head value.</summary>
        TcoListCell,
        /// <summary>Recursive deep copy of a pointer-bearing ADT (fields deep-copied) via a synthesized
        /// copier. Self-contained result, so a fixed-shape ADT accumulator can reset.</summary>
        DeepAdt,
    }
}
