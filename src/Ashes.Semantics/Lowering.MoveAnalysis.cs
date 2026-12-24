using Ashes.Frontend;

namespace Ashes.Semantics;

// Interprocedural move/linearity analysis for in-place-reuse copy elision.
//
// In-place reuse makes a fold's accumulator uniquely owned by deep-copying it at the fold
// function's entry, so the specialized `f$reuse` body may overwrite the accumulator's cells in
// place. That entry copy is the machinery's *only* mechanism for establishing uniqueness. When an
// outer loop threads a growing accumulator into an inner reuse fold, the inner fold's prologue copy
// re-executes on every re-entry and re-copies the whole structure — an O(re-entries × size) leak.
//
// This analysis proves, conservatively and whole-program, that the accumulator entering a fold is
// *already* uniquely owned at every external call site. When proven, the prologue copy is redundant
// (it would only duplicate an already-unique value) and is elided; the fold then receives exactly
// the precondition the copy used to guarantee. The default is always copy-stays: any shape the
// analysis cannot fully prove keeps the copy, so an incomplete analysis can only leak, never corrupt.
//
// Soundness rests on three checkable facts, no reuse-internals reasoning:
//   1. Move-linearity: at the call passing the accumulator, the argument has no other live
//      reference in the enclosing function (used at most once on any execution path, never captured
//      by a nested lambda). So overwriting it in place cannot corrupt a concurrently-live alias.
//   2. Transitivity: a Var argument is unique only if it is itself a move-safe accumulator
//      parameter of its enclosing function — recursively, down to a base seed. A greatest-fixpoint
//      computed on demand (cycles resolve to "not proven" = keep copy).
//   3. Seed safety: the base case is a value that is the *sole nullary constructor* of its type
//      (e.g. `Ashes.Collection.Map.empty = Empty`). Such a cell holds only its tag; the only reuse token it
//      can produce is a 0-field token, which — in a well-typed program — is consumed to rebuild the
//      same unique nullary constructor, writing the identical tag (a no-op). It therefore can never
//      be observably mutated, so it is safe to move even when shared. Field-bearing seeds have no
//      such guarantee and are not accepted.
//   4. Full visibility: a fold (or an intermediate function whose parameter is threaded) is only
//      considered if its name never escapes as a value — it appears solely as the head of a
//      saturated direct call — so the call-site census is provably complete.
public sealed partial class Lowering
{
    // Reference-identity key for one specific binding occurrence: its own Let/LetRecursive/LetResult
    // node, or a RecursiveGroupExpr plus member ordinal. Expr is a C# record (structural equality), so
    // — exactly like this file's other Expr-keyed
    // tables (_maExpressionFreshnessAll/_maExpressionFreshness below, both keyed by
    // ReferenceEqualityComparer) — wrapping the node and comparing by reference is what lets two
    // unrelated bindings that happen to share a bare name (e.g. two different functions each defining
    // their own local `let recursive go = ...` helper) resolve to two distinct identities instead of
    // colliding as dictionary keys.
    private readonly struct FuncKey : IEquatable<FuncKey>
    {
        private readonly Expr _owner;
        private readonly int _memberOrdinal;

        public FuncKey(Expr binder)
            : this(binder, -1)
        {
        }

        public FuncKey(Expr owner, int memberOrdinal)
        {
            _owner = owner;
            _memberOrdinal = memberOrdinal;
        }

        public bool Equals(FuncKey other) =>
            ReferenceEquals(_owner, other._owner) && _memberOrdinal == other._memberOrdinal;

        public override bool Equals(object? obj) => obj is FuncKey other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(
            System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(_owner),
            _memberOrdinal);
    }

    private sealed record MoveCallSite(
        FuncKey? Enclosing,
        IReadOnlyList<Expr> Args,
        IReadOnlyList<IReadOnlyDictionary<string, FuncKey>> ArgumentScopes);

    // Per top-level function: its curried parameter names (in order) and its innermost body. Keyed by
    // the binding's own FuncKey (its defining Let/LetRecursive/LetResult node), not its bare name.
    private readonly Dictionary<FuncKey, (List<string> Params, Expr Body)> _maFuncs = new();

    // Lambda literals in callee position (the shape every `x |> (given (y) -> ...)` stage desugars
    // to). They are applied through a closure call rather than beta-reduced, so their argument's
    // ownership is decided by an ownership summary exactly like a named callee's. Keyed by the lambda
    // node under a synthetic name no source binding can spell; kept out of the per-lambda origin map so
    // the IR keeps attributing the closure to its enclosing source function.
    private readonly Dictionary<Expr.Lambda, FuncKey> _maAppliedLambdaKeys =
        new(ReferenceEqualityComparer.Instance);

    // The lexical function scope at the entry of each registered function body. Populated by the same
    // normalized-body walk that collects calls, so ResultReach and move analysis resolve copied binders
    // to the same FuncKey as the call census.
    private readonly Dictionary<FuncKey, IReadOnlyDictionary<string, FuncKey>> _maFunctionScopes = new();

    // Open-world inspect-only parameters: for each function, the ordinals of parameters
    // BorrowInspectCall has proven inspect-only under the current whole-program fixpoint state — never
    // retained, stored, returned, or captured, whether by direct use in this function's own body or by
    // being handed whole to another statically-resolved function whose corresponding parameter is
    // ITSELF already in this table. Computed once by ComputeOpenWorldInspectOnlyParams as a monotone
    // least fixpoint (see its own doc) before BuildOwnershipSummaries runs, so every consumer of
    // BorrowInspectOnly — today only ComputeTcoParamFacts's ConsumedTail gate, via
    // IsBorrowableInspectOnlyList — sees through a proven hand-off automatically, with no changes of
    // their own.
    private readonly Dictionary<FuncKey, HashSet<int>> _maInspectOnlyParams = new();

    // Every globally-unambiguous value binding's right-hand side (used to resolve accumulator seeds).
    // Colliding plain values stay conservatively unresolved under the bare-name compatibility lookup.
    private readonly Dictionary<string, Expr> _maValueRhs = new(StringComparer.Ordinal);

    // Compatibility/global index for names seen exactly once across every value binding, removed when
    // a second binding of the same name is found. Bare-name call/escape collection, ResultReach/move
    // analysis, provenance, and TcoParamFactsWalk resolve through their own live lexical scopes.
    // Qualified module references and compatibility/introspection lookups still use this index.
    private readonly Dictionary<string, FuncKey> _maNameIndex = new(StringComparer.Ordinal);

    // The source name each registered FuncKey was declared under. Unlike _maNameIndex, this retains an
    // entry for every colliding function so internal analysis and later stable-origin materialization
    // never lose the binding identity.
    private readonly Dictionary<FuncKey, string> _maKeyName = new();

    // The `let acc2 = acc + rhs in ...` bindings the affine self-append analysis vetted per function,
    // keyed by the original binding node lowering sees (stitched bodies are analyzed as alias-stripped
    // copies, so each vetted copy is mapped back through _maOriginalBinderByCopy).
    private readonly Dictionary<FuncKey, HashSet<Expr.Let>> _maAffineAppendAliasLets = new();

    // Stable source/report identities are kept separately from FuncKey so later reporting can sort
    // and filter functions without leaking AST reference identity.
    private readonly Dictionary<FuncKey, SourceFunctionOrigin> _maFunctionOrigins = new();
    private readonly Dictionary<Expr.Lambda, SourceFunctionOrigin> _sourceFunctionOriginsByLambda =
        new(ReferenceEqualityComparer.Instance);

    // StripModuleAliasPrefix substitutes stitched aliases by rebuilding the remaining AST. Preserve an
    // explicit link from every rebuilt binding node to its original binding occurrence; name lookup
    // cannot recover this identity once two local functions legitimately share a source name.
    private readonly Dictionary<Expr, Expr> _maOriginalBinderByCopy =
        new(ReferenceEqualityComparer.Instance);

    // Saturated direct call sites, keyed by the callee's FuncKey: (enclosing function's FuncKey, or null
    // at top level, flattened args).
    private readonly Dictionary<FuncKey, List<MoveCallSite>> _maCallSites = new();

    // Functions that appear anywhere other than as the head of a saturated direct call. Their
    // call-site census is not provably complete, so they are never treated as move-safe.
    private readonly HashSet<FuncKey> _maEscaped = new();
    private readonly Dictionary<FuncKey, FunctionCallCensusCause> _maCallCensusCauses = new();

    // Memoization for the on-demand greatest fixpoint. A (func,param) currently being resolved is in
    // _maInProgress; re-encountering it (a cycle) yields "not proven" — the sound under-approximation.
    private readonly Dictionary<(FuncKey, string), bool> _maMoveSafeMemo = new();
    private readonly HashSet<(FuncKey, string)> _maInProgress = new();
    private readonly HashSet<(FuncKey, string)> _maMoveSafetyCycles = new();

    private bool _maAnalyzed;

    // The fully-desugared program body. Used as the "enclosing body" for the local-let move check at
    // top-level call sites (enclosing == ""), which have no registered function frame: a top-level
    // `let seed = <fresh> in ... F(seed) ...` binds `seed` on this spine, and move-linearity over the
    // whole program is the (stronger) proof that no other live reference exists.
    private Expr? _maBody;

    // Names bound by more than one let/letrec in the desugared tree. Internal function resolution is
    // lexical and does not consult this set. Name-keyed value/partial-application compatibility paths
    // remain conservative when a duplicated name cannot identify one binding occurrence.
    private readonly HashSet<string> _maAmbiguous = new(StringComparer.Ordinal);

    // Result-reachability (may-alias) summary, for result-alias elision: per registered function, a
    // conservative OVER-APPROXIMATION of which of its own parameters the function's RESULT value may be
    // reachable-through / alias, as a per-parameter multiplicity, plus a "poison" flag meaning the
    // result is not provably confined to the parameters (it may alias a top-level/global binding, an
    // unmodeled value, or be internally shared). Multiplicities are capped at 2: a parameter reachable
    // through two simultaneous heap positions (internal sharing, e.g. `Node(x)(0)(x)`) forces poison,
    // because moving such an argument would leave two live aliases the reuse fold could corrupt.
    // Computed once as a monotone least fixpoint — every function starts with empty reach and not
    // poisoned; reach sets and poison only grow until stable — so an under-computed early pass can only
    // stay smaller, never over-claim (the sound direction for a may-analysis). Used to admit a fold
    // accumulator seeded by a builder's *result* as a move: a `wrap`-style builder
    // (`let wrap x = Node(x)(0)(Leaf)`) reaches {x}, so `wrap(<arg>)` is a move iff the argument bound
    // to `x` is itself a move. A function whose result reaches {} and is not poisoned is result-fresh
    // (its result is a uniquely-owned freshly-allocated value for any arguments) — the higher-order-seed
    // case, subsumed here as the empty-reach special case.
    // <c>Whole</c> is set only on a stored (stripped) per-function state: the parameters the result may
    // alias AS THEMSELVES — reached by a path with no field segment — as opposed to only through a
    // destructured sub-cell ("values/0"). A working (path-keyed) state carries that distinction in
    // its keys instead and leaves this null.
    // Poison and the completeness of that account are independent. An unproven construct whose inputs
    // this walk enumerated — an unknown callee applied to known arguments — contributes their reach on
    // tagged paths (see ReachExposed): the result is still not provably confined, since it may be a
    // global or a fresh value, but no parameter can be in it that was not handed over, and one only
    // a destructured component cannot come back whole. A construct whose inputs are NOT enumerable (a
    // lambda's captured environment, an unmodelled node) additionally sets ResultReachCause's
    // UnenumeratedInputs, which is what tells a reader that absence from this state means unknown
    // rather than proven-absent.
    private readonly record struct ResultReachState(
        Dictionary<string, int> Counts,
        ResultReachCause Causes,
        IReadOnlySet<string>? Whole = null,
        IReadOnlySet<string>? Spine = null,
        IReadOnlySet<string>? Deep = null,
        HeldParts? Held = null)
    {
        // The roots a summary may hold below their elements: a part of a head, or a part the analysis
        // could not name. Null before a summary is stripped, which reads as every root.
        public bool HoldsPartsBelowElementsOf(string root) => Deep is null || Deep.Contains(root);

        // The roots a summary may hold a list spine of: the root itself, a run of tails, or a part
        // the analysis could not name. Null before a summary is stripped, which reads as every root.
        public bool HoldsSpineOf(string root) => Spine is null || Spine.Contains(root);

        public bool Poison => Causes != ResultReachCause.None;

        public IReadOnlySet<string> WholeRoots => Whole ?? EmptyWholeRoots;
    }

    private static readonly IReadOnlySet<string> EmptyWholeRoots = new HashSet<string>(StringComparer.Ordinal);

    private readonly Dictionary<FuncKey, ResultReachState> _maResultReach = new();
    private readonly Dictionary<FuncKey, HashSet<FuncKey>> _maResultReachDependents = new();
    private FuncKey? _maCurrentResultReachFunction;

    // Stable per-function ownership contracts materialized after the move-safety and result-reach
    // fixpoints converge. Later lowering passes read this table instead of reaching into the analysis
    // dictionaries directly, through the name-based GetOwnershipSummary surface below (resolved via
    // _maNameIndex), not this dictionary directly.
    private readonly Dictionary<FuncKey, FunctionOwnershipSummary> _ownershipSummaries = new();
    private readonly HashSet<OwnershipFactConsumption> _ownershipFactConsumptions = new();

    // Flat merge of every registered function's ExpressionFreshness map (see AnalyzeReuseCopyElision),
    // keyed by reference identity like the per-function maps it merges. Lets a shadow-compare hook
    // elsewhere in the lowering pass (see Lowering.OwnershipShadowCompare.cs) look up an arbitrary
    // expression's freshness fact without first having to determine which function's body it belongs to.
    private readonly Dictionary<Expr, bool> _maExpressionFreshnessAll = new(ReferenceEqualityComparer.Instance);

    // Recording sink for ExpressionFreshness (see RecordExpressionFreshness): non-null only during the
    // dedicated post-fixpoint recording pass for the function currently being (re-)walked in
    // ComputeExpressionFreshness, null (a no-op) during the hot while-changed fixpoint loop in
    // ComputeResultReach. Expr is a C# record (structural equality), so this — like every other
    // Expr-keyed table in this compiler (e.g. Lowering.cs's _inPlaceReuseCallExprs) — must key by
    // reference identity, not structural equality.
    private Dictionary<Expr, bool>? _maExpressionFreshness;

    // Reach multiplicity cap: any count reaching this is folded into the poison flag (internal sharing).
    private const int ReachCap = 2;

    // Marks a path as reaching its root only through a construct this analysis cannot see through (see
    // ReachExposed). No identifier, and no synthetic token segment, contains it.
    private const char ExposedTag = '~';

    // Per-binding synthetic identity token counter (reset at the start of each function's ResultReach
    // pass). Every locally-introduced binding (a `let`/let-result value, a `match` pattern variable) is
    // given a unique synthetic reach token summed into its env reach, so multiplicity is tracked for a
    // *fresh* (non-parameter) heap value exactly as it is for a parameter: embedding the same bound name
    // through two simultaneous heap positions (e.g. `let x = Node(...)(u)(...) in Node(x)(0)(x)`, or
    // `[x, x]`) sums the token to the cap and poisons — the fresh value is internally shared, so not
    // uniquely owned, and its entry copy (which exists precisely to unshare it) must stay. Tokens are
    // stripped from the stored per-function summary (see ComputeResultReach): a count-1 token is a fresh
    // internal cell escaping via a single path (harmless, confined), and a count-2 token has already set
    // poison during the sum. Token keys are prefixed with '#', which no real identifier uses, so they can
    // never collide with a parameter name and never reach IsResultAliasMove (which maps real params only).
    private int _maReachToken;

    // Recursion guard for over-application (closure seeds): OverApplicationReach inlines a
    // callee's body one level to see through a returned closure; a bounded depth caps any chain of
    // nested over-applications (each level poisons past the cap — the sound direction).
    private const int MaxOverAppDepth = 4;
    private int _maOverAppDepth;

    // Nested-rec-return (Map.set-shape) functions: a chain of outer-parameter lambdas whose innermost body
    // is `let recursive go = (given acc -> B) in go`, i.e. the function RETURNS a recursive single-accumulator
    // function. Such a function is registered in _maFuncs with the FULL parameter list (outer params +
    // acc) and body B, so its saturated (outerCount+1)-arg application is analyzable; the inner recursive
    // self-call `go(x)` is resolved to the function's own growing summary (see _maSelfRecursive / CallReach) with
    // the outer params held at identity and the accumulator bound to x. Retains the exact inner recursive
    // binder identity and name, the outer parameter names, and the accumulator parameter name.
    private readonly Dictionary<FuncKey, (FuncKey Recursive, string RecursiveName, List<string> Outer, string Acc)>
        _maNestedRecursive = new();

    // The nested-rec context of the function currently being analyzed by ComputeResultReach (set per pass,
    // null for ordinary functions). Lets CallReach recognize the inner `go(x)` self-call and map it to the
    // enclosing function's summary. Func is the registered (full-param) function's FuncKey.
    private (FuncKey Func, FuncKey Recursive, string RecursiveName, List<string> Outer, string Acc)? _maSelfRecursive;

    /// <summary>
    /// Builds the whole-program call-site census and function tables used by
    /// <see cref="IsParamMoveSafe"/> over the fully desugared program expression (which
    /// contains the stitched stdlib bindings, the user's top-level declarations, and the trailing
    /// expression as one nested let chain). Idempotent.
    /// </summary>
    private void AnalyzeReuseCopyElision(Expr desugaredBody)
    {
        _maFuncs.Clear();
        _maAppliedLambdaKeys.Clear();
        _maSynthesizedLoopKeys.Clear();
        _maValueRhs.Clear();
        _maNameIndex.Clear();
        _maKeyName.Clear();
        _maAffineAppendAliasLets.Clear();
        _maFunctionOrigins.Clear();
        _sourceFunctionOriginsByLambda.Clear();
        ClearHandlerEffectAnalysis();
        _maOriginalBinderByCopy.Clear();
        _maFunctionScopes.Clear();
        _maCallSites.Clear();
        ClearOwnershipDecisionState();
        _maAmbiguous.Clear();
        ClearOwnershipMemoization();
        _maResultReach.Clear();
        _maResultMustReach.Clear();
        _maNestedRecursive.Clear();
        _ownershipSummaries.Clear();
        _maExpressionFreshnessAll.Clear();
        _maInspectOnlyParams.Clear();
        _maBody = desugaredBody;

        RegisterBindings(desugaredBody, enclosingSource: null);

        // Duplicated names remain unavailable through the global compatibility/value indexes. Every
        // lambda-valued binding itself stays registered and is resolved internally through lexical
        // FuncKey scopes.
        foreach (var name in _maAmbiguous)
        {
            _maNameIndex.Remove(name);
            _maValueRhs.Remove(name);
        }

        // Inferred-trait discovery consumes only generalized binding schemes and type hints. It
        // still needs the registered function identities for recursive-group lowering and source
        // origins, but every result below this point controls ownership placement or emitted IR,
        // both of which this pass discards.
        if (_collectInferredTraitElaboration)
        {
            _maAnalyzed = true;
            return;
        }

        Ashes.Frontend.CompilePhaseTiming.Measure("lower.move-analysis.calls", () =>
            CollectCallsAndEscapes(desugaredBody, null, new Dictionary<string, FuncKey>(StringComparer.Ordinal)));
        Ashes.Frontend.CompilePhaseTiming.Measure("lower.move-analysis.handlers", ComputeLiveHandlerEffects);
        Ashes.Frontend.CompilePhaseTiming.Measure("lower.move-analysis.reach", ComputeResultReach);
        Ashes.Frontend.CompilePhaseTiming.Measure("lower.move-analysis.must-reach", ComputeResultMustReach);
        Ashes.Frontend.CompilePhaseTiming.Measure("lower.move-analysis.holds-nothing", ComputeResultHoldsNothingOf);
        Ashes.Frontend.CompilePhaseTiming.Measure("lower.move-analysis.provenance", ComputeFunctionResultProvenanceFixpoint);
        _maAnalyzed = true;
        Ashes.Frontend.CompilePhaseTiming.Measure("lower.move-analysis.inspect-only", ComputeOpenWorldInspectOnlyParams);
        Ashes.Frontend.CompilePhaseTiming.Measure("lower.move-analysis.adoption", ComputeAdoptableParameters);
        Ashes.Frontend.CompilePhaseTiming.Measure("lower.move-analysis.summaries", BuildOwnershipSummaries);
    }

    private void BuildOwnershipSummaries()
    {
        foreach (FuncKey key in _maFuncs.Keys
            .OrderBy(key => _maFunctionOrigins[key].QualifiedName, StringComparer.Ordinal)
            .ThenBy(key => _maFunctionOrigins[key].SourceName, StringComparer.Ordinal)
            .ThenBy(key => _maFunctionOrigins[key].DeclarationOffset))
        {
            var functionName = _maKeyName[key];
            var summary = CreateOwnershipSummary(key, functionName, _maFuncs[key]);
            _ownershipSummaries[key] = summary;

            // Every Expr node is reference-unique across the whole desugared program (each function's
            // body is a distinct subtree), so merging every function's ExpressionFreshness map into one
            // flat table is unambiguous and gives shadow-compare hooks elsewhere in the lowering pass an
            // O(1) lookup that does not require knowing which function currently owns a given node.
            foreach (var (expr, fresh) in summary.ExpressionFreshness)
            {
                _maExpressionFreshnessAll.TryAdd(expr, fresh);
            }
        }
    }

    private void ClearOwnershipMemoization()
    {
        _maMoveSafeMemo.Clear();
        _maInProgress.Clear();
        _maMoveSafetyCycles.Clear();
        ClearResultProvenanceAnalysis();
    }

    private void ClearOwnershipDecisionState()
    {
        _maEscaped.Clear();
        _maCallCensusCauses.Clear();
        _ownershipFactConsumptions.Clear();
        _patternBindingOwnershipDecisions.Clear();
        _maAdoption.Clear();
        _genericAdoptionBindingTypes.Clear();
    }

    private Expr StripOrSelf(Expr value)
    {
        try
        {
            return StripModuleAliasPrefix(
                value,
                (original, rebuilt) => _maOriginalBinderByCopy[rebuilt] = GetCanonicalBinder(original));
        }
        catch (System.NotSupportedException)
        {
            return value;
        }
    }

    /// <summary>
    /// Records every let/letrec binding in the desugared tree: lambda-valued ones as functions
    /// (params + innermost body), all as value RHS (for seed resolution). Flags duplicate names.
    /// </summary>
    private void RegisterBindings(Expr e, SourceFunctionOrigin? enclosingSource)
    {
        switch (e)
        {
            case Expr.Let l:
                RegisterBindings(l, enclosingSource);
                return;
            case Expr.LetRecursive lr:
                RegisterBindings(lr, enclosingSource);
                return;
            case Expr.LetResult lres:
                RegisterBindings(lres, enclosingSource);
                return;
            case RecursiveGroupExpr group:
                RegisterRecursiveGroupBindings(group, enclosingSource);
                return;
            case Expr.Lambda lam:
                RegisterBindings(lam.Body, enclosingSource);
                return;
            case Expr.If i:
                RegisterBindings(i.Cond, enclosingSource);
                RegisterBindings(i.Then, enclosingSource);
                RegisterBindings(i.Else, enclosingSource);
                return;
            case Expr.Match m:
                RegisterBindings(m.Value, enclosingSource);
                foreach (var c in m.Cases)
                {
                    RegisterBindings(c.Body, enclosingSource);
                    if (c.Guard is not null)
                    {
                        RegisterBindings(c.Guard, enclosingSource);
                    }
                }

                return;
            case Expr.Call c:
                RegisterAppliedLambda(c, enclosingSource);
                RegisterBindings(c.Func, enclosingSource);
                RegisterBindings(c.Arg, enclosingSource);
                return;
            default:
                foreach (var child in EnumerateChildren(e))
                {
                    RegisterBindings(child, enclosingSource);
                }

                return;
        }
    }

    private void RegisterAppliedLambda(Expr.Call call, SourceFunctionOrigin? enclosingSource)
    {
        if (StripOrSelf(call.Func) is not Expr.Lambda lambda)
        {
            return;
        }

        var key = new FuncKey(lambda);
        if (_maFuncs.ContainsKey(key))
        {
            return;
        }

        TextSpan span = AstSpans.GetOrDefault(lambda);
        string name = $"$applied@{span.Start}";
        _maFunctionOrigins[key] = CreateSourceFunctionOrigin(name, span, enclosingSource);
        _maFuncs[key] = (CollectLambdaParams(lambda), GetInnermostBody(lambda));
        _maKeyName[key] = name;
        _maAppliedLambdaKeys[lambda] = key;
    }

    private bool IsAppliedLambdaFunction(FuncKey key)
        => _maAppliedLambdaKeys.ContainsValue(key);

    // A dispatch loop the lowering synthesized for a recursive group is summarized for its own placement
    // only: the reports describe the functions the program declares.
    private readonly HashSet<FuncKey> _maSynthesizedLoopKeys = [];

    private bool IsSurfacedFunction(FuncKey key)
        => !IsAppliedLambdaFunction(key) && !_maSynthesizedLoopKeys.Contains(key);

    private void RegisterBindings(Expr.Let let, SourceFunctionOrigin? enclosingSource)
    {
        SourceFunctionOrigin? declared = RegisterOneBinding(
            let,
            let.Name,
            let.Value,
            AstSpans.GetLetNameOrDefault(let),
            enclosingSource);
        RegisterBindings(let.Value, declared ?? enclosingSource);
        RegisterBindings(let.Body, enclosingSource);
    }

    private void RegisterBindings(Expr.LetRecursive let, SourceFunctionOrigin? enclosingSource)
    {
        SourceFunctionOrigin? declared = RegisterOneBinding(
            let,
            let.Name,
            let.Value,
            AstSpans.GetLetRecursiveNameOrDefault(let),
            enclosingSource);
        RegisterBindings(let.Value, declared ?? enclosingSource);
        RegisterBindings(let.Body, enclosingSource);
    }

    private void RegisterBindings(Expr.LetResult let, SourceFunctionOrigin? enclosingSource)
    {
        SourceFunctionOrigin? declared = RegisterOneBinding(
            let,
            let.Name,
            let.Value,
            AstSpans.GetLetResultNameOrDefault(let),
            enclosingSource);
        RegisterBindings(let.Value, declared ?? enclosingSource);
        RegisterBindings(let.Body, enclosingSource);
    }

    private void RegisterRecursiveGroupBindings(
        RecursiveGroupExpr group,
        SourceFunctionOrigin? enclosingSource)
    {
        // A group is one AST node containing several simultaneous bindings. Register every member
        // first so subsequent traversal can seed the complete sibling scope.
        var origins = new SourceFunctionOrigin?[group.Bindings.Count];
        for (int i = 0; i < group.Bindings.Count; i++)
        {
            (string name, Expr value) = group.Bindings[i];
            TextSpan nameSpan = i < group.BindingNameSpans.Count
                ? group.BindingNameSpans[i]
                : AstSpans.GetOrDefault(value);
            origins[i] = RegisterOneBinding(
                GetRecursiveGroupMemberKey(group, i),
                name,
                value,
                nameSpan,
                enclosingSource);
        }

        for (int i = 0; i < group.Bindings.Count; i++)
        {
            RegisterBindings(group.Bindings[i].Value, origins[i] ?? enclosingSource);
        }

        RegisterBindings(group.Body, enclosingSource);
    }

    private SourceFunctionOrigin? RegisterOneBinding(
        Expr binder,
        string name,
        Expr value,
        TextSpan nameSpan,
        SourceFunctionOrigin? enclosingSource)
    {
        return RegisterOneBinding(
            GetCanonicalFuncKey(binder),
            name,
            value,
            nameSpan,
            enclosingSource);
    }

    private SourceFunctionOrigin? RegisterOneBinding(
        FuncKey key,
        string name,
        Expr value,
        TextSpan nameSpan,
        SourceFunctionOrigin? enclosingSource)
    {
        bool duplicate = _maAmbiguous.Contains(name)
            || _maValueRhs.ContainsKey(name)
            || _maNameIndex.ContainsKey(name);
        if (duplicate)
        {
            _maAmbiguous.Add(name);
            _maValueRhs.Remove(name);
            _maNameIndex.Remove(name);
        }

        var stripped = StripOrSelf(value);
        if (!duplicate)
        {
            _maValueRhs[name] = stripped;
        }

        if (stripped is Expr.Lambda lam)
        {
            SourceFunctionOrigin origin = CreateSourceFunctionOrigin(name, nameSpan, enclosingSource);
            _maFunctionOrigins[key] = origin;
            _maFunctionKeyByLambda[lam] = key;
            if (FindInnermostLambdaUnderLets(value) is { } sourceLambda)
            {
                _sourceFunctionOriginsByLambda[sourceLambda] = origin;
            }

            if (TryGetNestedRecursiveReturnShape(
                lam, out var outer, out var accParam, out var recursiveBinder, out var recursiveName, out var innerBody))
            {
                // Register the Map.set-shape with the accumulator as a real trailing parameter and the
                // inner recursive body as the function body, so its full (outer + accumulator) application
                // is analyzable. The inner `go(x)` self-call is resolved in CallReach via _maSelfRecursive.
                var full = new List<string>(outer) { accParam };
                _maFuncs[key] = (full, innerBody);
                _maNestedRecursive[key] = (
                    GetCanonicalFuncKey(recursiveBinder),
                    recursiveName,
                    outer,
                    accParam);
            }
            else
            {
                _maFuncs[key] = (CollectLambdaParams(lam), GetInnermostBody(lam));
            }

            if (!duplicate)
            {
                _maNameIndex[name] = key;
            }

            _maKeyName[key] = name;
            return origin;
        }

        return null;
    }

    private SourceFunctionOrigin CreateSourceFunctionOrigin(
        string compilerName,
        TextSpan nameSpan,
        SourceFunctionOrigin? enclosingSource)
    {
        string sourceName = compilerName;
        string? qualifiedName = null;
        if (enclosingSource is null
            && _functionSourceNames is not null
            && _functionSourceNames.TryGetValue(compilerName, out SourceFunctionName? mapped))
        {
            sourceName = mapped.SourceName;
            qualifiedName = mapped.QualifiedName;
        }
        else if (enclosingSource?.QualifiedName is { } parentQualified)
        {
            qualifiedName = $"{parentQualified}.{compilerName}";
        }

        return new SourceFunctionOrigin(
            sourceName,
            qualifiedName,
            ResolveSourceLocation(nameSpan),
            nameSpan.Start);
    }

    private FuncKey GetCanonicalFuncKey(Expr binder)
    {
        return new FuncKey(GetCanonicalBinder(binder));
    }

    private static FuncKey GetRecursiveGroupMemberKey(RecursiveGroupExpr group, int memberOrdinal)
    {
        return new FuncKey(group, memberOrdinal);
    }

    private Expr GetCanonicalBinder(Expr binder)
    {
        var visited = new HashSet<Expr>(ReferenceEqualityComparer.Instance);
        Expr canonical = binder;
        while (visited.Add(canonical)
            && _maOriginalBinderByCopy.TryGetValue(canonical, out Expr? original))
        {
            canonical = original;
        }

        return canonical;
    }

    /// <summary>
    /// Recognizes the nested-rec-return (Map.set) shape: a chain of outer-parameter lambdas whose innermost
    /// body is <c>let recursive go = (given acc -&gt; B) in go</c> (the letrec binder returned bare, its value a
    /// single-parameter lambda whose own body is not a further lambda). Outputs the outer parameter names,
    /// the accumulator parameter name, the recursive binder name, and the inner body B.
    /// </summary>
    private static bool TryGetNestedRecursiveReturnShape(
        Expr.Lambda lam,
        out List<string> outer,
        out string accParam,
        out Expr.LetRecursive recursiveBinder,
        out string recursiveName,
        out Expr innerBody)
    {
        outer = new List<string>();
        accParam = string.Empty;
        recursiveBinder = null!;
        recursiveName = string.Empty;
        innerBody = lam;
        Expr body = lam;
        while (body is Expr.Lambda inner)
        {
            outer.Add(inner.ParamName);
            body = inner.Body;
        }

        if (body is Expr.LetRecursive { Value: Expr.Lambda recursiveValue, Body: Expr.Var recursiveRef } letRecursive
            && string.Equals(letRecursive.Name, recursiveRef.Name, StringComparison.Ordinal)
            && recursiveValue.Body is not Expr.Lambda)
        {
            accParam = recursiveValue.ParamName;
            recursiveBinder = letRecursive;
            recursiveName = letRecursive.Name;
            innerBody = recursiveValue.Body;
            return true;
        }

        return false;
    }

    private static IEnumerable<Expr> EnumerateChildren(Expr e)
    {
        switch (e)
        {
            case Expr.Add or Expr.Subtract or Expr.Multiply or Expr.Divide or Expr.Modulo
                or Expr.BitwiseAnd or Expr.BitwiseOr or Expr.BitwiseXor
                or Expr.ShiftLeft or Expr.ShiftRight or Expr.BitwiseNot:
                return EnumerateChildrenArithmetic(e);
            case Expr.LogicalNot or Expr.LogicalAnd or Expr.LogicalOr:
                return EnumerateChildrenLogical(e);
            case Expr.GreaterThan or Expr.LessThan or Expr.GreaterOrEqual or Expr.LessOrEqual
                or Expr.Equal or Expr.NotEqual or Expr.ResultPipe or Expr.ResultMapErrorPipe
                or Expr.Cons or Expr.Await:
                return EnumerateChildrenComparisons(e);
            default:
                return EnumerateChildrenAggregates(e);
        }
    }

    private static IEnumerable<Expr> EnumerateChildrenArithmetic(Expr e)
    {
        switch (e)
        {
            case Expr.Add x: yield return x.Left; yield return x.Right; break;
            case Expr.Subtract x: yield return x.Left; yield return x.Right; break;
            case Expr.Multiply x: yield return x.Left; yield return x.Right; break;
            case Expr.Divide x: yield return x.Left; yield return x.Right; break;
            case Expr.Modulo x: yield return x.Left; yield return x.Right; break;
            case Expr.BitwiseAnd x: yield return x.Left; yield return x.Right; break;
            case Expr.BitwiseOr x: yield return x.Left; yield return x.Right; break;
            case Expr.BitwiseXor x: yield return x.Left; yield return x.Right; break;
            case Expr.ShiftLeft x: yield return x.Left; yield return x.Right; break;
            case Expr.ShiftRight x: yield return x.Left; yield return x.Right; break;
            case Expr.BitwiseNot x: yield return x.Operand; break;
            default:
                break;
        }
    }

    private static IEnumerable<Expr> EnumerateChildrenLogical(Expr e)
    {
        switch (e)
        {
            case Expr.LogicalNot x: yield return x.Operand; break;
            case Expr.LogicalAnd x: yield return x.Left; yield return x.Right; break;
            case Expr.LogicalOr x: yield return x.Left; yield return x.Right; break;
            default:
                break;
        }
    }

    private static IEnumerable<Expr> EnumerateChildrenComparisons(Expr e)
    {
        switch (e)
        {
            case Expr.GreaterThan x: yield return x.Left; yield return x.Right; break;
            case Expr.LessThan x: yield return x.Left; yield return x.Right; break;
            case Expr.GreaterOrEqual x: yield return x.Left; yield return x.Right; break;
            case Expr.LessOrEqual x: yield return x.Left; yield return x.Right; break;
            case Expr.Equal x: yield return x.Left; yield return x.Right; break;
            case Expr.NotEqual x: yield return x.Left; yield return x.Right; break;
            case Expr.ResultPipe x: yield return x.Left; yield return x.Right; break;
            case Expr.ResultMapErrorPipe x: yield return x.Left; yield return x.Right; break;
            case Expr.Cons x: yield return x.Head; yield return x.Tail; break;
            case Expr.Await x: yield return x.Task; break;
            default:
                break;
        }
    }

    private static IEnumerable<Expr> EnumerateChildrenAggregates(Expr e)
    {
        switch (e)
        {
            case Expr.TupleLit x:
                foreach (var el in x.Elements) { yield return el; }

                break;
            case Expr.ListLit x:
                foreach (var el in x.Elements) { yield return el; }

                break;
            case Expr.RecordLit x:
                foreach (var (_, fv) in x.Fields) { yield return fv; }

                break;
            case Expr.RecordUpdate x:
                yield return x.Target;
                foreach (var (_, uv) in x.Updates) { yield return uv; }

                break;
            default:
                break;
        }
    }

