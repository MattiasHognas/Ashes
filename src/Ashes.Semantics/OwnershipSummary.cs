using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// How a function treats an incoming parameter at its boundary. Borrowed parameters remain owned by
/// the caller; consumed parameters transfer their ownership to the callee. This is compiler-internal
/// metadata and does not add ownership syntax or restrictions to Ashes source programs.
/// </summary>
internal enum ParameterOwnership
{
    Borrowed,
    Consumed,
}

[Flags]
internal enum FunctionCallCensusCause
{
    None = 0,
    EscapedAsValue = 1 << 0,
    IncompleteApplication = 1 << 1,
    AmbiguousResolution = 1 << 2,
    UnknownResolution = 1 << 3,
}

internal sealed record FunctionCallCensus(
    int DirectCallCount,
    FunctionCallCensusCause Causes)
{
    public bool Complete => Causes == FunctionCallCensusCause.None;
}

[Flags]
internal enum ParameterMoveSafetyCause
{
    None = 0,
    FunctionEscaped = 1 << 0,
    IncompleteCallCensus = 1 << 1,
    NoDirectCallSites = 1 << 2,
    NoExternalCallSites = 1 << 3,
    CallArityMismatch = 1 << 4,
    SeedNotSafe = 1 << 5,
    MoveLinearity = 1 << 6,
    CapturedByClosure = 1 << 7,
    TransitiveParameterUnsafe = 1 << 8,
    ResultAliasUnsafe = 1 << 9,
    AmbiguousResolution = 1 << 10,
    ProofCycle = 1 << 11,
    ConservativeUnknown = 1 << 12,
}

internal sealed record ParameterMoveSafetyProof(
    bool IsMoveSafe,
    ParameterMoveSafetyCause Causes);

[Flags]
internal enum ResultReachCause
{
    None = 0,
    GlobalOrTopLevelReach = 1 << 0,
    UnmodelledReach = 1 << 1,
    InternalSharing = 1 << 2,
    ConservativeUnknown = 1 << 3,

    /// <summary>
    /// The values the unproven construct could see were not enumerated, so the reach paths say
    /// nothing about what it may have kept. Set alongside the cause that made the result unproven
    /// wherever that construct's inputs are unknown (a lambda's captured environment, an unmodelled
    /// node); left clear where they are known (an unknown callee applied to known arguments), which
    /// is what keeps the whole-reach account complete under poison.
    /// </summary>
    UnenumeratedInputs = 1 << 4,
}

/// <param name="ParameterReach">Each parameter the result may alias (through any path), at presence.</param>
/// <param name="Causes">Why the result is not provably confined to those parameters, if it is not.</param>
/// <param name="WholeParameterReach">The parameters the result may alias as themselves — not only
/// through a destructured component (a list's head or tail, a record field). A callee that stores a
/// parameter into the value it returns reaches it whole; one that rebuilds a value from the
/// parameter's parts does not.</param>
/// <param name="ExposedWholeParameterReach">The parameters handed whole to something this analysis
/// cannot see through — an unknown callee, which may hand any of them straight back. Kept apart from
/// <paramref name="ParameterReach"/> and <paramref name="WholeParameterReach"/>, which describe only
/// what the analysis could follow and whose readers answer for a poisoned summary by consulting
/// <see cref="Poisoned"/>.</param>
/// <param name="SpineParameterReach">The parameters the result may hold a list spine of: the parameter
/// itself, a run of its tails, or a part the analysis could not name. A parameter absent from it is
/// held, if at all, only through its elements.</param>
/// <param name="DeepParameterReach">The parameters the result may hold a part of below their list elements
/// (a part of a head, or a part the analysis could not name).</param>
/// <param name="SharedParameterReach">The parameters the result may hold more than once (null when unknown).</param>
internal sealed record FunctionResultReachFacts(
    IReadOnlyDictionary<string, int> ParameterReach,
    ResultReachCause Causes,
    IReadOnlySet<string> WholeParameterReach,
    IReadOnlySet<string> ExposedWholeParameterReach,
    IReadOnlySet<string>? SpineParameterReach = null,
    IReadOnlySet<string>? DeepParameterReach = null,
    IReadOnlySet<string>? SharedParameterReach = null)
{
    public bool Poisoned => Causes != ResultReachCause.None;

    /// <summary>
    /// Every value the result could have been built from was accounted for, so the reach paths are a
    /// complete account of which parameters the result may hold and at what depth — even where the
    /// result is poisoned. Poison and enumeration are independent: a call to an unknown function
    /// leaves the result unconfined (it may be a global or a fresh value) while its arguments are
    /// right there to be walked, and a parameter handed to it only as a destructured component
    /// therefore provably cannot come back whole.
    /// </summary>
    public bool ReachEnumerated => (Causes & ResultReachCause.UnenumeratedInputs) == ResultReachCause.None;
}

[Flags]
internal enum OwnershipDecisionFact
{
    None = 0,
    ParameterMoveSafety = 1 << 0,
    ResultProvenance = 1 << 1,
    RuntimeManageableResultType = 1 << 2,
}

internal enum OwnershipDecisionKind
{
    ReuseEntryCopyElision,
    RuntimeManagedCallResult,
}

internal sealed record OwnershipFactConsumption(
    SourceFunctionOrigin Function,
    OwnershipDecisionKind Decision,
    string? Parameter,
    OwnershipDecisionFact EvaluatedFacts,
    OwnershipDecisionFact PositiveFacts,
    bool Outcome);

/// <summary>
/// The provenance of a registered function's fully-saturated result, as classified from its innermost
/// body shape (see <c>Lowering.OwnershipProvenance.cs</c>). This is the AST-level, interprocedural
/// generalization of — and the real decision behind —
/// <c>TryResolveKnownFunctionResultOwnership</c>/<c>IsDirectRuntimeManagedFunctionCall</c> in
/// <c>Lowering.cs</c>. The IR-level mechanism this replaced only recognized a returned closure when a
/// function's body temp was produced by a literal <c>MakeClosure</c>/<c>MakeClosureStack</c> instruction
/// found by scanning backward through already-emitted IR, so it could not see a result computed by
/// CALLING another named function (a sibling helper) rather than directly constructing a value. This
/// record is built by classifying each function's body once, then resolving exact saturated forwarding
/// calls through a whole-program <c>FuncKey</c> graph fixpoint. Strongly-connected components converge
/// together, so productive mutual recursion can inherit an independently eligible result construction
/// while pure forwarding cycles and components with any conservative terminal arm fail closed.
/// </summary>
/// <param name="RcEligible">
/// True when the function's fully-saturated result is provably an ordinary heap allocation eligible
/// for RC management (a constructor application, list/tuple/record literal, a fully applied call to a
/// declared fresh-RC-producing builtin, an <c>Expr.Add</c> node, or a forwarding call whose own
/// ultimate target is itself RC-eligible) rather than a copy-typed scalar, a bare parameter passthrough,
/// or an unresolved/foreign value. This does not by itself decide RC-vs-arena representation (a
/// downstream, escape-driven choice) — it only answers "is this an RC-*eligible* ordinary heap value at
/// all."
/// </param>
/// <param name="ForwardsTo">
/// The immediate (one-hop) target's name when all forwarding terminal arms name one exact registered
/// function; null when there are no forwarding arms or when multiple distinct immediate targets occur.
/// This diagnostic correlation is independent of <paramref name="RcEligible"/>.
/// </param>
/// <param name="BytesProvenance">
/// Stable byte-storage provenance for a direct or forwarded result, independent of its selected
/// arena or runtime-RC representation.
/// </param>
internal sealed record FunctionResultProvenance(
    bool RcEligible,
    string? ForwardsTo,
    BuiltinRegistry.BytesOwnershipProvenance BytesProvenance);

/// <summary>
/// The shape a self-recursive function's own tail-call argument takes at a given parameter position,
/// across every exact self-call site found in its body. It is computed by the canonical
/// binding-identity-aware ownership walk, using the same whole-program AST-only fixpoint that
/// computes <see cref="FunctionOwnershipSummary.ExpressionFreshness"/>. Orthogonal list-reset and
/// closure-construction facts live on <see cref="TcoParamStructuralFacts"/>.
/// </summary>
internal enum TcoSelfCallArgumentShape
{
    /// Every self-recursive call site's argument at this position is a bare, unchanged reference to
    /// this same parameter — the loop-invariant shape (never rebuilt, so a plain per-iteration arena
    /// reset always leaves it valid).
    UnchangedPassthrough,

    /// Every self-recursive call site's argument at this position aliases no parameter of the
    /// function (<c>ExpressionFreshness[argExpr] == true</c> for every occurrence) and is not itself
    /// an unchanged passthrough — a self-contained value built fresh this iteration.
    FreshRebuilt,