    /// <summary>
    /// The authoritative reuse-elision predicate: the prologue deep-copy of accumulator parameter
    /// <paramref name="accParam"/> of fold <paramref name="funcName"/> can be safely elided exactly
    /// when the accumulator is a unique parameter of the fold's ownership summary (proven uniquely
    /// owned at every external call site). Read through <see cref="GetOwnershipSummary(string)"/> so the
    /// summary is the single source of truth for the decision. Conservative — false on any uncertainty
    /// (no summary, or the parameter not proven unique).
    /// </summary>
    private bool ReuseAccumulatorIsUnique(
        FuncKey? function,
        string funcName,
        string accParam,
        out ParameterMoveSafetyCause moveSafetyCauses)
    {
        FunctionOwnershipSummary? summary = function is { } key
            ? GetOwnershipSummary(key)
            : GetOwnershipSummary(funcName);
        if (summary is null)
        {
            moveSafetyCauses = ParameterMoveSafetyCause.ConservativeUnknown;
            return false;
        }

        ParameterMoveSafetyProof? proof =
            summary.ParameterMoveSafety.GetValueOrDefault(accParam);
        bool unique = proof?.IsMoveSafe == true;
        moveSafetyCauses =
            proof?.Causes ?? ParameterMoveSafetyCause.ConservativeUnknown;
        RecordOwnershipFactConsumption(
            summary,
            OwnershipDecisionKind.ReuseEntryCopyElision,
            accParam,
            OwnershipDecisionFact.ParameterMoveSafety,
            unique ? OwnershipDecisionFact.ParameterMoveSafety : OwnershipDecisionFact.None,
            unique);
        return unique;
    }

    /// <summary>
    /// The names of every top-level function the ownership analysis registered (empty until the
    /// program has been analysed). Introspection surface for ownership summaries.
    /// </summary>
    internal IReadOnlyCollection<string> AnalyzedFunctionNames =>
        _maAnalyzed
            ? _ownershipSummaries.Keys
                .Where(IsSurfacedFunction)
                .Select(key => _maKeyName[key])
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToList()
            : [];

    /// <summary>
    /// Every retained ownership summary of a source-declared function in stable source order (applied
    /// lambda literals are analysed but not surfaced). Returns an immutable projection rather than
    /// exposing the mutable analysis dictionary or its internal <see cref="FuncKey"/>.
    /// </summary>
    internal IReadOnlyList<FunctionOwnershipSummary> OwnershipSummaries =>
        _maAnalyzed
            ? OrderOwnershipSummaries(_ownershipSummaries
                .Where(entry => IsSurfacedFunction(entry.Key))
                .Select(entry => entry.Value))
                .ToList()
            : [];

    internal IReadOnlyList<OwnershipFactConsumption> OwnershipFactConsumptions =>
        _ownershipFactConsumptions
            .OrderBy(consumption => consumption.Function.QualifiedName, StringComparer.Ordinal)
            .ThenBy(consumption => consumption.Function.DeclarationOffset)
            .ThenBy(consumption => consumption.Decision)
            .ThenBy(consumption => consumption.Parameter, StringComparer.Ordinal)
            .ToList();

    private void RecordOwnershipFactConsumption(
        FunctionOwnershipSummary summary,
        OwnershipDecisionKind decision,
        string? parameter,
        OwnershipDecisionFact evaluatedFacts,
        OwnershipDecisionFact positiveFacts,
        bool outcome)
    {
        _ownershipFactConsumptions.Add(
            new OwnershipFactConsumption(
                summary.Origin,
                decision,
                parameter,
                evaluatedFacts,
                positiveFacts,
                outcome));
    }

    /// <summary>
    /// Returns the materialized <see cref="FunctionOwnershipSummary"/> for a top-level function, or null if
    /// the program has not been analysed or <paramref name="function"/> is not a registered,
    /// fully-visible top-level function. The summary combines the same move-safety and result-reach
    /// fixpoints the reuse path consumes with resource borrow inference and captured values.
    /// </summary>
    internal FunctionOwnershipSummary? GetOwnershipSummary(string function)
    {
        return _maAnalyzed
            && _maNameIndex.TryGetValue(function, out var key)
            ? GetOwnershipSummary(key)
            : null;
    }

    private FunctionOwnershipSummary? GetOwnershipSummary(FuncKey function)
    {
        return _maAnalyzed
            && _ownershipSummaries.TryGetValue(function, out FunctionOwnershipSummary? summary)
                ? summary
                : null;
    }

    // A recursive group's dispatch is synthesized while the group is lowered, after the move analysis
    // ran, so it is registered and summarized on its own: its loop then gets the structural
    // parameter facts an ordinary recursive loop gets from the analysis. Facts that come from the
    // whole-program passes (result reach, call census) are the conservative defaults.
    private FuncKey? RegisterSynthesizedLoopFunction(Expr.Lambda lambda, string name, SourceFunctionOrigin origin, FuncKey enclosingMember)
    {
        if (!_maAnalyzed || _collectInferredTraitElaboration)
        {
            return null;
        }

        var key = new FuncKey(lambda);
        _maFuncs[key] = (CollectLambdaParams(lambda), GetInnermostBody(lambda));
        _maFunctionOrigins[key] = origin;
        _maSynthesizedLoopKeys.Add(key);
        _maKeyName[key] = name;
        var scope = new Dictionary<string, FuncKey>(_maFunctionScopes.GetValueOrDefault(enclosingMember) ?? new Dictionary<string, FuncKey>(), StringComparer.Ordinal)
        {
            [name] = key,
        };
        _maFunctionScopes[key] = scope;
        _ownershipSummaries[key] = CreateOwnershipSummary(key, name, _maFuncs[key]);
        return key;
    }

    private FuncKey? GetRegisteredFunctionKey(Expr binder)
    {
        FuncKey key = GetCanonicalFuncKey(binder);
        return _maFuncs.ContainsKey(key) ? key : null;
    }

    private (
        IReadOnlySet<int> LoopInvariant,
        IReadOnlySet<int> ArenaSelfContainedListRebuild,
        IReadOnlySet<int> FreshClosureRebuild,
        IReadOnlySet<int> BytesProvenanceSafeListRebuild,
        IReadOnlySet<int> AffineConsList,
        IReadOnlySet<int> ConsumedListTail,
        IReadOnlySet<int> BorrowInspectOnly,
        IReadOnlySet<int> AffineSelfAppendOnly) GetTcoParameterOrdinalFacts(FuncKey? function)
        => (
            GetTcoParameterOrdinals(function, TcoSelfCallArgumentShape.UnchangedPassthrough),
            GetTcoParameterOrdinals(function, static facts => facts.ArenaSelfContainedListRebuild),
            GetTcoParameterOrdinals(function, static facts => facts.FreshClosureRebuild),
            GetTcoParameterOrdinals(
                function,
                static facts => facts.BytesProvenanceSafeListRebuild),
            GetTcoParameterOrdinals(function, TcoSelfCallArgumentShape.GrownCons),
            GetTcoParameterOrdinals(function, TcoSelfCallArgumentShape.ConsumedTail),
            GetTcoParameterOrdinals(
                function,
                static facts => facts.UseMode == TcoParamUseMode.BorrowInspectOnly),
            GetTcoParameterOrdinals(
                function,
                static facts => facts.ReuseAffinity == TcoParamReuseAffinity.SelfAppendOnly));

    private IReadOnlyList<PatternBindingOwnershipFact> GetPatternBindingOwnershipFacts(
        FuncKey? function)
    {
        return function is { } key && GetOwnershipSummary(key) is { } summary
            ? summary.PatternBindingOwnership
            : [];
    }

    private IReadOnlySet<int> GetTcoParameterOrdinals(
        FuncKey? function,
        TcoSelfCallArgumentShape shape)
        => GetTcoParameterOrdinals(function, facts => facts.Shape == shape);

    private IReadOnlySet<int> GetTcoParameterOrdinals(
        FuncKey? function,
        Func<TcoParamStructuralFacts, bool> matches)
    {
        HashSet<int> result = [];
        if (function is not { } key || GetOwnershipSummary(key) is not { } summary)
        {
            return result;
        }

        foreach (TcoParamStructuralFacts facts in summary.TcoParamFacts)
        {
            if (matches(facts))
            {
                result.Add(facts.ParameterOrdinal);
            }
        }

        return result;
    }

    private void RegisterOwnershipFunctionLabel(string label, Expr binder)
    {
        if (GetRegisteredFunctionKey(binder) is { } key)
        {
            RegisterOwnershipFunctionLabel(label, key);
        }
    }

    private void RegisterOwnershipFunctionLabel(string label, FuncKey function)
    {
        if (_maFuncs.ContainsKey(function))
        {
            _functionKeyByLabel[label] = function;
        }
    }

    private FunctionOwnershipSummary? GetOwnershipSummaryForLabel(string label)
    {
        if (_functionKeyByLabel.TryGetValue(label, out FuncKey key))
        {
            return GetOwnershipSummary(key);
        }

        return _functionNameByLabel.TryGetValue(label, out string? function)
            ? GetOwnershipSummary(function)
            : null;
    }

    private FunctionOwnershipSummary? GetOwnershipSummaryForCallRoot(Expr root)
    {
        if (StripOrSelf(root) is Expr.Lambda applied
            && _maAppliedLambdaKeys.TryGetValue(applied, out FuncKey appliedKey))
        {
            return GetOwnershipSummary(appliedKey);
        }

        if (TryResolveKnownFunctionLabel(root, out string label)
            && GetOwnershipSummaryForLabel(label) is { } exact)
        {
            return exact;
        }

        if (root is Expr.Var variable && Lookup(variable.Name) is not null)
        {
            return null;
        }

        string? function = root switch
        {
            Expr.Var unboundVariable => unboundVariable.Name,
            Expr.QualifiedVar => ResolveSpecializableCalleeName(root),
            _ => null,
        };
        return function is null ? null : GetOwnershipSummary(function);
    }

    // Collision-aware introspection for focused compiler tests. A bare-name compatibility lookup must
    // remain null when the name is ambiguous; this surface deliberately returns every retained binding
    // so tests can prove their distinct facts without weakening source-name resolution.
    internal IReadOnlyList<FunctionOwnershipSummary> GetOwnershipSummaries(string function)
    {
        return _maAnalyzed
            ? OrderOwnershipSummaries(_ownershipSummaries
                .Where(entry => string.Equals(_maKeyName[entry.Key], function, StringComparison.Ordinal))
                .Select(entry => entry.Value))
                .ToList()
            : [];
    }

    private static IOrderedEnumerable<FunctionOwnershipSummary> OrderOwnershipSummaries(
        IEnumerable<FunctionOwnershipSummary> summaries)
        => summaries
            .OrderBy(summary => summary.Origin.QualifiedName, StringComparer.Ordinal)
            .ThenBy(summary => summary.Origin.SourceName, StringComparer.Ordinal)
            .ThenBy(summary => summary.Origin.DeclarationOffset)
            .ThenBy(
                summary => summary.Origin.DeclarationLocation?.FilePath,
                StringComparer.Ordinal)
            .ThenBy(summary => summary.Origin.DeclarationLocation?.Line)
            .ThenBy(summary => summary.Origin.DeclarationLocation?.Column);

    private bool IsFreshOwnershipResultCall(Expr expression)
    {
        if (expression is not Expr.Call)
        {
            return false;
        }

        var arguments = new List<Expr>();
        Expr root = CollectCallArgs(expression, arguments);
        return GetOwnershipSummaryForCallRoot(root) is { ResultFresh: true } summary
            && arguments.Count == summary.Parameters.Count;
    }

    private FunctionOwnershipSummary CreateOwnershipSummary(
        FuncKey function,
        string functionName,
        (List<string> Params, Expr Body) info)
    {
        (HashSet<string> unique, Dictionary<string, ParameterMoveSafetyProof> moveSafety) =
            CreateParameterMoveSafety(function, info.Params);

        var parameterOwnership = new Dictionary<string, ParameterOwnership>(StringComparer.Ordinal);
        foreach (var param in info.Params)
        {
            parameterOwnership[param] = ParamUsedOnlyAsBorrowRead(info.Body, param)
                ? ParameterOwnership.Borrowed
                : ParameterOwnership.Consumed;
        }

        var bound = new HashSet<string>(info.Params, StringComparer.Ordinal);
        var captures = FreeVars(info.Body, bound)
            .Where(name => _maValueRhs.ContainsKey(name) && !_maNameIndex.ContainsKey(name))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();

        ResultReachState resultReach = _maResultReach.TryGetValue(function, out ResultReachState reach)
            ? reach
            : ReachPoisoned(ResultReachCause.ConservativeUnknown);
        var callCensus = new FunctionCallCensus(
            _maCallSites.GetValueOrDefault(function)?.Count ?? 0,
            _maCallCensusCauses.GetValueOrDefault(function));

        var expressionFreshness = ComputeExpressionFreshness(function, info);
        ResolvedFunctionResultProvenance resolvedProvenance = ResolveFunctionResultProvenance(function);
        string? forwardName = resolvedProvenance.ForwardsTo is { } forward
            && _maKeyName.TryGetValue(forward, out string? targetName)
                ? targetName
                : null;
        var provenance = new FunctionResultProvenance(
            resolvedProvenance.RcEligible,
            forwardName,
            resolvedProvenance.BytesProvenance);
        var tcoParamFacts = ComputeTcoParamFacts(function, info, expressionFreshness);
        IReadOnlyList<PatternBindingOwnershipFact> patternBindingOwnership =
            ComputePatternBindingOwnership(function, info);

        return new FunctionOwnershipSummary(
            functionName,
            _maFunctionOrigins[function],
            info.Params.ToList(),
            parameterOwnership,
            unique,
            callCensus,
            moveSafety,
            captures,
            BuildResultReachFacts(resultReach, _maSharedRoots.GetValueOrDefault(function)),
            expressionFreshness,
            _maFunctionsMayExecuteUnderLiveHandlerPost.Contains(function),
            provenance,
            tcoParamFacts,
            patternBindingOwnership)
        {
            AdoptableParameters = GetAdoptableParameterFacts(function, info.Params),
        };
    }

    // Splits the converged reach into the published contract: the may-alias set and the whole reach it
    // has always carried, built from the paths this analysis could follow, and separately what was
    // exposed to a construct it could not follow. Keeping the two apart is what lets the exposure
    // record answer a question of its own without moving any answer that was already there.
    private static FunctionResultReachFacts BuildResultReachFacts(ResultReachState reach, HashSet<string>? sharedRoots)
    {
        var parameterReach = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach ((string root, int multiplicity) in reach.Counts)
        {
            if (!IsExposedRoot(root))
            {
                parameterReach[root] = multiplicity;
            }
        }

        var whole = new HashSet<string>(StringComparer.Ordinal);
        var exposedWhole = new HashSet<string>(StringComparer.Ordinal);
        foreach (string root in reach.WholeRoots)
        {
            if (IsExposedRoot(root))
            {
                exposedWhole.Add(UntagRoot(root));
            }
            else
            {
                whole.Add(root);
            }
        }

        var spine = new HashSet<string>(StringComparer.Ordinal);
        foreach (string root in reach.Counts.Keys)
        {
            if (reach.HoldsSpineOf(root))
            {
                spine.Add(UntagRoot(root));
            }
        }

        var deep = new HashSet<string>(StringComparer.Ordinal);
        foreach (string root in reach.Counts.Keys)
        {
            if (reach.HoldsPartsBelowElementsOf(root))
            {
                deep.Add(UntagRoot(root));
            }
        }

        return new FunctionResultReachFacts(parameterReach, reach.Causes, whole, exposedWhole, spine, deep, sharedRoots is null ? null : new HashSet<string>(sharedRoots, StringComparer.Ordinal));
    }

    private (
        HashSet<string> Unique,
        Dictionary<string, ParameterMoveSafetyProof> Proofs)
        CreateParameterMoveSafety(FuncKey function, IReadOnlyList<string> parameters)
    {
        var unique = new HashSet<string>(StringComparer.Ordinal);
        var proofs = new Dictionary<string, ParameterMoveSafetyProof>(StringComparer.Ordinal);
        foreach (string parameter in parameters)
        {
            bool isMoveSafe = IsParamMoveSafe(function, parameter);
            if (isMoveSafe)
            {
                unique.Add(parameter);
            }

            proofs[parameter] = new ParameterMoveSafetyProof(
                isMoveSafe,
                isMoveSafe
                    ? ParameterMoveSafetyCause.None
                    : ExplainParameterMoveSafetyFailure(function, parameter));
        }

        return (unique, proofs);
    }

    // Mutable accumulator threaded through TcoParamFactsWalk*/ComputeTcoParamFacts: Observed[i]
    // narrows from "unclassified" to one shape, or locks into Mixed the first time two self-call
    // sites at the same position disagree. The three orthogonal booleans are ANDed across those exact
    // edges. SawSelfCall distinguishes "no self-call found at all" (an empty result) from
    // "self-calls found, every position landed on Mixed."
    private sealed class TcoParamFactsState
    {
        // The values of let bindings of a parameter whose name the let body reads other than as a
        // self-call argument: such a binding is not resolved to the parameter it aliases.
        public HashSet<Expr> StoredParameterAliasValues { get; } = new(ReferenceEqualityComparer.Instance);

        // In a match arm over a let-bound tuple literal: the element each tuple pattern binder names.
        public IReadOnlyDictionary<string, Expr> TuplePatternElementValues { get; set; } = new Dictionary<string, Expr>(StringComparer.Ordinal);

        // The parameters that count: numbers, which no list's cell can lose with a predecessor.
        public HashSet<int> Counters { get; } = [];

        public required TcoSelfCallArgumentShape?[] Observed { get; init; }
        public required bool?[] ArenaSelfContainedListRebuild { get; init; }
        public required bool?[] FreshOrHandedOnListRebuild { get; init; }
        public required bool?[] FreshClosureRebuild { get; init; }

        // The parameter ordinals a closure literal passed at each position captures.
        public Dictionary<int, HashSet<int>> FreshClosureCapturedParameters { get; } = [];
        public required bool?[] BytesProvenanceSafeListRebuild { get; init; }
        public required bool?[] AccumulatorEdges { get; init; }
        public required bool[] AnyRebuildEdge { get; init; }
        public required bool?[] ChoiceAccumulatorEdges { get; init; }
        public required bool[] AnyChoiceEdge { get; init; }
        public required bool?[] WalkOrRefillEdges { get; init; }
        public required bool[] AnyWalkEdge { get; init; }
        public required bool[] AnyRefillEdge { get; init; }
        public required bool[] AnyPushEdge { get; init; }
        public required bool?[] HandedOnOrGrownEdges { get; init; }
        public required bool?[] ConsedTailEdges { get; init; }
        public required bool[] AnyConsedTailEdge { get; init; }
        public required bool?[] InnerTailEdges { get; init; }
        public required bool[] AnyInnerTailEdge { get; init; }
        public required TcoSelfCallArgumentShape?[] ObservedBesideResets { get; init; }
        public required bool[] AnyResetSite { get; init; }
        public required string SelfName { get; init; }
        public bool SawSelfCall { get; set; }

        // The names a `match` arm in scope bound out of a call's result, the scrutinee: parts of a
        // value this iteration received, as a call's result itself is.
        public HashSet<string> CallResultParts { get; } = new(StringComparer.Ordinal);

        // The consumed tails a `match` arm in scope bound out of a tuple scrutinee built from the
        // parameters, which matches on a counted copy of an arena-placed list.
        public HashSet<string> TupleScrutineeTails { get; } = new(StringComparer.Ordinal);

        // The tails a `match` arm in scope bound out of the head of a list parameter's first cell
        // (`(x :: xs) :: rest`): retained for the arm like the parameter's own consumed tail.
        public HashSet<string> InnerListTails { get; } = new(StringComparer.Ordinal);

        // The binders a `match` arm in scope bound to a whole parameter at its own position in a tuple
        // scrutinee built from the parameters (`match (items, spare) with | (_, s)`), by ordinal.
        public Dictionary<string, int> OwnTupleBinders { get; } = new(StringComparer.Ordinal);

        public static TcoParamFactsState ForParameters(int count, string selfName)
            => new()
            {
                Observed = new TcoSelfCallArgumentShape?[count],
                ArenaSelfContainedListRebuild = new bool?[count],
                FreshOrHandedOnListRebuild = new bool?[count],
                FreshClosureRebuild = new bool?[count],
                BytesProvenanceSafeListRebuild = new bool?[count],
                AccumulatorEdges = new bool?[count],
                AnyRebuildEdge = new bool[count],
                ChoiceAccumulatorEdges = new bool?[count],
                AnyChoiceEdge = new bool[count],
                WalkOrRefillEdges = new bool?[count],
                AnyWalkEdge = new bool[count],
                AnyRefillEdge = new bool[count],
                AnyPushEdge = new bool[count],
                HandedOnOrGrownEdges = new bool?[count],
                ConsedTailEdges = new bool?[count],
                InnerTailEdges = new bool?[count],
                AnyInnerTailEdge = new bool[count],
                AnyConsedTailEdge = new bool[count],
                ObservedBesideResets = new TcoSelfCallArgumentShape?[count],
                AnyResetSite = new bool[count],
                SelfName = selfName,
            };
    }

    /// <summary>
    /// Classifies every parameter of <paramref name="function"/> that some self-recursive call site
    /// supplies an argument for, into the <see cref="TcoSelfCallArgumentShape"/> that argument's
    /// reference-ownership shape takes plus independently aggregated arena-self-contained-list,
    /// direct-closure-rebuild, and Bytes-provenance-safe-list facts across ALL such call sites. The
    /// shape is re-derived from this
    /// same fixpoint's already-computed <paramref name="expressionFreshness"/> map. Arena
    /// self-containment uses the narrower reset-boundary predicate, while closure construction stays
    /// separate because a new closure may capture an input reference and therefore is not reference
    /// fresh. A
    /// parameter with no self-recursive call site to classify from (an ordinary non-recursive
    /// function, or a parameter never itself threaded through the self-call) gets no entry at all —
    /// absence, not <see cref="TcoSelfCallArgumentShape.Mixed"/>, is "never asked."
    /// </summary>
    private IReadOnlyList<TcoParamStructuralFacts> ComputeTcoParamFacts(
        FuncKey function,
        (List<string> Params, Expr Body) info,
        IReadOnlyDictionary<Expr, bool> expressionFreshness)
    {
        var paramNames = info.Params;
        TcoParamFactsState state = TcoParamFactsState.ForParameters(paramNames.Count, _maKeyName[function]);
        state.Counters.UnionWith(LoopCounters(_maKeyName[function], paramNames, info.Body));

        // Use the same body-entry scope recorded by call census. It contains this binding's own name
        // only for recursive definitions; a plain local function whose body refers to an outer
        // same-named function must not be mistaken for self-recursion.
        IReadOnlyDictionary<string, FuncKey> scope = _maFunctionScopes.GetValueOrDefault(function)
            ?? new Dictionary<string, FuncKey>(StringComparer.Ordinal);
        TcoParamFactsWalk(
            info.Body,
            new Dictionary<string, int>(StringComparer.Ordinal),
            function,
            scope,
            CreateTcoParameterScope(paramNames),
            paramNames,
            expressionFreshness,
            new Dictionary<string, Expr>(StringComparer.Ordinal),
            state);

        var result = new List<TcoParamStructuralFacts>(paramNames.Count);
        if (!state.SawSelfCall)
        {
            return result;
        }

        IReadOnlySet<int> affineSelfAppendOnly =
            ComputeAffineSelfAppendOrdinals(function, info);
        for (int i = 0; i < paramNames.Count; i++)
        {
            if (EffectiveTcoShape(state, i) is { } shape)
            {
                result.Add(new TcoParamStructuralFacts(
                    i,
                    paramNames[i],
                    shape,
                    state.ArenaSelfContainedListRebuild[i] == true,
                    state.FreshClosureRebuild[i] == true && !DeclinesChainedFreshClosure(function, state, i),
                    state.BytesProvenanceSafeListRebuild[i] == true,
                    shape == TcoSelfCallArgumentShape.ConsumedTail
                        && BorrowInspectOnly(function, info, i)
                            ? TcoParamUseMode.BorrowInspectOnly
                            : TcoParamUseMode.GeneralOrUnknown,
                    affineSelfAppendOnly.Contains(i)
                        ? TcoParamReuseAffinity.SelfAppendOnly
                        : TcoParamReuseAffinity.GeneralOrUnknown,
                    state.AccumulatorEdges[i] == true && state.AnyRebuildEdge[i],
                    IsChoiceAccumulatorRebuild(state, i, shape),
                    state.WalkOrRefillEdges[i] == true
                        && (((state.AnyWalkEdge[i] || RefillOnlyListsEnabled) && state.AnyRefillEdge[i])
                            || (state.AnyWalkEdge[i] && state.AnyPushEdge[i])),
                    (state.FreshOrHandedOnListRebuild[i] == true && state.AnyRebuildEdge[i])
                        || (state.InnerTailEdges[i] == true && state.AnyInnerTailEdge[i])));
            }
        }

        return result;
    }

    // Every self-call at this position hands on the parameter, conses onto it or starts it afresh, and
    // one makes the choice; or every self-call hands on the parameter's consumed tail or a cons onto
    // it, and one conses.
    private static bool IsChoiceAccumulatorRebuild(TcoParamFactsState state, int ordinal, TcoSelfCallArgumentShape shape)
        => (state.ChoiceAccumulatorEdges[ordinal] == true
                && (state.AnyChoiceEdge[ordinal]
                    || (shape == TcoSelfCallArgumentShape.Mixed && state.HandedOnOrGrownEdges[ordinal] == true)))
            || (state.ConsedTailEdges[ordinal] == true && state.AnyConsedTailEdge[ordinal]);

    private sealed class AffineSelfAppendState
    {
        public required FuncKey Function { get; init; }
        public required string SelfName { get; init; }
        public required int ParamCount { get; init; }
        public required HashSet<int> Candidates { get; init; }
        public bool SawSelfCall { get; set; }

        // A single-use `let acc2 = acc + rhs in ...` binding aliases the candidate parameter's affine
        // append: `acc2` in the body resolves to `acc`'s ordinal so its use as the affine self-call
        // argument is recognized and any stray use still disqualifies. Scoped to the body walk.
        public Dictionary<string, int> AppendAliases { get; } = new(StringComparer.Ordinal);

        // Every alias `let` whose body continues the loop, keyed by the candidate ordinal it aliases.
        // Only these bindings may be lowered as in-place appends: a `let path = acc + rhs in ...` on an
        // exit-only path is never vetted (its uses are unrestricted), so growing the reservation there
        // would consume an accumulator the loop exit still releases.
        public Dictionary<Expr.Let, int> AliasLets { get; } = new(ReferenceEqualityComparer.Instance);
    }

    // Resolves a name to its affine-self-append candidate ordinal: a TCO parameter directly, or a
    // single-use `let`-bound alias of one (see AffineSelfAppendWalkLet).
    private static bool TryResolveAffineSelfAppendOrdinal(
        string name,
        IReadOnlyDictionary<string, int> parameterScope,
        AffineSelfAppendState state,
        out int ordinal)
    {
        if (parameterScope.TryGetValue(name, out ordinal))
        {
            return true;
        }

        return state.AppendAliases.TryGetValue(name, out ordinal);
    }

    /// <summary>
    /// Proves which parameters are affine across every loop-continuing path: each is consumed at
    /// most once, only as the leftmost leaf of the addition chain producing its own argument to an
    /// exact lexical self-call, or passed through unchanged. Exit-path uses are unrestricted because
    /// no later loop iteration can observe a mutated reservation.
    /// </summary>
    private IReadOnlySet<int> ComputeAffineSelfAppendOrdinals(
        FuncKey function,
        (List<string> Params, Expr Body) info)
    {
        IReadOnlyDictionary<string, int> parameterScope = CreateTcoParameterScope(info.Params);
        if (!_maFunctionScopes.TryGetValue(
            function,
            out IReadOnlyDictionary<string, FuncKey>? functionScope))
        {
            return new HashSet<int>();
        }

        var state = new AffineSelfAppendState
        {
            Function = function,
            SelfName = _maKeyName[function],
            ParamCount = info.Params.Count,
            Candidates = new HashSet<int>(parameterScope.Values),
        };
        AffineSelfAppendWalk(
            info.Body,
            new HashSet<string>(StringComparer.Ordinal),
            functionScope,
            parameterScope,
            state);
        if (!state.SawSelfCall)
        {
            return new HashSet<int>();
        }

        var vettedAliasLets = new HashSet<Expr.Let>(ReferenceEqualityComparer.Instance);
        foreach ((Expr.Let aliasLet, int ordinal) in state.AliasLets)
        {
            if (state.Candidates.Contains(ordinal) && GetCanonicalBinder(aliasLet) is Expr.Let original)
            {
                vettedAliasLets.Add(original);
            }
        }

        _maAffineAppendAliasLets[function] = vettedAliasLets;
        return state.Candidates;
    }

    // True when lowering may grow the accumulator's reservation in place at this `let`: the affine
    // analysis vetted it as a single-use alias feeding an exact self-call of the function being lowered.
    private bool IsVettedAffineAppendAliasLet(FuncKey? function, Expr.Let let)
        => function is { } key
            && _maAffineAppendAliasLets.TryGetValue(key, out HashSet<Expr.Let>? aliasLets)
            && aliasLets.Contains(let);

    // Returns whether the subtree contains an exact tail self-call. Uses on an exit-only path are
    // unrestricted; conditions, scrutinees, guards, and bindings are checked only when a descendant
    // continues the loop.
    private bool AffineSelfAppendWalk(
        Expr expression,
        HashSet<string> shadowed,
        IReadOnlyDictionary<string, FuncKey> functionScope,
        IReadOnlyDictionary<string, int> parameterScope,
        AffineSelfAppendState state)
    {
        switch (expression)
        {
            case Expr.If conditional:
                bool thenContinues = AffineSelfAppendWalk(
                    conditional.Then, shadowed, functionScope, parameterScope, state);
                bool elseContinues = AffineSelfAppendWalk(
                    conditional.Else, shadowed, functionScope, parameterScope, state);
                if (thenContinues || elseContinues)
                {
                    DisqualifyAffineSelfAppendMentions(
                        conditional.Cond, shadowed, parameterScope, state);
                }

                return thenContinues || elseContinues;
            case Expr.Match match:
                return AffineSelfAppendWalkMatch(
                    match, shadowed, functionScope, parameterScope, state);
            case Expr.Let let:
                return AffineSelfAppendWalkLet(
                    let, shadowed, functionScope, parameterScope, state);
            case Expr.LetResult letResult:
                return AffineSelfAppendWalkLetResult(
                    letResult, shadowed, functionScope, parameterScope, state);
            case Expr.LetRecursive letRecursive:
                return AffineSelfAppendWalkLetRecursive(
                    letRecursive, shadowed, functionScope, parameterScope, state);
            case Expr.Call:
                return AffineSelfAppendWalkCall(
                    expression, shadowed, functionScope, parameterScope, state);
            default:
                return false;
        }
    }

    private bool AffineSelfAppendWalkMatch(
        Expr.Match match,
        HashSet<string> shadowed,
        IReadOnlyDictionary<string, FuncKey> functionScope,
        IReadOnlyDictionary<string, int> parameterScope,
        AffineSelfAppendState state)
    {
        bool anyContinues = false;
        foreach (MatchCase matchCase in match.Cases)
        {
            var binders = new HashSet<string>(StringComparer.Ordinal);
            CollectPatternBinders(matchCase.Pattern, binders);
            var armShadowed = new HashSet<string>(shadowed, StringComparer.Ordinal);
            armShadowed.UnionWith(binders);
            bool caseContinues = AffineSelfAppendWalk(
                matchCase.Body,
                armShadowed,
                RemoveFuncNames(functionScope, binders),
                RemoveTcoParameterNames(parameterScope, binders),
                state);
            if (caseContinues && matchCase.Guard is not null)
            {
                DisqualifyAffineSelfAppendMentions(
                    matchCase.Guard, armShadowed, parameterScope, state);
            }

            anyContinues |= caseContinues;
        }

        if (anyContinues)
        {
            DisqualifyAffineSelfAppendMentions(
                match.Value, shadowed, parameterScope, state);
        }

        return anyContinues;
    }

    private bool AffineSelfAppendWalkLet(
        Expr.Let let,
        HashSet<string> shadowed,
        IReadOnlyDictionary<string, FuncKey> functionScope,
        IReadOnlyDictionary<string, int> parameterScope,
        AffineSelfAppendState state)
    {
        // `let acc2 = acc + rhs in <body>` where `acc` is a live candidate, the append is its own
        // affine leftmost-leaf append, and `acc2` is used exactly once in the body: treat `acc2` as an
        // alias of `acc`'s ordinal for the body walk so its single use as the self-call argument is
        // recognized (and any other use still disqualifies). Single-use is what makes the later
        // in-place lowering sound, so the analysis mirrors that exact eligibility here.
        if (TryGetAffineAppendAliasOrdinal(let.Value, shadowed, parameterScope, state, out int aliasOrdinal)
            && CountFreeAffineAliasUses(let.Body, let.Name) == 1)
        {
            bool aliasReplaced = state.AppendAliases.TryGetValue(let.Name, out int previousAlias);
            state.AppendAliases[let.Name] = aliasOrdinal;
            bool aliasBodyContinues = AffineSelfAppendWalk(
                let.Body,
                shadowed,
                ExtendTcoFuncScope(functionScope, let, let.Name, let.Value),
                RemoveTcoParameterNames(parameterScope, [let.Name]),
                state);
            if (aliasReplaced)
            {
                state.AppendAliases[let.Name] = previousAlias;
            }
            else
            {
                state.AppendAliases.Remove(let.Name);
            }

            if (aliasBodyContinues)
            {
                state.AliasLets[let] = aliasOrdinal;
            }

            // The append IS the candidate's affine own-append; do not disqualify it.
            return aliasBodyContinues;
        }

        HashSet<string> bodyShadowed = SetAffineSelfAppendShadow(shadowed, let.Name);
        bool bodyContinues = AffineSelfAppendWalk(
            let.Body,
            bodyShadowed,
            ExtendTcoFuncScope(functionScope, let, let.Name, let.Value),
            RemoveTcoParameterNames(parameterScope, [let.Name]),
            state);
        if (bodyContinues)
        {
            DisqualifyAffineSelfAppendMentions(
                let.Value, shadowed, parameterScope, state);
        }

        return bodyContinues;
    }

    // The single candidate ordinal whose affine leftmost-leaf append `value` is (`acc + rhs`, no other
    // reference to `acc` in the chain), or false. `acc` may itself be a parameter or an already-
    // registered single-use alias, so nested `let` appends chain naturally.
    private bool TryGetAffineAppendAliasOrdinal(
        Expr value,
        HashSet<string> shadowed,
        IReadOnlyDictionary<string, int> parameterScope,
        AffineSelfAppendState state,
        out int ordinal)
    {
        ordinal = -1;
        if (value is not Expr.Add)
        {
            return false;
        }

        Expr chain = value;
        while (chain is Expr.Add addition)
        {
            chain = addition.Left;
        }

        if (chain is not Expr.Var leaf
            || shadowed.Contains(leaf.Name)
            || !TryResolveAffineSelfAppendOrdinal(leaf.Name, parameterScope, state, out int candidate)
            || !state.Candidates.Contains(candidate)
            || !IsAffineSelfAppendOwnArgument(value, shadowed, parameterScope, state, candidate))
        {
            return false;
        }

        ordinal = candidate;
        return true;
    }

    // Free-occurrence count of `name`, stopping descent where `name` is rebound; saturates at 2 (the
    // only distinction the single-use gate needs). Fails safe: any node shape not explicitly walked
    // counts as 2 (decline) rather than being skipped, so a real use can never be under-counted before
    // `name` is treated as a single-use in-place accumulator. Used only for that eligibility gate.
    private int CountFreeAffineAliasUses(Expr expression, string name)
    {
        switch (expression)
        {
            case Expr.IntLit or Expr.UIntLit or Expr.BigIntLit or Expr.FloatLit
                or Expr.StrLit or Expr.RuneLit or Expr.BoolLit or Expr.QualifiedVar:
                return 0;
            case Expr.Var v:
                return string.Equals(v.Name, name, StringComparison.Ordinal) ? 1 : 0;
            case Expr.Add a:
                return SaturateAdd(CountFreeAffineAliasUses(a.Left, name), CountFreeAffineAliasUses(a.Right, name));
            case Expr.Subtract s:
                return SaturateAdd(CountFreeAffineAliasUses(s.Left, name), CountFreeAffineAliasUses(s.Right, name));
            case Expr.Multiply m:
                return SaturateAdd(CountFreeAffineAliasUses(m.Left, name), CountFreeAffineAliasUses(m.Right, name));
            case Expr.Divide d:
                return SaturateAdd(CountFreeAffineAliasUses(d.Left, name), CountFreeAffineAliasUses(d.Right, name));
            case Expr.Modulo mo:
                return SaturateAdd(CountFreeAffineAliasUses(mo.Left, name), CountFreeAffineAliasUses(mo.Right, name));
            case Expr.Call c:
                return SaturateAdd(CountFreeAffineAliasUses(c.Func, name), CountFreeAffineAliasUses(c.Arg, name));
            case Expr.If iff:
                return SaturateAdd(
                    CountFreeAffineAliasUses(iff.Cond, name),
                    SaturateAdd(CountFreeAffineAliasUses(iff.Then, name), CountFreeAffineAliasUses(iff.Else, name)));
            case Expr.Let l:
                int letValue = CountFreeAffineAliasUses(l.Value, name);
                // A rebinding of `name` shadows it in the body; our occurrences there are none.
                int letBody = string.Equals(l.Name, name, StringComparison.Ordinal)
                    ? 0
                    : CountFreeAffineAliasUses(l.Body, name);
                return SaturateAdd(letValue, letBody);
            case Expr.Match match:
                return CountFreeAffineAliasUsesMatch(match, name);
            default:
                return 2;
        }
    }

    private static int SaturateAdd(int left, int right) => left + right >= 2 ? 2 : left + right;

    private int CountFreeAffineAliasUsesMatch(Expr.Match match, string name)
    {
        int total = CountFreeAffineAliasUses(match.Value, name);
        foreach (MatchCase matchCase in match.Cases)
        {
            var binders = new HashSet<string>(StringComparer.Ordinal);
            CollectPatternBinders(matchCase.Pattern, binders);
            if (binders.Contains(name))
            {
                // `name` is rebound by this arm's pattern; it is not free in the arm.
                continue;
            }

            if (matchCase.Guard is not null)
            {
                total = SaturateAdd(total, CountFreeAffineAliasUses(matchCase.Guard, name));
            }

            total = SaturateAdd(total, CountFreeAffineAliasUses(matchCase.Body, name));
            if (total >= 2)
            {
                break;
            }
        }

        return total;
    }

    private bool AffineSelfAppendWalkLetResult(
        Expr.LetResult letResult,
        HashSet<string> shadowed,
        IReadOnlyDictionary<string, FuncKey> functionScope,
        IReadOnlyDictionary<string, int> parameterScope,
        AffineSelfAppendState state)
    {
        bool bodyContinues = AffineSelfAppendWalk(
            letResult.Body,
            SetAffineSelfAppendShadow(shadowed, letResult.Name),
            ExtendFuncScope(functionScope, letResult, letResult.Name),
            RemoveTcoParameterNames(parameterScope, [letResult.Name]),
            state);
        if (bodyContinues)
        {
            DisqualifyAffineSelfAppendMentions(
                letResult.Value, shadowed, parameterScope, state);
        }

        return bodyContinues;
    }

    private bool AffineSelfAppendWalkLetRecursive(
        Expr.LetRecursive letRecursive,
        HashSet<string> shadowed,
        IReadOnlyDictionary<string, FuncKey> functionScope,
        IReadOnlyDictionary<string, int> parameterScope,
        AffineSelfAppendState state)
    {
        HashSet<string> bodyShadowed = SetAffineSelfAppendShadow(shadowed, letRecursive.Name);
        IReadOnlyDictionary<string, FuncKey> bodyFunctionScope =
            ExtendFuncScope(functionScope, letRecursive, letRecursive.Name);
        IReadOnlyDictionary<string, int> bodyParameterScope =
            RemoveTcoParameterNames(parameterScope, [letRecursive.Name]);
        bool bodyContinues = AffineSelfAppendWalk(
            letRecursive.Body,
            bodyShadowed,
            bodyFunctionScope,
            bodyParameterScope,
            state);
        if (bodyContinues)
        {
            DisqualifyAffineSelfAppendMentions(
                letRecursive.Value, bodyShadowed, bodyParameterScope, state);
        }

        return bodyContinues;
    }

    private bool AffineSelfAppendWalkCall(
        Expr expression,
        HashSet<string> shadowed,
        IReadOnlyDictionary<string, FuncKey> functionScope,
        IReadOnlyDictionary<string, int> parameterScope,
        AffineSelfAppendState state)
    {
        var arguments = new List<Expr>();
        Expr root = CollectCallArgs(expression, arguments);
        if (root is not Expr.Var callee
            || !string.Equals(callee.Name, state.SelfName, StringComparison.Ordinal)
            || !functionScope.TryGetValue(callee.Name, out FuncKey calleeKey)
            || !calleeKey.Equals(state.Function)
            || arguments.Count != state.ParamCount)
        {
            return false;
        }

        state.SawSelfCall = true;
        for (int argumentIndex = 0; argumentIndex < arguments.Count; argumentIndex++)
        {
            foreach (int candidate in state.Candidates.ToArray())
            {
                if (argumentIndex == candidate
                    && IsAffineSelfAppendOwnArgument(
                        arguments[argumentIndex], shadowed, parameterScope, state, candidate))
                {
                    continue;
                }

                DisqualifyAffineSelfAppendMentions(
                    arguments[argumentIndex],
                    shadowed,
                    parameterScope,
                    state,
                    candidate);
            }
        }

        return true;
    }

    private bool IsAffineSelfAppendOwnArgument(
        Expr argument,
        HashSet<string> shadowed,
        IReadOnlyDictionary<string, int> parameterScope,
        AffineSelfAppendState state,
        int candidate)
    {
        Expr chain = argument;
        while (chain is Expr.Add addition)
        {
            if (ReferencesAffineSelfAppendCandidate(
                addition.Right, shadowed, parameterScope, state, candidate))
            {
                return false;
            }

            chain = addition.Left;
        }

        return chain is Expr.Var variable
            && !shadowed.Contains(variable.Name)
            && TryResolveAffineSelfAppendOrdinal(variable.Name, parameterScope, state, out int ordinal)
            && ordinal == candidate;
    }

    private void DisqualifyAffineSelfAppendMentions(
        Expr expression,
        HashSet<string> shadowed,
        IReadOnlyDictionary<string, int> parameterScope,
        AffineSelfAppendState state,
        int? onlyCandidate = null)
    {
        foreach (string name in FreeVars(expression, shadowed))
        {
            if (TryResolveAffineSelfAppendOrdinal(name, parameterScope, state, out int ordinal)
                && (onlyCandidate is null || onlyCandidate == ordinal))
            {
                state.Candidates.Remove(ordinal);
            }
        }
    }

    private bool ReferencesAffineSelfAppendCandidate(
        Expr expression,
        HashSet<string> shadowed,
        IReadOnlyDictionary<string, int> parameterScope,
        AffineSelfAppendState state,
        int candidate)
    {
        foreach (string name in FreeVars(expression, shadowed))
        {
            if (TryResolveAffineSelfAppendOrdinal(name, parameterScope, state, out int ordinal)
                && ordinal == candidate)
            {
                return true;
            }
        }

        return false;
    }

    private static HashSet<string> SetAffineSelfAppendShadow(
        HashSet<string> shadowed,
        string name)
        => new(shadowed, StringComparer.Ordinal) { name };

    private enum BorrowInspectTaint
    {
        Tail,
        Head,
    }

    private readonly record struct BorrowInspectContext(
        FuncKey SelfFunction,
        string SelfName,
        int ParamCount,
        int ParamIndex);

    /// <summary>
    /// Proves that one consumed-tail parameter and every head/tail reference structurally derived
    /// from it are used only for inspection or transferred to the same parameter of an exact
    /// lexical self-call. The live taint environment is lexical: crossing a let or pattern binder
    /// replaces the source name's prior meaning, so same-named bindings cannot inherit ownership
    /// from an unrelated parameter or extracted value.
    /// </summary>
    /// <summary>
    /// Open-world extension of the inspect-only proof: unlike <see cref="ComputeTcoParamFacts"/>'s
    /// gate (which only ever asks about a parameter consumed at a function's OWN tail self-call),
    /// this asks the same question — does BorrowInspectOnly prove this parameter is only ever
    /// inspected — for EVERY parameter of EVERY registered function, so a hand-off to a
    /// plain statically-resolved sibling function (not just a self-call) can also be proven safe. A
    /// monotone least fixpoint: <see cref="_maInspectOnlyParams"/> starts empty (every function's first
    /// pass sees an unrecognized-callee hand-off fail exactly as it does today), and each further pass
    /// lets <see cref="BorrowInspectCall"/> treat a hand-off to a callee ALREADY proven inspect-only in
    /// the previous pass as satisfied — so a chain of self-contained helpers (A hands to B, B hands to
    /// C, C is self-contained) converges over several passes, while a genuine cycle (A needs B, B needs
    /// A) never does, since neither side is ever in the table when the other is checked. Bounded by the
    /// finite (function, parameter) domain, so termination is guaranteed by construction (same argument
    /// as every other <see cref="WholeProgramFixpoint"/> user in this compiler).
    /// </summary>
    private void ComputeOpenWorldInspectOnlyParams()
    {
        foreach (FuncKey key in _maFuncs.Keys)
        {
            _maInspectOnlyParams[key] = [];
        }

        WholeProgramFixpoint.RunToFixpoint(() =>
        {
            bool changed = false;
            foreach ((FuncKey key, (List<string> Params, Expr Body) info) in _maFuncs)
            {
                if (!_maFunctionScopes.ContainsKey(key))
                {
                    continue;
                }

                HashSet<int> proven = _maInspectOnlyParams[key];
                for (int i = 0; i < info.Params.Count; i++)
                {
                    if (proven.Contains(i))
                    {
                        continue;
                    }

                    if (BorrowInspectOnly(key, info, i))
                    {
                        proven.Add(i);
                        changed = true;
                    }
                }
            }

            return changed;
        });
    }

    private bool BorrowInspectOnly(
        FuncKey function,
        (List<string> Params, Expr Body) info,
        int paramIndex)
    {
        IReadOnlyDictionary<string, int> parameterScope = CreateTcoParameterScope(info.Params);
        string paramName = info.Params[paramIndex];
        if (!parameterScope.TryGetValue(paramName, out int visibleOrdinal)
            || visibleOrdinal != paramIndex
            || !_maFunctionScopes.TryGetValue(
                function,
                out IReadOnlyDictionary<string, FuncKey>? functionScope))
        {
            return false;
        }

        Dictionary<string, BorrowInspectTaint> taints = new(StringComparer.Ordinal)
        {
            [paramName] = BorrowInspectTaint.Tail,
        };
        BorrowInspectContext context = new(
            function,
            _maKeyName[function],
            info.Params.Count,
            paramIndex);
        return BorrowInspectExpression(info.Body, taints, context, functionScope);
    }

    // Approved uses are a tainted head/tail as a match scrutinee and a tainted tail at the
    // candidate's own position in an exact self-call. Every other bare reference escapes. Unknown
    // expression shapes fail closed, retaining the existing normalization path.
    private bool BorrowInspectExpression(
        Expr expression,
        IReadOnlyDictionary<string, BorrowInspectTaint> taints,
        BorrowInspectContext context,
        IReadOnlyDictionary<string, FuncKey> functionScope)
    {
        switch (expression)
        {
            case Expr.Var variable:
                return !taints.ContainsKey(variable.Name);
            case Expr.QualifiedVar:
            case Expr.IntLit:
            case Expr.BigIntLit:
            case Expr.UIntLit:
            case Expr.FloatLit:
            case Expr.StrLit or Expr.RuneLit:
            case Expr.BoolLit:
                return true;
            case Expr.If conditional:
                return BorrowInspectAll(
                    [conditional.Cond, conditional.Then, conditional.Else],
                    taints,
                    context,
                    functionScope);
            case Expr.Let let:
                return BorrowInspectLet(let, taints, context, functionScope);
            case Expr.LetResult letResult:
                return BorrowInspectExpression(letResult.Value, taints, context, functionScope)
                    && BorrowInspectExpression(
                        letResult.Body,
                        RemoveBorrowInspectTaints(taints, [letResult.Name]),
                        context,
                        ExtendFuncScope(functionScope, letResult, letResult.Name));
            case Expr.LetRecursive letRecursive:
                IReadOnlyDictionary<string, FuncKey> recursiveScope =
                    ExtendFuncScope(functionScope, letRecursive, letRecursive.Name);
                IReadOnlyDictionary<string, BorrowInspectTaint> recursiveTaints =
                    RemoveBorrowInspectTaints(taints, [letRecursive.Name]);
                return BorrowInspectExpression(
                        letRecursive.Value,
                        recursiveTaints,
                        context,
                        recursiveScope)
                    && BorrowInspectExpression(
                        letRecursive.Body,
                        recursiveTaints,
                        context,
                        recursiveScope);
            case Expr.Match match:
                return BorrowInspectMatch(match, taints, context, functionScope);
            case Expr.Call:
                return BorrowInspectCall(expression, taints, context, functionScope);
            default:
                return BorrowInspectCompositeExpression(
                    expression,
                    taints,
                    context,
                    functionScope);
        }
    }

    private bool BorrowInspectCompositeExpression(
        Expr expression,
        IReadOnlyDictionary<string, BorrowInspectTaint> taints,
        BorrowInspectContext context,
        IReadOnlyDictionary<string, FuncKey> functionScope)
    {
        IReadOnlyList<Expr>? operands = expression switch
        {
            Expr.Add binary => [binary.Left, binary.Right],
            Expr.Subtract binary => [binary.Left, binary.Right],
            Expr.Multiply binary => [binary.Left, binary.Right],
            Expr.Divide binary => [binary.Left, binary.Right],
            Expr.Modulo binary => [binary.Left, binary.Right],
            Expr.Equal binary => [binary.Left, binary.Right],
            Expr.NotEqual binary => [binary.Left, binary.Right],
            Expr.GreaterThan binary => [binary.Left, binary.Right],
            Expr.LessThan binary => [binary.Left, binary.Right],
            Expr.GreaterOrEqual binary => [binary.Left, binary.Right],
            Expr.LessOrEqual binary => [binary.Left, binary.Right],
            Expr.TupleLit tuple => tuple.Elements,
            _ => null,
        };
        return operands is not null
            && BorrowInspectAll(operands, taints, context, functionScope);
    }

    private bool BorrowInspectAll(
        IReadOnlyList<Expr> expressions,
        IReadOnlyDictionary<string, BorrowInspectTaint> taints,
        BorrowInspectContext context,
        IReadOnlyDictionary<string, FuncKey> functionScope)
    {
        foreach (Expr expression in expressions)
        {
            if (!BorrowInspectExpression(expression, taints, context, functionScope))
            {
                return false;
            }
        }

        return true;
    }

    private bool BorrowInspectLet(
        Expr.Let let,
        IReadOnlyDictionary<string, BorrowInspectTaint> taints,
        BorrowInspectContext context,
        IReadOnlyDictionary<string, FuncKey> functionScope)
    {
        IReadOnlyDictionary<string, FuncKey> bodyFunctionScope =
            ExtendTcoFuncScope(functionScope, let, let.Name, let.Value);

        // A bare reference carries the same owner into the new lexical binding. Any other value
        // must be independently clean, and the new binder shadows an older same-named taint.
        if (let.Value is Expr.Var alias
            && taints.TryGetValue(alias.Name, out BorrowInspectTaint aliasTaint))
        {
            return BorrowInspectExpression(
                let.Body,
                SetBorrowInspectTaint(taints, let.Name, aliasTaint),
                context,
                bodyFunctionScope);
        }

        return BorrowInspectExpression(let.Value, taints, context, functionScope)
            && BorrowInspectExpression(
                let.Body,
                RemoveBorrowInspectTaints(taints, [let.Name]),
                context,
                bodyFunctionScope);
    }