    /// Every self-recursive call site's argument at this position is a name pattern-extracted, one
    /// match level deep, as the cons-tail of this same parameter's own value — a strictly smaller
    /// structural decomposition of the parameter, never rebuilt and never handed to a different
    /// parameter's own slot. Does not model field extraction beyond a list cons-tail, matching what
    /// the classifier it re-derives actually checks.
    ConsumedTail,

    /// Every self-recursive call site's argument at this position is a fresh cons cell whose tail is a
    /// bare, unchanged reference to this same parameter — the accumulator grows by one cell per
    /// iteration, consing onto its own prior value rather than replacing it wholesale. Distinct from
    /// <see cref="FreshRebuilt"/> (the cons cell is NOT alias-free — it embeds the parameter's own
    /// previous value as its tail) and from <see cref="ConsumedTail"/> (the parameter grows here,
    /// rather than shrinking via pattern-extraction).
    GrownCons,

    /// No single shape above holds at every classified tail self-call site. The producer
    /// returns no parameter facts when there are no such sites.
    Mixed,
}

/// <summary>
/// How a TCO parameter and values structurally derived from it are used by the recursive body.
/// This is intentionally separate from <see cref="TcoSelfCallArgumentShape"/>: the successor may
/// consume a list tail while the current iteration either only inspects that graph or lets a
/// derived reference escape.
/// </summary>
internal enum TcoParamUseMode
{
    /// <summary>
    /// The body contains an owning/escaping use, or the analysis encountered a shape it cannot
    /// classify. Consumers must retain the conservative ownership path.
    /// </summary>
    GeneralOrUnknown,

    /// <summary>
    /// The parameter is consumed through its tail and every derived head/tail reference is used
    /// only for structural inspection or transferred to the same parameter of an exact self-call.
    /// </summary>
    BorrowInspectOnly,
}

/// <summary>
/// The affine ownership discipline proven for a TCO parameter across loop-continuing paths. This is
/// independent of the successor value's structural shape and of the parameter's borrow-inspection
/// mode: it records whether a consuming reuse operation may treat the current value as the sole live
/// loop reference.
/// </summary>
internal enum TcoParamReuseAffinity
{
    /// <summary>
    /// The body contains another continuing-path use, or the analysis encountered a shape it cannot
    /// classify. Reuse consumers must retain their non-affine path.
    /// </summary>
    GeneralOrUnknown,

    /// <summary>
    /// Along every loop-continuing path, the parameter is used at most once and only as the
    /// leftmost leaf of the addition chain producing its own exact self-call argument, or is passed
    /// through unchanged. Combined with the loop-entry watermark, this licenses string reservation
    /// reuse.
    /// </summary>
    SelfAppendOnly,
}

/// <summary>
/// One parameter position's self-call argument classification. Parameter ordinal is the stable
/// binding identity within the function's curried parameter list; the source name is retained for
/// diagnostics but is not used to join facts back to lowering slots. Facts are present only for a
/// self-recursive function whose exact self-call sites supply every parameter position.
/// </summary>
/// <param name="ParameterOrdinal">Zero-based position in the curried parameter list.</param>
/// <param name="ParameterName">Source name retained for diagnostics.</param>
/// <param name="Shape">
/// The reference-ownership shape shared by every exact self-call argument at this parameter position.
/// </param>
/// <param name="ArenaSelfContainedListRebuild">
/// True when every exact self-call argument at this position rebuilds a list during the current
/// iteration in a form that is independent of the called helper's arena extent. This licenses a
/// bounded whole-list copy at the TCO reset boundary; it does not claim reference freshness. In
/// particular, a helper call result may be arena-self-contained while still retaining an input tail.
/// </param>
/// <param name="FreshClosureRebuild">
/// True when every exact self-call argument at this position directly constructs a closure, or
/// selects between direct closure constructions. This is separate from <paramref name="Shape"/>
/// because a new closure may legitimately capture and therefore reach an input reference.
/// </param>
/// <param name="BytesProvenanceSafeListRebuild">
/// True when every rebuilt list argument containing byte storage constructs each new element from
/// explicit owned or materializable borrowed provenance rather than an unknown or program-lifetime
/// value.
/// </param>
/// <param name="UseMode">
/// The canonical ownership use mode for this parameter and values structurally derived from it.
/// </param>
/// <param name="ReuseAffinity">
/// The canonical affine-use proof consumed by representation-specific reuse lowering.
/// </param>
/// <param name="AccumulatorRebuild">
/// True when every self-recursive call site was classified at this position, each one passing the
/// parameter itself, a cons onto it, or a call's result, and at least one of them rebuilds it: an
/// accumulator whose per-site shapes differ (extended in one arm, handed on in another).
/// </param>
/// <param name="ChoiceAccumulatorRebuild">
/// True when every self-recursive call site passes the parameter itself, a cons onto it, or a
/// choice (an if or a match) between those, and either one site passes such a choice or the sites
/// differ with every one of them handing the parameter on or consing onto it (a fresh list
/// reading a loop parameter, or a same-named rebinding, at a site is neither), and no consed head reads a loop parameter: a head
/// that is a sibling parameter is released with that parameter's predecessor at the back edge.
/// </param>
/// <param name="FreshOrHandedOnListRebuild">
/// True when every self-recursive call site passes the parameter itself or an arena-self-contained
/// list rebuild, and at least one rebuilds it: a list replaced by a helper's result in one arm and
/// handed on in another, which the reset boundary treats like a list rebuilt at every site.
/// </param>
/// <param name="WalkedOrRefilled">
/// True when every self-recursive call site passes the parameter's own consumed tail, the parameter
/// itself, or a call's result, and both a consumed tail and a call's result occur: a list the loop
/// walks and refills (a worklist's front queue refilled from its back queue).
/// </param>
internal sealed record TcoParamStructuralFacts(
    int ParameterOrdinal,
    string ParameterName,
    TcoSelfCallArgumentShape Shape,
    bool ArenaSelfContainedListRebuild,
    bool FreshClosureRebuild,
    bool BytesProvenanceSafeListRebuild,
    TcoParamUseMode UseMode,
    TcoParamReuseAffinity ReuseAffinity,
    bool AccumulatorRebuild = false,
    bool ChoiceAccumulatorRebuild = false,
    bool WalkedOrRefilled = false,
    bool FreshOrHandedOnListRebuild = false);

/// <summary>
/// A parameter the function moves exactly once on every path: it returns the value, passes it at an
/// adoptable position of a known function (itself and its recursive siblings included), or passes it
/// to an intermediate curried stage of a closure it does not know. A value such a hand-over gives
/// back (the result of the call) is held to the same rule, so the function never keeps, borrows,
/// duplicates or drops anything it took over. A known callee may be applied partially only in the
/// function's result position, and over-applied only through its saturated prefix.
/// </summary>
/// <param name="Parameter">The parameter's name.</param>
/// <param name="Ordinal">The parameter's position in the function's flattened curried parameters.</param>
/// <param name="ClosureParameterRoutes">
/// The ordinals of this function's own parameters holding a closure the value, or a value given
/// back for it, is handed to at an intermediate stage, directly or through a callee's routes. A
/// caller picking the owned mode checks that the argument it passes at each of these positions is a
/// function whose stage takes over a handed argument.
/// </param>
/// <param name="CapturedClosureRoutes">
/// The names of captured values (free variables of the function) holding such a closure. A function
/// defined inside another resolves these against the enclosing function's parameters when that
/// function calls it, so a top-level function normally has none.
/// </param>
internal sealed record ParameterAdoptionFacts(
    string Parameter,
    int Ordinal,
    IReadOnlyList<int> ClosureParameterRoutes,
    IReadOnlyList<string> CapturedClosureRoutes)
{
    /// <summary>
    /// The let-bound values a hand-over of the parameter gave back, held to the same rule. With the
    /// parameter, they are the values an owned-mode body hands on owned. No binder of the body rebinds
    /// any of these names.
    /// </summary>
    public IReadOnlyList<string> DerivedValues { get; init; } = [];
}