    private bool BorrowInspectMatch(
        Expr.Match match,
        IReadOnlyDictionary<string, BorrowInspectTaint> taints,
        BorrowInspectContext context,
        IReadOnlyDictionary<string, FuncKey> functionScope)
    {
        BorrowInspectTaint? scrutineeTaint = match.Value is Expr.Var scrutinee
            && taints.TryGetValue(scrutinee.Name, out BorrowInspectTaint found)
                ? found
                : null;
        if (scrutineeTaint is null
            && !BorrowInspectExpression(match.Value, taints, context, functionScope))
        {
            return false;
        }

        foreach (MatchCase matchCase in match.Cases)
        {
            HashSet<string> binders = new(StringComparer.Ordinal);
            CollectPatternBinders(matchCase.Pattern, binders);
            IReadOnlyDictionary<string, FuncKey> armFunctionScope =
                RemoveFuncNames(functionScope, binders);
            IReadOnlyDictionary<string, BorrowInspectTaint> armTaints =
                RemoveBorrowInspectTaints(taints, binders);
            if (scrutineeTaint is { } tracked
                && !TryBindBorrowInspectPattern(
                    matchCase.Pattern,
                    tracked,
                    armTaints,
                    out armTaints))
            {
                return false;
            }

            if (matchCase.Guard is { } guard
                && !BorrowInspectExpression(guard, armTaints, context, armFunctionScope))
            {
                return false;
            }

            if (!BorrowInspectExpression(
                matchCase.Body,
                armTaints,
                context,
                armFunctionScope))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryBindBorrowInspectPattern(
        Pattern pattern,
        BorrowInspectTaint scrutineeTaint,
        IReadOnlyDictionary<string, BorrowInspectTaint> taints,
        out IReadOnlyDictionary<string, BorrowInspectTaint> boundTaints)
    {
        boundTaints = taints;
        if (scrutineeTaint == BorrowInspectTaint.Head)
        {
            switch (pattern)
            {
                case Pattern.Wildcard:
                case Pattern.Constructor:
                    return true;
                case Pattern.Var alias:
                    boundTaints = SetBorrowInspectTaint(
                        taints,
                        alias.Name,
                        BorrowInspectTaint.Head);
                    return true;
                default:
                    return false;
            }
        }

        switch (pattern)
        {
            case Pattern.EmptyList:
            case Pattern.Wildcard:
                return true;
            case Pattern.Var whole:
                boundTaints = SetBorrowInspectTaint(
                    taints,
                    whole.Name,
                    BorrowInspectTaint.Tail);
                return true;
            case Pattern.Cons cons:
                if (cons.Head is Pattern.Var head)
                {
                    boundTaints = SetBorrowInspectTaint(
                        boundTaints,
                        head.Name,
                        BorrowInspectTaint.Head);
                }
                else if (cons.Head is not Pattern.Wildcard)
                {
                    return false;
                }

                if (cons.Tail is Pattern.Var tail)
                {
                    boundTaints = SetBorrowInspectTaint(
                        boundTaints,
                        tail.Name,
                        BorrowInspectTaint.Tail);
                }
                else if (cons.Tail is not Pattern.Wildcard)
                {
                    return false;
                }

                return true;
            default:
                return false;
        }
    }

    private bool BorrowInspectCall(
        Expr expression,
        IReadOnlyDictionary<string, BorrowInspectTaint> taints,
        BorrowInspectContext context,
        IReadOnlyDictionary<string, FuncKey> functionScope)
    {
        List<Expr> arguments = [];
        Expr root = CollectCallArgs(expression, arguments);
        bool isSelfCall = root is Expr.Var function
            && string.Equals(function.Name, context.SelfName, StringComparison.Ordinal)
            && functionScope.TryGetValue(function.Name, out FuncKey callee)
            && callee.Equals(context.SelfFunction)
            && arguments.Count == context.ParamCount;

        // Open-world hand-off: a tainted argument passed whole to a DIFFERENT,
        // statically-resolved function is approved when that callee's own parameter at the same
        // position is already proven inspect-only by ComputeOpenWorldInspectOnlyParams's fixpoint —
        // the callee is itself proven never to retain, store, return, or capture the value. Deliberately
        // excludes the self-function (a partial self-application is a separate question this task does
        // not target) and any callee this fixpoint has not resolved (a closure parameter, a capability-
        // generic call, or a callee outside the registered top-level function set all fall through to
        // the unchanged fail-closed path below).
        IReadOnlySet<int>? calleeInspectOnly = !isSelfCall
            && root is Expr.Var calleeVar
            && functionScope.TryGetValue(calleeVar.Name, out FuncKey resolvedCallee)
            && !resolvedCallee.Equals(context.SelfFunction)
            && _maFuncs.TryGetValue(resolvedCallee, out (List<string> Params, Expr Body) calleeInfo)
            && arguments.Count == calleeInfo.Params.Count
                ? _maInspectOnlyParams.GetValueOrDefault(resolvedCallee)
                : null;

        for (int i = 0; i < arguments.Count; i++)
        {
            if (isSelfCall
                && i == context.ParamIndex
                && arguments[i] is Expr.Var tailArgument
                && taints.GetValueOrDefault(tailArgument.Name) == BorrowInspectTaint.Tail)
            {
                continue;
            }

            if (calleeInspectOnly is not null
                && calleeInspectOnly.Contains(i)
                && arguments[i] is Expr.Var handoffArgument
                && taints.ContainsKey(handoffArgument.Name))
            {
                continue;
            }

            if (!BorrowInspectExpression(arguments[i], taints, context, functionScope))
            {
                return false;
            }
        }

        return root is Expr.Var or Expr.QualifiedVar
            || BorrowInspectExpression(root, taints, context, functionScope);
    }

    private static IReadOnlyDictionary<string, BorrowInspectTaint> SetBorrowInspectTaint(
        IReadOnlyDictionary<string, BorrowInspectTaint> taints,
        string name,
        BorrowInspectTaint taint)
    {
        Dictionary<string, BorrowInspectTaint> next = new(taints, StringComparer.Ordinal)
        {
            [name] = taint,
        };
        return next;
    }

    private static IReadOnlyDictionary<string, BorrowInspectTaint> RemoveBorrowInspectTaints(
        IReadOnlyDictionary<string, BorrowInspectTaint> taints,
        IEnumerable<string> names)
    {
        Dictionary<string, BorrowInspectTaint> next = new(taints, StringComparer.Ordinal);
        foreach (string name in names)
        {
            next.Remove(name);
        }

        return next;
    }

    // Walks the tail spine (If arms, Match case bodies, Let bodies), threading a tail-owner map
    // (extracted binding name -> the parameter it was pattern-matched out of, one Cons level deep)
    // so a self-call argument that is just that extracted tail can be recognized as ConsumedTail.
    // Also threads a live, lexically-
    // extended scope (name -> the FuncKey it currently denotes), copy-on-write extended at every
    // Let/LetRecursive/LetResult crossed exactly the way ExtendEnv extends ResultReach's own env: a
    // locally nested binding of the same name as one already in scope shadows it for the rest of this
    // node's body, resolving to the newly-crossed binder's own FuncKey when that binder itself
    // registered as a function, to an existing FuncKey for an immutable plain-let function alias,
    // or to no function at all (removed from scope) when it did not —
    // matching a bare _maFuncs.ContainsKey check's own verdict for that exact occurrence, not a
    // whole-program name lookup. parameterScope separately resolves live value names to their
    // original parameter ordinal. Crossing a let or pattern binder removes a same-named parameter,
    // so source spelling alone can never classify a rebound value as the original parameter.
    private void TcoParamFactsWalk(
        Expr expression,
        IReadOnlyDictionary<string, int> tailOwners,
        FuncKey function,
        IReadOnlyDictionary<string, FuncKey> scope,
        IReadOnlyDictionary<string, int> parameterScope,
        IReadOnlyList<string> paramNames,
        IReadOnlyDictionary<Expr, bool> expressionFreshness,
        IReadOnlyDictionary<string, Expr> letValues,
        TcoParamFactsState state)
    {
        switch (expression)
        {
            case Expr.If iff:
                TcoParamFactsWalk(
                    iff.Then, tailOwners, function, scope, parameterScope, paramNames, expressionFreshness,
                    letValues, state);
                TcoParamFactsWalk(
                    iff.Else, tailOwners, function, scope, parameterScope, paramNames, expressionFreshness,
                    letValues, state);
                return;
            case Expr.Match match:
                TcoParamFactsWalkMatch(
                    match, tailOwners, function, scope, parameterScope, paramNames, expressionFreshness,
                    letValues, state);
                return;
            case Expr.Let let:
                TcoParamFactsWalkLet(
                    let, tailOwners, function, scope, parameterScope, paramNames, expressionFreshness,
                    letValues, state);
                return;
            case Expr.LetResult letResult:
                TcoParamFactsWalkBinding(
                    letResult.Body, letResult.Name,
                    ExtendFuncScope(scope, letResult, letResult.Name),
                    RemoveLetValueNames(letValues, [letResult.Name]),
                    tailOwners, function, parameterScope, paramNames, expressionFreshness, state);
                return;
            case Expr.LetRecursive letRecursive:
                TcoParamFactsWalkBinding(
                    letRecursive.Body, letRecursive.Name,
                    ExtendFuncScope(scope, letRecursive, letRecursive.Name),
                    RemoveLetValueNames(letValues, [letRecursive.Name]),
                    tailOwners, function, parameterScope, paramNames, expressionFreshness, state);
                return;
            case Expr.Call:
                TcoParamFactsWalkCall(
                    expression,
                    tailOwners,
                    function,
                    scope,
                    parameterScope,
                    paramNames,
                    expressionFreshness,
                    letValues,
                    state);
                return;
            // A self call in the tail of a cons (`head :: loop(rest)(next)`) becomes a back edge of
            // the same loop once tail-modulo-cons applies, so its arguments are edges too: a
            // parameter it grows is no longer handed on unchanged at every edge, however the
            // other edges pass it.
            case Expr.Cons { Tail: Expr.Call tailCall }:
                TcoParamFactsWalkCall(
                    tailCall, tailOwners, function, scope, parameterScope, paramNames, expressionFreshness,
                    letValues, state);
                return;
        }
    }

    private void TcoParamFactsWalkLet(
        Expr.Let let,
        IReadOnlyDictionary<string, int> tailOwners,
        FuncKey function,
        IReadOnlyDictionary<string, FuncKey> scope,
        IReadOnlyDictionary<string, int> parameterScope,
        IReadOnlyList<string> paramNames,
        IReadOnlyDictionary<Expr, bool> expressionFreshness,
        IReadOnlyDictionary<string, Expr> letValues,
        TcoParamFactsState state)
    {
        if (DispatchParameterRenameOrdinal(let, parameterScope, state.SelfName) is int renamedOrdinal)
        {
            TcoParamFactsWalkBinding(
                let.Body, let.Name,
                ExtendTcoFuncScope(scope, let, let.Name, let.Value),
                RemoveLetValueNames(letValues, [let.Name]),
                tailOwners, function, parameterScope, paramNames, expressionFreshness, state, renamedOrdinal);
            return;
        }

        NoteStoredParameterAlias(let, state);
        TcoParamFactsWalkBinding(
            let.Body, let.Name,
            ExtendTcoFuncScope(scope, let, let.Name, let.Value),
            SetLetValue(letValues, let.Name, let.Value),
            tailOwners, function, parameterScope, paramNames, expressionFreshness, state);
    }

    // Every binding form shadows its name in its own body, whatever else it changes.
    private void TcoParamFactsWalkBinding(
        Expr body,
        string name,
        IReadOnlyDictionary<string, FuncKey> scope,
        IReadOnlyDictionary<string, Expr> letValues,
        IReadOnlyDictionary<string, int> tailOwners,
        FuncKey function,
        IReadOnlyDictionary<string, int> parameterScope,
        IReadOnlyList<string> paramNames,
        IReadOnlyDictionary<Expr, bool> expressionFreshness,
        TcoParamFactsState state,
        int? renamedParameterOrdinal = null)
    {
        bool shadowsCallResultPart = state.CallResultParts.Remove(name);
        bool shadowsInnerTail = state.InnerListTails.Remove(name);
        bool shadowsOwnBinder = state.OwnTupleBinders.Remove(name, out int ownOrdinal);
        TcoParamFactsWalk(
            body,
            RemoveTailOwnerNames(tailOwners, [name]),
            function,
            scope,
            renamedParameterOrdinal is int renamed
                ? AddTcoParameterName(parameterScope, name, renamed)
                : RemoveTcoParameterNames(parameterScope, [name]),
            paramNames,
            expressionFreshness,
            letValues,
            state);
        if (shadowsCallResultPart)
        {
            state.CallResultParts.Add(name);
        }

        if (shadowsInnerTail)
        {
            state.InnerListTails.Add(name);
        }

        if (shadowsOwnBinder)
        {
            state.OwnTupleBinders[name] = ownOrdinal;
        }
    }

    // A `let` whose body tail-calls the loop passes the bound NAME, so every structural fact below
    // would be read off a bare Var and collapse to false. Recording the bound value lets the call
    // site classify the argument by what it was bound to.
    private static IReadOnlyDictionary<string, Expr> SetLetValue(
        IReadOnlyDictionary<string, Expr> letValues,
        string name,
        Expr value)
    {
        var next = new Dictionary<string, Expr>(letValues, StringComparer.Ordinal)
        {
            [name] = value,
        };
        return next;
    }

    private static IReadOnlyDictionary<string, Expr> RemoveLetValueNames(
        IReadOnlyDictionary<string, Expr> letValues,
        IEnumerable<string> names)
    {
        var next = new Dictionary<string, Expr>(letValues, StringComparer.Ordinal);
        foreach (string name in names)
        {
            next.Remove(name);
        }

        return next;
    }

    private void TcoParamFactsWalkMatch(
        Expr.Match match,
        IReadOnlyDictionary<string, int> tailOwners,
        FuncKey function,
        IReadOnlyDictionary<string, FuncKey> scope,
        IReadOnlyDictionary<string, int> parameterScope,
        IReadOnlyList<string> paramNames,
        IReadOnlyDictionary<Expr, bool> expressionFreshness,
        IReadOnlyDictionary<string, Expr> letValues,
        TcoParamFactsState state)
    {
        foreach (MatchCase matchCase in match.Cases)
        {
            var binders = new HashSet<string>(StringComparer.Ordinal);
            CollectPatternBinders(matchCase.Pattern, binders);
            var armTailOwners = new Dictionary<string, int>(tailOwners, StringComparer.Ordinal);
            foreach (string binder in binders)
            {
                armTailOwners.Remove(binder);
            }

            if (match.Value is Expr.Var source
                && parameterScope.TryGetValue(source.Name, out int sourceParameterOrdinal)
                && matchCase.Pattern is Pattern.Cons { Tail: Pattern.Var tail })
            {
                armTailOwners[tail.Name] = sourceParameterOrdinal;
            }

            List<string> tupleTails = AddTupleScrutineeTailOwners(match.Value, matchCase.Pattern, parameterScope, armTailOwners);
            HashSet<string> callParts = CallResultPartBinders(match.Value, matchCase.Pattern, binders, letValues);
            List<string> changedParts = MarkArmCallResultParts(state, binders, callParts);
            List<(string Name, bool Added)> changedTupleTails = MarkArmTupleScrutineeTails(state.TupleScrutineeTails, binders, tupleTails);
            List<(string Name, bool Added)> changedInnerTails = MarkArmTupleScrutineeTails(
                state.InnerListTails,
                binders,
                InnerListTailBinders(match.Value, matchCase.Pattern, parameterScope));
            List<(string Name, int? Previous)> changedOwnBinders = MarkArmOwnTupleBinders(state, match.Value, matchCase.Pattern, binders, parameterScope);
            IReadOnlyDictionary<string, Expr> outerTupleElements = EnterTuplePatternElements(state, match.Value, matchCase.Pattern, binders, letValues);
            TcoParamFactsWalk(
                matchCase.Body,
                armTailOwners,
                function,
                RemoveFuncNames(scope, binders),
                RemoveTcoParameterNames(parameterScope, binders),
                paramNames,
                expressionFreshness,
                RemoveLetValueNames(letValues, binders),
                state);
            RestoreArmCallResultParts(state, changedParts, callParts);
            RestoreArmTupleScrutineeTails(state.TupleScrutineeTails, changedTupleTails);
            RestoreArmTupleScrutineeTails(state.InnerListTails, changedInnerTails);
            RestoreArmOwnTupleBinders(state, changedOwnBinders);
            state.TuplePatternElementValues = outerTupleElements;
        }
    }

    // The tail of a list matched out as the head of a list parameter's first cell (`(x :: xs) :: rest`),
    // on the parameter alone or at its position in a tuple scrutinee built from the parameters.
    private static List<string> InnerListTailBinders(
        Expr scrutinee,
        Pattern pattern,
        IReadOnlyDictionary<string, int> parameterScope)
    {
        var tails = new List<string>();
        if (!InnerListTailsAreHandedOn)
        {
            return tails;
        }

        if (scrutinee is Expr.Var source && parameterScope.ContainsKey(source.Name))
        {
            AddInnerListTail(pattern, tails);
        }
        else if (scrutinee is Expr.TupleLit tuple
            && pattern is Pattern.Tuple parts
            && tuple.Elements.Count == parts.Elements.Count)
        {
            for (int i = 0; i < tuple.Elements.Count; i++)
            {
                if (tuple.Elements[i] is Expr.Var element && parameterScope.ContainsKey(element.Name))
                {
                    AddInnerListTail(parts.Elements[i], tails);
                }
            }
        }

        return tails;
    }

    private static void AddInnerListTail(Pattern pattern, List<string> tails)
    {
        if (pattern is Pattern.Cons { Head: Pattern.Cons { Tail: Pattern.Var inner } })
        {
            tails.Add(inner.Name);
        }
    }

    private static bool InnerListTailsAreHandedOn
        => Environment.GetEnvironmentVariable("GRC_NO_INNERTAILHANDON") is null;

    // An arm's binders shadow the own-position tuple binders in scope, and the binders it puts at a
    // parameter's own position of a tuple scrutinee built from the parameters join them.
    private static List<(string Name, int? Previous)> MarkArmOwnTupleBinders(
        TcoParamFactsState state,
        Expr scrutinee,
        Pattern pattern,
        HashSet<string> binders,
        IReadOnlyDictionary<string, int> parameterScope)
    {
        var changed = new List<(string Name, int? Previous)>();
        foreach (string binder in binders)
        {
            changed.Add((binder, state.OwnTupleBinders.Remove(binder, out int previous) ? previous : null));
        }

        if (InnerListTailsAreHandedOn
            && scrutinee is Expr.TupleLit tuple
            && pattern is Pattern.Tuple parts
            && tuple.Elements.Count == parts.Elements.Count)
        {
            for (int i = 0; i < tuple.Elements.Count; i++)
            {
                if (tuple.Elements[i] is Expr.Var element
                    && parameterScope.TryGetValue(element.Name, out int ordinal)
                    && parts.Elements[i] is Pattern.Var own)
                {
                    state.OwnTupleBinders[own.Name] = ordinal;
                }
            }
        }

        return changed;
    }

    private static void RestoreArmOwnTupleBinders(TcoParamFactsState state, List<(string Name, int? Previous)> changed)
    {
        foreach ((string name, int? previous) in changed)
        {
            state.OwnTupleBinders.Remove(name);
            if (previous is { } ordinal)
            {
                state.OwnTupleBinders[name] = ordinal;
            }
        }
    }

    // A tuple scrutinee built from the parameters (`match (pending, state) with | (item :: rest, _)`)
    // takes each parameter apart as a match on it alone does: the tail bound out of a list
    // parameter's position is that parameter's consumed tail.
    private static List<string> AddTupleScrutineeTailOwners(
        Expr scrutinee,
        Pattern pattern,
        IReadOnlyDictionary<string, int> parameterScope,
        Dictionary<string, int> armTailOwners)
    {
        var added = new List<string>();
        if (!TupleScrutineeTailsAreOwned
            || scrutinee is not Expr.TupleLit tuple
            || pattern is not Pattern.Tuple parts
            || tuple.Elements.Count != parts.Elements.Count)
        {
            return added;
        }

        for (int i = 0; i < tuple.Elements.Count; i++)
        {
            if (tuple.Elements[i] is Expr.Var source
                && parameterScope.TryGetValue(source.Name, out int parameterOrdinal)
                && TupleScrutineeTailBinder(parts.Elements[i]) is { } tail)
            {
                armTailOwners[tail.Name] = parameterOrdinal;
                added.Add(tail.Name);
            }
        }

        return added;
    }

    private static bool TupleScrutineeTailsAreOwned
        => Environment.GetEnvironmentVariable("GRC_NO_TUPLETAILOWNER") is null;

    // The tail binder of a list pattern at a tuple position: the tail of a single cons (`item :: rest`),
    // or of a chain of them (`a :: b :: rest`), which consumes the list as far as its last cell.
    private static Pattern.Var? TupleScrutineeTailBinder(Pattern pattern)
    {
        if (pattern is not Pattern.Cons { Tail: var tail })
        {
            return null;
        }

        while (TupleScrutineeChainTailsAreOwned && tail is Pattern.Cons { Tail: var next })
        {
            tail = next;
        }

        return tail as Pattern.Var;
    }

    private static bool TupleScrutineeChainTailsAreOwned
        => Environment.GetEnvironmentVariable("GRC_NO_TUPLECHAINTAIL") is null;

    // A consumed tail matched out of the parameter alone, not only out of a tuple scrutinee, makes a
    // consed-tail edge.
    private static bool ConsedTailsOfAnyMatchCount
        => Environment.GetEnvironmentVariable("GRC_NO_CONSEDTAILANYMATCH") is null;

    // A scrutinee whose every part is a call's fresh result: the call itself, or a tuple literal of
    // calls (`match (take(a), take(b)) with ((x, xs), (y, ys)) -> ...`). The tuple holds the results
    // it was built from, so an arm's binders are parts of call results like those of one call.
    private static bool IsCallResultScrutinee(Expr scrutinee)
        => scrutinee is Expr.Call
            || (scrutinee is Expr.TupleLit { Elements.Count: > 0 } tuple
                && Environment.GetEnvironmentVariable("GRC_NO_TUPLECALLSCRUTINEEPARTS") is null
                && tuple.Elements.All(static element => element is Expr.Call));

    // The binders an arm takes out of call results: every binder of an arm over a call scrutinee,
    // and, of a tuple literal mixing calls with other values (`match ("b", build(n)) with
    // | (_, more) -> ...`), the binders matched at a call's position. A let-bound scrutinee is
    // read through its binding (`let pair = (..) in match pair with ...`, a constructor applied to a
    // call's result). The tuple holds the results it was built from, so those binders are parts of
    // call results like those of one call (GRC_NO_FRESHAGGREGATEPARTS).
    private static HashSet<string> CallResultPartBinders(Expr scrutinee, Pattern pattern, HashSet<string> binders, IReadOnlyDictionary<string, Expr> letValues)
    {
        if (IsCallResultScrutinee(scrutinee))
        {
            return binders;
        }

        var parts = new HashSet<string>(StringComparer.Ordinal);
        if (Environment.GetEnvironmentVariable("GRC_NO_FRESHAGGREGATEPARTS") is not null)
        {
            return parts;
        }

        Expr value = scrutinee is Expr.Var name && letValues.TryGetValue(name.Name, out Expr? bound) ? bound : scrutinee;
        if (!ReferenceEquals(value, scrutinee) && IsCallResultScrutinee(value))
        {
            return binders;
        }

        if (value is Expr.TupleLit tuple && pattern is Pattern.Tuple tuplePattern && tuplePattern.Elements.Count == tuple.Elements.Count)
        {
            for (int index = 0; index < tuple.Elements.Count; index++)
            {
                if (tuple.Elements[index] is Expr.Call)
                {
                    CollectPatternBinders(tuplePattern.Elements[index], parts);
                }
            }
        }

        return parts;
    }

    // An arm over a call's result binds parts of it; any other arm's binders shadow such a part.
    // Returns the names whose membership changed, for the restore after the arm.
    private static List<string> MarkArmCallResultParts(TcoParamFactsState state, HashSet<string> binders, HashSet<string> callParts)
    {
        var changed = new List<string>();
        foreach (string binder in binders)
        {
            if (callParts.Contains(binder) ? state.CallResultParts.Add(binder) : state.CallResultParts.Remove(binder))
            {
                changed.Add(binder);
            }
        }

        return changed;
    }

    private static void RestoreArmCallResultParts(TcoParamFactsState state, List<string> changed, HashSet<string> callParts)
    {
        foreach (string binder in changed)
        {
            if (callParts.Contains(binder))
            {
                state.CallResultParts.Remove(binder);
            }
            else
            {
                state.CallResultParts.Add(binder);
            }
        }
    }

    // An arm's binders shadow the tuple-scrutinee tails in scope, and the tails it binds out of a
    // tuple scrutinee join them, for the arm's body.
    private static List<(string Name, bool Added)> MarkArmTupleScrutineeTails(
        HashSet<string> inScope,
        HashSet<string> binders,
        List<string> tupleTails)
    {
        var changed = new List<(string Name, bool Added)>();
        foreach (string binder in binders)
        {
            bool tail = tupleTails.Contains(binder, StringComparer.Ordinal);
            if (tail ? inScope.Add(binder) : inScope.Remove(binder))
            {
                changed.Add((binder, tail));
            }
        }

        return changed;
    }

    private static void RestoreArmTupleScrutineeTails(HashSet<string> inScope, List<(string Name, bool Added)> changed)
    {
        foreach ((string name, bool added) in changed)
        {
            if (added)
            {
                inScope.Remove(name);
            }
            else
            {
                inScope.Add(name);
            }
        }
    }

    private static IReadOnlyDictionary<string, int> CreateTcoParameterScope(
        IReadOnlyList<string> paramNames)
    {
        var scope = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < paramNames.Count; i++)
        {
            // Curried lambdas are nested from left to right, so a later same-named parameter is the
            // live binding in the innermost body.
            scope[paramNames[i]] = i;
        }

        return scope;
    }

    // A recursion group's dispatch loop binds each member's parameter to its dispatch slot
    // (`let temps = __recgroup_arg0 in ...`). The member's name is that loop parameter, as in a loop
    // of its own (GRC_NO_DISPATCHPARAMRENAME). With GRC_NO_DISPATCHLOOPPARAMETERS it is only when its
    // arm reads it as a whole self-call argument or as a list the arm takes apart, the reads under
    // which a stored let alias of a parameter is resolved to it too, and a member that stores or
    // returns the whole value keeps its own binding.
    private static string? DispatchParameterRenamed(Expr.Let let, string dispatchName)
        => Environment.GetEnvironmentVariable("GRC_NO_DISPATCHPARAMRENAME") is null
            && let.Value is Expr.Var source
            && source.Name.StartsWith("__recgroup_arg", StringComparison.Ordinal)
            && (DispatchLoopParametersEnabled
                || ReadOnlyAsSelfCallArgument(let.Body, let.Name, dispatchName, 0, scrutineeReads: true))
                ? source.Name
                : null;

    private static int? DispatchParameterRenameOrdinal(Expr.Let let, IReadOnlyDictionary<string, int> parameterScope, string dispatchName)
        => DispatchParameterRenamed(let, dispatchName) is { } source
            && parameterScope.TryGetValue(source, out int ordinal)
                ? ordinal
                : null;

    private static IReadOnlyDictionary<string, int> AddTcoParameterName(
        IReadOnlyDictionary<string, int> parameterScope,
        string name,
        int ordinal)
    {
        var next = new Dictionary<string, int>(parameterScope, StringComparer.Ordinal)
        {
            [name] = ordinal,
        };
        return next;
    }

    private static IReadOnlyDictionary<string, int> RemoveTcoParameterNames(
        IReadOnlyDictionary<string, int> parameterScope,
        IEnumerable<string> names)
    {
        var next = new Dictionary<string, int>(parameterScope, StringComparer.Ordinal);
        foreach (string name in names)
        {
            next.Remove(name);
        }

        return next;
    }

    private static IReadOnlyDictionary<string, int> RemoveTailOwnerNames(
        IReadOnlyDictionary<string, int> tailOwners,
        IEnumerable<string> names)
    {
        var next = new Dictionary<string, int>(tailOwners, StringComparer.Ordinal);
        foreach (string name in names)
        {
            next.Remove(name);
        }

        return next;
    }

    // A nested binder shadows `name` for everything in its own body. Original and
    // StripModuleAliasPrefix-rebuilt binders both resolve through their canonical reference identity;
    // a non-function binder removes the name.
    private IReadOnlyDictionary<string, FuncKey> ExtendFuncScope(
        IReadOnlyDictionary<string, FuncKey> scope, Expr binder, string name)
    {
        var next = new Dictionary<string, FuncKey>(scope, StringComparer.Ordinal);
        if (TryResolveBindingFunctionKey(binder, out FuncKey key))
        {
            next[name] = key;
        }
        else if (ImportedFunctionAliasKey(binder) is { } aliased)
        {
            next[name] = aliased;
        }
        else if (FunctionVariableAliasKey(binder, scope) is { } variableAliased)
        {
            next[name] = variableAliased;
        }
        else
        {
            next.Remove(name);
        }

        return next;
    }

    // A selector import (`import M.f`) arrives as `let f = M.f`: the name is the stitched function itself,
    // so a call through it is that function's call, not an unknown callee.
    private FuncKey? ImportedFunctionAliasKey(Expr binder)
        => Environment.GetEnvironmentVariable("GRC_NO_IMPORTALIASSCOPE") is null
            && binder is Expr.Let { Value: var value }
            && StripOrSelf(value) is Expr.QualifiedVar qualified
            && ResolveSpecializableCalleeName(qualified) is { } stitched
            && _maNameIndex.TryGetValue(stitched, out FuncKey key)
                ? key
                : null;

    // A selector import stitched into one compilation arrives as `let f = Module_f`, a plain name of a
    // function already in scope: a call through `f` is that function's call (GRC_NO_IMPORTALIASVAR).
    private FuncKey? FunctionVariableAliasKey(Expr binder, IReadOnlyDictionary<string, FuncKey> scope)
        => Environment.GetEnvironmentVariable("GRC_NO_IMPORTALIASVAR") is null
            && binder is Expr.Let { Value: var value }
            && StripOrSelf(value) is Expr.Var alias
            && scope.TryGetValue(alias.Name, out FuncKey key)
                ? key
                : null;

    // Plain lets may bind an immutable alias of an exact function already present in scope. Live
    // TCO preserves that identity through the local slot's known function label, so structural TCO
    // analyses must preserve the same FuncKey or they can omit a live back edge. Other let-like
    // forms retain ExtendFuncScope's binder-identity semantics.
    private IReadOnlyDictionary<string, FuncKey> ExtendTcoFuncScope(
        IReadOnlyDictionary<string, FuncKey> scope,
        Expr binder,
        string name,
        Expr value)
    {
        if (value is Expr.Var alias && scope.TryGetValue(alias.Name, out FuncKey aliasedFunction))
        {
            return SetFuncName(scope, name, aliasedFunction);
        }

        return ExtendFuncScope(scope, binder, name);
    }

    // The self-call site itself: classifies every argument position's local shape and narrows (or
    // locks to Mixed on disagreement) the running per-position verdict in state.Observed.
    private void TcoParamFactsWalkCall(
        Expr expression,
        IReadOnlyDictionary<string, int> tailOwners,
        FuncKey function,
        IReadOnlyDictionary<string, FuncKey> scope,
        IReadOnlyDictionary<string, int> parameterScope,
        IReadOnlyList<string> paramNames,
        IReadOnlyDictionary<Expr, bool> expressionFreshness,
        IReadOnlyDictionary<string, Expr> letValues,
        TcoParamFactsState state)
    {
        var arguments = new List<Expr>();
        Expr root = CollectCallArgs(expression, arguments);
        if (root is not Expr.Var callee
            || !string.Equals(callee.Name, state.SelfName, StringComparison.Ordinal)
            || !scope.TryGetValue(callee.Name, out var calleeKey)
            || !calleeKey.Equals(function)
            || arguments.Count != paramNames.Count)
        {
            return;
        }

        state.SawSelfCall = true;
        for (int i = 0; i < paramNames.Count; i++)
        {
            Expr argument = ResolveLetBoundParameterAlias(arguments[i], parameterScope, tailOwners, letValues, state.StoredParameterAliasValues);
            // A let-bound argument names a value built earlier in this iteration. Its own binding
            // is the structural fact; the Var is only how the tail call spells it. Resolved only
            // after the two tests that must see the name itself: an unchanged parameter and a
            // consumed tail are both classified by WHICH binding the name refers to.
            bool passesParameterItself = argument is Expr.Var passVar
                && (parameterScope.ContainsKey(passVar.Name) || tailOwners.ContainsKey(passVar.Name));
            Expr structural = !passesParameterItself
                && argument is Expr.Var letVar
                && letValues.TryGetValue(letVar.Name, out Expr? boundValue)
                    ? ResolveLetAliasChain(boundValue, parameterScope, tailOwners, letValues)
                    : argument;
            bool freshClosureRebuild = IsFreshClosureRebuildOrJoin(
                TuplePatternElementValue(state, structural, parameterScope, tailOwners, letValues), i, parameterScope);
            bool bytesProvenanceSafeListRebuild = IsBytesProvenanceSafeListRebuildExpr(structural, scope);
            TcoSelfCallArgumentShape local = ClassifyTcoSelfCallArgument(
                argument, structural, i, parameterScope, tailOwners, expressionFreshness);

            state.Observed[i] = state.Observed[i] is { } already && already != local
                ? TcoSelfCallArgumentShape.Mixed
                : state.Observed[i] ?? local;
            RecordJoinedListRebuildEdge(state, i, local, structural, passesParameterItself, paramNames[i], parameterScope);
            RecordResetSite(state, i, local, argument, parameterScope, HandsParameterToAnotherPosition(arguments, i, paramNames[i], letValues));
            state.FreshClosureRebuild[i] = FreshClosureRebuildAfter(state.FreshClosureRebuild[i], local, freshClosureRebuild);
            RecordFreshClosureCapturedParameters(state, i, structural, parameterScope);
            state.BytesProvenanceSafeListRebuild[i] =
                (state.BytesProvenanceSafeListRebuild[i] ?? true) && bytesProvenanceSafeListRebuild;
            bool accumulatorEdge = IsAccumulatorEdge(local, structural, passesParameterItself, state)
                || (!passesParameterItself && IsJoinedAccumulatorEdge(structural, paramNames[i], i, parameterScope, state.CallResultParts));
            state.AccumulatorEdges[i] = (state.AccumulatorEdges[i] ?? true) && accumulatorEdge;
            state.AnyRebuildEdge[i] |= local != TcoSelfCallArgumentShape.UnchangedPassthrough;
            bool choiceEdge = local == TcoSelfCallArgumentShape.Mixed
                && IsBranchingAccumulatorEdge(structural, paramNames[i], i, parameterScope);
            state.ChoiceAccumulatorEdges[i] = (state.ChoiceAccumulatorEdges[i] ?? true)
                && (choiceEdge || IsAccumulatorEdgeArm(structural, paramNames[i], i, parameterScope));
            state.AnyChoiceEdge[i] |= choiceEdge;
            state.HandedOnOrGrownEdges[i] = (state.HandedOnOrGrownEdges[i] ?? true)
                && IsHandedOnOrGrownEdge(local, structural, parameterScope);
            RecordWalkOrRefillEdge(state, i, local, structural, parameterScope, IsCallResultPartRebuild(structural, passesParameterItself, state), tailOwners, IsConsOntoLetBoundCall(structural, parameterScope, tailOwners, letValues));
            RecordConsedTailEdge(state, i, local, structural, tailOwners, parameterScope);
            RecordInnerTailEdge(state, i, local, structural, passesParameterItself);
        }
    }

    // A self-call argument that names a let binding of a loop parameter (`let next = known in
    // loop(next)`) hands the parameter on as itself: the binding is the same value under another
    // name. Classified by its own name, the edge counted as an unknown rebuild, which kept the
    // parameter in the arena while the loop's other edges handed it reference-counted results
    // that no iteration released.
    private static Expr ResolveLetBoundParameterAlias(
        Expr argument,
        IReadOnlyDictionary<string, int> parameterScope,
        IReadOnlyDictionary<string, int> tailOwners,
        IReadOnlyDictionary<string, Expr> letValues,
        HashSet<Expr> storedAliasValues)
        => Environment.GetEnvironmentVariable("GRC_NO_TCOPARAMETERALIAS") is null
            && argument is Expr.Var alias
            && !parameterScope.ContainsKey(alias.Name)
            && !tailOwners.ContainsKey(alias.Name)
            && letValues.TryGetValue(alias.Name, out Expr? bound)
            && bound is Expr.Var parameter
            && parameterScope.ContainsKey(parameter.Name)
            && !storedAliasValues.Contains(bound)
                ? parameter
                : argument;

    private static bool StoredParameterAliasRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_STOREDPARAMETERALIAS") is null;

    // A let binding of a parameter (`let next = param`) read anywhere but as a self-call argument
    // (stored into an aggregate the loop returns, say) is a read the lowering does not see as the
    // parameter's: placing the parameter on the reference-counted heap through the alias would let
    // the loop's exit release it under an aggregate that only borrowed it.
    private static void NoteStoredParameterAlias(Expr.Let let, TcoParamFactsState state)
    {
        if (StoredParameterAliasRuleEnabled
            && let.Value is Expr.Var
            && !ReadOnlyAsSelfCallArgument(let.Body, let.Name, state.SelfName, 0))
        {
            state.StoredParameterAliasValues.Add(let.Value);
        }
    }

    // A dispatch member's parameter stored whole in a tuple (`then (t, temps)`) is read as the loop
    // parameter's own value, as a single loop reads it: a loop-result tuple copies it into the arena
    // (DeferArenaCopiesOfLoopResultTupleParameters).
    private static bool DispatchTupleElementReadsEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_DISPATCHTUPLEELEMENTREAD") is null;

    // Whether every read of the name in the expression is a whole argument of a call to the
    // function itself; an expression this walk does not read through counts as another read. With
    // scrutineeReads, the scrutinee of a match whose every case takes the list apart (`[]`, `_`,
    // `head :: tail`) is a read too: only parts of the value leave the match, as in a loop walking
    // its own list parameter; so is a whole element of a tuple (DispatchTupleElementReadsEnabled).
    private static bool ReadOnlyAsSelfCallArgument(Expr expression, string name, string selfName, int depth, bool scrutineeReads = false)
    {
        if (depth > 256)
        {
            return false;
        }

        bool Reads(Expr inner) => ReadOnlyAsSelfCallArgument(inner, name, selfName, depth + 1, scrutineeReads);
        if (expression is Expr.Call)
        {
            List<Expr> arguments = [];
            Expr root = CollectCallArgs(expression, arguments);
            bool selfCall = root is Expr.Var callee && string.Equals(callee.Name, selfName, StringComparison.Ordinal);
            return (selfCall || Reads(root))
                && arguments.TrueForAll(argument =>
                    (selfCall && argument is Expr.Var read && string.Equals(read.Name, name, StringComparison.Ordinal))
                    || Reads(argument));
        }

        return expression switch
        {
            Expr.Var variable => !string.Equals(variable.Name, name, StringComparison.Ordinal),
            Expr.Let let => Reads(let.Value)
                && (string.Equals(let.Name, name, StringComparison.Ordinal) || Reads(let.Body)),
            Expr.If conditional => Reads(conditional.Cond) && Reads(conditional.Then) && Reads(conditional.Else),
            Expr.Match match => (Reads(match.Value) || (scrutineeReads && IsDestructuredScrutinee(match, name)))
                && match.Cases.All(matchCase => Reads(matchCase.Body)
                    && (matchCase.Guard is null || Reads(matchCase.Guard))),
            Expr.TupleLit tuple when scrutineeReads && DispatchTupleElementReadsEnabled => tuple.Elements.All(element =>
                (element is Expr.Var read && string.Equals(read.Name, name, StringComparison.Ordinal)) || Reads(element)),
            _ => !ExprMentionsName(expression, name, 0),
        };
    }

    private static bool IsDestructuredScrutinee(Expr.Match match, string name)
        => match.Value is Expr.Var scrutinee
            && string.Equals(scrutinee.Name, name, StringComparison.Ordinal)
            && match.Cases.All(matchCase => matchCase.Pattern is Pattern.EmptyList or Pattern.Wildcard or Pattern.Cons);

    // A let bound to another local let (`let fallback = setInt(...) in let next = fallback in
    // loop(next)`) names that binding's value: the edge is classified by the value at the end of
    // the chain, as it is for a single binding. A loop parameter or a consumed tail ends the chain,
    // since those are classified by the name itself.
    private static Expr ResolveLetAliasChain(
        Expr bound,
        IReadOnlyDictionary<string, int> parameterScope,
        IReadOnlyDictionary<string, int> tailOwners,
        IReadOnlyDictionary<string, Expr> letValues)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_LETALIASCHAIN") is not null)
        {
            return bound;
        }

        Expr current = bound;
        for (int depth = 0; depth < 8
            && current is Expr.Var alias
            && !parameterScope.ContainsKey(alias.Name)
            && !tailOwners.ContainsKey(alias.Name)
            && letValues.TryGetValue(alias.Name, out Expr? next)
            && !ReferenceEquals(next, current); depth++)
        {
            current = next;
        }

        return current;
    }

    // An arena-self-contained list rebuild at every site, or at every site that does not hand the
    // parameter on unchanged; at those, a part matched out of a call's result counts as a rebuild.
    private static void RecordListRebuildEdge(
        TcoParamFactsState state,
        int ordinal,
        TcoSelfCallArgumentShape local,
        bool arenaSelfContainedListRebuild,
        bool callResultPart)
    {
        state.ArenaSelfContainedListRebuild[ordinal] =
            (state.ArenaSelfContainedListRebuild[ordinal] ?? true) && arenaSelfContainedListRebuild;
        state.FreshOrHandedOnListRebuild[ordinal] = (state.FreshOrHandedOnListRebuild[ordinal] ?? true)
            && (arenaSelfContainedListRebuild || callResultPart || local == TcoSelfCallArgumentShape.UnchangedPassthrough);
    }

    // A list of scalars handed on from a part matched out of a call's result (`| Some((a, b)) ->
    // go(a)`) is a value this iteration received, as the call's result is. Left in the arena, the
    // parameter kept the reference the part was retained with for it, and no later iteration
    // released it.
    private static bool IsCallResultPartRebuild(Expr structural, bool passesParameterItself, TcoParamFactsState state)
        => !passesParameterItself
            && Environment.GetEnvironmentVariable("GRC_NO_CALLPARTREBUILD") is null
            && structural is Expr.Var part
            && state.CallResultParts.Contains(part.Name);

    // A list of scalars handed on from the tail of a sibling list's inner list (`| ((x :: xs) :: rest, s)
    // -> walk(rest)(xs)`) holds a reference the match retained for the arm. Left in the arena, the
    // parameter kept that reference and no later iteration released it. When every other self-call
    // hands the parameter on, as itself or as its own tuple binder (`s`), it is placed on the
    // reference-counted heap: it takes the reference and its back edge releases the predecessor.
    private static void RecordInnerTailEdge(
        TcoParamFactsState state,
        int ordinal,
        TcoSelfCallArgumentShape local,
        Expr structural,
        bool passesParameterItself)
    {
        bool innerTail = !passesParameterItself
            && structural is Expr.Var part
            && state.InnerListTails.Contains(part.Name);
        bool ownBinder = structural is Expr.Var binder
            && state.OwnTupleBinders.TryGetValue(binder.Name, out int binderOrdinal)
            && binderOrdinal == ordinal;
        state.InnerTailEdges[ordinal] = (state.InnerTailEdges[ordinal] ?? true)
            && (innerTail || ownBinder || local == TcoSelfCallArgumentShape.UnchangedPassthrough);
        state.AnyInnerTailEdge[ordinal] |= innerTail;
    }

    // A self-call that hands on a cons onto the parameter's consumed tail (`| ((x :: xs) :: rest, same)
    // -> walk(xs :: rest)(same)`), no head reading a loop parameter. Matched in a tuple, the list is a
    // counted copy, so the parts the cell stores are retained for it; left in the arena, the cell kept
    // those references and no later iteration released them. Placed on the reference-counted heap like
    // a choice accumulator, the successor is copied at the back edge and the predecessor released. A
    // tail matched out of the parameter alone (`At(span, inner) :: rest -> walk(inner :: rest)`) is
    // placed the same way: its cell's duplicates are released after the copy like a tuple's parts. A
    // consumed tail handed on alone counts as an edge of the same list.
    private static void RecordConsedTailEdge(
        TcoParamFactsState state,
        int ordinal,
        TcoSelfCallArgumentShape local,
        Expr structural,
        IReadOnlyDictionary<string, int> tailOwners,
        IReadOnlyDictionary<string, int> parameterScope)
    {
        bool consedTail = Environment.GetEnvironmentVariable("GRC_NO_CONSEDTAILREBUILD") is null
            && IsConsedTailArgument(state, ordinal, structural, tailOwners, WithoutLoopCounters(state, parameterScope));
        // A helper refill (or cells consed onto one) composes with the already-proven
        // consumed-tail/cons-tail edges.
        // The existing placement gates still decide whether this element graph can be owned;
        // the back edge then normalizes the refill before releasing its borrowed producers.
        bool callRefill = Environment.GetEnvironmentVariable("GRC_NO_CONSEDTAILCALLREFILL") is null
            && (structural is Expr.Call || (WalkRefillConsOntoCallEnabled && IsConsOntoCall(structural)));
        state.ConsedTailEdges[ordinal] = (state.ConsedTailEdges[ordinal] ?? true)
            && (consedTail || callRefill || local == TcoSelfCallArgumentShape.ConsumedTail);
        state.AnyConsedTailEdge[ordinal] |= consedTail;
    }

    // A cons cell onto the consumed tail, or a choice between such cells (`walk(if c then xs :: rest
    // else (x - 1 :: xs) :: rest)`), which hands on the same list whichever arm runs. A choice arm
    // may hand on the consumed tail itself; one arm must cons.
    private static bool IsConsedTailArgument(
        TcoParamFactsState state,
        int ordinal,
        Expr structural,
        IReadOnlyDictionary<string, int> tailOwners,
        IReadOnlyDictionary<string, int> parameterScope)
    {
        if (structural is Expr.If conditional && ConsedTailChoicesCount)
        {
            bool thenConsed = IsConsedTailArgument(state, ordinal, conditional.Then, tailOwners, parameterScope);
            bool elseConsed = IsConsedTailArgument(state, ordinal, conditional.Else, tailOwners, parameterScope);
            return (thenConsed || IsOwnedConsumedTail(conditional.Then, ordinal, tailOwners))
                && (elseConsed || IsOwnedConsumedTail(conditional.Else, ordinal, tailOwners))
                && (thenConsed || elseConsed);
        }

        return structural is Expr.Cons { Tail: var consTail }
            && (consTail is Expr.Var || ConsedTailChainsCount)
            && GrownConsChainTail(structural) is Expr.Var tail
            && (state.TupleScrutineeTails.Contains(tail.Name) || ConsedTailsOfAnyMatchCount)
            && tailOwners.TryGetValue(tail.Name, out int ownerOrdinal)
            && ownerOrdinal == ordinal
            && ConsChainHeads(structural).All(head => !ReadsLoopParameter(head, parameterScope));
    }

    // A chain of two or more cells pushed onto the consumed tail (`walk(fresh :: more :: rest)`) counts
    // like a single one while the back edge's copy covers every cell of it (CollectCopiedChainCells,
    // GRC_NO_COPIEDCHAINCELLS).
    private static bool ConsedTailChainsCount
        => CopiedChainCellsEnabled;

    private static bool CopiedChainCellsEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_COPIEDCHAINCELLS") is null;

    private static bool IsOwnedConsumedTail(Expr arm, int ordinal, IReadOnlyDictionary<string, int> tailOwners)
        => arm is Expr.Var tail && tailOwners.TryGetValue(tail.Name, out int owner) && owner == ordinal;

    private static bool ConsedTailChoicesCount
        => Environment.GetEnvironmentVariable("GRC_NO_CONSEDTAILCHOICE") is null;

    // An accumulator's edge hands the parameter on, conses onto it, or replaces it with a call's
    // result or a part matched out of one; a consumed tail or any other expression is not one.
    private static bool IsAccumulatorEdge(
        TcoSelfCallArgumentShape local,
        Expr structural,
        bool passesParameterItself,
        TcoParamFactsState state)
        => local is TcoSelfCallArgumentShape.UnchangedPassthrough or TcoSelfCallArgumentShape.GrownCons
            || (local != TcoSelfCallArgumentShape.ConsumedTail
                && (structural is Expr.Call
                    || (!passesParameterItself
                        && Environment.GetEnvironmentVariable("GRC_NO_CALLPARTEDGE") is null
                        && structural is Expr.Var part
                        && state.CallResultParts.Contains(part.Name))));

    // A site that starts the list afresh (`first :: []`), with no head reading a loop parameter,
    // holds nothing of the predecessor, which its back edge releases. Beside sites that
    // all grow the parameter by cons cells it leaves the parameter a grown accumulator
    // (EffectiveTcoShape); the other shapes see it as the site it is.
    private static void RecordResetSite(
        TcoParamFactsState state,
        int ordinal,
        TcoSelfCallArgumentShape local,
        Expr argument,
        IReadOnlyDictionary<string, int> parameterScope,
        bool handedToAnotherPosition)
    {
        if (local != TcoSelfCallArgumentShape.GrownCons
            && ((IsFreshResetList(argument, parameterScope) && !(handedToAnotherPosition && HandedOnFreshResetSiteEnabled))
                || (!handedToAnotherPosition && (IsParameterHeadResetList(argument) || IsEmptiedResetSite(argument)))))
        {
            state.AnyResetSite[ordinal] = true;
            return;
        }

        state.ObservedBesideResets[ordinal] = state.ObservedBesideResets[ordinal] is { } already && already != local
            ? TcoSelfCallArgumentShape.Mixed
            : state.ObservedBesideResets[ordinal] ?? local;
    }

    // A list literal with elements (`[first]`), or a chain of cons cells ending in the empty list,
    // none of whose elements reads a loop parameter. The empty list alone is left to the rules for
    // emptied lists.
    private static bool IsFreshResetList(Expr expression, IReadOnlyDictionary<string, int> parameterScope)
        => expression switch
        {
            Expr.ListLit { Elements.Count: > 0 } list => Environment.GetEnvironmentVariable("GRC_NO_RESETLITERAL") is null
                && list.Elements.All(element => !ReadsLoopParameter(element, parameterScope)),
            Expr.Cons cons => !ReadsLoopParameter(cons.Head, parameterScope)
                && (cons.Tail is Expr.ListLit { Elements.Count: 0 } || IsFreshResetList(cons.Tail, parameterScope)),
            _ => false,
        };

    // Cells consed onto nil whose heads read a loop parameter (`Slot(fixed) :: []`). Beside sites
    // that all grow the parameter by cons cells the back edge copies this list onto the counted
    // heap as it copies a grown cell whose head reads one (`Slot(fixed) :: reversed`): the copy
    // takes references of its own to what the heads read, so the predecessor is released.
    private static bool IsParameterHeadResetList(Expr expression)
        => Environment.GetEnvironmentVariable("GRC_NO_PARAMETERHEADRESETSITE") is null
            && expression is Expr.Cons
            && GrownConsChainTail(expression) is Expr.ListLit { Elements.Count: 0 };

    // The empty list, beside sites that all grow the parameter by cons cells, holds nothing at all.
    private static bool IsEmptiedResetSite(Expr expression)
        => Environment.GetEnvironmentVariable("GRC_NO_EMPTIEDRESETSITE") is null
            && expression is Expr.ListLit { Elements.Count: 0 };

    // A site whose other arguments read the parameter, directly or through the lets they name
    // (`let finished = component :: components in sccs(..)([])(finished)`), hands the predecessor to
    // another position instead of dropping it: placed on the reference-counted heap beside such a
    // site, the grown accumulator was stored into the other position's arena cells, which never
    // release it, so the emptied list and the cells over a parameter's head are no reset site there
    // (GRC_NO_HANDEDONRESETSITE).
    private static bool HandsParameterToAnotherPosition(
        List<Expr> arguments,
        int ordinal,
        string parameterName,
        IReadOnlyDictionary<string, Expr> letValues)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_HANDEDONRESETSITE") is not null)
        {
            return false;
        }

        for (int index = 0; index < arguments.Count; index++)
        {
            if (index != ordinal && MentionsThroughLets(arguments[index], parameterName, letValues, 0))
            {
                return true;
            }
        }