/// <summary>
/// The ownership contract inferred for one fully-visible top-level function. It is the stable bridge
/// between today's move/reuse analyses and the owned and borrowed environments used by RC Perceus.
/// <paramref name="MayExecuteUnderLiveHandlerPost"/> is the conservative call-graph effect consumed
/// by representation placement when handler posts may extend arena lifetimes.
/// </summary>
internal sealed record FunctionOwnershipSummary(
    string Function,
    SourceFunctionOrigin Origin,
    IReadOnlyList<string> Parameters,
    IReadOnlyDictionary<string, ParameterOwnership> ParameterOwnership,
    IReadOnlySet<string> UniqueParameters,
    FunctionCallCensus CallCensus,
    IReadOnlyDictionary<string, ParameterMoveSafetyProof> ParameterMoveSafety,
    IReadOnlyList<string> CapturedValues,
    FunctionResultReachFacts ResultReachFacts,
    IReadOnlyDictionary<Expr, bool> ExpressionFreshness,
    bool MayExecuteUnderLiveHandlerPost,
    FunctionResultProvenance ResultProvenance,
    IReadOnlyList<TcoParamStructuralFacts> TcoParamFacts,
    IReadOnlyList<PatternBindingOwnershipFact> PatternBindingOwnership)
{
    /// <summary>
    /// The parameters this function moves exactly once on every path (see
    /// <see cref="ParameterAdoptionFacts"/>), in parameter order. The analysis is structural: it holds
    /// parameters of any type, and only one whose type is a type variable is an adopting parameter of
    /// the generic-parameter contract (see <c>Lowering.GetGenericAdoptingParameters</c>).
    /// </summary>
    public IReadOnlyList<ParameterAdoptionFacts> AdoptableParameters { get; init; } = [];

    /// <summary>The adoption facts of the parameter at <paramref name="ordinal"/>, if it is adoptable.</summary>
    public ParameterAdoptionFacts? GetAdoptableParameter(int ordinal)
    {
        foreach (ParameterAdoptionFacts facts in AdoptableParameters)
        {
            if (facts.Ordinal == ordinal)
            {
                return facts;
            }
        }

        return null;
    }

    public IReadOnlyDictionary<string, int> ResultReach => ResultReachFacts.ParameterReach;

    public bool ResultPoisoned => ResultReachFacts.Poisoned;

    /// <summary>Parameters whose ownership remains with the caller.</summary>
    public IReadOnlyList<string> BorrowedParameters => Parameters
        .Where(parameter => ParameterOwnership[parameter] == Ashes.Semantics.ParameterOwnership.Borrowed)
        .ToList();

    /// <summary>Parameters whose ownership transfers to the callee.</summary>
    public IReadOnlyList<string> ConsumedParameters => Parameters
        .Where(parameter => ParameterOwnership[parameter] == Ashes.Semantics.ParameterOwnership.Consumed)
        .ToList();

    /// <summary>
    /// The result is a fresh, uniquely-owned value: it aliases no parameter and is not poisoned.
    /// </summary>
    public bool ResultFresh => !ResultPoisoned && ResultReach.Count == 0;

    /// <summary>True if the result may alias parameter <paramref name="parameter"/>.</summary>
    public bool ResultReaches(string parameter) => ResultReach.ContainsKey(parameter);

    /// <summary>
    /// True if the result may alias parameter <paramref name="parameter"/> as itself (embedded or
    /// returned whole), not merely through one of its destructured components.
    /// </summary>
    public bool ResultReachesWhole(string parameter) => ResultReachFacts.WholeParameterReach.Contains(parameter);

    /// <summary>
    /// True if the result provably never holds parameter <paramref name="parameter"/> as itself — it
    /// may still hold the parameter's components. This is <see cref="ResultReachesWhole"/> read as a
    /// proof rather than a possibility, so it additionally requires the reach account to be complete
    /// (see <see cref="FunctionResultReachFacts.ReachEnumerated"/>): absence from an incomplete
    /// account means unknown, not proven-absent.
    /// </summary>
    public bool ResultCannotKeepParameterWhole(string parameter)
        => ResultReachFacts.ReachEnumerated
            && !ResultReachesWhole(parameter)
            && !ResultReachFacts.ExposedWholeParameterReach.Contains(parameter);

    /// <summary>
    /// True if the result provably never holds a list spine of parameter <paramref name="parameter"/>:
    /// it may hold the list's elements (or parts of them), but not the list, nor any of its tails.
    /// Like <see cref="ResultCannotKeepParameterWhole"/> it needs a complete reach account.
    /// </summary>
    public bool ResultCannotKeepParameterSpine(string parameter)
        => ResultCannotKeepParameterWhole(parameter)
            && ResultReachFacts.SpineParameterReach is { } spine
            && !spine.Contains(parameter);

    /// <summary>
    /// True if the result holds parameter <paramref name="parameter"/> only as whole list elements: never
    /// the list, a tail of it, or a part of an element.
    /// </summary>
    public bool ResultHoldsOnlyElementsOf(string parameter)
        => ResultCannotKeepParameterSpine(parameter)
            && ResultReachFacts.DeepParameterReach is { } deep
            && !deep.Contains(parameter)
            && ((ResultReachFacts.Causes & ResultReachCause.InternalSharing) == ResultReachCause.None
                || (ResultReachFacts.SharedParameterReach is { } shared && !shared.Contains(parameter)));
}