        return false;
    }

    // The same holds for a fresh start whose elements read no loop parameter (`sccs(tail)([head])
    // (head :: [])(finished)`): the predecessor it replaces is handed to another position, which
    // stores it into its arena cells (GRC_NO_HANDEDONFRESHRESETSITE).
    private static bool HandedOnFreshResetSiteEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_HANDEDONFRESHRESETSITE") is null;

    private static bool MentionsThroughLets(
        Expr expression,
        string parameterName,
        IReadOnlyDictionary<string, Expr> letValues,
        int letDepth)
        => ExprMentionsName(expression, parameterName, 0)
            || (letDepth < 8
                && letValues.Any(entry => !string.Equals(entry.Key, parameterName, StringComparison.Ordinal)
                    && ExprMentionsName(expression, entry.Key, 0)
                    && MentionsThroughLets(entry.Value, parameterName, letValues, letDepth + 1)));

    private static bool ResetSitesKeepGrownAccumulatorsEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_RESETSITE") is null;

    // The parameter's shape over every self-call site, except that fresh starts beside sites that
    // all grow it by cons cells leave it a grown accumulator.
    private static TcoSelfCallArgumentShape? EffectiveTcoShape(TcoParamFactsState state, int ordinal)
        => ResetSitesKeepGrownAccumulatorsEnabled
            && state.AnyResetSite[ordinal]
            && state.ObservedBesideResets[ordinal] == TcoSelfCallArgumentShape.GrownCons
                ? TcoSelfCallArgumentShape.GrownCons
                : state.Observed[ordinal];

    // A site that hands the parameter on as it is, conses onto it a head reading no loop parameter,
    // empties it, or starts it afresh with elements reading no loop parameter (`[first]`, which
    // holds nothing of the predecessor, as the same list in an arm of a choice does); any other
    // fresh list, or a same-named rebinding, is none of these.
    private static bool IsHandedOnOrGrownEdge(
        TcoSelfCallArgumentShape local,
        Expr structural,
        IReadOnlyDictionary<string, int> parameterScope)
    {
        return local == TcoSelfCallArgumentShape.UnchangedPassthrough
            || (local == TcoSelfCallArgumentShape.GrownCons
                && ConsChainHeads(structural).All(head => !ReadsLoopParameter(head, parameterScope)))
            || (EmptiedAccumulatorsEnabled && structural is Expr.ListLit { Elements.Count: 0 })
            || (ResetChoiceAccumulatorsEnabled
                && local != TcoSelfCallArgumentShape.GrownCons
                && IsFreshResetList(structural, parameterScope));
    }

    private static bool EmptiedAccumulatorsEnabled => Environment.GetEnvironmentVariable("GRC_NO_EMPTIEDACCUMULATOR") is null;

    private static bool ResetChoiceAccumulatorsEnabled => Environment.GetEnvironmentVariable("GRC_NO_RESETACCUMULATOR") is null;

    private static bool ConsumingCallAccumulatorsEnabled => Environment.GetEnvironmentVariable("GRC_NO_CONSUMINGCALLACCUMULATOR") is null;

    private static bool IsCallConsumingParameter(Expr.Call call, int ordinal, IReadOnlyDictionary<string, int> parameterScope)
        => call.Arg is Expr.Var passed
            && parameterScope.TryGetValue(passed.Name, out int passedOrdinal)
            && passedOrdinal == ordinal
            && CallFunctionReadsNoLoopParameter(call.Func, parameterScope);

    private static bool CallFunctionReadsNoLoopParameter(Expr function, IReadOnlyDictionary<string, int> parameterScope)
        => function switch
        {
            Expr.Var callee => !parameterScope.ContainsKey(callee.Name),
            Expr.Call inner => !ReadsLoopParameter(inner.Arg, parameterScope) && CallFunctionReadsNoLoopParameter(inner.Func, parameterScope),
            _ => false,
        };

    // A walked-or-refilled list's edge passes the parameter's consumed tail, the parameter itself,
    // a call's result, a part matched out of one or cells consed onto one, or an empty list. A list
    // only ever handed on, emptied or refilled holds nothing older than its refills, so a walk among
    // its edges is not required of it. A list walked as a stack, popped by its consumed tail and
    // pushed by cells consed onto the parameter (or started afresh with elements reading no loop
    // parameter), is walked and refilled by its pushes.
    private static void RecordWalkOrRefillEdge(
        TcoParamFactsState state,
        int ordinal,
        TcoSelfCallArgumentShape local,
        Expr structural,
        IReadOnlyDictionary<string, int> parameterScope,
        bool callResultPart,
        IReadOnlyDictionary<string, int> tailOwners,
        bool consOntoLetBoundCall = false)
    {
        bool push = WalkedStacksEnabled
            && (local == TcoSelfCallArgumentShape.GrownCons
                || (local != TcoSelfCallArgumentShape.ConsumedTail
                    && local != TcoSelfCallArgumentShape.UnchangedPassthrough
                    && structural is Expr.Cons or Expr.ListLit { Elements.Count: > 0 }
                    && IsFreshResetList(structural, WithoutLoopCounters(state, parameterScope))));
        // A cell consed onto the consumed tail pops and pushes in one edge, alongside an edge consing
        // onto a call's refill.
        bool poppedAndPushed = WalkRefillConsOntoCallEnabled
            && local != TcoSelfCallArgumentShape.ConsumedTail
            && local != TcoSelfCallArgumentShape.UnchangedPassthrough
            && IsConsedTailArgument(state, ordinal, structural, tailOwners, WithoutLoopCounters(state, parameterScope));
        bool walk = local == TcoSelfCallArgumentShape.ConsumedTail || poppedAndPushed;
        bool refill = local != TcoSelfCallArgumentShape.ConsumedTail
            && local != TcoSelfCallArgumentShape.UnchangedPassthrough
            && (structural is Expr.Call
                || (callResultPart && WalkRefillCallPartEnabled)
                || (WalkRefillConsOntoCallEnabled && (IsConsOntoCall(structural) || consOntoLetBoundCall
                    || IsConsOntoRefillChoice(structural, ordinal, parameterScope, tailOwners))));
        bool emptied = RefillOnlyListsEnabled && structural is Expr.ListLit { Elements.Count: 0 };
        state.WalkOrRefillEdges[ordinal] = (state.WalkOrRefillEdges[ordinal] ?? true)
            && (walk || refill || emptied || push || local == TcoSelfCallArgumentShape.UnchangedPassthrough);
        state.AnyWalkEdge[ordinal] |= walk;
        state.AnyRefillEdge[ordinal] |= refill;
        // Replacing the first cell (`(i, s) :: rest`) pushes as much as it pops: a loop that starts its
        // list afresh when it is empty has no other push (GRC_NO_POPPEDANDPUSHEDSTACK).
        state.AnyPushEdge[ordinal] |= (push && local == TcoSelfCallArgumentShape.GrownCons)
            || (poppedAndPushed && Environment.GetEnvironmentVariable("GRC_NO_POPPEDANDPUSHEDSTACK") is null);
    }

    // Cells consed onto a call's result (`walk(root :: append(arguments)(rest))`): the call refills the
    // list and the cells push onto the refill, so the edge refills it.
    private static bool IsConsOntoCall(Expr structural)
        => structural is Expr.Cons cons && (cons.Tail is Expr.Call || IsConsOntoCall(cons.Tail));

    // Cells consed onto a let binding of a call's result (`let afterLeft = walk(acc)(left) in
    // walk((key :: value) :: afterLeft)(right)`): the binding names the refill, so the edge refills
    // the list as cells consed onto the call itself do.
    private static bool IsConsOntoLetBoundCall(
        Expr structural,
        IReadOnlyDictionary<string, int> parameterScope,
        IReadOnlyDictionary<string, int> tailOwners,
        IReadOnlyDictionary<string, Expr> letValues)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_CONSONTOLETCALL") is not null)
        {
            return false;
        }

        Expr current = structural;
        for (int depth = 0; depth < 64 && current is Expr.Cons cons; depth++)
        {
            if (cons.Tail is Expr.Var tail
                && !parameterScope.ContainsKey(tail.Name)
                && !tailOwners.ContainsKey(tail.Name)
                && letValues.TryGetValue(tail.Name, out Expr? bound))
            {
                return ResolveLetAliasChain(bound, parameterScope, tailOwners, letValues) is Expr.Call;
            }

            current = cons.Tail;
        }

        return false;
    }

    private static bool WalkRefillConsOntoCallEnabled => Environment.GetEnvironmentVariable("GRC_NO_WALKREFILLCONSONTOCALL") is null;

    private static bool WalkRefillCallPartEnabled => Environment.GetEnvironmentVariable("GRC_NO_WALKREFILLCALLPART") is null;

    private static bool WalkedStacksEnabled => Environment.GetEnvironmentVariable("GRC_NO_WALKEDSTACK") is null;

    private static bool RefillOnlyListsEnabled => Environment.GetEnvironmentVariable("GRC_NO_REFILLONLY") is null;

    // A choice between accumulator edges (the parameter handed on in one arm, a cons onto it in
    // another) is one itself, as long as no arm's pattern rebinds the parameter's name.
    private static bool IsBranchingAccumulatorEdge(
        Expr expression,
        string parameterName,
        int ordinal,
        IReadOnlyDictionary<string, int> parameterScope)
        => Environment.GetEnvironmentVariable("GRC_NO_BRANCHACCUMULATOR") is null
            && expression switch
            {
                Expr.If conditional => IsAccumulatorEdgeArm(conditional.Then, parameterName, ordinal, parameterScope)
                    && IsAccumulatorEdgeArm(conditional.Else, parameterName, ordinal, parameterScope),
                Expr.Match match => match.Cases.All(arm => !PatternBinds(arm.Pattern, parameterName)
                    && (IsAccumulatorEdgeArm(arm.Body, parameterName, ordinal, parameterScope)
                        || IsCallResultPartArm(match, arm, parameterScope))),
                _ => false,
            };

    private static bool IsAccumulatorEdgeArm(
        Expr arm,
        string parameterName,
        int ordinal,
        IReadOnlyDictionary<string, int> parameterScope)
        => arm switch
        {
            Expr.Var passed => parameterScope.TryGetValue(passed.Name, out int passedOrdinal) && passedOrdinal == ordinal,
            Expr.Cons { Tail: Expr.Var tail } cons => parameterScope.TryGetValue(tail.Name, out int tailOrdinal)
                && tailOrdinal == ordinal
                && !ReadsLoopParameter(cons.Head, parameterScope),
            // A fresh list (nil resets the accumulator), written as a literal or as cells consed onto
            // nil, holds nothing of the predecessor's, as long as none of its elements reads a loop
            // parameter.
            Expr.ListLit fresh => fresh.Elements.All(element => !ReadsLoopParameter(element, parameterScope)),
            Expr.Cons fresh when ResetChoiceAccumulatorsEnabled => IsFreshResetList(fresh, parameterScope),
            // A call handed the parameter as its last argument, its other arguments reading no loop
            // parameter, consumes the parameter and returns the list it is to become.
            Expr.Call call when ConsumingCallAccumulatorsEnabled => IsCallConsumingParameter(call, ordinal, parameterScope),
            _ => IsBranchingAccumulatorEdge(arm, parameterName, ordinal, parameterScope),
        };

    // A head that is a sibling parameter, or is built from one, is released with that parameter's
    // predecessor at the back edge; the accumulator would be left holding it.
    private static bool ReadsLoopParameter(Expr expression, IReadOnlyDictionary<string, int> parameterScope)
        => expression switch
        {
            Expr.Var variable => parameterScope.ContainsKey(variable.Name),
            Expr.QualifiedVar qualified => parameterScope.ContainsKey(qualified.Module),
            _ => EnumerateChildren(expression).Any(child => ReadsLoopParameter(child, parameterScope)),
        };

    // The last tail of a cons that grows a list by one cell (`head :: tail`) or, a chain written
    // out, by several (`first :: separator :: acc`): the accumulator the cells are consed onto.
    // Anything else has none. A chain grows the accumulator whatever its heads read, as one cell
    // does: a head reading a loop parameter (`first :: separator :: acc`) is retained into its
    // reference-counted cell, which an arena cell would have kept with nothing to release it.
    private static Expr? GrownConsChainTail(Expr expression)
    {
        if (expression is not Expr.Cons cons)
        {
            return null;
        }

        Expr tail = cons.Tail;
        while (tail is Expr.Cons inner && ConsChainsGrowAccumulators)
        {
            tail = inner.Tail;
        }

        return tail;
    }

    private static bool ConsChainsGrowAccumulators
        => Environment.GetEnvironmentVariable("GRC_NO_CONSCHAIN") is null;

    private static bool ConsChainHeadsMayReadParameters
        => Environment.GetEnvironmentVariable("GRC_NO_CHAINPARAMHEAD") is null;

    // The heads of a cons chain, outermost first.
    private static IEnumerable<Expr> ConsChainHeads(Expr expression)
    {
        while (expression is Expr.Cons cons)
        {
            yield return cons.Head;
            expression = cons.Tail;
        }
    }

    // `argument` is how the tail call spells the value; `structural` is what it was bound to. The
    // first two shapes ask which binding the name refers to, so they read the spelling.
    private static TcoSelfCallArgumentShape ClassifyTcoSelfCallArgument(
        Expr argument,
        Expr structural,
        int ordinal,
        IReadOnlyDictionary<string, int> parameterScope,
        IReadOnlyDictionary<string, int> tailOwners,
        IReadOnlyDictionary<Expr, bool> expressionFreshness)
        => argument is Expr.Var argVar
            && parameterScope.TryGetValue(argVar.Name, out int parameterOrdinal)
            && parameterOrdinal == ordinal
            ? TcoSelfCallArgumentShape.UnchangedPassthrough
        : argument is Expr.Var tailVar
            && tailOwners.TryGetValue(tailVar.Name, out int ownerOrdinal)
            && ownerOrdinal == ordinal
            ? TcoSelfCallArgumentShape.ConsumedTail
        : GrownConsChainTail(structural) is Expr.Var consTail
            && parameterScope.TryGetValue(consTail.Name, out int tailParameterOrdinal)
            && tailParameterOrdinal == ordinal
            && (structural is Expr.Cons { Tail: Expr.Var }
                || ConsChainHeadsMayReadParameters
                || ConsChainHeads(structural).All(head => !ReadsLoopParameter(head, parameterScope)))
            ? TcoSelfCallArgumentShape.GrownCons
        : expressionFreshness.TryGetValue(structural, out bool fresh) && fresh
            ? TcoSelfCallArgumentShape.FreshRebuilt
        : TcoSelfCallArgumentShape.Mixed;

    private bool IsBytesProvenanceSafeListRebuildExpr(Expr expression, IReadOnlyDictionary<string, FuncKey> scope)
    {
        return expression switch
        {
            // Every cell of a chain pushed at once is counted (a named head takes a reference of its
            // own), so each head has to be safe, and a named one is. Without that reference a named
            // head would be released under the cell, so the two switch off together.
            Expr.Cons { Tail: Expr.Cons } chain
                when Environment.GetEnvironmentVariable("GRC_NO_CHAINBYTESPROVENANCE") is null
                    && Environment.GetEnvironmentVariable("GRC_NO_CHAINRCTAILHEAD") is null
                => ConsChainHeads(chain).All(head => head is Expr.Var
                    || IsBytesProvenanceSafeAggregateValue(head, scope)),
            Expr.Cons cons => IsBytesProvenanceSafeAggregateValue(cons.Head, scope),
            Expr.ListLit list => list.Elements.All(element => IsBytesProvenanceSafeAggregateValue(element, scope)),
            Expr.If conditional => IsBytesProvenanceSafeListRebuildExpr(conditional.Then, scope)
                && IsBytesProvenanceSafeListRebuildExpr(conditional.Else, scope),
            _ => false,
        };
    }

    private bool IsBytesProvenanceSafeAggregateValue(Expr expression, IReadOnlyDictionary<string, FuncKey> scope)
    {
        if (TryGetBuiltinBytesProvenance(expression, out var provenance))
        {
            return provenance is BuiltinRegistry.BytesOwnershipProvenance.FreshOwnedBuffer
                or BuiltinRegistry.BytesOwnershipProvenance.BorrowedView;
        }

        if (expression is Expr.TupleLit tuple)
        {
            return tuple.Elements.All(element => IsBytesProvenanceSafeAggregateValue(element, scope));
        }

        if (expression is Expr.ListLit list)
        {
            return list.Elements.All(element => IsBytesProvenanceSafeAggregateValue(element, scope));
        }

        if (expression is Expr.Cons cons)
        {
            return IsBytesProvenanceSafeAggregateValue(cons.Head, scope)
                && IsBytesProvenanceSafeAggregateValue(cons.Tail, scope);
        }

        if (expression is Expr.Call)
        {
            var arguments = new List<Expr>();
            Expr head = CollectCallArgs(expression, arguments);
            if (head is Expr.Var constructor && _constructorSymbols.ContainsKey(constructor.Name))
            {
                return arguments.All(element => IsBytesProvenanceSafeAggregateValue(element, scope));
            }

            // A saturated call to a function whose results are all fresh buffers or borrowed views
            // is as safe as the builtin that produces them.
            return Environment.GetEnvironmentVariable("GRC_NO_CALLBYTESPROVENANCE") is null
                && head is Expr.Var callee
                && scope.TryGetValue(callee.Name, out FuncKey calleeKey)
                && _maFuncs.TryGetValue(calleeKey, out var calleeInfo)
                && calleeInfo.Params.Count == arguments.Count
                && ResolveFunctionResultProvenance(calleeKey).BytesProvenance
                    is BuiltinRegistry.BytesOwnershipProvenance.FreshOwnedBuffer
                    or BuiltinRegistry.BytesOwnershipProvenance.BorrowedView;
        }

        return expression is Expr.IntLit or Expr.UIntLit or Expr.FloatLit or Expr.BoolLit
            or Expr.BigIntLit or Expr.StrLit or Expr.RuneLit or Expr.Add;
    }

    private void RecordFreshClosureCapturedParameters(
        TcoParamFactsState state,
        int position,
        Expr structural,
        IReadOnlyDictionary<string, int> parameterScope)
    {
        if (structural is Expr.If conditional)
        {
            RecordFreshClosureCapturedParameters(state, position, conditional.Then, parameterScope);
            RecordFreshClosureCapturedParameters(state, position, conditional.Else, parameterScope);
            return;
        }

        if (structural is not Expr.Lambda lambda)
        {
            return;
        }

        if (!state.FreshClosureCapturedParameters.TryGetValue(position, out HashSet<int>? captured))
        {
            captured = [];
            state.FreshClosureCapturedParameters[position] = captured;
        }

        foreach (string name in FreeVars(lambda.Body, new HashSet<string>(StringComparer.Ordinal) { lambda.ParamName }))
        {
            if (parameterScope.TryGetValue(name, out int ordinal))
            {
                captured.Add(ordinal);
            }
        }
    }

    // A closure literal that captures a parameter some self-call rebuilds as a fresh closure (its own
    // predecessor, the accumulator `given (x) -> f(x) + n`) would hold a counted closure the back
    // edge releases while the new closure still calls it: every closure of the chain stays reachable
    // from the next, so the position keeps the arena placement, where the chain lives as long as the
    // loop's arena (GRC_NO_CHAINEDFRESHCLOSURE turns this off).
    private static bool CapturesFreshClosureParameter(TcoParamFactsState state, int position)
        => ChainedFreshClosureDeclineEnabled
            && state.FreshClosureCapturedParameters.TryGetValue(position, out HashSet<int>? captured)
            && captured.Any(ordinal => ordinal < state.FreshClosureRebuild.Length && state.FreshClosureRebuild[ordinal] == true);

    private static bool ChainedFreshClosureDeclineEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CHAINEDFRESHCLOSURE") is null;

    // A self-call that hands the closure parameter on unchanged beside self-calls that rebuild it as
    // a closure literal (`if i % 2 == 0 then go(i - 1)(f) else go(i - 1)(given (k) -> ..)`) keeps
    // what the slot already holds: the parameter is still rebuilt as a fresh closure wherever it
    // changes, so the unchanged edge does not withdraw the fact. A parameter no self-call rebuilds
    // has no fresh closure and stays as before (GRC_NO_FRESHCLOSUREORPASSTHROUGH).
    private static bool? FreshClosureRebuildAfter(bool? seen, TcoSelfCallArgumentShape local, bool freshClosureRebuild)
        => local == TcoSelfCallArgumentShape.UnchangedPassthrough
            && Environment.GetEnvironmentVariable("GRC_NO_FRESHCLOSUREORPASSTHROUGH") is null
                ? seen
                : (seen ?? true) && freshClosureRebuild;

    private static bool IsFreshClosureRebuildExpr(Expr expression)
        => expression is Expr.Lambda
            || expression is Expr.If conditional
                && IsFreshClosureRebuildExpr(conditional.Then)
                && IsFreshClosureRebuildExpr(conditional.Else);

    /// <summary>
    /// Formats stable, single-line ownership summaries. <paramref name="selection"/> may be a
    /// comma-separated function list; null, empty, <c>1</c>, and <c>all</c> select every function.
    /// </summary>
    internal IReadOnlyList<string> FormatOwnershipSummaries(string? selection = null)
    {
        HashSet<string>? selected = ParseOwnershipExplainSelection(selection);
        var lines = new List<string>();
        foreach (var function in AnalyzedFunctionNames)
        {
            if (selected is not null && !selected.Contains(function))
            {
                continue;
            }

            if (GetOwnershipSummary(function) is not { } summary)
            {
                continue;
            }

            string parameters = string.Join(", ", summary.Parameters.Select(parameter =>
                $"{parameter}:{summary.ParameterOwnership[parameter].ToString().ToLowerInvariant()}"));
            string unique = string.Join(",", summary.UniqueParameters.OrderBy(name => name, StringComparer.Ordinal));
            string captures = string.Join(",", summary.CapturedValues);
            string result = summary.ResultPoisoned
                ? "poisoned"
                : summary.ResultFresh
                    ? "fresh"
                    : $"reaches{{{string.Join(",", summary.ResultReach.Keys.OrderBy(name => name, StringComparer.Ordinal))}}}";
            int freshExpressions = summary.ExpressionFreshness.Values.Count(fresh => fresh);
            string provenance = $"rc-eligible:{summary.ResultProvenance.RcEligible.ToString().ToLowerInvariant()} "
                + $"forwards-to:{summary.ResultProvenance.ForwardsTo ?? "none"} "
                + $"bytes:{summary.ResultProvenance.BytesProvenance.ToString().ToLowerInvariant()}";
            lines.Add(
                $"[ownership] {summary.Function}({parameters}) unique={{{unique}}} captures={{{captures}}} "
                    + $"result={result} expr-fresh={freshExpressions}/{summary.ExpressionFreshness.Count} "
                    + $"handler-post={summary.MayExecuteUnderLiveHandlerPost.ToString().ToLowerInvariant()} "
                    + $"provenance={{{provenance}}}");
        }

        return lines;
    }

    private static HashSet<string>? ParseOwnershipExplainSelection(string? selection)
    {
        if (string.IsNullOrWhiteSpace(selection)
            || string.Equals(selection, "1", StringComparison.Ordinal)
            || string.Equals(selection, "all", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return new HashSet<string>(
            selection.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            StringComparer.Ordinal);
    }

    /// <summary>
    /// Greatest-fixpoint node: the value bound to parameter <paramref name="param"/> of top-level
    /// function <paramref name="func"/> is uniquely owned at every invocation. Computed on demand
    /// with cycle-breaking (a cycle resolves to false — the sound under-approximation).
    /// </summary>
    private bool IsParamMoveSafe(FuncKey func, string param)
    {
        var key = (func, param);
        if (_maMoveSafeMemo.TryGetValue(key, out var cached))
        {
            return cached;
        }

        if (!_maInProgress.Add(key))
        {
            _maMoveSafetyCycles.Add(key);
            return false; // cycle — not proven this pass
        }

        bool result = ComputeParamMoveSafe(func, param);
        _maInProgress.Remove(key);
        _maMoveSafeMemo[key] = result;
        return result;
    }

    private bool ComputeParamMoveSafe(FuncKey func, string param)
    {
        // The function must be fully visible (never escapes as a value) and have a known parameter
        // list, otherwise its call sites are not provably complete.
        if (!_maFuncs.TryGetValue(func, out var info)
            || _maEscaped.Contains(func)
            || _maCallCensusCauses.GetValueOrDefault(func)
                != FunctionCallCensusCause.None)
        {
            return false;
        }

        int paramIndex = info.Params.IndexOf(param);
        if (paramIndex < 0)
        {
            return false;
        }

        if (!_maCallSites.TryGetValue(func, out var sites))
        {
            return false; // no observed call site — never proven (dead or hidden)
        }

        bool sawExternal = false;
        foreach (MoveCallSite site in sites)
        {
            if (site.Enclosing is { } enclosingKey && enclosingKey.Equals(func))
            {
                continue; // self-recursion is the TCO back-edge, not an external entry
            }

            if (paramIndex >= site.Args.Count)
            {
                return false; // under-applied at this site — cannot map the argument
            }

            sawExternal = true;
            if (!ArgIsMove(site.Args[paramIndex], site.Enclosing, site.ArgumentScopes[paramIndex]))
            {
                return false;
            }
        }

        return sawExternal;
    }

    private ParameterMoveSafetyCause ExplainParameterMoveSafetyFailure(
        FuncKey func,
        string param)
    {
        if (!_maFuncs.TryGetValue(func, out var info))
        {
            return ParameterMoveSafetyCause.ConservativeUnknown;
        }

        ParameterMoveSafetyCause causes = ParameterMoveSafetyCause.None;
        FunctionCallCensusCause censusCauses = _maCallCensusCauses.GetValueOrDefault(func);
        if (_maEscaped.Contains(func))
        {
            causes |= ParameterMoveSafetyCause.FunctionEscaped;
        }

        if (censusCauses != FunctionCallCensusCause.None)
        {
            causes |= ParameterMoveSafetyCause.IncompleteCallCensus;
        }

        if ((censusCauses & FunctionCallCensusCause.AmbiguousResolution)
            != FunctionCallCensusCause.None)
        {
            causes |= ParameterMoveSafetyCause.AmbiguousResolution;
        }

        if (!info.Params.Contains(param))
        {
            return causes | ParameterMoveSafetyCause.ConservativeUnknown;
        }

        if (!_maCallSites.TryGetValue(func, out var sites))
        {
            return causes | ParameterMoveSafetyCause.NoDirectCallSites;
        }

        causes |= ExplainMoveCallSites(func, info.Params.IndexOf(param), sites);

        if (_maMoveSafetyCycles.Contains((func, param)))
        {
            causes |= ParameterMoveSafetyCause.ProofCycle;
        }

        return causes == ParameterMoveSafetyCause.None
            ? ParameterMoveSafetyCause.ConservativeUnknown
            : causes;
    }

    private ParameterMoveSafetyCause ExplainMoveCallSites(
        FuncKey function,
        int parameterIndex,
        IReadOnlyList<MoveCallSite> sites)
    {
        ParameterMoveSafetyCause causes = ParameterMoveSafetyCause.None;
        bool sawExternal = false;
        foreach (MoveCallSite site in sites)
        {
            if (site.Enclosing is { } enclosingKey && enclosingKey.Equals(function))
            {
                continue;
            }

            sawExternal = true;
            if (parameterIndex >= site.Args.Count)
            {
                causes |= ParameterMoveSafetyCause.CallArityMismatch
                    | ParameterMoveSafetyCause.IncompleteCallCensus;
            }
            else if (!ArgIsMove(
                site.Args[parameterIndex],
                site.Enclosing,
                site.ArgumentScopes[parameterIndex]))
            {
                causes |= ExplainMoveArgumentFailure(
                    site.Args[parameterIndex],
                    site.Enclosing,
                    site.ArgumentScopes[parameterIndex]);
            }
        }

        return sawExternal
            ? causes
            : causes | ParameterMoveSafetyCause.NoExternalCallSites;
    }

    private ParameterMoveSafetyCause ExplainMoveArgumentFailure(
        Expr argument,
        FuncKey? enclosing,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        if (argument is Expr.Call)
        {
            return ParameterMoveSafetyCause.ResultAliasUnsafe;
        }

        if (argument is not Expr.Var variable)
        {
            return ParameterMoveSafetyCause.SeedNotSafe;
        }

        if (_constructorSymbols.ContainsKey(variable.Name))
        {
            return ParameterMoveSafetyCause.SeedNotSafe;
        }

        if (enclosing is { } enclosingKey
            && _maFuncs.TryGetValue(enclosingKey, out var enclosingInfo)
            && enclosingInfo.Params.Contains(variable.Name))
        {
            int occurrences = MaxPathOccurrences(variable.Name, enclosingInfo.Body);
            if (occurrences > 1)
            {
                return IsCapturedByNestedLambda(variable.Name, enclosingInfo.Body)
                    ? ParameterMoveSafetyCause.CapturedByClosure
                    : ParameterMoveSafetyCause.MoveLinearity;
            }

            if (!IsParamMoveSafe(enclosingKey, variable.Name))
            {
                return ParameterMoveSafetyCause.TransitiveParameterUnsafe;
            }

            return ParameterMoveSafetyCause.ConservativeUnknown;
        }

        return ExplainLocalMoveArgumentFailure(variable, enclosing, scope);
    }

    private ParameterMoveSafetyCause ExplainLocalMoveArgumentFailure(
        Expr.Var variable,
        FuncKey? enclosing,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        ParameterMoveSafetyCause causes = ParameterMoveSafetyCause.None;
        Expr? enclosingBody = enclosing is null
            ? _maBody
            : _maFuncs.GetValueOrDefault(enclosing.Value).Body;
        if (_maAmbiguous.Contains(variable.Name))
        {
            causes |= ParameterMoveSafetyCause.AmbiguousResolution;
        }

        if (enclosingBody is not null
            && TryFindLocalLet(variable.Name, enclosingBody) is var (boundRhs, boundScope)
            && boundRhs is not null
            && boundScope is not null)
        {
            int occurrences = MaxPathOccurrences(variable.Name, boundScope);
            if (occurrences > 1)
            {
                causes |= IsCapturedByNestedLambda(variable.Name, boundScope)
                    ? ParameterMoveSafetyCause.CapturedByClosure
                    : ParameterMoveSafetyCause.MoveLinearity;
            }

            if (!IsFullyFreshConstruction(boundRhs)
                && !IsResultAliasMove(boundRhs, enclosing, scope))
            {
                causes |= ParameterMoveSafetyCause.ResultAliasUnsafe;
            }

            return causes;
        }

        return causes | ParameterMoveSafetyCause.ConservativeUnknown;
    }

    private bool IsCapturedByNestedLambda(string name, Expr expression)
    {
        switch (expression)
        {
            case Expr.Lambda lambda:
                if (string.Equals(lambda.ParamName, name, StringComparison.Ordinal))
                {
                    return false;
                }

                return FreeVars(
                    lambda.Body,
                    new HashSet<string>(StringComparer.Ordinal) { lambda.ParamName })
                    .Contains(name);
            case Expr.Let let:
                return IsCapturedByNestedLambda(name, let.Value)
                    || !string.Equals(let.Name, name, StringComparison.Ordinal)
                    && IsCapturedByNestedLambda(name, let.Body);
            case Expr.LetResult letResult:
                return IsCapturedByNestedLambda(name, letResult.Value)
                    || !string.Equals(letResult.Name, name, StringComparison.Ordinal)
                    && IsCapturedByNestedLambda(name, letResult.Body);
            case Expr.LetRecursive recursive:
                return !string.Equals(recursive.Name, name, StringComparison.Ordinal)
                    && (IsCapturedByNestedLambda(name, recursive.Value)
                        || IsCapturedByNestedLambda(name, recursive.Body));
            case Expr.If conditional:
                return IsCapturedByNestedLambda(name, conditional.Cond)
                    || IsCapturedByNestedLambda(name, conditional.Then)
                    || IsCapturedByNestedLambda(name, conditional.Else);
            case Expr.Call call:
                return IsCapturedByNestedLambda(name, call.Func)
                    || IsCapturedByNestedLambda(name, call.Arg);
            case Expr.Match match:
                return IsCapturedByNestedLambdaInMatch(name, match);
            case Expr.Perform perform:
                return IsCapturedByNestedLambda(name, perform.Operation);
            case Expr.Handle handle:
                return IsCapturedByNestedLambdaInHandle(name, handle);
            case RecursiveGroupExpr group:
                return IsCapturedByNestedLambdaInRecursiveGroup(name, group);
            case CapabilityPostExpr post:
                return IsCapturedByNestedLambda(name, post.Value)
                    || IsCapturedByNestedLambda(name, post.PostLambda);
        }

        foreach (Expr child in EnumerateChildren(expression))
        {
            if (IsCapturedByNestedLambda(name, child))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsCapturedByNestedLambdaInHandle(string name, Expr.Handle handle)
    {
        if (IsCapturedByNestedLambda(name, handle.Body))
        {
            return true;
        }

        foreach (HandlerArm arm in handle.Arms)
        {
            if (arm.Parameters.Any(pattern => PatternBinds(pattern, name)))
            {
                continue;
            }

            if (IsCapturedByNestedLambda(name, arm.Body))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsCapturedByNestedLambdaInRecursiveGroup(
        string name,
        RecursiveGroupExpr group)
    {
        if (group.Bindings.Any(binding =>
            string.Equals(binding.Name, name, StringComparison.Ordinal)))
        {
            return false;
        }

        return group.Bindings.Any(binding =>
                IsCapturedByNestedLambda(name, binding.Value))
            || IsCapturedByNestedLambda(name, group.Body);
    }

    private bool IsCapturedByNestedLambdaInMatch(string name, Expr.Match match)
    {
        if (IsCapturedByNestedLambda(name, match.Value))
        {
            return true;
        }

        foreach (MatchCase matchCase in match.Cases)
        {
            if (PatternBinds(matchCase.Pattern, name))
            {
                continue;
            }

            if (IsCapturedByNestedLambda(name, matchCase.Body)
                || matchCase.Guard is not null
                && IsCapturedByNestedLambda(name, matchCase.Guard))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// True when argument <paramref name="arg"/>, passed from function <paramref name="enclosing"/>
    /// (null at top level), denotes a uniquely-owned value that is moved (not retained) here: either a
    /// safe nullary seed, or a move-linear reference to a move-safe accumulator parameter of the
    /// enclosing function.
    /// </summary>
    private bool ArgIsMove(
        Expr arg,
        FuncKey? enclosing,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        if (IsNullarySeed(arg, new HashSet<string>(StringComparer.Ordinal)))
        {
            return true;
        }

        // A syntactically fully-fresh allocation (a saturated constructor application / literal /
        // aggregate literal built solely from constructors and literals, with NO variable reference
        // anywhere in it) is unaliased by construction: every reachable cell is freshly allocated by
        // this very expression and reachable only through this single argument reference, so moving
        // it into a reuse fold can never corrupt a concurrently-live value. Unlike a nullary seed
        // (safe even when *shared*), the guarantee here is uniqueness-by-construction, so any nullary
        // constructor — not only the sole one — is admissible, and non-nullary shapes are covered.
        if (IsFullyFreshConstruction(arg))
        {
            return true;
        }

        // (Result-alias) A saturated call to a registered function written inline at the call site
        // whose result is a move here: the callee's result-reach summary is not poisoned, and for every
        // parameter its result may alias, the argument bound to it is itself a move (recursively). A
        // result-fresh callee reaches {} and is admitted unconditionally (the empty-reach special case,
        // subsuming the earlier higher-order-seed rule); a `wrap`-style builder that returns a parameter
        // is admitted exactly when that parameter's argument is a move.
        if (IsResultAliasMove(arg, enclosing, scope))
        {
            return true;
        }

        if (arg is Expr.Var v)
        {
            return ArgIsMoveVar(v, enclosing, scope);
        }

        return false;
    }

    /// <summary>
    /// The <c>Var</c>-argument cases of <see cref="ArgIsMove"/>: a move-linear reference to a
    /// move-safe accumulator parameter of the enclosing function, or a let-bound fresh construction
    /// that is move-linear within its binding scope.
    /// </summary>
    private bool ArgIsMoveVar(
        Expr.Var v,
        FuncKey? enclosing,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        FuncKey? encKey = null;
        (List<string> Params, Expr Body)? encInfo = null;
        if (enclosing is { } candidateKey && _maFuncs.TryGetValue(candidateKey, out var candidateInfo))
        {
            encKey = candidateKey;
            encInfo = candidateInfo;
        }

        // (i) A move-linear reference to a move-safe accumulator parameter of the enclosing
        // function (the transitive, interprocedural step).
        if (encInfo is { } enc
            && encKey is { } resolvedKey
            && enc.Params.Contains(v.Name)
            && IsMoveLinear(v.Name, enc.Body)
            && IsUseOfScopeBinding(v, enc.Body)
            && IsParamMoveSafe(resolvedKey, v.Name))
        {
            return true;
        }

        // (ii) Richer aliasing: a `Var` that is NOT syntactically fresh at the
        // call site, but is bound by a `let` LOCAL to the enclosing scope to a fully-fresh
        // construction, and is move-linear here (used at most once on any path, never captured).
        // The `let` confines the name's scope to this body, so move-linearity there proves no
        // other live reference exists anywhere; the fresh construction proves the bound value is
        // unaliased and free of internal sharing. Together the value is uniquely owned and
        // dead-after-this-use — a sound move — even though the freshness is at the binding site
        // rather than at the call site. Only accepted when the name is unambiguous program-wide (a
        // single binding), so the located RHS is definitive. At a top-level call site (no
        // registered function frame) the enclosing body is the whole desugared program; a
        // top-level `let seed = <fresh>` lives on its spine and move-linearity over the whole
        // program is the stronger proof of unique ownership.
        Expr? encBody = encInfo?.Body ?? (enclosing is null ? _maBody : null);
        if (encBody is not null
            && !_maAmbiguous.Contains(v.Name)
            && TryFindLocalLet(v.Name, encBody) is var (boundRhs, boundScope)
            && boundRhs is not null
            && boundScope is not null
            // Fresh by construction, or (result-alias) the result of a builder call that is a
            // move here (result-reach not poisoned, and every reached parameter's argument is itself
            // a move) — both give a uniquely-owned, internally-unshared bound value.
            && (IsFullyFreshConstruction(boundRhs) || IsResultAliasMove(boundRhs, enclosing, scope))
            // Move-linear within the binding's own scope (its `let` body): used at most once on
            // any path there, never captured. Counting in the scope — not the whole enclosing
            // body — is essential: the whole-body count would stop at this very definition
            // (treating it as a shadow) and spuriously report zero uses.
            && MaxPathOccurrences(v.Name, boundScope) <= 1
            && IsUseOfScopeBinding(v, boundScope))
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// Locates a non-recursive <c>let</c>/<c>let-result</c> binding of <paramref name="name"/> within
    /// <paramref name="body"/> and returns its right-hand side together with the binding's <b>scope</b>
    /// (the <c>let</c> body, over which <paramref name="name"/> is live). Returns <c>(null, null)</c>
    /// when no such binding exists. Traverses control-flow structure but never descends into a nested
    /// <c>Lambda</c> body — a nested lambda is a separate function scope, so a binding inside it is not
    /// local to this function. Recursive (<c>let recursive</c>) bindings are excluded: their RHS is
    /// self-referential and never a fresh construction. Returning the scope (not the whole enclosing
    /// body) is what lets the caller count uses correctly — a whole-body occurrence count would stop
    /// at this very definition (treating it as a shadow) and report zero uses.
    /// </summary>
    private static (Expr? Rhs, Expr? Scope) TryFindLocalLet(string name, Expr body)
    {
        switch (body)
        {
            case Expr.Let l:
                if (string.Equals(l.Name, name, StringComparison.Ordinal))
                {
                    return (l.Value, l.Body);
                }

                return FirstFound(TryFindLocalLet(name, l.Value), () => TryFindLocalLet(name, l.Body));

            case Expr.LetResult lr:
                if (string.Equals(lr.Name, name, StringComparison.Ordinal))
                {
                    return (lr.Value, lr.Body);
                }

                return FirstFound(TryFindLocalLet(name, lr.Value), () => TryFindLocalLet(name, lr.Body));

            case Expr.LetRecursive lrec:
                // A self-referential binding is never a fresh construction; only search its subtrees.
                if (string.Equals(lrec.Name, name, StringComparison.Ordinal))
                {
                    return (null, null);
                }

                return FirstFound(TryFindLocalLet(name, lrec.Value), () => TryFindLocalLet(name, lrec.Body));

            case RecursiveGroupExpr group:
                return TryFindLocalLetInRecursiveGroup(name, group);

            case Expr.If i:
                return FirstFound(
                    TryFindLocalLet(name, i.Cond),
                    () => FirstFound(TryFindLocalLet(name, i.Then), () => TryFindLocalLet(name, i.Else)));

            case Expr.Match m:
                return TryFindLocalLetInMatch(name, m);

            case Expr.Call c:
                return FirstFound(TryFindLocalLet(name, c.Func), () => TryFindLocalLet(name, c.Arg));

            // A nested lambda is a separate function scope: do NOT descend (a binding inside it is not
            // local to this function, and this function's `name` cannot be bound there).
            case Expr.Lambda:
                return (null, null);

            default:
                return TryFindLocalLetInChildren(name, body);
        }
    }

    private static (Expr? Rhs, Expr? Scope) TryFindLocalLetInRecursiveGroup(
        string name,
        RecursiveGroupExpr group)
    {
        // Every member name is recursively in scope in all member values and in the continuation,
        // so a matching member shadows the searched outer binding throughout.
        if (group.Bindings.Any(
            binding => string.Equals(binding.Name, name, StringComparison.Ordinal)))
        {
            return (null, null);
        }

        foreach ((_, Expr value) in group.Bindings)
        {
            var found = TryFindLocalLet(name, value);
            if (found.Rhs is not null)
            {
                return found;
            }
        }

        return TryFindLocalLet(name, group.Body);
    }

    private static (Expr? Rhs, Expr? Scope) TryFindLocalLetInMatch(string name, Expr.Match m)
    {
        var found = TryFindLocalLet(name, m.Value);
        if (found.Rhs is not null)
        {
            return found;
        }

        foreach (var c in m.Cases)
        {
            // A pattern binding of the same name shadows the let we are after in that arm.
            if (PatternBinds(c.Pattern, name))
            {
                continue;
            }

            found = TryFindLocalLet(name, c.Body);
            if (found.Rhs is not null)
            {
                return found;
            }

            if (c.Guard is not null)
            {
                found = TryFindLocalLet(name, c.Guard);
                if (found.Rhs is not null)
                {
                    return found;
                }
            }
        }

        return (null, null);
    }

    private static (Expr? Rhs, Expr? Scope) TryFindLocalLetInChildren(string name, Expr body)
    {
        foreach (var child in EnumerateChildren(body))
        {
            var found = TryFindLocalLet(name, child);
            if (found.Rhs is not null)
            {
                return found;
            }
        }

        return (null, null);
    }

    private static (Expr? Rhs, Expr? Scope) FirstFound((Expr? Rhs, Expr? Scope) first, System.Func<(Expr? Rhs, Expr? Scope)> second)
    {
        return first.Rhs is not null ? first : second();
    }

    /// <summary>
    /// True when <paramref name="arg"/> resolves to the sole nullary constructor of its type — a
    /// value whose cell can never be observably overwritten by in-place reuse (see the file header).
    /// Follows top-level value aliases (e.g. <c>Ashes.Collection.Map.empty → Empty</c>), cycle-guarded.
    /// </summary>
    private bool IsNullarySeed(Expr arg, HashSet<string> visiting)
    {
        switch (arg)
        {
            case Expr.Var v:
                if (_constructorSymbols.TryGetValue(v.Name, out var ctor))
                {
                    return IsSoleNullaryConstructor(ctor);
                }

                if (visiting.Add(v.Name) && _maValueRhs.TryGetValue(v.Name, out var rhs))
                {
                    return IsNullarySeed(rhs, visiting);
                }

                return false;

            case Expr.QualifiedVar qv:
                var resolved = ResolveSpecializableCalleeName(qv);
                if (resolved is not null && visiting.Add(resolved) && _maValueRhs.TryGetValue(resolved, out var qrhs))
                {
                    return IsNullarySeed(qrhs, visiting);
                }

                return false;

            default:
                return false;
        }
    }

    private bool IsSoleNullaryConstructor(ConstructorSymbol ctor)
    {
        if (ctor.Arity != 0 || !_typeSymbols.TryGetValue(ctor.ParentType, out var typeSym))
        {
            return false;
        }

        int nullaryCount = 0;
        foreach (var c in typeSym.Constructors)
        {
            if (c.Arity == 0)
            {
                nullaryCount++;
            }
        }

        return nullaryCount == 1;
    }

    /// <summary>
    /// True when <paramref name="arg"/> is a syntactically fully-fresh allocation: a saturated
    /// constructor application, a scalar/string literal, or a tuple/list/cons/record literal, whose
    /// every sub-expression is itself fully fresh. Crucially it contains <b>no variable reference</b>
    /// (no <c>Var</c>/<c>QualifiedVar</c>, no <c>Call</c> to a non-constructor) — a variable could
    /// alias shared data or introduce internal sharing (e.g. <c>let x = Node(..) in Node(0, x, x)</c>),
    /// which reuse could then corrupt. With no variables the value is a fresh tree with no internal
    /// sharing, reachable only through this one argument reference, hence a sound move. A bare
    /// (unapplied) <c>Var</c> is never fresh here — nullary seeds go through <see cref="IsNullarySeed"/>.
    /// </summary>
    private bool IsFullyFreshConstruction(Expr arg)
    {
        switch (arg)
        {
            case Expr.IntLit:
            case Expr.UIntLit:
            case Expr.BigIntLit:
            case Expr.FloatLit:
            case Expr.StrLit or Expr.RuneLit:
            case Expr.BoolLit:
                return true;

            // A bare name is fresh only when it is the sole nullary constructor of its type — a
            // 0-field cell whose reuse-overwrite is a no-op even if shared (the seed rule). Any other
            // variable may alias shared data, so it breaks freshness.
            case Expr.Var:
            case Expr.QualifiedVar:
                return IsNullarySeed(arg, new HashSet<string>(StringComparer.Ordinal));

            case Expr.TupleLit t:
                return t.Elements.All(IsFullyFreshConstruction);
            case Expr.ListLit lst:
                return lst.Elements.All(IsFullyFreshConstruction);
            case Expr.Cons cons:
                return IsFullyFreshConstruction(cons.Head) && IsFullyFreshConstruction(cons.Tail);
            case Expr.RecordLit rec:
                return rec.Fields.All(f => IsFullyFreshConstruction(f.Value));

            case Expr.Call:
                {
                    var args = new List<Expr>();
                    var head = CollectCallArgs(arg, args);
                    // Only a saturated application of a data constructor is a fresh allocation; any
                    // other call may return an aliased/shared (or reuse-rewritten) value.
                    if (head is Expr.Var hv
                        && _constructorSymbols.TryGetValue(hv.Name, out var ctor)
                        && args.Count == ctor.Arity)
                    {
                        return args.All(IsFullyFreshConstruction);
                    }

                    return false;
                }

            default:
                return false;
        }
    }

    /// <summary>
    /// Computes the result-reachability (may-alias) summary (<see cref="_maResultReach"/>) as a monotone
    /// least fixpoint: every registered function starts with empty reach and not poisoned, and each pass
    /// recomputes its result-reach from its body under the current summaries, unioning the growth in,
    /// until stable. Starting from the empty (bottom) approximation and only growing is the sound
    /// direction for a MAY-analysis (over-approximation): an under-computed early pass can only stay
    /// smaller, never over-claim confinement. Recursion is handled naturally — a self/mutual call reads
    /// the callee's current (growing) summary — so a recursive builder converges without a special cycle
    /// rule; a poison source (a global reference, an unmodeled node, or internal sharing) is detected
    /// directly in the body and propagates through the fixpoint.
    /// </summary>
    private void ComputeResultReach()
    {
        _maResultReach.Clear();
        _maResultReachDependents.Clear();
        var worklist = new Queue<FuncKey>();
        var queued = new HashSet<FuncKey>();
        foreach (FuncKey name in _maFuncs.Keys)
        {
            _maResultReach[name] = ReachBottom();
            worklist.Enqueue(name);
            queued.Add(name);
        }

        while (worklist.TryDequeue(out FuncKey name))
        {
            queued.Remove(name);
            ResultReachState computed = ComputeResultReachForFunction(name, _maFuncs[name]);
            ResultReachState merged = ReachJoin(_maResultReach[name], computed);
            if (ReachEquals(_maResultReach[name], merged))
            {
                continue;
            }

            _maResultReach[name] = merged;
            EnqueueResultReachDependents(name, worklist, queued);
        }
    }

    // The roots a function's result may hold more than once (a count at the cap, a value beside one of its
    // own parts, or a root a callee holds more than once), collected while its reach is evaluated.
    private readonly Dictionary<FuncKey, HashSet<string>> _maSharedRoots = new();

    [ThreadStatic]
    private static HashSet<string>? s_reachSharedRoots;

    private static void SetReachSharedRoots(HashSet<string>? roots) => s_reachSharedRoots = roots;

    private static void NoteSharedToken(string token)
    {
        int slash = token.IndexOf('/');
        string name = UntagRoot(slash < 0 ? token : token.Substring(0, slash));
        if (name.Length > 0 && name[0] != '#')
        {
            s_reachSharedRoots?.Add(name);
        }
    }

    // The taken-over record's reach mode: a call result whose owned slot a loop or return freed the
    // spine of, handing its elements to the result, is a fresh value of the function's own ("#S"),
    // never a reach of that call's arguments. The main reach follows the arguments, since a generic
    // callee's result may hold them; lowering kept this one in an owned slot, where it holds its own
    // references (see the record proof in Lowering.TakenOverRecord). Null outside that mode.
    private HashSet<Expr>? _maRecordReachCuts;

    // The unstripped reach of a function's result in the record mode, paths kept.
    private ResultReachState? ComputeRecordReach(FuncKey function, HashSet<Expr> cuts)
    {
        if (!_maFuncs.TryGetValue(function, out var info))
        {
            return null;
        }

        var env = new Dictionary<string, ResultReachState>(StringComparer.Ordinal);
        foreach (string parameter in info.Params)
        {
            env[parameter] = new ResultReachState(
                new Dictionary<string, int>(StringComparer.Ordinal) { [parameter] = 1 },
                ResultReachCause.None);
        }

        int savedToken = _maReachToken;
        var savedSelf = _maSelfRecursive;
        var savedCurrent = _maCurrentResultReachFunction;
        _maReachToken = 0;
        _maCurrentResultReachFunction = function;
        _maSelfRecursive = _maNestedRecursive.TryGetValue(function, out var nested)
            ? (function, nested.Recursive, nested.RecursiveName, nested.Outer, nested.Acc)
            : null;
        _maRecordReachCuts = cuts;
        bool hadSummary = _maResultReach.TryGetValue(function, out ResultReachState original);
        try
        {
            // The function's own calls read its record-mode summary, iterated to a fixpoint from the
            // bottom: the main summary still follows the arguments of the calls cut here.
            IReadOnlyDictionary<string, FuncKey> scope = _maFunctionScopes.GetValueOrDefault(function)
                ?? new Dictionary<string, FuncKey>(StringComparer.Ordinal);
            return RecordReachFixpoint(function, info.Body, env, scope);
        }
        finally
        {
            if (hadSummary)
            {
                _maResultReach[function] = original;
            }
            else
            {
                _maResultReach.Remove(function);
            }

            _maRecordReachCuts = null;
            _maSelfRecursive = savedSelf;
            _maCurrentResultReachFunction = savedCurrent;
            _maReachToken = savedToken;
        }
    }

    // The record mode's own summary of the function, with paths: its calls to itself compose a path
    // below each argument instead of the main reach's component, so a tail's fields keep their types.
    private ResultReachState? _maRecordSelfReach;
    private FuncKey? _maRecordFunction;

    private ResultReachState RecordSelfCompose(
        ResultReachState selfPaths,
        List<string> parameters,
        List<Expr> args,
        Dictionary<string, ResultReachState> env,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        ResultReachCause causes = selfPaths.Causes;
        foreach ((string token, int mult) in selfPaths.Counts)
        {
            int slash = token.IndexOf('/');
            string root = slash < 0 ? token : token.Substring(0, slash);
            string path = slash < 0 ? "" : token.Substring(slash);
            if (root.StartsWith("#S", StringComparison.Ordinal) || root.StartsWith("#F", StringComparison.Ordinal))
            {
                counts[token] = Math.Min(ReachCap, counts.GetValueOrDefault(token) + mult);
                continue;
            }

            int index = parameters.IndexOf(UntagRoot(root));
            if (index < 0 || index >= args.Count)
            {
                return ReachPoisoned(ResultReachCause.ConservativeUnknown);
            }

            ResultReachState argument = ResultReach(args[index], env, scope);
            causes |= argument.Causes;
            foreach ((string argumentToken, int argumentMult) in argument.Counts)
            {
                string composed = NormalizeRecordPath(argumentToken + path);
                counts[composed] = Math.Min(ReachCap, counts.GetValueOrDefault(composed) + (mult * argumentMult));
            }
        }

        return new ResultReachState(counts, causes);
    }

    // Runs of tails collapse to one: a tail has its list's type, so the fixpoint stays finite.
    private static string NormalizeRecordPath(string token)
    {
        string normalized = token;
        while (normalized.Contains("/1/1", StringComparison.Ordinal))
        {
            normalized = normalized.Replace("/1/1", "/1", StringComparison.Ordinal);
        }

        return normalized;
    }

    // The record mode's summary keeps paths and the "#S" values, and drops binding identity tokens.
    private static ResultReachState RecordSummaryOf(ResultReachState reach)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach ((string token, int mult) in reach.Counts)
        {
            if (token.StartsWith("#B", StringComparison.Ordinal))
            {
                continue;
            }

            string prefix = token.StartsWith("#S", StringComparison.Ordinal) ? "#S" : token.StartsWith("#F", StringComparison.Ordinal) ? "#F" : "";
            string normalized = NormalizeRecordPath(prefix.Length > 0 ? prefix + token.Substring(token.IndexOf('/') is int s && s > 0 ? s : token.Length) : token);
            // A "#S" of the summary stands for each call's own owned list, a distinct value per call:
            // held at presence. A body holding its own twice says so in its local "#S<n>" count.
            counts[normalized] = normalized.StartsWith('#')
                ? 1
                : Math.Min(ReachCap, counts.GetValueOrDefault(normalized) + mult);
        }

        return new ResultReachState(counts, reach.Causes);
    }

    private ResultReachState? RecordReachFixpoint(
        FuncKey function,
        Expr body,
        Dictionary<string, ResultReachState> env,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        ResultReachState current = ReachBottom();
        _maRecordFunction = function;
        try
        {
            for (int round = 0; round < 16; round++)
            {
                _maResultReach[function] = StripSyntheticTokens(current);
                _maRecordSelfReach = current;
                _maReachToken = 0;
                ResultReachState reach = ResultReach(body, env, scope);
                ResultReachState next = RecordSummaryOf(reach);
                if (ReachEquals(next, current))
                {
                    return reach;
                }

                current = ReachJoin(current, next);
            }

            return null;
        }
        finally
        {
            _maRecordSelfReach = null;
            _maRecordFunction = null;
        }
    }

    private IReadOnlyList<string>? RecordReachParameters(FuncKey function)
        => _maFuncs.TryGetValue(function, out var info) ? info.Params : null;

    private ResultReachState ComputeResultReachForFunction(
        FuncKey function,
        (List<string> Params, Expr Body) info)
    {
        if (!_maSharedRoots.TryGetValue(function, out HashSet<string>? sharedRoots))
        {
            sharedRoots = new HashSet<string>(StringComparer.Ordinal);
            _maSharedRoots[function] = sharedRoots;
        }

        SetReachSharedRoots(sharedRoots);
        var env = new Dictionary<string, ResultReachState>(StringComparer.Ordinal);
        foreach (string parameter in info.Params)
        {
            env[parameter] = new ResultReachState(
                new Dictionary<string, int>(StringComparer.Ordinal) { [parameter] = 1 },
                ResultReachCause.None);
        }

        _maReachToken = 0;
        _maCurrentResultReachFunction = function;
        _maSelfRecursive = _maNestedRecursive.TryGetValue(function, out var nested)
            ? (function, nested.Recursive, nested.RecursiveName, nested.Outer, nested.Acc)
            : null;
        IReadOnlyDictionary<string, FuncKey> scope = _maFunctionScopes.GetValueOrDefault(function)
            ?? new Dictionary<string, FuncKey>(StringComparer.Ordinal);
        ResultReachState computed = StripSyntheticTokens(ResultReach(info.Body, env, scope));
        _maSelfRecursive = null;
        SetReachSharedRoots(null);
        _maCurrentResultReachFunction = null;
        return computed;
    }

    private void EnqueueResultReachDependents(
        FuncKey function,
        Queue<FuncKey> worklist,
        HashSet<FuncKey> queued)
    {
        if (!_maResultReachDependents.TryGetValue(function, out HashSet<FuncKey>? dependents))
        {
            return;
        }

        foreach (FuncKey dependent in dependents)
        {
            if (queued.Add(dependent))
            {
                worklist.Enqueue(dependent);
            }
        }
    }

    private void RecordResultReachDependency(FuncKey callee)
    {
        if (_maCurrentResultReachFunction is not { } caller)
        {
            return;
        }

        if (!_maResultReachDependents.TryGetValue(callee, out HashSet<FuncKey>? dependents))
        {
            dependents = [];
            _maResultReachDependents.Add(callee, dependents);
        }

        dependents.Add(caller);
    }

    /// <summary>
    /// Expression-level freshness for every sub-expression <see cref="ResultReach"/> visits while
    /// walking <paramref name="function"/>'s body, keyed by node identity. Must run only after
    /// <see cref="ComputeResultReach"/> has converged (<c>_maResultReach</c> stable for every function):
    /// this re-walks the body exactly once more with the same env-construction rules, now with
    /// recording turned on, so it reproduces the converged pass's per-node verdicts rather than an
    /// earlier, not-yet-stable iteration's.
    /// </summary>
    private Dictionary<Expr, bool> ComputeExpressionFreshness(FuncKey function, (List<string> Params, Expr Body) info)
    {
        var env = new Dictionary<string, ResultReachState>(StringComparer.Ordinal);
        foreach (var p in info.Params)
        {
            env[p] = new ResultReachState(
                new Dictionary<string, int>(StringComparer.Ordinal) { [p] = 1 },
                ResultReachCause.None);
        }

        var map = new Dictionary<Expr, bool>(ReferenceEqualityComparer.Instance);
        _maExpressionFreshness = map;
        _maReachToken = 0;
        _maSelfRecursive = _maNestedRecursive.TryGetValue(function, out var nr)
            ? (function, nr.Recursive, nr.RecursiveName, nr.Outer, nr.Acc)
            : null;
        IReadOnlyDictionary<string, FuncKey> scope = _maFunctionScopes.GetValueOrDefault(function)
            ?? new Dictionary<string, FuncKey>(StringComparer.Ordinal);
        ResultReach(info.Body, env, scope);
        _maSelfRecursive = null;
        _maExpressionFreshness = null;
        return map;
    }

    private static ResultReachState ReachBottom()
        => new(new Dictionary<string, int>(StringComparer.Ordinal), ResultReachCause.None);

    // The fully conservative verdict: the result is not provably confined to the parameters, and the
    // values the unproven construct could see were not enumerated either, so neither the reach nor the
    // whole-reach account says anything about it. A site whose inputs ARE known reports them through
    // ReachExposed instead and keeps its account complete.
    private static ResultReachState ReachPoisoned(ResultReachCause cause = ResultReachCause.UnmodelledReach)
        => new(
            new Dictionary<string, int>(StringComparer.Ordinal),
            cause | ResultReachCause.UnenumeratedInputs);

    // An unproven result built only from values this walk enumerated, <paramref name="inputs"/> being
    // their summed reach. The unknown construct may hand back any of them or one of their sub-cells,
    // so each is reached at exactly the depth it was exposed at; it may equally hand back a global or
    // a freshly allocated value, which is what <paramref name="cause"/> records.
    // Exposure travels on tagged paths, which stay out of the published may-alias set. Answering
    // "which parameters may the result alias" is what the poison flag is for, and every reader of
    // that set already treats a poisoned summary as knowing nothing; changing it here would move
    // decisions that have nothing to do with the question being asked. What the tagged paths add is
    // the one thing poison cannot express — the depth the exposure happened at, which is what proves
    // a parameter handed over in pieces never comes back whole.
    private static ResultReachState ReachExposed(ResultReachState inputs, ResultReachCause cause)
        => new(TagExposedPaths(inputs.Counts), inputs.Causes | cause, inputs.Whole, Held: HeldPartReachEnabled ? HeldBy(inputs).Exposed() : null);

    // Re-tags a reach substituted for an exposed root of a callee's summary: what that callee exposed,
    // this caller exposes too.
    private static ResultReachState TagExposed(ResultReachState reach)
        => new(TagExposedPaths(reach.Counts), reach.Causes, reach.Whole, Held: reach.Held?.Exposed());

    // Prefixes every path with the exposure tag, a character no identifier or synthetic token segment
    // contains. An already tagged path stays as it is: exposing what an earlier exposure produced is
    // still one exposure, and double tagging would lose the root's name.
    private static Dictionary<string, int> TagExposedPaths(Dictionary<string, int> counts)
    {
        var tagged = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach ((string path, int multiplicity) in counts)
        {
            tagged[IsExposedRoot(path) ? path : ExposedTag + path] = multiplicity;
        }

        return tagged;
    }

    private static bool IsExposedRoot(string root) => root.Length > 0 && root[0] == ExposedTag;

    private static string UntagRoot(string root) => IsExposedRoot(root) ? root[1..] : root;

    // Sequential composition (simultaneously-live heap positions — a constructor's heap fields, an
    // aggregate's elements): multiplicities add, so a parameter reachable through two positions reaches
    // the cap and poisons (internal sharing — a moved argument would be doubly aliased in the result).
    private static ResultReachState ReachSum(
        ResultReachState a,
        ResultReachState b)
    {
        var counts = new Dictionary<string, int>(a.Counts, StringComparer.Ordinal);
        ResultReachCause causes = a.Causes | b.Causes;
        foreach (var (k, v) in b.Counts)
        {
            int nv = (counts.TryGetValue(k, out var e) ? e : 0) + v;
            counts[k] = nv >= ReachCap ? ReachCap : nv;
        }

        foreach (var (k, v) in counts)
        {
            if (v >= ReachCap)
            {
                NoteSharedToken(k);
            }
        }

        foreach (var v in counts.Values)
        {
            if (v >= ReachCap)
            {
                causes |= ResultReachCause.InternalSharing;
            }
        }

        // Internal-sharing at the cell-identity level: two SIMULTANEOUSLY-live tokens where one is a
        // proper path-ancestor of the other (e.g. "map" and "map/1", or a fresh "#3" and "#3/0") mean the
        // result embeds both a value AND one of its own sub-cells — the sub-cell is reachable through two
        // paths, exactly the internal sharing the entry copy exists to unshare. Disjoint sibling sub-cells
        // ("map/1" and "map/2") are NOT in an ancestor relation, so partitioning a value and re-embedding
        // its distinct parts (a rebalance/rebuild) never falsely poisons. Only summed (simultaneously-live)
        // positions are checked — branch joins (ReachMax) never manufacture this.
        if (s_reachSharedRoots is not null && HasPathAncestorPair(counts))
        {
            foreach (string k in counts.Keys)
            {
                NoteSharedToken(k);
            }
        }

        if ((causes & ResultReachCause.InternalSharing) == ResultReachCause.None
            && HasPathAncestorPair(counts))
        {
            causes |= ResultReachCause.InternalSharing;
        }

        return new ResultReachState(counts, causes, Held: MergeHeld(a, b));
    }

    // True when the token set contains a proper path-ancestor/descendant pair: some key k and another key
    // equal to k + "/" + suffix. Path segments are separated by '/', which no identifier or synthetic
    // token segment contains, so a prefix up to a '/' boundary is a genuine containment relation.
    private static bool HasPathAncestorPair(Dictionary<string, int> counts)
    {
        // Asked from the descendant's side: a path has few ancestors, a sum may hold thousands of paths.
        Dictionary<string, int>.AlternateLookup<ReadOnlySpan<char>> paths = counts.GetAlternateLookup<ReadOnlySpan<char>>();
        foreach (string inner in counts.Keys)
        {
            // A boundary with nothing behind it names no sub-cell.
            for (int i = inner.IndexOf('/'); i >= 0 && i < inner.Length - 1; i = inner.IndexOf('/', i + 1))
            {
                if (paths.ContainsKey(inner.AsSpan(0, i)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // Extends every token in a reach by a heap-field position: destructuring a value's field <c>field</c>
    // yields a DISTINCT sub-cell of every cell the value may alias, so each token k becomes "k/field".
    // Distinct fields therefore stay disjoint (siblings), while a field of a field nests deeper — the path
    // records the containment used by <see cref="HasPathAncestorPair"/>.
    private static ResultReachState ExtendPaths(
        ResultReachState r,
        int field)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (k, v) in r.Counts)
        {
            counts[k + "/" + field] = v;
        }

        return new ResultReachState(counts, r.Causes, Held: r.Held?.Field(FieldSegment(field)));
    }

    // Branch join (if/match arms — at most one executes): multiplicities take the max, so distinct arms
    // never manufacture sharing.
    private static ResultReachState ReachMax(
        ResultReachState a,
        ResultReachState b)
    {
        var counts = new Dictionary<string, int>(a.Counts, StringComparer.Ordinal);
        foreach (var (k, v) in b.Counts)
        {
            counts[k] = counts.TryGetValue(k, out var e) && e > v ? e : v;
        }

        IReadOnlySet<string>? whole = a.Whole is null && b.Whole is null
            ? null
            : new HashSet<string>(a.WholeRoots.Concat(b.WholeRoots), StringComparer.Ordinal);
        return new ResultReachState(counts, a.Causes | b.Causes, whole, MergeSpine(a, b), MergeDeep(a, b), MergeHeld(a, b));
    }

    // Fixpoint join: identical to the branch max (grow reach sets / poison until stable).
    private static ResultReachState ReachJoin(
        ResultReachState a,
        ResultReachState b)
        => ReachMax(a, b);

    // Scale by a callee's per-parameter multiplicity: a callee embedding a parameter twice doubles the
    // reach of the argument bound to it (again capped into poison at the sharing boundary).
    private static ResultReachState ReachScale(
        ResultReachState a,
        int factor)
    {
        if (factor <= 0)
        {
            return ReachBottom();
        }

        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        ResultReachCause causes = a.Causes;
        foreach (var (k, v) in a.Counts)
        {
            int nv = v * factor;
            if (nv >= ReachCap)
            {
                NoteSharedToken(k);
                nv = ReachCap;
                causes |= ResultReachCause.InternalSharing;
            }

            counts[k] = nv;
        }

        return new ResultReachState(counts, causes, Held: a.Held);
    }

    private static bool ReachEquals(
        ResultReachState a,
        ResultReachState b)
    {
        if (a.Causes != b.Causes || a.Counts.Count != b.Counts.Count || !a.WholeRoots.SetEquals(b.WholeRoots) || !SameSpine(a, b) || !SameDeep(a, b) || !SameHeld(a, b))
        {
            return false;
        }

        foreach (var (k, v) in a.Counts)
        {
            if (!b.Counts.TryGetValue(k, out var bv) || bv != v)
            {
                return false;
            }
        }

        return true;
    }

    // A fresh per-binding synthetic identity token, reach {token:1}. Summed into a binding's env reach so
    // multiplicity of a fresh (non-parameter) heap value is tracked exactly as for a parameter.
    // In the record mode a value the function constructs is a value of its own ("#F"), which the record
    // proof declines: it cannot tell whether the function also releases it. Outside the mode, nothing.
    private ResultReachState WithRecordConstruction(ResultReachState reach)
    {
        if (_maRecordReachCuts is null)
        {
            return reach;
        }

        var counts = new Dictionary<string, int>(StringComparer.Ordinal) { ["#F" + _maReachToken] = 1 };
        _maReachToken++;
        return ReachSum(reach, new ResultReachState(counts, ResultReachCause.None));
    }

    private ResultReachState TokenReach()
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal) { [(_maRecordReachCuts is null ? "#" : "#B") + _maReachToken] = 1 };
        _maReachToken++;
        return new ResultReachState(counts, ResultReachCause.None);
    }

    // Collapses a working reach to the stored per-function summary: each path token is reduced to its ROOT
    // (the segment before the first '/'), synthetic '#'-rooted identity tokens are dropped (they are local
    // to one function's ResultReach pass and must never be stored or reach IsResultAliasMove), and each
    // surviving real parameter is recorded at presence (multiplicity 1) — a parameter reached through two
    // DISJOINT sub-cells ("map/1" and "map/2") is reached once, not twice; a genuine same-cell double
    // (which would be internal sharing) already set poison during the sum before this collapse. Poison is
    // preserved. The result keys are exactly parameter names, each still carrying the exposure tag if it
    // had one, so IsResultAliasMove/CallReach can map them back to the parameter either way.
    private static ResultReachState StripSyntheticTokens(
        ResultReachState r)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var whole = new HashSet<string>(StringComparer.Ordinal);
        var spine = new HashSet<string>(StringComparer.Ordinal);
        var deep = new HashSet<string>(StringComparer.Ordinal);
        // The paths a value taken out of a cell of this body really has are read beside the summed ones.
        foreach (string k in r.Held is { } held ? r.Counts.Keys.Concat(held.AllPaths()) : r.Counts.Keys)
        {
            int slash = k.IndexOf('/');
            string root = slash < 0 ? k : k.Substring(0, slash);
            string name = UntagRoot(root);
            if (name.Length == 0 || name[0] == '#')
            {
                continue;
            }

            counts[root] = 1;
            if (slash < 0)
            {
                whole.Add(root);
            }

            if (slash < 0 || IsSpinePath(k.Substring(slash + 1)))
            {
                spine.Add(root);
            }

            if (slash >= 0 && IsBelowElementPath(k.Substring(slash + 1)))
            {
                deep.Add(root);
            }
        }

        // The spine and below-element accounts take part in the fixpoint's convergence test, so they
        // are kept only while a rule reads them: with both off the analysis is the one without them.
        bool tracked = SpineReachRuleEnabled || TakenOverRecordRuleEnabled;
        return new ResultReachState(counts, r.Causes, whole, tracked ? spine : null, tracked ? deep : null, r.Held?.Summarized());
    }

    // Whether a path below a root may name a list spine: a run of tails ("1") ending there, or any
    // segment the analysis cannot read as an element ("*", a field name). A head ("0") or an
    // element of a callee's ("e") ends the spine.
    private static bool IsSpinePath(string path)
    {
        foreach (string segment in path.Split('/'))
        {
            if (string.Equals(segment, "1", StringComparison.Ordinal))
            {
                continue;
            }

            return !string.Equals(segment, "0", StringComparison.Ordinal) && !string.Equals(segment, "e", StringComparison.Ordinal);
        }

        return true;
    }

    // Whether a path below a root goes below a list element: a run of tails, a head ("0") or a callee's
    // element ("e"), then any further segment; a segment the analysis cannot read is below too.
    private static bool IsBelowElementPath(string path)
    {
        bool atElement = false;
        foreach (string segment in path.Split('/'))
        {
            if (atElement)
            {
                return true;
            }

            if (string.Equals(segment, "1", StringComparison.Ordinal))
            {
                continue;
            }

            if (string.Equals(segment, "0", StringComparison.Ordinal) || string.Equals(segment, "e", StringComparison.Ordinal))
            {
                atElement = true;
                continue;
            }

            return true;
        }

        return false;
    }

    private static IReadOnlySet<string>? MergeDeep(ResultReachState a, ResultReachState b)
        => a.Deep is null && b.Deep is null
            ? null
            : new HashSet<string>((a.Deep ?? (IEnumerable<string>)a.Counts.Keys).Concat(b.Deep ?? (IEnumerable<string>)b.Counts.Keys), StringComparer.Ordinal);

    private static bool SameDeep(ResultReachState a, ResultReachState b)
        => (a.Deep is null && b.Deep is null)
            || (a.Deep is { } left && b.Deep is { } right && left.SetEquals(right));

    private static IReadOnlySet<string>? MergeSpine(ResultReachState a, ResultReachState b)
        => a.Spine is null && b.Spine is null
            ? null
            : new HashSet<string>(SpineOrEveryRoot(a).Concat(SpineOrEveryRoot(b)), StringComparer.Ordinal);

    // A state without a spine account holds a spine of every root it names (none, for the bottom).
    private static IEnumerable<string> SpineOrEveryRoot(ResultReachState state)
        => state.Spine ?? (IEnumerable<string>)state.Counts.Keys;

    private static bool SameSpine(ResultReachState a, ResultReachState b)
        => (a.Spine is null && b.Spine is null)
            || (a.Spine is { } left && b.Spine is { } right && left.SetEquals(right));

    // Extends every token by an element position: a callee whose result keeps only elements of its
    // parameter (never the spine) holds elements of the argument, which a caller's summary reads as
    // not reaching the argument's spine.
    private static ResultReachState ExtendPathsElement(ResultReachState r)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (k, v) in r.Counts)
        {
            counts[k + "/e"] = v;
        }

        return new ResultReachState(counts, r.Causes, Held: r.Held?.AnyField("e"));
    }

    private static bool SpineReachRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_GENERICSPINERELEASE") is null;

    // Extends every token by an unspecified sub-cell position: a callee that reaches its parameter
    // only through destructured components hands the caller a value containing parts of the
    // argument, never the argument itself, so the argument's roots must not read as reached whole.
    private static ResultReachState ExtendPathsComponent(
        ResultReachState r)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (k, v) in r.Counts)
        {
            counts[k + "/*"] = v;
        }

        return new ResultReachState(counts, r.Causes, Held: r.Held?.AnyField("*"));
    }

    /// <summary>
    /// The result-reach of <paramref name="e"/> as the returned value of a function body: the set of the
    /// enclosing function's parameters (with multiplicity) the value may alias, plus a poison flag when
    /// the value is not provably confined to those parameters. <paramref name="env"/> maps each in-scope
    /// name to its reach (each parameter to itself; let/pattern bindings to the reach of what they bind).
    /// A bare free reference (a top-level/global binding or unmodeled name), a non-sole nullary or
    /// partially-applied constructor, an unresolved/under-or-over-applied call, or any unmodeled node
    /// poisons; the conservative default is poison, so an unproven shape never over-claims confinement.
    /// </summary>
    private ResultReachState ResultReach(
        Expr e,
        Dictionary<string, ResultReachState> env,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        if (_maRecordReachCuts is { } cuts && cuts.Contains(e))
        {
            var cut = new Dictionary<string, int>(StringComparer.Ordinal) { ["#S" + _maReachToken] = 1 };
            _maReachToken++;
            return new ResultReachState(cut, ResultReachCause.None);
        }

        var result = ResultReachCore(e, env, scope);
        RecordExpressionFreshness(e, result);
        return result;
    }

    // Every node ResultReach visits is, by construction, exactly the set of sub-expressions whose
    // freshness matters below the whole-function-result level (see ExpressionFreshness on
    // FunctionOwnershipSummary): a let/let-result value and body, an if/match arm, a match scrutinee,
    // an aggregate literal's elements, a call's arguments. Recording each one's verdict here — rather
    // than forking a parallel traversal — guarantees the expression-level fact can never drift from the
    // already-audited whole-function fixpoint it generalizes. Only active during the dedicated
    // post-fixpoint recording pass (see ComputeExpressionFreshness); a null map during the hot
    // while-changed fixpoint loop makes this a no-op there, so recording cannot affect convergence.
    private void RecordExpressionFreshness(Expr e, ResultReachState result)
    {
        if (_maExpressionFreshness is { } map)
        {
            map[e] = result is { Poison: false, Counts.Count: 0 };
        }
    }

    private ResultReachState ResultReachCore(
        Expr e,
        Dictionary<string, ResultReachState> env,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        if (ResultReachIsCopyScalar(e))
        {
            return ReachBottom();
        }

        switch (e)
        {
            case Expr.Var v:
                return ResultReachVar(v, env);

            case Expr.QualifiedVar qualified:
                return ResultReachQualifiedVar(qualified, env);

            // Control flow: the returned value is one of the arms; the scrutinee/condition is not part
            // of the returned value (but a match's scrutinee reach flows into its pattern bindings).
            case Expr.If i:
                return ReachMax(ResultReach(i.Then, env, scope), ResultReach(i.Else, env, scope));
            case Expr.Match m:
                return MatchReach(m, env, scope);

            case Expr.Let l:
                return ResultReach(
                    l.Body,
                    ExtendEnv(env, l.Name, ReachSum(ResultReach(l.Value, env, scope), TokenReach())),
                    ExtendFuncScope(scope, l, l.Name));
            case Expr.LetResult lr:
                return ResultReach(
                    lr.Body,
                    ExtendEnv(env, lr.Name, ReachSum(ResultReach(lr.Value, env, scope), TokenReach())),
                    ExtendFuncScope(scope, lr, lr.Name));
            case Expr.LetRecursive lrec:
                // A self-referential local binding is not modeled; treat any use of it as poison.
                return ResultReach(
                    lrec.Body,
                    ExtendEnv(env, lrec.Name, ReachPoisoned()),
                    ExtendFuncScope(scope, lrec, lrec.Name));

            // Aggregate/list literals: every element is simultaneously live, so reach sums.
            case Expr.Cons cons:
                return ResultReachCell([cons.Head, cons.Tail], env, scope);
            case Expr.ListLit { Elements.Count: 0 }:
                return ReachBottom();
            case Expr.ListLit lst:
                List<ResultReachState> elements = [.. lst.Elements.Select(element => ResultReach(element, env, scope))];
                return HoldingElements(WithRecordConstruction(SumReach(elements)), elements);
            case Expr.TupleLit t:
                return ResultReachCell(t.Elements, env, scope);
            case Expr.RecordLit rec:
                return WithRecordConstruction(ResultReachRecordLit(rec, env, scope));
            case Expr.RecordUpdate update:
                return ResultReachRecordUpdate(update, env, scope);

            case Expr.Call:
                return CallReach(e, env, scope);

            default:
                // Unmodeled node (Lambda, Await, Result pipes, …): not provably confined.
                return ReachPoisoned();
        }
    }

    // Literal and arithmetic/comparison/bitwise/shift results are copy-typed scalars — they reach no
    // heap cell, so they are confined and reach no parameter.
    private static bool ResultReachIsCopyScalar(Expr e)
    {
        return e is Expr.IntLit or Expr.UIntLit or Expr.BigIntLit or Expr.FloatLit or Expr.StrLit or Expr.RuneLit
            or Expr.BoolLit
            or Expr.Add or Expr.Subtract or Expr.Multiply or Expr.Divide or Expr.Modulo
            or Expr.BitwiseAnd or Expr.BitwiseOr or Expr.BitwiseXor
            or Expr.ShiftLeft or Expr.ShiftRight or Expr.BitwiseNot or Expr.LogicalNot
            or Expr.LogicalAnd or Expr.LogicalOr
            or Expr.GreaterThan or Expr.LessThan or Expr.GreaterOrEqual or Expr.LessOrEqual
            or Expr.Equal or Expr.NotEqual;
    }

    private ResultReachState ResultReachVar(
        Expr.Var v,
        Dictionary<string, ResultReachState> env)
    {
        if (env.TryGetValue(v.Name, out var bound))
        {
            return bound;
        }

        if (_constructorSymbols.TryGetValue(v.Name, out var ctor))
        {
            // A nullary constructor value reaches no parameter; it is confined only when it is
            // the sole nullary constructor of its type (a no-op-safe tag cell). Any other nullary
            // (a possibly-shared non-sole singleton) or a partially-applied constructor poisons.
            return ctor.Arity == 0 && IsSoleNullaryConstructor(ctor) ? ReachBottom() : ReachPoisoned();
        }

        // A registered nonlocal value is a top-level/global reach. A name absent from the binding
        // census is conservatively unknown rather than guessed to be global.
        return ReachPoisoned(
            _maValueRhs.ContainsKey(v.Name)
                ? ResultReachCause.GlobalOrTopLevelReach
                : ResultReachCause.ConservativeUnknown);
    }

    // A dotted name whose first segment is a bound local reads a field of that binding's value, so the
    // result reaches whatever the binding reaches, through the named field's own sub-cell (one path
    // segment per dotted segment, so a field of a field nests deeper). Any other dotted name is a
    // module member: a global reach.
    private static ResultReachState ResultReachQualifiedVar(
        Expr.QualifiedVar qualified,
        Dictionary<string, ResultReachState> env)
    {
        string[] segments = qualified.Module.Split('.');
        if (!env.TryGetValue(segments[0], out ResultReachState bound))
        {
            return ReachPoisoned(ResultReachCause.GlobalOrTopLevelReach);
        }

        ResultReachState reach = bound;
        for (int i = 1; i < segments.Length; i++)
        {
            reach = ExtendPathsNamed(reach, segments[i]);
        }

        return ExtendPathsNamed(reach, qualified.Name);
    }

    // Extends every token in a reach by a heap field named <paramref name="field"/>: the sub-cell a field
    // read of that name yields. A field named by a pattern is addressed by its index instead, so the same
    // field reached both ways is not recognized as one cell; two reads of the same name are.
    private static ResultReachState ExtendPathsNamed(
        ResultReachState r,
        string field)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (k, v) in r.Counts)
        {
            counts[k + "/" + field] = v;
        }

        return new ResultReachState(counts, r.Causes, Held: r.Held?.Field(field));
    }

    // A record update builds a fresh cell whose updated fields hold their new values whole (each value's
    // reach sums, exactly as a record literal's fields do) and whose other fields alias the target's own
    // fields: the target reaches the result only through its components, never as itself, so a caller
    // that hands the target over still releases its cell while retaining what the result kept of it.
    private ResultReachState ResultReachRecordUpdate(
        Expr.RecordUpdate update,
        Dictionary<string, ResultReachState> env,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        ResultReachState target = ResultReach(update.Target, env, scope);
        var acc = ExtendPathsComponent(target);
        List<(string Segment, ResultReachState Part)> parts = [];
        foreach ((string field, Expr value) in update.Updates)
        {
            ResultReachState part = ResultReach(value, env, scope);
            acc = ReachSum(acc, part);
            parts.AddRange(NamedFieldParts(field, part));
        }

        return HoldingUpdatedCell(acc, target, parts);
    }

    private ResultReachState ResultReachRecordLit(
        Expr.RecordLit rec,
        Dictionary<string, ResultReachState> env,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        ConstructorSymbol? constructor = _constructorSymbols.GetValueOrDefault(rec.TypeName);
        IReadOnlyList<string> fieldNames = constructor?.DeclaringSyntax.FieldNames ?? [];
        var acc = ReachBottom();
        List<(string Segment, ResultReachState Part)> parts = [];
        foreach (var (fieldName, fieldValue) in rec.Fields)
        {
            int fieldIndex = -1;
            for (int i = 0; i < fieldNames.Count; i++)
            {
                if (string.Equals(fieldNames[i], fieldName, StringComparison.Ordinal))
                {
                    fieldIndex = i;
                    break;
                }
            }
            bool copyField = constructor is not null
                && fieldIndex >= 0
                && fieldIndex < constructor.ParameterTypes.Count
                && CanArenaReset(constructor.ParameterTypes[fieldIndex]);
            if (!copyField)
            {
                ResultReachState part = ResultReach(fieldValue, env, scope);
                acc = ReachSum(acc, part);
                parts.AddRange(FieldParts(constructor, fieldIndex, part));
            }
        }

        return HoldingCell(acc, parts);
    }

    private ResultReachState SumReach(
        IReadOnlyList<Expr> exprs,
        Dictionary<string, ResultReachState> env,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        var acc = ReachBottom();
        foreach (var el in exprs)
        {
            acc = ReachSum(acc, ResultReach(el, env, scope));
        }

        return acc;
    }

    private static ResultReachState SumReach(List<ResultReachState> elements)
        => elements.Aggregate(ReachBottom(), ReachSum);

    private static Dictionary<string, ResultReachState> ExtendEnv(
        Dictionary<string, ResultReachState> env,
        string name,
        ResultReachState value)
    {
        var env2 = new Dictionary<string, ResultReachState>(env, StringComparer.Ordinal)
        {
            [name] = value,
        };
        return env2;
    }

    /// <summary>
    /// Result-reach of a <c>match</c>: the scrutinee's reach flows into each arm's pattern variables
    /// (each pattern binding may alias the scrutinee — sub-values of a value the fold could overwrite),
    /// then the arms join by max (at most one executes). A copy-typed pattern variable so bound is only
    /// ever used in a copy position (ignored by the constructor case), so over-approximating it here is
    /// harmless.
    /// </summary>
    private ResultReachState MatchReach(
        Expr.Match m,
        Dictionary<string, ResultReachState> env,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        var scrut = ResultReach(m.Value, env, scope);
        ResultReachState? acc = null;
        foreach (var c in m.Cases)
        {
            var env2 = BindPatternReach(c.Pattern, scrut, env);
            var binders = new HashSet<string>(StringComparer.Ordinal);
            CollectPatternBinders(c.Pattern, binders);
            var arm = ResultReach(c.Body, env2, RemoveFuncNames(scope, binders));
            acc = acc is null ? arm : ReachMax(acc.Value, arm);
        }

        return acc ?? ReachPoisoned(ResultReachCause.ConservativeUnknown);
    }

    private Dictionary<string, ResultReachState> BindPatternReach(
        Pattern p,
        ResultReachState scrut,
        Dictionary<string, ResultReachState> env)
    {
        var env2 = new Dictionary<string, ResultReachState>(env, StringComparer.Ordinal);
        BindPatternPaths(p, scrut, env2);
        return env2;
    }

    /// <summary>
    /// Binds each variable of pattern <paramref name="p"/> to its reach, deriving DISJOINT sub-cell paths
    /// from the scrutinee reach <paramref name="parentReach"/>: a constructor/tuple/cons field at index
    /// <c>i</c> is a distinct sub-cell, so its reach is <see cref="ExtendPaths"/>(parent, i). Distinct
    /// fields stay disjoint siblings (rebuilding a value from its own distinct parts never manufactures
    /// sharing), while the same variable used twice, or a field-of-a-field co-embedded with its parent,
    /// still poisons through the path relation. A bound variable additionally carries a fresh identity
    /// token so the same-variable-twice case poisons even when the scrutinee is a fresh (path-less) value.
    /// </summary>
    private void BindPatternPaths(
        Pattern p,
        ResultReachState parentReach,
        Dictionary<string, ResultReachState> env2)
    {
        switch (p)
        {
            case Pattern.Var v:
                // A bare Var pattern whose name is a data constructor is a NULLARY-constructor pattern
                // (matching a specific 0-field tag), not a variable binding — it binds nothing, and the
                // matched value is that nullary constant. Leaving it unbound lets any reference to the
                // name in the arm resolve as the constructor (a sole-nullary reaches nothing; a non-sole
                // nullary poisons), instead of aliasing the whole scrutinee. Without this, a nullary arm
                // that reuses the tag (`| Empty -> makeNode(Empty)(k)(v)(Empty)`) would bind "Empty" to the
                // scrutinee and, using it twice, falsely report the scrutinee as internally shared.
                if (!_constructorSymbols.ContainsKey(v.Name))
                {
                    env2[v.Name] = ReachSum(parentReach, TokenReach());
                }

                break;
            case Pattern.Constructor c:
                for (int i = 0; i < c.Patterns.Count; i++)
                {
                    BindPatternPaths(c.Patterns[i], ExtendPaths(parentReach, i), env2);
                }

                break;
            case Pattern.Tuple t:
                for (int i = 0; i < t.Elements.Count; i++)
                {
                    BindPatternPaths(t.Elements[i], ExtendPaths(parentReach, i), env2);
                }

                break;
            case Pattern.Cons cons:
                BindPatternPaths(cons.Head, ExtendPaths(parentReach, 0), env2);
                BindPatternPaths(cons.Tail, ExtendPaths(parentReach, 1), env2);
                break;
            case Pattern.Record record:
                if (TryResolveConstructorSymbol(record.TypeName, GetSpan(record), out ConstructorSymbol? constructor))
                {
                    foreach ((string fieldName, Pattern fieldPattern) in record.Fields)
                    {
                        int index = FindFieldIndex(constructor.DeclaringSyntax.FieldNames, fieldName);
                        BindPatternPaths(fieldPattern, ExtendPaths(parentReach, index), env2);
                    }
                }

                break;
            case Pattern.As asPattern:
                env2[asPattern.Name] = ReachSum(parentReach, TokenReach());
                BindPatternPaths(asPattern.Inner, parentReach, env2);
                break;
            case Pattern.Or { Alternatives.Count: > 0 } orPattern:
                BindPatternPaths(orPattern.Alternatives[0], parentReach, env2);
                break;
            default:
                break;
        }
    }

    /// <summary>
    /// Result-reach of a call expression: a saturated data-constructor application (its heap-typed fields
    /// sum — copy-typed fields hold scalars inline and are ignored), or a saturated call to a registered
    /// function (substitute the argument bound to each parameter the callee's result may reach, scaled by
    /// its multiplicity, and sum). A partial/over-applied constructor, an unresolved/ambiguous/mis-arity
    /// call, or a poisoned callee poisons.
    /// </summary>
    private ResultReachState CallReach(
        Expr e,
        Dictionary<string, ResultReachState> env,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        var args = new List<Expr>();
        var head = CollectCallArgs(e, args);

        // Inner recursive self-call of a nested-rec (Map.set-shape) function: `go(x)` denotes the enclosing
        // function applied to the SAME outer params with the accumulator set to x. Resolve it against the
        // enclosing function's own (growing) summary: substitute the accumulator parameter's reach with
        // reach(x) and hold every outer parameter at its identity reach in env. This closes the recursion
        // through the standard monotone fixpoint (the self summary starts at bottom and only grows).
        if (_maSelfRecursive is { } sr
            && head is Expr.Var rv
            && scope.TryGetValue(rv.Name, out FuncKey recursiveKey)
            && recursiveKey.Equals(sr.Recursive)
            && args.Count == 1)
        {
            return CallReachSelfRecursive(sr, args, env, scope);
        }

        if (head is Expr.Var hv && _constructorSymbols.TryGetValue(hv.Name, out var ctor))
        {
            return CallReachConstructor(ctor, args, env, scope);
        }

        // A builtin declared to produce a fresh, uniquely owned reference-counted value (a byte
        // slice, a concatenation, a number's text) copies what it reads: its result reaches none
        // of its arguments, so a caller handing it a parameter keeps nothing past the call.
        if (TryGetFreshRcBuiltinProducerKind(e, out _))
        {
            return ReachBottom();
        }

        if (head is Expr.Lambda applied)
        {
            return CallReachAppliedLambda(applied, args, env, scope);
        }

        return CallReachNamed(head, args, env, scope);
    }

    // The named-callee tail of CallReach: resolve the head to a registered function and substitute
    // its own summary, or poison where the callee cannot be resolved at all.
    private ResultReachState CallReachNamed(
        Expr head,
        List<Expr> args,
        Dictionary<string, ResultReachState> env,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        string? name = head switch
        {
            Expr.Var v => v.Name,
            Expr.QualifiedVar => ResolveSpecializableCalleeName(head),
            _ => null,
        };

        if (name is null
            || TryResolveFunctionKey(head, name, scope) is not { } key
            || !_maFuncs.TryGetValue(key, out var info))
        {
            return UnknownCalleeReach(head, args, env, scope);
        }

        // Over-application: the callee returns a closure that is applied to the surplus
        // arguments, e.g. `(makeBuilder(x))(n)` where `makeBuilder`'s body reduces to a lambda behind
        // an if/match (so currying did not statically flatten it into one function). Model it by
        // inlining the callee's body one level, binding each surplus argument to the returned lambda's
        // parameter (capture-aware: a captured parameter embedded in the produced value is reached via
        // its argument marker; a captured global or unmodeled capture poisons). The symbolic reach is
        // over "@i" argument-position markers; substitute each marker's argument's reach and sum.
        if (args.Count > info.Params.Count)
        {
            return CallReachOverApplied(key, info, args, env, scope);
        }

        return CallReachRegistered(key, info, args, env, scope);
    }

    // A call this compiler cannot resolve to a registered function: a parameter applied as a function
    // (the `f(head)` of every map), a builtin with no reach declaration of its own, a call through a
    // let-bound value. What the callee does is unknown; what it was given is not. Nothing here mutates,
    // so a value can only come out of that call if it went in — the callee value itself (a closure may
    // return what it captured) or an argument — which leaves the reach paths a complete account even
    // though the result is unconfined: a parameter handed over only as a destructured component is
    // reached at that depth and provably never comes back whole. A callee this walk cannot place at
    // all is the one case that breaks the account, since the value behind the name may be derived from
    // a parameter in a way that was never bound.
    private ResultReachState UnknownCalleeReach(
        Expr head,
        List<Expr> args,
        Dictionary<string, ResultReachState> env,
        IReadOnlyDictionary<string, FuncKey> scope)
        => CalleeValueReach(head, env) is { } calleeReach
            ? ReachExposed(
                ReachSum(calleeReach, SumReach(args, env, scope)),
                ResultReachCause.UnmodelledReach)
            : ReachPoisoned(ResultReachCause.UnmodelledReach);

    // The reach of the value standing in callee position: a bound name's own reach, or none at all for
    // a name this analysis knows to be a top-level function, value or constructor — those close over
    // top-level values, never over the parameters of the function being walked. Null for a name that
    // is neither, and for any other callee expression.
    private ResultReachState? CalleeValueReach(
        Expr head,
        Dictionary<string, ResultReachState> env)
    {
        switch (head)
        {
            case Expr.Var v when env.TryGetValue(v.Name, out ResultReachState bound):
                return bound;
            case Expr.Var v:
                return _maNameIndex.ContainsKey(v.Name)
                    || _maValueRhs.ContainsKey(v.Name)
                    || _constructorSymbols.ContainsKey(v.Name)
                        ? ReachBottom()
                        : null;
            case Expr.QualifiedVar qualified:
                return env.ContainsKey(qualified.Module.Split('.')[0])
                    ? ResultReachQualifiedVar(qualified, env)
                    : ReachBottom();
            default:
                return null;
        }
    }

    private ResultReachState CallReachSelfRecursive(
        (FuncKey Func, FuncKey Recursive, string RecursiveName, List<string> Outer, string Acc) sr,
        List<Expr> args,
        Dictionary<string, ResultReachState> env,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        RecordResultReachDependency(sr.Func);
        if (!_maResultReach.TryGetValue(sr.Func, out var selfSummary))
        {
            return ReachBottom();
        }

        var selfResult = new ResultReachState(
            new Dictionary<string, int>(StringComparer.Ordinal),
            selfSummary.Causes);
        Dictionary<string, ResultReachState> arguments = new(StringComparer.Ordinal);
        foreach (var (root, mult) in selfSummary.Counts)
        {
            string paramName = UntagRoot(root);
            ResultReachState paramReach;
            if (string.Equals(paramName, sr.Acc, StringComparison.Ordinal))
            {
                paramReach = ResultReach(args[0], env, scope);
            }
            else if (env.TryGetValue(paramName, out var outerReach))
            {
                paramReach = outerReach; // an outer parameter, held at identity
            }
            else
            {
                return ReachPoisoned(ResultReachCause.ConservativeUnknown);
            }

            arguments[paramName] = paramReach;
            if (!selfSummary.WholeRoots.Contains(root))
            {
                paramReach = SpineReachRuleEnabled && !selfSummary.HoldsSpineOf(root) && !selfSummary.HoldsPartsBelowElementsOf(root)
                    ? ExtendPathsElement(paramReach)
                    : ExtendPathsComponent(paramReach);
            }

            if (IsExposedRoot(root))
            {
                paramReach = TagExposed(paramReach);
            }

            selfResult = ReachSum(selfResult, ReachScale(paramReach, mult));
        }

        return HoldingSummarizedParts(selfResult, selfSummary, arguments);
    }

    private ResultReachState CallReachConstructor(
        ConstructorSymbol ctor,
        List<Expr> args,
        Dictionary<string, ResultReachState> env,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        return WithRecordConstruction(CallReachConstructorFields(ctor, args, env, scope));
    }

    private ResultReachState CallReachConstructorFields(
        ConstructorSymbol ctor,
        List<Expr> args,
        Dictionary<string, ResultReachState> env,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        if (args.Count != ctor.Arity)
        {
            return ReachPoisoned(); // partial or over-applied constructor
        }

        var acc = ReachBottom();
        List<(string Segment, ResultReachState Part)> parts = [];
        for (int i = 0; i < args.Count; i++)
        {
            bool copyField = ctor.ParameterTypes.Count == ctor.Arity
                && CanArenaReset(ctor.ParameterTypes[i]);
            if (copyField)
            {
                continue; // inline scalar — cannot alias a heap cell the fold overwrites
            }

            ResultReachState part = ResultReach(args[i], env, scope);
            acc = ReachSum(acc, part);
            parts.AddRange(FieldParts(ctor, i, part));
        }

        return HoldingCell(acc, parts);
    }

    // A lambda literal in callee position — what every `x |> (given (y) -> ...)` stage desugars to —
    // has no name to resolve, so the call dispatcher above would otherwise poison the enclosing
    // function's whole reach and lose every "the result keeps this argument" fact with it. The body
    // is right there, so the application is modelled by evaluating that body one level down with each
    // parameter bound to its argument's reach: a value the body stores into its result is then
    // reached exactly as it would be had the body been written in place, including through the
    // captures it reads — and those captures are the enclosing function's own parameters, which is
    // precisely what a caller needs to know before releasing what it handed over.
    //
    // Anything other than an exactly saturating application — a partial one, whose result is a
    // closure holding the arguments, or a surplus one applied to whatever that closure returns —
    // keeps the conservative verdict it had before.
    private ResultReachState CallReachAppliedLambda(
        Expr.Lambda lambda,
        List<Expr> args,
        Dictionary<string, ResultReachState> env,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        var bound = new Dictionary<string, ResultReachState>(env, StringComparer.Ordinal);
        Expr body = lambda;
        foreach (Expr argument in args)
        {
            if (body is not Expr.Lambda stage)
            {
                return ReachPoisoned(ResultReachCause.ConservativeUnknown);
            }

            bound[stage.ParamName] = ResultReach(argument, env, scope);
            body = stage.Body;
        }

        return body is Expr.Lambda
            ? ReachPoisoned(ResultReachCause.ConservativeUnknown)
            : ResultReach(body, bound, scope);
    }

    private ResultReachState CallReachOverApplied(
        FuncKey key,
        (List<string> Params, Expr Body) info,
        List<Expr> args,
        Dictionary<string, ResultReachState> env,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        var over = OverApplicationReach(key, info, args);
        if (over is not { } ov)
        {
            return ReachPoisoned(ResultReachCause.ConservativeUnknown);
        }

        var acc = new ResultReachState(
            new Dictionary<string, int>(StringComparer.Ordinal),
            ov.Causes);
        Dictionary<string, ResultReachState> arguments = new(StringComparer.Ordinal);
        foreach (var (marker, mult) in ov.Counts)
        {
            int ai = ArgMarkerIndex(UntagRoot(marker));
            if (ai < 0 || ai >= args.Count)
            {
                return ReachPoisoned(ResultReachCause.ConservativeUnknown);
            }

            ResultReachState argumentReach = ResultReach(args[ai], env, scope);
            arguments[UntagRoot(marker)] = argumentReach;
            acc = ReachSum(
                acc,
                ReachScale(IsExposedRoot(marker) ? TagExposed(argumentReach) : argumentReach, mult));
        }

        return HoldingSummarizedParts(acc, ov, arguments);
    }

    private ResultReachState CallReachRegistered(
        FuncKey key,
        (List<string> Params, Expr Body) info,
        List<Expr> args,
        Dictionary<string, ResultReachState> env,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        RecordResultReachDependency(key);
        if (args.Count != info.Params.Count
            || !_maResultReach.TryGetValue(key, out var summary))
        {
            // Under-applied — the result is a closure holding the arguments given so far — or not yet
            // summarized. The callee is a registered top-level function whose own captures are
            // top-level values, so those arguments are the only values of this function's it can hold.
            // Summing them visits each one, which is the freshness recording this arm owes its
            // arguments (see RecordUncoveredCallArgumentsFreshness).
            return ReachExposed(SumReach(args, env, scope), ResultReachCause.UnmodelledReach);
        }

        if (_maRecordSelfReach is { } selfPaths && _maRecordFunction is { } recordFunction && key.Equals(recordFunction))
        {
            return RecordSelfCompose(selfPaths, info.Params, args, env, scope);
        }

        ResultReachState result = ReachBottom() with { Causes = summary.Causes };
        HashSet<int>? covered = _maExpressionFreshness is not null ? new HashSet<int>() : null;
        Dictionary<string, ResultReachState> arguments = new(StringComparer.Ordinal);
        foreach (var (root, mult) in summary.Counts)
        {
            int idx = info.Params.IndexOf(UntagRoot(root));
            if (idx < 0 || idx >= args.Count)
            {
                return ReachPoisoned(ResultReachCause.ConservativeUnknown);
            }

            // A let-scoped settlement's reach: an owned result holds its own reference or copy.
            if (_maOwnedCompleteCalls && OwnedCallResultCopiesArgument(OwnedContractResultTypes(key), args[idx]))
            {
                continue;
            }

            ResultReachState argumentReach = ResultReach(args[idx], env, scope);
            NoteArgumentSharedByCallee(key, summary, UntagRoot(root), argumentReach);
            arguments[info.Params[idx]] = argumentReach;
            if (!summary.WholeRoots.Contains(root))
            {
                argumentReach = SpineReachRuleEnabled && !summary.HoldsSpineOf(root) && !summary.HoldsPartsBelowElementsOf(root)
                    ? ExtendPathsElement(argumentReach)
                    : ExtendPathsComponent(argumentReach);
            }

            // What the callee exposed to something it could not see through, this call exposes too.
            result = ReachSum(
                result,
                ReachScale(IsExposedRoot(root) ? TagExposed(argumentReach) : argumentReach, mult));
            covered?.Add(idx);
        }

        RecordUncoveredCallArgumentsFreshness(args, env, scope, covered);
        return HoldingSummarizedParts(result, summary, arguments);
    }

    // An argument whose parameter the callee's result holds twice is shared inside this call's result.
    private void NoteArgumentSharedByCallee(FuncKey callee, ResultReachState summary, string parameter, ResultReachState argumentReach)
    {
        if ((summary.Causes & ResultReachCause.InternalSharing) == ResultReachCause.None
            || (_maSharedRoots.TryGetValue(callee, out HashSet<string>? calleeShared) && !calleeShared.Contains(parameter)))
        {
            return;
        }

        foreach (string token in argumentReach.Counts.Keys)
        {
            NoteSharedToken(token);
        }
    }

    // Visits every argument at position NOT already covered by the loop above purely so
    // RecordExpressionFreshness gets a chance to record its own freshness verdict, without changing
    // what this call contributes to the caller's own reach (that contribution is exactly the sum the
    // loop above already computed from summary.Counts, and stays untouched). This exists because a
    // callee's own result-reach summary only lists parameters the callee's FINAL result may alias — a
    // self-recursive accumulator that is consumed/rendered into something else (never itself returned)
    // has no entry there at all, so without this, none of that self-call's own argument expressions
    // would ever reach RecordExpressionFreshness, leaving every downstream consumer of
    // ExpressionFreshness (including FunctionOwnershipSummary.TcoParamFacts) with no fact to read for
    // that position. Outside the dedicated post-fixpoint recording pass (see ComputeExpressionFreshness)
    // this is a genuine no-op: _maExpressionFreshness is null during the hot while-changed fixpoint loop
    // that computes _maResultReach itself, so this can never affect that fixpoint's convergence or its
    // stored result for any function. Idempotent for a position visited twice (deterministic given the
    // same expression and env), so re-visiting a position the ordinary loop above already covered would
    // be harmless too, even though covered lets us skip it.
    private void RecordUncoveredCallArgumentsFreshness(
        List<Expr> args,
        Dictionary<string, ResultReachState> env,
        IReadOnlyDictionary<string, FuncKey> scope,
        HashSet<int>? covered)
    {
        if (_maExpressionFreshness is null)
        {
            return;
        }

        for (int i = 0; i < args.Count; i++)
        {
            if (covered is null || !covered.Contains(i))
            {
                ResultReach(args[i], env, scope);
            }
        }
    }

    /// <summary>
    /// True when <paramref name="arg"/> is a saturated call to a registered function whose result is a
    /// MOVE at this site: the callee's result-reach summary is not poisoned, and for every parameter its
    /// result may alias, the argument bound to it here is itself a move (recursively via
    /// <see cref="ArgIsMove"/>). A result-fresh callee reaches {} and is admitted unconditionally (the
    /// empty-reach special case — subsuming the earlier higher-order-seed rule); a <c>wrap</c>-style
    /// builder that returns/embeds a parameter is admitted exactly when that parameter's argument is a
    /// move. A saturated constructor application is excluded (already covered by
    /// <see cref="IsFullyFreshConstruction"/>); this is the non-constructor case that rule cannot see
    /// through.
    /// </summary>
    private bool IsResultAliasMove(
        Expr arg,
        FuncKey? enclosing,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        if (arg is not Expr.Call)
        {
            return false;
        }

        var args = new List<Expr>();
        var head = CollectCallArgs(arg, args);

        // A constructor application is not a "result call" — IsFullyFreshConstruction handles it.
        if (head is Expr.Var cv && _constructorSymbols.ContainsKey(cv.Name))
        {
            return false;
        }

        string? name = head switch
        {
            Expr.Var v => v.Name,
            Expr.QualifiedVar => ResolveSpecializableCalleeName(head),
            _ => null,
        };

        if (name is null
            || TryResolveFunctionKey(head, name, scope) is not { } key
            || !_maFuncs.TryGetValue(key, out var info))
        {
            return false;
        }

        // Over-application through a returned closure: `(makeBuilder(x))(n)` is a move iff the
        // over-application's symbolic result-reach is not poisoned and every argument position its
        // result may alias is itself a move. A closure capturing a fresh/moved value is admitted; one
        // capturing a retained value or a global is declined (poison / non-move argument).
        if (args.Count > info.Params.Count)
        {
            return IsResultAliasMoveOverApplied(key, info, args, enclosing, scope);
        }

        if (args.Count != info.Params.Count
            || !_maResultReach.TryGetValue(key, out var summary)
            || summary.Poison)
        {
            return false;
        }

        foreach (var (paramName, _) in summary.Counts)
        {
            int idx = info.Params.IndexOf(paramName);
            if (idx < 0 || idx >= args.Count || !ArgIsMove(args[idx], enclosing, scope))
            {
                return false;
            }
        }

        return true;
    }

    private bool IsResultAliasMoveOverApplied(
        FuncKey key,
        (List<string> Params, Expr Body) info,
        List<Expr> args,
        FuncKey? enclosing,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        var over = OverApplicationReach(key, info, args);
        if (over is not { } ov || ov.Poison)
        {
            return false;
        }

        foreach (var (marker, _) in ov.Counts)
        {
            int ai = ArgMarkerIndex(marker);
            if (ai < 0 || ai >= args.Count || !ArgIsMove(args[ai], enclosing, scope))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Symbolic result-reach of an <b>over-applied</b> call to registered function
    /// <paramref name="key"/> — one whose surplus arguments are applied to a closure the callee
    /// returns. Returns a reach over <c>"@i"</c> argument-position markers (with the callee's own
    /// parameters mapped to their argument markers, so capture of a parameter is tracked), plus a
    /// poison flag; <c>null</c> when not over-applied. Inlines the callee body one level, binding each
    /// surplus argument to the returned lambda's parameter as it descends through the closure-producing
    /// structure (a returned lambda, or lambdas behind if/match/let). Any other closure source (a
    /// nested call result, an unmodeled node) poisons — the conservative default. Synthetic identity
    /// tokens are stripped; the depth guard poisons a chain of nested over-applications.
    /// </summary>
    private ResultReachState? OverApplicationReach(
        FuncKey key,
        (List<string> Params, Expr Body) info,
        List<Expr> args)
    {
        if (args.Count <= info.Params.Count)
        {
            return null;
        }

        if (_maOverAppDepth >= MaxOverAppDepth)
        {
            return ReachPoisoned(ResultReachCause.ConservativeUnknown);
        }

        var symEnv = new Dictionary<string, ResultReachState>(StringComparer.Ordinal);
        for (int i = 0; i < info.Params.Count; i++)
        {
            symEnv[info.Params[i]] = new ResultReachState(
                new Dictionary<string, int>(StringComparer.Ordinal) { ["@" + i] = 1 },
                ResultReachCause.None);
        }

        var extra = new List<string>();
        for (int j = info.Params.Count; j < args.Count; j++)
        {
            extra.Add("@" + j);
        }

        _maOverAppDepth++;
        IReadOnlyDictionary<string, FuncKey> scope = _maFunctionScopes.GetValueOrDefault(key)
            ?? new Dictionary<string, FuncKey>(StringComparer.Ordinal);
        var reach = OverApplyReachSym(info.Body, extra, 0, symEnv, scope);
        _maOverAppDepth--;
        return StripSyntheticTokens(reach);
    }

    /// <summary>
    /// Descends through a closure-producing expression, binding the surplus argument markers
    /// (<paramref name="extra"/>, indexed by <paramref name="idx"/>) to the parameters of the lambdas
    /// it returns, until every surplus argument is consumed — at which point the fully-applied value is
    /// the terminal ADT and its reach is taken by <see cref="ResultReach"/>. Control-flow arms join by
    /// max. Any node that is not a returned lambda / control-flow structure while an argument is still
    /// unconsumed (a nested call, an unmodeled node) poisons.
    /// </summary>
    private ResultReachState OverApplyReachSym(
        Expr body,
        List<string> extra,
        int idx,
        Dictionary<string, ResultReachState> env,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        if (idx >= extra.Count)
        {
            // All surplus arguments consumed — the value is the terminal (ADT) result.
            return ResultReach(body, env, scope);
        }

        switch (body)
        {
            case Expr.Lambda lam:
                {
                    var env2 = ExtendEnv(
                        env,
                        lam.ParamName,
                        new ResultReachState(
                            new Dictionary<string, int>(StringComparer.Ordinal) { [extra[idx]] = 1 },
                            ResultReachCause.None));
                    return OverApplyReachSym(
                        lam.Body, extra, idx + 1, env2, RemoveFuncNames(scope, [lam.ParamName]));
                }

            case Expr.If i:
                return ReachMax(
                    OverApplyReachSym(i.Then, extra, idx, env, scope),
                    OverApplyReachSym(i.Else, extra, idx, env, scope));

            case Expr.Match m:
                return OverApplyMatchReachSym(m, extra, idx, env, scope);

            case Expr.Let l:
                return OverApplyReachSym(
                    l.Body,
                    extra,
                    idx,
                    ExtendEnv(env, l.Name, ReachSum(ResultReach(l.Value, env, scope), TokenReach())),
                    ExtendFuncScope(scope, l, l.Name));
            case Expr.LetResult lr:
                return OverApplyReachSym(
                    lr.Body,
                    extra,
                    idx,
                    ExtendEnv(env, lr.Name, ReachSum(ResultReach(lr.Value, env, scope), TokenReach())),
                    ExtendFuncScope(scope, lr, lr.Name));
            case Expr.LetRecursive lrec:
                return OverApplyReachSym(
                    lrec.Body,
                    extra,
                    idx,
                    ExtendEnv(env, lrec.Name, ReachPoisoned()),
                    ExtendFuncScope(scope, lrec, lrec.Name));

            default:
                // A closure produced by anything else (a nested call result, an unmodeled node) — not
                // provably confined; poison keeps the copy.
                return ReachPoisoned();
        }
    }

    private ResultReachState OverApplyMatchReachSym(
        Expr.Match match,
        List<string> extra,
        int idx,
        Dictionary<string, ResultReachState> env,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        var scrut = ResultReach(match.Value, env, scope);
        ResultReachState? acc = null;
        foreach (MatchCase matchCase in match.Cases)
        {
            var env2 = BindPatternReach(matchCase.Pattern, scrut, env);
            var binders = new HashSet<string>(StringComparer.Ordinal);
            CollectPatternBinders(matchCase.Pattern, binders);
            var arm = OverApplyReachSym(
                matchCase.Body, extra, idx, env2, RemoveFuncNames(scope, binders));
            acc = acc is null ? arm : ReachMax(acc.Value, arm);
        }

        return acc ?? ReachPoisoned(ResultReachCause.ConservativeUnknown);
    }

    // Parses an "@i" argument-position marker back to its index, or -1 when not a marker.
    private static int ArgMarkerIndex(string marker)
    {
        if (marker.Length < 2 || marker[0] != '@')
        {
            return -1;
        }

        return int.TryParse(marker.AsSpan(1), System.Globalization.CultureInfo.InvariantCulture, out var i) ? i : -1;
    }

    /// <summary>
    /// True when <paramref name="name"/> is used at most once on any execution path through
    /// <paramref name="body"/> and is never captured by a nested lambda — so on the path that moves
    /// it into a call, no other live reference to it exists.
    /// </summary>
    private static bool IsMoveLinear(string name, Expr body)
    {
        return MaxPathOccurrences(name, body) <= 1;
    }

    // Sentinel forcing decline: any capture by a nested lambda, or an unmodeled node.
    private const int OccEscape = 1 << 20;

    /// <summary>
    /// Maximum number of times <paramref name="name"/> can be evaluated on a single execution path
    /// through <paramref name="e"/>. Branches take the max of their arms; sequential sub-expressions
    /// sum. A capturing lambda or an unmodeled node returns <see cref="OccEscape"/> (forces decline).
    /// A binding that shadows <paramref name="name"/> stops counting in the shadowed scope.
    /// </summary>
    private static int MaxPathOccurrences(string name, Expr e)
    {
        switch (e)
        {
            case Expr.Var v:
                return string.Equals(v.Name, name, StringComparison.Ordinal) ? 1 : 0;

            case Expr.QualifiedVar:
            case Expr.IntLit:
            case Expr.UIntLit:
            case Expr.BigIntLit:
            case Expr.FloatLit:
            case Expr.StrLit or Expr.RuneLit:
            case Expr.BoolLit:
                return 0;

            case Expr.If i:
                return MaxPathOccurrences(name, i.Cond)
                    + System.Math.Max(MaxPathOccurrences(name, i.Then), MaxPathOccurrences(name, i.Else));

            case Expr.Match m:
                return MaxPathOccurrencesMatch(name, m);

            case Expr.Let l:
                // The value is evaluated in the outer scope; the body sees the new binding, which
                // shadows `name` when the names coincide.
                return MaxPathOccurrences(name, l.Value)
                    + (string.Equals(l.Name, name, StringComparison.Ordinal) ? 0 : MaxPathOccurrences(name, l.Body));

            case Expr.LetResult lr:
                return MaxPathOccurrences(name, lr.Value)
                    + (string.Equals(lr.Name, name, StringComparison.Ordinal) ? 0 : MaxPathOccurrences(name, lr.Body));

            case Expr.LetRecursive lrec:
                // Recursive: the bound name is in scope for both value and body.
                return string.Equals(lrec.Name, name, StringComparison.Ordinal)
                    ? 0
                    : MaxPathOccurrences(name, lrec.Value) + MaxPathOccurrences(name, lrec.Body);

            case RecursiveGroupExpr group:
                return MaxPathOccurrencesInRecursiveGroup(name, group);

            case Expr.Lambda lam:
                // A capture keeps the value live beyond a single evaluation and may alias it.
                if (string.Equals(lam.ParamName, name, StringComparison.Ordinal))
                {
                    return 0; // shadowed
                }

                return MaxPathOccurrences(name, lam.Body) > 0 ? OccEscape : 0;

            case Expr.Call c:
                return MaxPathOccurrences(name, c.Func) + MaxPathOccurrences(name, c.Arg);

            default:
                return MaxPathOccurrencesOperators(name, e);
        }
    }

    private static int MaxPathOccurrencesInRecursiveGroup(string name, RecursiveGroupExpr group)
    {
        // Every group name is recursively in scope in every member value and the continuation.
        // Otherwise all member definitions are evaluated before the body.
        if (group.Bindings.Any(
            binding => string.Equals(binding.Name, name, StringComparison.Ordinal)))
        {
            return 0;
        }

        int total = MaxPathOccurrences(name, group.Body);
        foreach ((_, Expr value) in group.Bindings)
        {
            total += MaxPathOccurrences(name, value);
        }

        return total;
    }

    private static int MaxPathOccurrencesMatch(string name, Expr.Match m)
    {
        int worst = 0;
        foreach (var c in m.Cases)
        {
            // A pattern binding of the same name shadows it inside that arm.
            int arm = PatternBinds(c.Pattern, name)
                ? 0
                : MaxPathOccurrences(name, c.Body)
                    + (c.Guard is null ? 0 : MaxPathOccurrences(name, c.Guard));
            worst = System.Math.Max(worst, arm);
        }

        return MaxPathOccurrences(name, m.Value) + worst;
    }

    private static int MaxPathOccurrencesOperators(string name, Expr e)
    {
        switch (e)
        {
            case Expr.Add x: return MaxPathOccurrences(name, x.Left) + MaxPathOccurrences(name, x.Right);
            case Expr.Subtract x: return MaxPathOccurrences(name, x.Left) + MaxPathOccurrences(name, x.Right);
            case Expr.Multiply x: return MaxPathOccurrences(name, x.Left) + MaxPathOccurrences(name, x.Right);
            case Expr.Divide x: return MaxPathOccurrences(name, x.Left) + MaxPathOccurrences(name, x.Right);
            case Expr.Modulo x: return MaxPathOccurrences(name, x.Left) + MaxPathOccurrences(name, x.Right);
            case Expr.BitwiseAnd x: return MaxPathOccurrences(name, x.Left) + MaxPathOccurrences(name, x.Right);
            case Expr.BitwiseOr x: return MaxPathOccurrences(name, x.Left) + MaxPathOccurrences(name, x.Right);
            case Expr.BitwiseXor x: return MaxPathOccurrences(name, x.Left) + MaxPathOccurrences(name, x.Right);
            case Expr.ShiftLeft x: return MaxPathOccurrences(name, x.Left) + MaxPathOccurrences(name, x.Right);
            case Expr.ShiftRight x: return MaxPathOccurrences(name, x.Left) + MaxPathOccurrences(name, x.Right);
            case Expr.BitwiseNot x: return MaxPathOccurrences(name, x.Operand);
            case Expr.LogicalNot x: return MaxPathOccurrences(name, x.Operand);
            case Expr.GreaterThan x: return MaxPathOccurrences(name, x.Left) + MaxPathOccurrences(name, x.Right);
            case Expr.LessThan x: return MaxPathOccurrences(name, x.Left) + MaxPathOccurrences(name, x.Right);
            case Expr.GreaterOrEqual x: return MaxPathOccurrences(name, x.Left) + MaxPathOccurrences(name, x.Right);
            case Expr.LessOrEqual x: return MaxPathOccurrences(name, x.Left) + MaxPathOccurrences(name, x.Right);
            case Expr.Equal x: return MaxPathOccurrences(name, x.Left) + MaxPathOccurrences(name, x.Right);
            case Expr.NotEqual x: return MaxPathOccurrences(name, x.Left) + MaxPathOccurrences(name, x.Right);
            case Expr.ResultPipe x: return MaxPathOccurrences(name, x.Left) + MaxPathOccurrences(name, x.Right);
            case Expr.ResultMapErrorPipe x: return MaxPathOccurrences(name, x.Left) + MaxPathOccurrences(name, x.Right);
            // Unlike `If`'s then/else (mutually exclusive alternatives, so max not sum), `&&`/`||`'s
            // right operand is a possibly-skipped CONTINUATION of the same path, not an alternative
            // to it: the worst case (right operand not skipped) executes both, so the conservative
            // per-path bound is the sum, matching every other eager binary operator here.
            case Expr.LogicalAnd x: return MaxPathOccurrences(name, x.Left) + MaxPathOccurrences(name, x.Right);
            case Expr.LogicalOr x: return MaxPathOccurrences(name, x.Left) + MaxPathOccurrences(name, x.Right);

            default:
                return MaxPathOccurrencesAggregates(name, e);
        }
    }

    private static int MaxPathOccurrencesAggregates(string name, Expr e)
    {
        switch (e)
        {
            case Expr.Cons cons:
                return MaxPathOccurrences(name, cons.Head) + MaxPathOccurrences(name, cons.Tail);

            case Expr.Await aw:
                return MaxPathOccurrences(name, aw.Task);

            case Expr.TupleLit t:
                return SumOccurrences(name, t.Elements);
            case Expr.ListLit lst:
                return SumOccurrences(name, lst.Elements);

            case Expr.RecordLit rec:
                {
                    int total = 0;
                    foreach (var (_, fv) in rec.Fields)
                    {
                        total += MaxPathOccurrences(name, fv);
                    }

                    return total;
                }

            case Expr.RecordUpdate ru:
                {
                    int total = MaxPathOccurrences(name, ru.Target);
                    foreach (var (_, uv) in ru.Updates)
                    {
                        total += MaxPathOccurrences(name, uv);
                    }

                    return total;
                }

            default:
                // Unmodeled node — decline conservatively.
                return OccEscape;
        }
    }

    private static int SumOccurrences(string name, IReadOnlyList<Expr> exprs)
    {
        int total = 0;
        foreach (var e in exprs)
        {
            total += MaxPathOccurrences(name, e);
        }

        return total;
    }

    private static bool PatternBinds(Pattern p, string name)
    {
        switch (p)
        {
            case Pattern.Var v:
                return string.Equals(v.Name, name, StringComparison.Ordinal);
            case Pattern.Constructor c:
                foreach (var sub in c.Patterns)
                {
                    if (PatternBinds(sub, name))
                    {
                        return true;
                    }
                }

                return false;
            case Pattern.Tuple t:
                foreach (var sub in t.Elements)
                {
                    if (PatternBinds(sub, name))
                    {
                        return true;
                    }
                }

                return false;
            case Pattern.Cons cons:
                return PatternBinds(cons.Head, name) || PatternBinds(cons.Tail, name);
            case Pattern.Record record:
                return record.Fields.Any(field => PatternBinds(field.Pattern, name));
            case Pattern.As asPattern:
                return string.Equals(asPattern.Name, name, StringComparison.Ordinal)
                    || PatternBinds(asPattern.Inner, name);
            case Pattern.Or orPattern:
                return orPattern.Alternatives.Any(alternative => PatternBinds(alternative, name));
            default:
                return false;
        }
    }

    /// <summary>
    /// Records saturated direct call sites and marks any function name that appears in a non-call-head
    /// position (bare value, partial/over-application) as escaped.
    /// </summary>
    private void CollectCallsAndEscapes(
        Expr e,
        FuncKey? enclosing,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        switch (e)
        {
            case Expr.Call:
                CollectCallsAndEscapesCall(e, enclosing, scope);
                return;

            case Expr.Var v:
                CollectFunctionValueEscape(v, scope);
                return;

            case Expr.QualifiedVar qv:
                CollectQualifiedFunctionValueEscape(qv);
                return;

            case Expr.If i:
                CollectCallsAndEscapes(i.Cond, enclosing, scope);
                CollectCallsAndEscapes(i.Then, enclosing, scope);
                CollectCallsAndEscapes(i.Else, enclosing, scope);
                return;

            case Expr.Match m:
                CollectCallsAndEscapesMatch(m, enclosing, scope);
                return;

            case Expr.Let l when TryCollectPartialFoldBinding(l, enclosing, scope):
                return;

            case Expr.Let l:
                WalkBindingValue(l, l.Name, l.Value, enclosing, scope);
                CollectCallsAndEscapes(l.Body, enclosing, ExtendFuncScope(scope, l, l.Name));
                return;

            case Expr.LetResult lr:
                WalkBindingValue(lr, lr.Name, lr.Value, enclosing, scope);
                CollectCallsAndEscapes(lr.Body, enclosing, ExtendFuncScope(scope, lr, lr.Name));
                return;

            case Expr.LetRecursive lrec:
                CollectCallsAndEscapesRecursiveBinding(lrec, enclosing, scope);
                return;

            case RecursiveGroupExpr group:
                CollectCallsAndEscapesRecursiveGroup(group, enclosing, scope);
                return;

            case Expr.Lambda lam:
                CollectCallsAndEscapes(lam.Body, enclosing, RemoveFuncNames(scope, [lam.ParamName]));
                return;

            case Expr.Perform perform: CollectCallsAndEscapes(perform.Operation, enclosing, scope); return;

            case Expr.Handle handle:
                CollectCallsAndEscapesHandle(handle, enclosing, scope);
                return;

            default:
                CollectCallsAndEscapesOperators(e, enclosing, scope);
                return;
        }
    }

    private void CollectQualifiedFunctionValueEscape(Expr.QualifiedVar variable)
    {
        if (ResolveSpecializableCalleeName(variable) is { } qualifiedName
            && _maNameIndex.TryGetValue(qualifiedName, out FuncKey function))
        {
            MarkFunctionEscaped(function);
        }
    }

    private void CollectCallsAndEscapesHandle(
        Expr.Handle handle,
        FuncKey? enclosing,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        CollectCallsAndEscapes(handle.Body, enclosing, scope);
        foreach (HandlerArm arm in handle.Arms)
        {
            var binders = new HashSet<string>(StringComparer.Ordinal);
            foreach (Pattern parameter in arm.Parameters)
            {
                CollectPatternBinders(parameter, binders);
            }

            CollectCallsAndEscapes(
                arm.Body,
                enclosing,
                RemoveFuncNames(scope, binders));
        }
    }

    private void CollectFunctionValueEscape(
        Expr.Var variable,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        if (scope.TryGetValue(variable.Name, out FuncKey key))
        {
            MarkFunctionEscaped(key);
        }
    }

    private void CollectCallsAndEscapesRecursiveBinding(
        Expr.LetRecursive binding,
        FuncKey? enclosing,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        IReadOnlyDictionary<string, FuncKey> recursiveScope =
            ExtendFuncScope(scope, binding, binding.Name);
        WalkBindingValue(binding, binding.Name, binding.Value, enclosing, recursiveScope);
        CollectCallsAndEscapes(binding.Body, enclosing, recursiveScope);
    }

    private void CollectCallsAndEscapesRecursiveGroup(
        RecursiveGroupExpr group,
        FuncKey? enclosing,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        var groupScope = new Dictionary<string, FuncKey>(scope, StringComparer.Ordinal);
        for (int i = 0; i < group.Bindings.Count; i++)
        {
            (string name, _) = group.Bindings[i];
            FuncKey key = GetRecursiveGroupMemberKey(group, i);
            if (_maFuncs.ContainsKey(key))
            {
                groupScope[name] = key;
            }
            else
            {
                groupScope.Remove(name);
            }
        }

        for (int i = 0; i < group.Bindings.Count; i++)
        {
            (string name, Expr value) = group.Bindings[i];
            WalkBindingValue(GetRecursiveGroupMemberKey(group, i), name, value, groupScope);
        }

        CollectCallsAndEscapes(group.Body, enclosing, groupScope);
    }

    private void CollectCallsAndEscapesCall(
        Expr e,
        FuncKey? enclosing,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        var args = new List<Expr>();
        var root = CollectCallArgs(e, args);
        if (StripOrSelf(root) is Expr.Lambda appliedLambda
            && _maAppliedLambdaKeys.TryGetValue(appliedLambda, out FuncKey appliedKey))
        {
            CollectAppliedLambdaCall(appliedLambda, appliedKey, args, enclosing, scope);
            return;
        }

        string? calleeName = root switch
        {
            Expr.Var v => v.Name,
            Expr.QualifiedVar qv => ResolveSpecializableCalleeName(qv),
            _ => null,
        };
        if (calleeName is not null
            && TryResolveFunctionKey(root, calleeName, scope) is { } calleeKey
            && _maFuncs.TryGetValue(calleeKey, out var callee)
            && args.Count == callee.Params.Count)
        {
            // A complete, saturated call to a known function: record it and recurse into
            // the arguments only (the head is accounted for, not an escape).
            if (!_maCallSites.TryGetValue(calleeKey, out var list))
            {
                list = new List<MoveCallSite>();
                _maCallSites[calleeKey] = list;
            }

            list.Add(new MoveCallSite(
                enclosing,
                args,
                Enumerable.Repeat(scope, args.Count).ToList()));
            foreach (var a in args)
            {
                CollectCallsAndEscapes(a, enclosing, scope);
            }

            return;
        }

        RecordIncompleteCallCensus(root, calleeName, scope);

        // Not a complete saturated call to a known function: fall through to the generic
        // walk, which will surface any known-function name as an escape.
        var call = (Expr.Call)e;
        CollectCallsAndEscapes(call.Func, enclosing, scope);
        CollectCallsAndEscapes(call.Arg, enclosing, scope);
    }

    // An applied lambda literal is both a function body to walk under its own scope and a call site of
    // that function: a saturated application is recorded in the call census (so parameter move safety
    // sees every argument it receives), a partial one escapes as an incomplete application.
    private void CollectAppliedLambdaCall(
        Expr.Lambda lambda,
        FuncKey key,
        List<Expr> args,
        FuncKey? enclosing,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        (List<string> Params, Expr Body) callee = _maFuncs[key];
        if (args.Count == callee.Params.Count)
        {
            if (!_maCallSites.TryGetValue(key, out var list))
            {
                list = new List<MoveCallSite>();
                _maCallSites[key] = list;
            }

            list.Add(new MoveCallSite(
                enclosing,
                args,
                Enumerable.Repeat(scope, args.Count).ToList()));
        }
        else
        {
            MarkFunctionEscaped(key, FunctionCallCensusCause.IncompleteApplication);
        }

        WalkBindingValueCore(TryResolveBindingFunction(key, lambda), lambda, enclosing, scope);
        foreach (Expr arg in args)
        {
            CollectCallsAndEscapes(arg, enclosing, scope);
        }
    }

    private void RecordIncompleteCallCensus(
        Expr root,
        string? calleeName,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        if (calleeName is null)
        {
            return;
        }

        if (TryResolveFunctionKey(root, calleeName, scope) is { } incompleteKey
            && _maFuncs.ContainsKey(incompleteKey))
        {
            MarkFunctionEscaped(
                incompleteKey,
                FunctionCallCensusCause.IncompleteApplication);
            return;
        }

        if (!_maAmbiguous.Contains(calleeName))
        {
            return;
        }

        foreach ((FuncKey key, string name) in _maKeyName)
        {
            if (string.Equals(name, calleeName, StringComparison.Ordinal))
            {
                AddCallCensusCause(key, FunctionCallCensusCause.AmbiguousResolution);
            }
        }
    }

    // `let g = f(partialArgs) in body` where f is a known function and g is used ONLY as saturated
    // completing calls `g(moreArgs)`. Resolving g to f's completed call sites makes f fully visible
    // (its accumulator can then be proven uniquely owned) instead of escaping as a partially-applied
    // value. Sound by construction, fail-closed: any use of g that is not a completing call leaves f to
    // escape via the normal walk. Returns true when the binding was resolved and handled here.
    private bool TryCollectPartialFoldBinding(
        Expr.Let l,
        FuncKey? enclosing,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        if (_maAmbiguous.Contains(l.Name))
        {
            return false;
        }

        var partialArgs = new List<Expr>();
        var root = CollectCallArgs(l.Value, partialArgs);
        if (root is not Expr.Var f
            || !scope.TryGetValue(f.Name, out var fKey)
            || !_maFuncs.TryGetValue(fKey, out var callee)
            || partialArgs.Count == 0
            || partialArgs.Count >= callee.Params.Count)
        {
            return false;
        }

        int neededMore = callee.Params.Count - partialArgs.Count;
        var completing = new List<(List<Expr> Args, IReadOnlyDictionary<string, FuncKey> Scope)>();
        IReadOnlyDictionary<string, FuncKey> bodyScope = ExtendFuncScope(scope, l, l.Name);
        if (!AllUsesAreCompletingCalls(l.Body, l.Name, neededMore, completing, bodyScope))
        {
            return false;
        }

        // Record f's now-visible saturated call sites (partial args ++ each completing call's args).
        if (!_maCallSites.TryGetValue(fKey, out var sites))
        {
            sites = new List<MoveCallSite>();
            _maCallSites[fKey] = sites;
        }

        foreach (var completion in completing)
        {
            var combined = new List<Expr>(partialArgs);
            combined.AddRange(completion.Args);
            var argumentScopes = Enumerable.Repeat(scope, partialArgs.Count).ToList();
            argumentScopes.AddRange(Enumerable.Repeat(completion.Scope, completion.Args.Count));
            sites.Add(new MoveCallSite(enclosing, combined, argumentScopes));
        }

        // The partial args live in the binding value (not walked below); account for them. The body
        // walk handles the completing-call arguments and everything else — g is not a known function,
        // so it never escapes anything.
        foreach (var a in partialArgs)
        {
            CollectCallsAndEscapes(a, enclosing, scope);
        }

        CollectCallsAndEscapes(l.Body, enclosing, bodyScope);
        return true;
    }

    // Fail-closed: true only when every occurrence of g in e is the root of a saturated completing call
    // g(exactly neededMore args); each call's arg list is collected into completing. Any bare use, wrong
    // arity, closure capture, shadowing binder, or unhandled node yields false.
    private bool AllUsesAreCompletingCalls(
        Expr e,
        string g,
        int neededMore,
        List<(List<Expr> Args, IReadOnlyDictionary<string, FuncKey> Scope)> completing,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        switch (e)
        {
            case Expr.IntLit or Expr.BigIntLit or Expr.UIntLit or Expr.FloatLit
                or Expr.StrLit or Expr.RuneLit or Expr.BoolLit or Expr.QualifiedVar:
                return true;

            case Expr.Var v:
                return !string.Equals(v.Name, g, StringComparison.Ordinal);

            case Expr.Call:
                return CallUsesGOnlyAsCompleting(e, g, neededMore, completing, scope);

            case Expr.If i:
                return AllUsesAreCompletingCalls(i.Cond, g, neededMore, completing, scope)
                    && AllUsesAreCompletingCalls(i.Then, g, neededMore, completing, scope)
                    && AllUsesAreCompletingCalls(i.Else, g, neededMore, completing, scope);

            case Expr.Let l:
                return CompletingLetLike(l, l.Name, l.Value, l.Body, recursive: false, g, neededMore, completing, scope);
            case Expr.LetResult lr:
                return CompletingLetLike(lr, lr.Name, lr.Value, lr.Body, recursive: false, g, neededMore, completing, scope);
            case Expr.LetRecursive lc:
                return CompletingLetLike(lc, lc.Name, lc.Value, lc.Body, recursive: true, g, neededMore, completing, scope);

            case Expr.Lambda lam:
                return string.Equals(lam.ParamName, g, StringComparison.Ordinal) || !MentionsVar(lam.Body, g);

            case Expr.Match m:
                return CompletingMatch(m, g, neededMore, completing, scope);

            case Expr.TupleLit t:
                return t.Elements.All(x => AllUsesAreCompletingCalls(x, g, neededMore, completing, scope));
            case Expr.ListLit ls:
                return ls.Elements.All(x => AllUsesAreCompletingCalls(x, g, neededMore, completing, scope));

            case Expr.Cons cons:
                return AllUsesAreCompletingCalls(cons.Head, g, neededMore, completing, scope)
                    && AllUsesAreCompletingCalls(cons.Tail, g, neededMore, completing, scope);

            case Expr.Await aw:
                return AllUsesAreCompletingCalls(aw.Task, g, neededMore, completing, scope);

            case Expr.BitwiseNot bn:
                return AllUsesAreCompletingCalls(bn.Operand, g, neededMore, completing, scope);

            case Expr.LogicalNot logicalNot:
                return AllUsesAreCompletingCalls(logicalNot.Operand, g, neededMore, completing, scope);

            default:
                return CompletingBinary(e, g, neededMore, completing, scope);
        }
    }

    private FuncKey? TryResolveFunctionKey(
        Expr root,
        string calleeName,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        IReadOnlyDictionary<string, FuncKey> source =
            root is Expr.QualifiedVar ? _maNameIndex : scope;
        return source.TryGetValue(calleeName, out FuncKey key) ? key : null;
    }

    private bool CallUsesGOnlyAsCompleting(
        Expr call,
        string g,
        int neededMore,
        List<(List<Expr> Args, IReadOnlyDictionary<string, FuncKey> Scope)> completing,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        var args = new List<Expr>();
        var root = CollectCallArgs(call, args);
        if (root is Expr.Var rv && string.Equals(rv.Name, g, StringComparison.Ordinal))
        {
            // g at a call head: it must be a saturated completing call, and its args must not re-use g.
            if (args.Count != neededMore)
            {
                return false;
            }

            if (!args.All(a => AllUsesAreCompletingCalls(a, g, neededMore, completing, scope)))
            {
                return false;
            }

            completing.Add((args, scope));
            return true;
        }

        return AllUsesAreCompletingCalls(root, g, neededMore, completing, scope)
            && args.All(a => AllUsesAreCompletingCalls(a, g, neededMore, completing, scope));
    }

    private bool CompletingLetLike(
        Expr binder,
        string boundName,
        Expr value,
        Expr body,
        bool recursive,
        string g,
        int neededMore,
        List<(List<Expr> Args, IReadOnlyDictionary<string, FuncKey> Scope)> completing,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        if (string.Equals(boundName, g, StringComparison.Ordinal))
        {
            return false;
        }

        IReadOnlyDictionary<string, FuncKey> bodyScope = ExtendFuncScope(scope, binder, boundName);
        IReadOnlyDictionary<string, FuncKey> valueScope = recursive ? bodyScope : scope;
        return AllUsesAreCompletingCalls(value, g, neededMore, completing, valueScope)
            && AllUsesAreCompletingCalls(body, g, neededMore, completing, bodyScope);
    }

    private bool CompletingMatch(
        Expr.Match m,
        string g,
        int neededMore,
        List<(List<Expr> Args, IReadOnlyDictionary<string, FuncKey> Scope)> completing,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        if (!AllUsesAreCompletingCalls(m.Value, g, neededMore, completing, scope))
        {
            return false;
        }

        foreach (var c in m.Cases)
        {
            var binders = new HashSet<string>(StringComparer.Ordinal);
            CollectPatternBinders(c.Pattern, binders);
            IReadOnlyDictionary<string, FuncKey> armScope = RemoveFuncNames(scope, binders);
            if (PatternBinds(c.Pattern, g)
                || !AllUsesAreCompletingCalls(c.Body, g, neededMore, completing, armScope)
                || (c.Guard is not null
                    && !AllUsesAreCompletingCalls(c.Guard, g, neededMore, completing, armScope)))
            {
                return false;
            }
        }

        return true;
    }

    private bool CompletingBinary(
        Expr e,
        string g,
        int neededMore,
        List<(List<Expr> Args, IReadOnlyDictionary<string, FuncKey> Scope)> completing,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        (Expr Left, Expr Right)? ops = e switch
        {
            Expr.Add x => (x.Left, x.Right),
            Expr.Subtract x => (x.Left, x.Right),
            Expr.Multiply x => (x.Left, x.Right),
            Expr.Divide x => (x.Left, x.Right),
            Expr.Modulo x => (x.Left, x.Right),
            Expr.BitwiseAnd x => (x.Left, x.Right),
            Expr.BitwiseOr x => (x.Left, x.Right),
            Expr.BitwiseXor x => (x.Left, x.Right),
            Expr.ShiftLeft x => (x.Left, x.Right),
            Expr.ShiftRight x => (x.Left, x.Right),
            Expr.GreaterThan x => (x.Left, x.Right),
            Expr.LessThan x => (x.Left, x.Right),
            Expr.GreaterOrEqual x => (x.Left, x.Right),
            Expr.LessOrEqual x => (x.Left, x.Right),
            Expr.Equal x => (x.Left, x.Right),
            Expr.NotEqual x => (x.Left, x.Right),
            Expr.ResultPipe x => (x.Left, x.Right),
            Expr.ResultMapErrorPipe x => (x.Left, x.Right),
            Expr.LogicalAnd x => (x.Left, x.Right),
            Expr.LogicalOr x => (x.Left, x.Right),
            _ => null,
        };

        if (ops is not { } b)
        {
            return !MentionsVar(e, g); // unmodeled node: fail-closed
        }

        return AllUsesAreCompletingCalls(b.Left, g, neededMore, completing, scope)
            && AllUsesAreCompletingCalls(b.Right, g, neededMore, completing, scope);
    }

    private void CollectCallsAndEscapesMatch(
        Expr.Match m,
        FuncKey? enclosing,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        CollectCallsAndEscapes(m.Value, enclosing, scope);
        foreach (var c in m.Cases)
        {
            var binders = new HashSet<string>(StringComparer.Ordinal);
            CollectPatternBinders(c.Pattern, binders);
            IReadOnlyDictionary<string, FuncKey> armScope = RemoveFuncNames(scope, binders);
            CollectCallsAndEscapes(c.Body, enclosing, armScope);
            if (c.Guard is not null)
            {
                CollectCallsAndEscapes(c.Guard, enclosing, armScope);
            }
        }
    }

    private void CollectCallsAndEscapesOperators(
        Expr e,
        FuncKey? enclosing,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        switch (e)
        {
            case Expr.Add x: CollectBinary(x.Left, x.Right, enclosing, scope); return;
            case Expr.Subtract x: CollectBinary(x.Left, x.Right, enclosing, scope); return;
            case Expr.Multiply x: CollectBinary(x.Left, x.Right, enclosing, scope); return;
            case Expr.Divide x: CollectBinary(x.Left, x.Right, enclosing, scope); return;
            case Expr.Modulo x: CollectBinary(x.Left, x.Right, enclosing, scope); return;
            case Expr.BitwiseAnd x: CollectBinary(x.Left, x.Right, enclosing, scope); return;
            case Expr.BitwiseOr x: CollectBinary(x.Left, x.Right, enclosing, scope); return;
            case Expr.BitwiseXor x: CollectBinary(x.Left, x.Right, enclosing, scope); return;
            case Expr.ShiftLeft x: CollectBinary(x.Left, x.Right, enclosing, scope); return;
            case Expr.ShiftRight x: CollectBinary(x.Left, x.Right, enclosing, scope); return;
            case Expr.BitwiseNot x: CollectCallsAndEscapes(x.Operand, enclosing, scope); return;
            case Expr.LogicalNot x: CollectCallsAndEscapes(x.Operand, enclosing, scope); return;
            case Expr.GreaterThan x: CollectBinary(x.Left, x.Right, enclosing, scope); return;
            case Expr.LessThan x: CollectBinary(x.Left, x.Right, enclosing, scope); return;
            case Expr.GreaterOrEqual x: CollectBinary(x.Left, x.Right, enclosing, scope); return;
            case Expr.LessOrEqual x: CollectBinary(x.Left, x.Right, enclosing, scope); return;
            case Expr.Equal x: CollectBinary(x.Left, x.Right, enclosing, scope); return;
            case Expr.NotEqual x: CollectBinary(x.Left, x.Right, enclosing, scope); return;

            default:
                CollectCallsAndEscapesAggregates(e, enclosing, scope);
                return;
        }
    }

    private void CollectCallsAndEscapesAggregates(
        Expr e,
        FuncKey? enclosing,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        switch (e)
        {
            case Expr.ResultPipe x: CollectBinary(x.Left, x.Right, enclosing, scope); return;
            case Expr.ResultMapErrorPipe x: CollectBinary(x.Left, x.Right, enclosing, scope); return;
            case Expr.LogicalAnd x: CollectBinary(x.Left, x.Right, enclosing, scope); return;
            case Expr.LogicalOr x: CollectBinary(x.Left, x.Right, enclosing, scope); return;

            case Expr.Cons cons:
                CollectBinary(cons.Head, cons.Tail, enclosing, scope);
                return;

            case Expr.Await aw:
                CollectCallsAndEscapes(aw.Task, enclosing, scope);
                return;

            case Expr.TupleLit t:
                foreach (var el in t.Elements)
                {
                    CollectCallsAndEscapes(el, enclosing, scope);
                }

                return;

            case Expr.ListLit lst:
                foreach (var el in lst.Elements)
                {
                    CollectCallsAndEscapes(el, enclosing, scope);
                }

                return;

            case Expr.RecordLit rec:
                foreach (var (_, fv) in rec.Fields)
                {
                    CollectCallsAndEscapes(fv, enclosing, scope);
                }

                return;

            case Expr.RecordUpdate ru:
                CollectCallsAndEscapes(ru.Target, enclosing, scope);
                foreach (var (_, uv) in ru.Updates)
                {
                    CollectCallsAndEscapes(uv, enclosing, scope);
                }

                return;

            default:
                return;
        }
    }

    private void CollectBinary(
        Expr left,
        Expr right,
        FuncKey? enclosing,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        CollectCallsAndEscapes(left, enclosing, scope);
        CollectCallsAndEscapes(right, enclosing, scope);
    }

    /// <summary>
    /// Walks a binding's normalized value while attributing its calls to the registered function
    /// identity. This keeps module-alias substitutions visible to the census without losing the
    /// original <see cref="FuncKey"/> when normalization copied nested binder nodes.
    /// </summary>
    private void WalkBindingValue(
        Expr binder,
        string name,
        Expr value,
        FuncKey? enclosing,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        WalkBindingValueCore(TryResolveBindingFunction(binder, value), value, enclosing, scope);
    }

    private void WalkBindingValue(
        FuncKey functionKey,
        string name,
        Expr value,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        WalkBindingValueCore(
            TryResolveBindingFunction(functionKey, value),
            value,
            functionKey,
            scope);
    }

    private void WalkBindingValueCore(
        (
            FuncKey Key,
            IReadOnlyList<string> Params,
            Expr Body,
            (string RecursiveName, IReadOnlyList<string> Outer, string Acc)? Nested)? function,
        Expr value,
        FuncKey? enclosing,
        IReadOnlyDictionary<string, FuncKey> scope)
    {
        if (function is { } resolved)
        {
            IReadOnlyDictionary<string, FuncKey> bodyScope;
            if (resolved.Nested is { } nested)
            {
                bodyScope = RemoveFuncNames(scope, nested.Outer);
                FuncKey recursiveKey = _maNestedRecursive[resolved.Key].Recursive;
                bodyScope = SetFuncName(bodyScope, nested.RecursiveName, recursiveKey);
                bodyScope = RemoveFuncNames(bodyScope, [nested.Acc]);
                _maFunctionScopes[recursiveKey] = bodyScope;
                _maProvenanceBodies[recursiveKey] = resolved.Body;
            }
            else
            {
                bodyScope = RemoveFuncNames(scope, resolved.Params);
            }

            _maFunctionScopes[resolved.Key] = bodyScope;
            _maProvenanceBodies[resolved.Key] = resolved.Body;
            CollectCallsAndEscapes(resolved.Body, resolved.Key, bodyScope);
        }
        else
        {
            CollectCallsAndEscapes(StripOrSelf(value), enclosing, scope);
        }
    }

    private (
        FuncKey Key,
        IReadOnlyList<string> Params,
        Expr Body,
        (string RecursiveName, IReadOnlyList<string> Outer, string Acc)? Nested)?
        TryResolveBindingFunction(Expr binder, Expr value)
    {
        if (!TryResolveBindingFunctionKey(binder, out FuncKey key))
        {
            return null;
        }

        return TryResolveBindingFunction(key, value);
    }

    private (
        FuncKey Key,
        IReadOnlyList<string> Params,
        Expr Body,
        (string RecursiveName, IReadOnlyList<string> Outer, string Acc)? Nested)?
        TryResolveBindingFunction(FuncKey key, Expr value)
    {
        if (!_maFuncs.ContainsKey(key) || StripOrSelf(value) is not Expr.Lambda lambda)
        {
            return null;
        }

        if (TryGetNestedRecursiveReturnShape(
            lambda,
            out var outer,
            out string acc,
            out _,
            out string recursiveName,
            out Expr innerBody))
        {
            return (key, new List<string>(outer) { acc }, innerBody, (recursiveName, outer, acc));
        }

        return (key, CollectLambdaParams(lambda), GetInnermostBody(lambda), null);
    }

    private bool TryResolveBindingFunctionKey(Expr binder, out FuncKey key)
    {
        key = GetCanonicalFuncKey(binder);
        return _maFuncs.ContainsKey(key);
    }

    private void MarkFunctionEscaped(
        FuncKey key,
        FunctionCallCensusCause cause = FunctionCallCensusCause.EscapedAsValue)
    {
        _maEscaped.Add(key);
        AddCallCensusCause(key, cause);
    }

    private void AddCallCensusCause(FuncKey key, FunctionCallCensusCause cause)
    {
        _maCallCensusCauses[key] = _maCallCensusCauses.GetValueOrDefault(key) | cause;
    }

    private static IReadOnlyDictionary<string, FuncKey> RemoveFuncNames(
        IReadOnlyDictionary<string, FuncKey> scope,
        IEnumerable<string> names)
    {
        var next = new Dictionary<string, FuncKey>(scope, StringComparer.Ordinal);
        foreach (string name in names)
        {
            next.Remove(name);
        }

        return next;
    }

    private static IReadOnlyDictionary<string, FuncKey> SetFuncName(
        IReadOnlyDictionary<string, FuncKey> scope,
        string name,
        FuncKey key)
    {
        return new Dictionary<string, FuncKey>(scope, StringComparer.Ordinal)
        {
            [name] = key,
        };
    }
}
