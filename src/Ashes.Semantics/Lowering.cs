using System.Collections.Immutable;
using System.Diagnostics;
using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    /// <summary>The inferred type of a source span, recorded during lowering so the language server can
    /// answer hover and type-at-position queries.</summary>
    /// <param name="Span">The source range this type covers.</param>
    /// <param name="Name">The bound name at the span, when the span is a named binding or reference; otherwise null.</param>
    /// <param name="Type">The inferred type of the expression occupying the span.</param>
    /// <param name="Constraints"></param>
    /// <param name="ParameterNames">Source parameter names for a directly declared function, in curried order.</param>
    /// <param name="IsParameter">Whether the named span declares or references a function parameter.</param>
    /// <param name="IsDefinition">Whether the span is the binding's own definition, whose <see cref="Type"/> is the
    /// generalized scheme body — as opposed to a use site, whose type is that use's instantiation (its capability
    /// row unified with the calling context's).</param>
    public readonly record struct HoverTypeInfo(
        TextSpan Span,
        string? Name,
        TypeRef Type,
        IReadOnlyList<TraitConstraint>? Constraints = null,
        IReadOnlyList<string>? ParameterNames = null,
        bool IsParameter = false,
        bool IsDefinition = false);

    /// <summary>Declared affine ownership metadata exposed to tooling without reimplementing FFI semantics.</summary>
    public readonly record struct ExternalOwnershipInfo(
        bool IsResourceType,
        string? Destructor,
        IReadOnlyList<string> ParameterOwnerships,
        bool ReturnsOwnedResource);

    private readonly Diagnostics _diag;
    private readonly LoweringConfiguration _configuration;
    private readonly IReadOnlySet<string> _importedStdModules;
    private readonly bool _enableInferredTraitElaboration;
    private readonly bool _collectInferredTraitElaboration;
    private readonly bool _enableTraitValidationPass;
    private readonly bool _includeTraitValidationBindings;
    private readonly bool _emitTraitDictionaries;
    private readonly bool _isTraitValidationSubpass;
    private bool _traitValidationCompletedDuringElaboration;
    private int _nextTempSlot;
    private int _nextLocalSlot;
    private int _nextTypeVar;
    private int _nextLambdaId;
    private int _nextLabelId;

    private List<IrInst> _inst = new();
    private readonly List<IrFunction> _funcs = new();
    private readonly HashSet<IrInst.CallClosure> _borrowedArgumentCalls = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<IrInst.CallClosure> _arenaResultRequestingCalls = new(ReferenceEqualityComparer.Instance);

    private bool _hasDeferredTupleMaterializations;
    private readonly List<IrStringLiteral> _strings = new();
    private readonly Dictionary<string, string> _stringIntern = new(StringComparer.Ordinal);
    private Dictionary<int, string> _localNames = new();
    private Dictionary<int, TypeRef> _localTypes = new();

    private bool _usesPrintInt;
    private bool _usesPrintStr;
    private bool _usesPrintBool;
    private bool _usesConcatStr;
    private bool _usesClosures;
    private bool _usesAsync;
    // True while lowering the body of an async task that is being built as a suspending coroutine.
    // Inside such a body an `await` is a suspension point (IrInst.AwaitTask, split by
    // StateMachineTransform), not a blocking driver (IrInst.RunTask). Outside any coroutine body an
    // `await` still lowers to a blocking RunTask, preserving today's eager semantics.
    private bool _inCoroutineBody;

    // True only while lowering an operation arm closure's OWN top-level body (LowerHandleLowerArmClosures'
    // LowerExpr(armLambda, ...) call) — NOT while lowering any other function merely reachable from a
    // live handler post. AllowsOrdinaryRcPlacement stays conservative for the latter (an
    // ordinary call has no adopt/release safety net at its result); this narrower flag lets ONLY the
    // arm's own escaping result reach the RC heap, because PlanPerformResultOwnership's perform-site
    // fix now unconditionally requests and releases the arena form of whatever the arm returns.
    private bool _loweringHandlerArmOwnResult;

    // The `async` intrinsic binding, created once at root-scope setup and re-seeded into every lambda
    // scope so a function body can itself build a task with `async(E)`.
    private Binding.Intrinsic? _asyncBinding;
    private readonly List<HoverTypeInfo> _hoverTypes = [];
    private readonly Dictionary<TextSpan, TypeScheme> _recursiveHoverSignatures = [];
    // Generated derived-implementation bodies carry their type declaration's span, so an expression
    // hover with exactly that span is never recorded.
    private readonly HashSet<TextSpan> _derivedSpans = [];
    private readonly Dictionary<int, IReadOnlyList<string>> _hoverParameterNamesByDefinitionStart = [];
    private readonly HashSet<int> _hoverParameterDefinitionStarts = [];

    // Source location tracking for debug info
    private string? _currentFilePath;
    private SourceTextIndex? _sourceIndex;
    private Expr? _currentSourceExpr;
    private IReadOnlyList<(string FilePath, int StartOffset, int EndOffset)>? _moduleOffsets;
    private SourceTextIndex[]? _moduleSourceIndexes;
    private IReadOnlyDictionary<string, SourceFunctionName>? _functionSourceNames;
    private IReadOnlyDictionary<string, Dictionary<string, IReadOnlySet<string>>>? _qualifiedValueScopes;
    private IReadOnlyDictionary<string, ModuleProvenance>? _moduleProvenanceByPath;
    private IReadOnlyDictionary<string, IReadOnlySet<string>>? _visibleModulesByModule;
    private TextSpan? _typeReferenceSpan;
    private readonly HashSet<TextSpan> _reportedUnimportedNameSpans = [];
    private readonly Dictionary<int, string> _referencingModuleByOffset = [];

    // Spans of the type declarations; code the compiler derives for a declaration carries its span.
    private readonly HashSet<TextSpan> _typeDeclarationSpans = [];

    private readonly bool _hasAshesIO;
    private readonly IReadOnlyDictionary<string, string> _moduleAliases;
    // Maps a module name to the ADT constructor names its own `type` declarations introduce, so a
    // qualified reference (`alias.Ctor`) can be scoped to the module the alias actually resolves to.
    // Constructors themselves stay in the single global `_constructorSymbols` registry (types are
    // hoisted unqualified into the combined source); this only records which module a name may be
    // qualified through.
    private readonly IReadOnlyDictionary<string, IReadOnlySet<string>> _constructorModulesByName;
    private readonly List<string> _diagnosticContext = [];
    private readonly Stack<TextSpan> _diagnosticSpans = new();
    private int _suppressedUnificationDiagnostics;
    private readonly Stack<string> _diagnosticCodes = new();





    private TcoContext? _tcoCtx;

    // Async tail-recursive loops: a `let recursive` helper defined inside a coroutine body whose own
    // body awaits is lowered as a task-returning closure wrapping a *transparent* coroutine (raw body
    // result, no Ok-wrap), so its awaits become suspend points on the enclosing run instead of nested
    // blocking scheduler runs. Self tail calls restart that coroutine in place (store params + jump),
    // and every saturated call site awaits the returned task implicitly, keeping the helper's source
    // type (its body's type) at the call site.
    private sealed record HelperCoroutineInfo(string Name, List<string> ParamNames, Expr Body);
    private HelperCoroutineInfo? _pendingHelperCoroutine;
    private int _nextAsyncLoopId;

    private readonly Stack<ImmutableSortedDictionary<string, Binding>> _scopes = new();


    // Stack of ownership scopes, parallel to _scopes.
    // Each scope level tracks owned values introduced at that level.
    private readonly Stack<Dictionary<string, OwnershipInfo>> _ownershipScopes = new();

    // Ownership scopes are intentionally sparse, so looking up a name by walking every lexical
    // level is expensive in deeply nested programs. Keep the live entries for each source name in
    // outer-to-inner order while retaining the scope dictionaries as the cleanup authority.
    private readonly Dictionary<string, List<OwnershipInfo>> _ownedValuesByName = new(StringComparer.Ordinal);

    // Arena watermark local slot pairs (cursor, end) for each ownership scope.
    // SaveArenaState is emitted at scope entry; RestoreArenaState may be emitted
    // at scope exit when the scope's result is a copy type (no heap escapes).
    private readonly Stack<(int CursorSlot, int EndSlot)> _arenaWatermarks = new();

    // Alias map for ownership: when `let y = x` and x is owned, y → x.
    // This prevents double-Drop and propagates diagnostics through aliases.
    // Aliases are resolved transitively (y → x → z chains are followed).
    private readonly Dictionary<string, string> _ownershipAliases = new(StringComparer.Ordinal);

    // What each ownership scope changed in the alias map, newest last, with the target the name had
    // before (null for none). The map is keyed by source name, so an alias outliving its scope would
    // redirect every later binding of the same name, in any function, to an owner that is gone.
    private readonly Dictionary<Dictionary<string, OwnershipInfo>, List<(string Name, string? Previous)>> _ownershipAliasChanges =
        new(ReferenceEqualityComparer.Instance);
    private sealed record PatternBindingPlacementSite(
        int LocalSlot,
        int RootParameterSlot,
        int InsertIndex,
        TypeRef Type,
        PatternBindingOwnershipFact Ownership,
        bool HeldByReferenceCountedTuple);

    // Stable ownership facts are joined to emitted binder slots as soon as a pattern is lowered.
    // The semantic owner is therefore available to ordinary scope cleanup and move handling even
    // when the root TCO parameter's physical representation cannot be decided until post-body type
    // resolution. Finalization only selects arena-erased versus runtime-RC markers; it does not
    // rediscover escape behavior from source names or emitted instructions.
    private List<PatternBindingPlacementSite> _patternBindingPlacementSites = [];
    private readonly List<PatternBindingOwnershipDecision> _patternBindingOwnershipDecisions = [];

    internal IReadOnlyList<PatternBindingOwnershipDecision> PatternBindingOwnershipDecisions =>
        _patternBindingOwnershipDecisions
            .OrderBy(decision => decision.Function?.QualifiedName, StringComparer.Ordinal)
            .ThenBy(decision => decision.Function?.SourceName, StringComparer.Ordinal)
            .ThenBy(decision => decision.Function?.DeclarationOffset)
            .ThenBy(decision => decision.BindingOrdinal)
            .ThenBy(decision => decision.LocalSlot)
            .ToList();

    // Closure temp → the resource bindings it captures, with each one's env offset and type. When
    // such a closure is a scope's result the captured resources escape with it; the scope moves them
    // into the closure (a synthesized dropper stored at closure+24 closes them when the closure is
    // dropped) instead of closing them at scope exit, which would be a use-after-close.
    private readonly Dictionary<int, List<(int EnvOffset, string Name, TypeRef Type)>> _closureResourceCaptures = new();

    // In-place reuse. Names of TCO accumulator params that have been made uniquely-owned (deep-copied
    // once at loop entry) and are therefore safe to reuse in place.
    private HashSet<string> _linearReuseNames = new(StringComparer.Ordinal);

    // Available reuse tokens (dead ADT cells converted by DropReuse), innermost last. Each is the
    // token temp, field count, and allocation regime; a same-arity constructor in the arm consumes
    // one through the matching arena/runtime AllocReusing path. See LowerConstructorApplication /
    // LowerMatch.
    private List<ReuseToken> _reuseTokens = new();
    // Source function whose current match arm produced a reuse token. This remains set while the
    // arm body lowers even after its token is consumed, so later constructors in that same body can
    // retain their concrete fresh-allocation fallback. Generated nested functions have a different
    // origin and therefore do not inherit the enclosing arm's reporting context.
    private IrFunctionOrigin? _activeReuseArmOrigin;

    // In-place-overwrite guard: see ReuseTokenFieldIsDead in Lowering.Symbols.cs.
    private readonly Dictionary<int, Dictionary<int, (int Slot, int TotalRefs)>> _reuseTokenFieldBindings = new();
    private readonly Dictionary<int, int> _reuseBindingSeenBySlot = new();
    private readonly Dictionary<int, string> _reuseTrackedSlotNames = new();

    private static Dictionary<string, int> CountNameOccurrences(
        IEnumerable<Expr> expressions,
        IEnumerable<string> trackedNames)
    {
        var counts = trackedNames
            .Distinct(StringComparer.Ordinal)
            .ToDictionary(name => name, _ => 0, StringComparer.Ordinal);
        foreach (Expr expression in expressions)
        {
            CountNameOccurrences(expression, counts);
        }

        return counts;
    }

    private static int CountNameOccurrences(Expr expression, string name)
    {
        Dictionary<string, int> counts = CountNameOccurrences([expression], [name]);
        return counts[name];
    }

    private static void CountNameOccurrences(Expr expression, Dictionary<string, int> counts)
    {
        if (CountNameOccurrencesAtomOrArithmetic(expression, counts)
            || CountNameOccurrencesBitwiseOrCompare(expression, counts)
            || CountNameOccurrencesApplicationOrAggregate(expression, counts))
        {
            return;
        }

        CountNameOccurrencesBinderForms(expression, counts);
    }

    private static bool CountNameOccurrencesAtomOrArithmetic(
        Expr expression,
        Dictionary<string, int> counts)
    {
        switch (expression)
        {
            case Expr.IntLit or Expr.UIntLit or Expr.BigIntLit or Expr.FloatLit or Expr.StrLit or Expr.RuneLit
                or Expr.BoolLit or Expr.QualifiedVar:
                return true;
            case Expr.Var variable:
                if (counts.ContainsKey(variable.Name))
                {
                    counts[variable.Name]++;
                }
                return true;
            case Expr.Add value: CountBoth(value.Left, value.Right, counts); return true;
            case Expr.Subtract value: CountBoth(value.Left, value.Right, counts); return true;
            case Expr.Multiply value: CountBoth(value.Left, value.Right, counts); return true;
            case Expr.Divide value: CountBoth(value.Left, value.Right, counts); return true;
            case Expr.Modulo value: CountBoth(value.Left, value.Right, counts); return true;
            default: return false;
        }
    }

    private static bool CountNameOccurrencesBitwiseOrCompare(
        Expr expression,
        Dictionary<string, int> counts)
    {
        switch (expression)
        {
            case Expr.BitwiseAnd value: CountBoth(value.Left, value.Right, counts); return true;
            case Expr.BitwiseOr value: CountBoth(value.Left, value.Right, counts); return true;
            case Expr.BitwiseXor value: CountBoth(value.Left, value.Right, counts); return true;
            case Expr.ShiftLeft value: CountBoth(value.Left, value.Right, counts); return true;
            case Expr.ShiftRight value: CountBoth(value.Left, value.Right, counts); return true;
            case Expr.BitwiseNot value: CountNameOccurrences(value.Operand, counts); return true;
            case Expr.LogicalNot value: CountNameOccurrences(value.Operand, counts); return true;
            case Expr.GreaterThan value: CountBoth(value.Left, value.Right, counts); return true;
            case Expr.GreaterOrEqual value: CountBoth(value.Left, value.Right, counts); return true;
            case Expr.LessThan value: CountBoth(value.Left, value.Right, counts); return true;
            case Expr.LessOrEqual value: CountBoth(value.Left, value.Right, counts); return true;
            case Expr.Equal value: CountBoth(value.Left, value.Right, counts); return true;
            case Expr.NotEqual value: CountBoth(value.Left, value.Right, counts); return true;
            case Expr.ResultPipe value: CountBoth(value.Left, value.Right, counts); return true;
            case Expr.ResultMapErrorPipe value: CountBoth(value.Left, value.Right, counts); return true;
            case Expr.LogicalAnd value: CountBoth(value.Left, value.Right, counts); return true;
            case Expr.LogicalOr value: CountBoth(value.Left, value.Right, counts); return true;
            default: return false;
        }
    }

    private static bool CountNameOccurrencesApplicationOrAggregate(
        Expr expression,
        Dictionary<string, int> counts)
    {
        switch (expression)
        {
            case Expr.Call value: CountBoth(value.Func, value.Arg, counts); return true;
            case Expr.TupleLit value: CountNameOccurrences(value.Elements, counts); return true;
            case Expr.ListLit value: CountNameOccurrences(value.Elements, counts); return true;
            case Expr.Cons value: CountBoth(value.Head, value.Tail, counts); return true;
            case Expr.If value:
                CountNameOccurrences(value.Cond, counts);
                CountNameOccurrences(value.Then, counts);
                CountNameOccurrences(value.Else, counts);
                return true;
            case Expr.RecordLit value:
                CountNameOccurrences(value.Fields.Select(field => field.Value), counts);
                return true;
            case Expr.RecordUpdate value:
                CountNameOccurrences(value.Target, counts);
                CountNameOccurrences(value.Updates.Select(update => update.Value), counts);
                return true;
            default: return false;
        }
    }

    private static void CountNameOccurrencesBinderForms(
        Expr expression,
        Dictionary<string, int> counts)
    {
        switch (expression)
        {
            case Expr.Let value: CountBoth(value.Value, value.Body, counts); return;
            case Expr.LetResult value: CountBoth(value.Value, value.Body, counts); return;
            case Expr.LetRecursive value: CountBoth(value.Value, value.Body, counts); return;
            case RecursiveGroupExpr value:
                CountNameOccurrences(value.Bindings.Select(binding => binding.Value), counts);
                CountNameOccurrences(value.Body, counts);
                return;
            case Expr.Lambda value: CountNameOccurrences(value.Body, counts); return;
            case Expr.Match value: CountNameOccurrences(value, counts); return;
            case Expr.Await value: CountNameOccurrences(value.Task, counts); return;
            case Expr.Perform value: CountNameOccurrences(value.Operation, counts); return;
            case CapabilityPostExpr value: CountBoth(value.Value, value.PostLambda, counts); return;
            case Expr.Handle value:
                CountNameOccurrences(value.Body, counts);
                CountNameOccurrences(value.Arms.Select(arm => arm.Body), counts);
                return;
            default: throw new NotSupportedException(expression.GetType().Name);
        }
    }

    private static void CountNameOccurrences(
        Expr.Match expression,
        Dictionary<string, int> counts)
    {
        CountNameOccurrences(expression.Value, counts);
        foreach (MatchCase matchCase in expression.Cases)
        {
            CountNameOccurrences(matchCase.Body, counts);
            if (matchCase.Guard is not null)
            {
                CountNameOccurrences(matchCase.Guard, counts);
            }
        }
    }

    private static void CountNameOccurrences(
        IEnumerable<Expr> expressions,
        Dictionary<string, int> counts)
    {
        foreach (Expr expression in expressions)
        {
            CountNameOccurrences(expression, counts);
        }
    }

    private static void CountBoth(
        Expr left,
        Expr right,
        Dictionary<string, int> counts)
    {
        CountNameOccurrences(left, counts);
        CountNameOccurrences(right, counts);
    }

    /// <summary>Branch adjustment for the reuse-token seen-counters: references in a mutually-exclusive
    /// sibling branch can never execute after a constructor in THIS branch, so they are
    /// pre-credited as seen while the branch lowers and reverted afterwards.</summary>
    private Dictionary<int, int>? BeginExclusiveBranch(IEnumerable<Expr> otherBranches)
    {
        if (_reuseTrackedSlotNames.Count == 0)
        {
            return null;
        }

        // Snapshot the seen-counters: on exit the whole map is restored, rolling back BOTH the
        // sibling credits below AND this branch's own increments — a sibling branch (or code after
        // the join) must not observe references that only execute on this path. Inside the branch,
        // sibling references are pre-credited as seen (they can never execute after a constructor
        // on this path).
        var snapshot = new Dictionary<int, int>(_reuseBindingSeenBySlot);
        Dictionary<string, int> occurrenceCounts = CountNameOccurrences(
            otherBranches,
            _reuseTrackedSlotNames.Values);
        foreach (var (slot, name) in _reuseTrackedSlotNames)
        {
            int credit = occurrenceCounts[name];
            if (credit > 0)
            {
                _reuseBindingSeenBySlot[slot] = _reuseBindingSeenBySlot.GetValueOrDefault(slot) + credit;
            }
        }

        return snapshot;
    }

    private void EndExclusiveBranch(Dictionary<int, int>? snapshot)
    {
        if (snapshot is null)
        {
            return;
        }

        _reuseBindingSeenBySlot.Clear();
        foreach (var kv in snapshot)
        {
            _reuseBindingSeenBySlot[kv.Key] = kv.Value;
        }
    }

    // Non-recursive top-level functions, by name → (param names, body). When such a function is
    // called saturated inside a reuse arm (a token is live), the call is inlined so its constructor
    // becomes local and can reuse the dead cell — extending in-place reuse across a helper rebuild
    // like loop(...)(mk(l)(v+n)(r)). Recursion (let recursive / RecursiveGroup) is excluded.
    private readonly Dictionary<string, (IReadOnlyList<string> Params, Expr Body)> _inlinableFunctions = new(StringComparer.Ordinal);

    // Non-recursive let-bound functions that perform a parameterized capability operation whose
    // instance depends on their inputs, and for which a provider exists. Inlining them at a concrete
    // call site monomorphizes the body so the operation resolves to the provider (a `needs {Ord(a)}`
    // function called at `Ord(Int)` gets a copy where `Ord.compare` resolves statically).
    private readonly HashSet<string> _capabilityGenericInline = new(StringComparer.Ordinal);

    // Top-level functions specializable for in-place reuse, by name. Two shapes:
    //   • single-parameter recursion: let recursive f = given p -> body (LinearParam = p, ArgCount = 1);
    //   • nested-rec-returning: let f = given a -> ... -> (let recursive go = given m -> _ in go) — f isn't
    //     itself recursive but returns a recursive single-param function (LinearParam = m, ArgCount =
    //     outer params + 1, the accumulator being the last applied argument), e.g. Map.set.
    // Applied to a uniquely-owned accumulator (the last arg), f is specialized into an f$reuse clone
    // whose recursive parameter (LinearParam) is a linear reuse root, so its match-then-rebuild
    // reuses the node in place and the recursion stays within the reuse-enabled body.
    // Recursive lambda chains whose final parameter can be consumed as a unique accumulator.
    // ArgCount includes any earlier configuration parameters that are forwarded unchanged.
    private readonly Dictionary<string, (Expr.Lambda Lambda, string LinearParam, int ArgCount)> _specializableFunctions = new(StringComparer.Ordinal);
    // Direct recursive functions with configuration parameters are currently specialized only for
    // a fresh call-result composition. Keep them out of loop-entry accumulator specialization,
    // whose established multi-argument support is the nested-recursive-return shape.
    private readonly HashSet<string> _freshCompositionOnlySpecializable = new(StringComparer.Ordinal);

    // Cache of generated reuse specializations: original name → f$reuse function label.
    private readonly Dictionary<string, string> _reuseSpecializations = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyList<string>> _reuseSpecializationCaptures =
        new(StringComparer.Ordinal);
    private readonly List<ReuseDecision> _reuseDecisions = [];

    /// <summary>
    /// Reuse decisions retained in deterministic source/function order. This projection prevents
    /// reporting consumers from observing or mutating lowering's working set.
    /// </summary>
    internal IReadOnlyList<ReuseDecision> ReuseDecisions =>
        _reuseDecisions
            .OrderBy(
                decision => decision.Function.Source?.QualifiedName
                    ?? decision.Function.Source?.SourceName
                    ?? decision.Function.CompilerOwner?.Name,
                StringComparer.Ordinal)
            .ThenBy(decision => decision.Function.Source?.DeclarationOffset ?? int.MaxValue)
            .ThenBy(decision => decision.Function.GeneratedLabel, StringComparer.Ordinal)
            .ThenBy(decision => decision.Decision)
            .ThenBy(decision => decision.Mechanism)
            .ThenBy(decision => decision.Candidate?.Kind)
            .ThenBy(decision => decision.Candidate?.SourceName, StringComparer.Ordinal)
            .ThenBy(decision => decision.Candidate?.LocalSlot ?? int.MaxValue)
            .ThenBy(decision => decision.Candidate?.Temp ?? int.MaxValue)
            .ThenBy(decision => decision.TargetFunction, StringComparer.Ordinal)
            .ThenBy(decision => decision.RelatedGeneratedLabel, StringComparer.Ordinal)
            .ThenBy(decision => decision.Location?.FilePath, StringComparer.Ordinal)
            .ThenBy(decision => decision.Location?.Line ?? int.MaxValue)
            .ThenBy(decision => decision.Location?.Column ?? int.MaxValue)
            .ThenBy(decision => decision.Outcome)
            .ThenBy(decision => decision.Reason)
            .ThenBy(decision => decision.MoveSafetyCauses)
            .ThenBy(decision => decision.Layout?.TargetConstructor, StringComparer.Ordinal)
            .ThenBy(decision => decision.Layout?.ProducedFieldCount ?? int.MaxValue)
            .ThenBy(decision => decision.Layout?.RequestedFieldCount ?? int.MaxValue)
            .ThenBy(decision => decision.Layout?.ProducedListCell)
            .ThenBy(decision => decision.Layout?.RequestedListCell)
            .ThenBy(decision => decision.Layout?.RuntimeManagedToken)
            .ThenBy(decision => decision.Layout?.RuntimeManagedAllowed)
            .ThenBy(decision => decision.TokenLifecycle?.TokenTemp ?? int.MaxValue)
            .ThenBy(decision => decision.TokenLifecycle?.SourceValueTemp ?? int.MaxValue)
            .ThenBy(decision => decision.TokenLifecycle?.AllocationTemp ?? int.MaxValue)
            .ThenBy(decision => decision.TokenLifecycle?.FieldCount ?? int.MaxValue)
            .ThenBy(decision => decision.TokenLifecycle?.ListCell)
            .ThenBy(decision => decision.TokenLifecycle?.RuntimeManaged)
            .ThenBy(decision => decision.TokenLifecycle?.TargetConstructor, StringComparer.Ordinal)
            .ThenBy(decision => decision.TokenLifecycle?.FallbackKind)
            .ToList();

    // Stitched names of the data-parallel combinators. The grain-parameterized `mapGrained`/`reduceGrained`
    // are the recursive divide-and-conquer functions whose above-grain split routes through the
    // concrete-result-typed `both` primitive, so a monomorphic specialization at a concrete element type
    // lets `both` genuinely fork (the polymorphic copy runs sequentially). `map`/`reduce` are the grain-1
    // wrappers — a saturated call to one routes to the corresponding grained combinator with grain = 1.
    private static readonly string ParallelModulePrefix = ProjectSupport.SanitizeModuleBindingName("Ashes.Task.Parallel");
    private static readonly string ParallelMapName = ParallelModulePrefix + "_map";
    private static readonly string ParallelReduceName = ParallelModulePrefix + "_reduce";
    private static readonly string ParallelMapGrainedName = ParallelModulePrefix + "_mapGrained";
    private static readonly string ParallelReduceGrainedName = ParallelModulePrefix + "_reduceGrained";

    // The stripped lambda + full arity of each grained parallel combinator (registered when the embedded
    // module is lowered), used to generate a monomorphic self-recursive specialization at each concrete
    // call. Keyed by the grained name; `map`/`reduce` calls are rewritten to the grained form first.
    private readonly Dictionary<string, (Expr.Lambda Lambda, int ArgCount)> _parallelSpecializable = new(StringComparer.Ordinal);

    // Cache of generated parallel specializations: name|concrete-param-types → specialized function label.
    private readonly Dictionary<string, string> _parallelSpecializations = new(StringComparer.Ordinal);

    // Concrete recursive functions whose abstract trait operators can be lowered back to the
    // primitive IR selected at a concrete call site. This retains optimizations that depend on the
    // operator living in the caller's loop body, notably affine string-accumulator growth.
    private readonly Dictionary<string, string> _traitOperatorSpecializations = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyList<string>> _traitOperatorSpecializationCaptures =
        new(StringComparer.Ordinal);

    // True while generating a parallel specialization body, so a self-recursive call to the combinator
    // resolves to the specialization's own label (Binding.Self) instead of re-triggering specialization.
    private bool _inParallelSpecialization;

    // f$reuse labels that are "fully reusing": every value they return is below the loop watermark
    // (an AllocReusing result, the scrutinee, or a recursive f$reuse result), with only self-recursion
    // scaffolding (env allocs + self-closures) freshly allocated. Only these allow the loop arena
    // reset — anything else could leave a fresh, above-watermark cell in the result.
    private readonly HashSet<string> _fullyReusingLabels = new(StringComparer.Ordinal);

    // Accumulator names whose specialization is fully reusing, so the loop back-edge may reset the
    // arena: the new accumulator is rewritten in place below the watermark and survives the reset.
    // Membership alone is not sufficient to reset: the actual back-edge argument expression must also
    // be proven address-stable (IsStableAccumulatorExpr) — a name-marked accumulator threaded back
    // through a relocating (declined) entry copy is above the watermark and a plain reset frees it.
    private HashSet<string> _resetSafeAccumulators = new(StringComparer.Ordinal);

    // Reuse-specialized call nodes whose result IS the accumulator (their last argument) rewritten in
    // place — the specialization fully reuses and the accumulator is fully persistent. Recorded by the
    // call Expr's identity so IsStableAccumulatorExpr can tell an in-place rewrite (address-stable when
    // its input is) from a relocating allocation. Reference identity, not name/span keyed.
    private readonly HashSet<Expr> _inPlaceReuseCallExprs = new(ReferenceEqualityComparer.Instance);

    // User folds proven to thread their accumulator through at a stable address: the accumulator is the
    // last curried param, its spec-path entry deep-copy was elided (no relocation on entry), and every
    // tail leaf of the body preserves the accumulator's address (Var acc, an in-place reuse call with a
    // stable acc arg, or a self back-edge with a stable acc arg). Keyed by the fold's definition span
    // (Binding.Self inherits the outer binding's span, so a caller and the fold's self-calls resolve the
    // identical span; any shadowing binder has a distinct span) → the fold's curried parameter count.
    private readonly Dictionary<TextSpan, int> _accStableFolds = new();

    // When generating an f$reuse specialization, the parameter name to treat as a linear
    // (uniquely-owned) reuse root inside the lowered body. Null outside specialization.
    private string? _specializingLinearParam;

    // Set when the linear param above is injected: the IR label of the function that owns it (the
    // recursive reuse function — f$reuse itself, or the inner go inside a nested-rec specialization).
    // That is the function whose return values determine reset-safety, not the outer wrapper.
    private string? _specializingReuseLabel;

    // True while lowering a reuse specialization body, so saturated helper calls inline
    // unconditionally (folding helpers down to constructors rather than leaving uncaptured calls).
    private bool _inSpecialization;

    // Trait-operator specializations may be requested while lowering a reuse specialization, but
    // generating one trait specialization must not recursively specialize its own helper calls.
    // Those calls retain their already-resolved static dictionaries.
    private bool _inTraitOperatorSpecialization;

    // True only while evaluating a tail self-call's successor arguments. A fresh-result,
    // non-recursive helper can be inlined here so its arena graph stays inside the loop window
    // instead of crossing an intermediate call boundary before the back-edge copy/reset.
    private bool _loweringTcoBackEdgeArguments;

    // The cons a tail self call passes as the successor of a list parameter whose back edge copies
    // its successor with references of its own: the cell borrows its head and tail.
    private Expr? _backEdgeCopiedCell;

    // The cons cells at the arms of a choice argument whose successor the back edge copies.
    private readonly HashSet<Expr> _backEdgeCopiedArmCells = new(ReferenceEqualityComparer.Instance);

    // The inner cells of a chain consed onto a loop's list parameter while the chain is being lowered.
    private readonly HashSet<Expr> _loopChainTailCells = new(ReferenceEqualityComparer.Instance);

    // The tuples written as the heads of those cells: the back edge copies an arena head with the
    // cell, its parts taking references of their own, so the tuple borrows them as the cell does.
    private readonly HashSet<Expr> _backEdgeCopiedHeadTuples = new(ReferenceEqualityComparer.Instance);

    // The head tuples of cells a back edge may yet copy: a successor whose parameter is placed on
    // the reference-counted heap only once the self call's argument types resolve. Such a tuple
    // is lowered as one the back edge keeps, so a pattern owner stored in it takes a duplicate.
    private readonly HashSet<Expr> _backEdgeLateCopiedHeadTuples = new(ReferenceEqualityComparer.Instance);

    // The cells of a successor not yet known to be copied, whose heads' duplicates are released
    // after the back edge's copy when it does copy them (see NoteLateCopiedHeadTuples).
    private readonly HashSet<Expr> _backEdgeLateCopiedCells = new(ReferenceEqualityComparer.Instance);

    // The slot of a binder matched out of a reference-counted tuple scrutinee at a loop parameter's
    // own position (`match (items, kept) with | (_, same)`), mapped to that parameter's slot.
    private readonly Dictionary<(TcoContext Loop, int Slot), int> _tupleBinderParameterSlots = [];

    // The cons cells written as field values of the record successor being lowered.
    private readonly HashSet<Expr> _backEdgeRecordFieldCells = new(ReferenceEqualityComparer.Instance);

    // The duplicates those tuples took, by loop and argument position: released after the back
    // edge has copied the successor, when the parameter did end up on the reference-counted heap.
    private readonly List<LateCopiedHeadTupleDuplicate> _lateCopiedHeadTupleDuplicates = [];

    // The loop and argument position of the self-call argument being lowered.
    private (TcoContext Loop, int Index)? _backEdgeArgumentPosition;

    // The cons a loop returns onto one of its list parameters, while it is lowered.
    private Expr.Cons? _loopExitCell;

    // The cons a call argument writes out, while the argument is lowered. It leaves the loop through
    // the call as the cell a loop returns does: the callee keeps it in its result or borrows it, and
    // either way a reference-counted cell is released after the call unless the result keeps it,
    // where an arena cell kept the references its parts took (a pattern owner's, upgraded only after
    // the call) that nothing released. A call whose result type holds no reference to a list
    // (`MayHoldListCell`) only borrows the cell, and it stays the plain cell.
    private Expr.Cons? _callArgumentCell;

    private static bool CopiedCellBorrowsEnabled => Environment.GetEnvironmentVariable("GRC_NO_COPIEDCELLBORROW") is null;

    // The parameter slot the tail self-call argument being lowered is stored into (-1 outside a
    // back edge's arguments): a read of that same parameter inside its own successor is the
    // reference the back edge moves, every other parameter read into an aggregate there is a
    // reference the aggregate must retain.
    private int _loweringTcoBackEdgeArgumentSlot = -1;

    // Nesting depth of LowerLambdaCore (0 = lowering a top-level declaration's value). Used to snapshot
    // the top-level scope so a lazily-generated reuse specialization can resolve the stdlib helper
    // functions it references (Ashes_Map_makeNode, ...) as globals, even though it is generated deep
    // inside a loop body whose scope no longer contains them. See LowerLambdaCore.
    private int _lambdaDepth;
    private ImmutableSortedDictionary<string, Binding>[] _topLevelScopeStack = [];

    // Registry of top-level functions with an EMPTY closure environment (no captures), keyed by binding
    // name → (IR label, generalized type scheme). Such a function's closure can be reconstructed anywhere
    // from just its label (a null env), so a reuse specialization — which runs in an isolated scope with no
    // access to the generation-site slots — can CALL it directly (MakeClosure(label, null)) instead of
    // inlining it. This lets non-allocating helpers (e.g. an AVL height/max reader) stay out of the
    // reuse-inline set, keeping the specialized function small. See LowerVar's specialization fallback.
    private readonly Dictionary<string, (string Label, TypeScheme Scheme)> _topLevelFunctionRefs = new(StringComparer.Ordinal);

    // Top-level bindings each inline candidate's body reads, computed once per candidate. An inline
    // site checks these against the scope it would splice the body into.
    private readonly Dictionary<string, HashSet<string>> _inlinableBodyExternalReferences = new(StringComparer.Ordinal);
    // Compatibility reverse lookup from a declaration-site label to its source name. Exact ownership
    // consumers use _functionKeyByLabel; this remains for older lowering paths whose labels do not yet
    // retain a binder identity.
    private readonly Dictionary<string, string> _functionNameByLabel = new(StringComparer.Ordinal);
    // Exact ownership-analysis identity for every declaration-site label where lowering still has the
    // original binder node. This is the primary summary bridge; the name map above remains a
    // compatibility fallback for labels produced by paths that do not yet retain a binder identity.
    private readonly Dictionary<string, FuncKey> _functionKeyByLabel = new(StringComparer.Ordinal);
    // Whether a lambda's OWN compiled body (keyed by its own label) was proven by its canonical
    // lowered-temp ownership fact to produce a RuntimeManaged result — populated
    // once per LowerLambdaCore invocation, for EVERY lambda (named or anonymous), not just registered
    // top-level functions. This is deliberately NOT derived from FunctionOwnershipSummary.ResultProvenance:
    // ResultProvenance classifies from AST shape alone, before lowering, so it cannot see a result that
    // ends up RuntimeManaged only because of a lowering-time representation decision outside its model
    // (a TCO loop's own accumulator-representation analysis promoting a parameter to RC; a closure's own
    // capture analysis choosing RC for its environment) — exactly the gap that caused
    // Linux_backend_llvm_runtime_rc_unreturned_TCO_parameter_memory_should_plateau to leak linearly with
    // iteration count when this table was first replaced by a ResultProvenance-based guess: a function
    // whose TCO accumulator is actually RC, but whose AST shape isn't one ClassifyExpressionProvenance
    // recognizes, would get RcEligible=false — treated as "verified not RC", when it is actually RC via a
    // path this pre-lowering classifier cannot see; LowerVarUnbound/LowerVarBound's Binding.Self case
    // reconstruct a closure reference to this already-compiled function from a different scope and must
    // bake in this SAME, accurate fact, not a possibly-wrong AST-shape guess.
    private readonly Dictionary<string, bool> _bodyRuntimeManagedByLabel = new(StringComparer.Ordinal);
    // A callee whose own compiled body is nothing but a borrowed field read of its own single
    // parameter — LoadLocal(argSlot) [Borrow] GetAdtField(bodyTemp) — and nothing else: no other
    // allocation, call, or transformation the returned reference could instead derive from. A call
    // site that independently proves its own argument for this parameter is RC-placed may then
    // retain (RcDup) the call result instead of paying CopyOutArena RcNormalization's full byte
    // copy: since an RC parent may only own inline data, static non-owning data, or independently
    // owned RC children (see the memory-model doc), a genuinely RC aggregate's field is itself a
    // standalone RC value with its own header, safe to RcDup. Populated in LowerLambdaCore
    // alongside _bodyRuntimeManagedByLabel; consulted only at a call site (LowerAppliedClosureCall),
    // never used to change the callee's own ReturnsRuntimeManaged bit.
    private readonly HashSet<string> _isTrivialParameterFieldAccessorByLabel = new(StringComparer.Ordinal);
    // Curried application labels whose argument is normalized into an independent RC graph at the
    // admitted TCO loop entry. A consumed runtime argument may be released after the saturated chain.
    private readonly HashSet<string> _runtimeNormalizedFunctionArgumentLabels = new(StringComparer.Ordinal);

    // The parameter of the function being lowered that its entry copies into an owned
    // runtime-managed value because the result always reaches it
    // (LowerLambdaCoreNormalizeAlwaysReturnedParameter), so a read of it counts as a fresh owned
    // child of the aggregate storing it. Null while lowering a function without one.
    private (string Name, int Slot, TypeRef Type)? _normalizedAlwaysReturnedParameter;

    // Whether a tuple of the function being lowered stored its entry-normalized parameter without a
    // retain of its own, and the functions whose tuples did: their parameter is not released after
    // the result.
    private bool _normalizedParameterMovedIntoAggregate;
    private readonly HashSet<string> _normalizedParameterMovedLabels = new(StringComparer.Ordinal);
    // Whether an escaping arena tuple of the function being lowered stored an independent copy of its
    // entry-normalized string parameter, and the functions whose tuples did.
    private bool _normalizedParameterClonedIntoArenaTuple;
    private readonly HashSet<string> _normalizedParameterClonedLabels = new(StringComparer.Ordinal);
    private Dictionary<int, int> _pendingRuntimeArgumentFlags = [];
    // Curried functions return the next lambda as a closure. Preserve that statically known label chain
    // so a saturated direct call can reach the innermost function's result provenance without treating
    // an arbitrary closure value as known.
    private readonly Dictionary<string, string> _functionReturnedClosureLabels = new(StringComparer.Ordinal);
    // Local slots that are exact aliases of a statically known function closure. Slot identity keeps
    // shadowing precise while allowing a direct let alias to retain call-result ownership provenance.
    private Dictionary<int, string> _knownFunctionLabelsBySlot = new();
    private Dictionary<int, string> _knownFunctionLabelsByEnvIndex = new();
    // The label each lambda expression was last lowered to, so a lambda applied where it is written
    // (a pipe stage) is a callee whose compiled result the call can read.
    private readonly Dictionary<Expr.Lambda, string> _appliedLambdaLabels = new(ReferenceEqualityComparer.Instance);
    private string _lastLoweredLambdaLabel = "";
    private bool _lastLoweredLambdaEmptyEnv;
    private int _depth0LambdaCount;

    // Concrete per-parameter types for the reuse specialization currently being generated, and a cursor
    // consumed once per lambda in its curried chain. Monomorphizes the otherwise-polymorphic spec body
    // (e.g. resolves Map.set's `newKey : K` to `Str`), so the heap-field check that materializes a key
    // into the to-space can fire. Null when not generating a spec.
    private IReadOnlyList<TypeRef>? _specializationConcreteParamTypes;
    private int _specializationParamCursor;
    // Parameter arg-types peeled from a `let f : A -> B -> ... = <lambda>` annotation, seeded into each
    // curried lambda's parameter type BEFORE its body is lowered (bidirectional checking). Without this,
    // a numeric operator on an annotated-Float parameter is lowered while the parameter is still an
    // unbound type variable, so ResolveNumericOperandTypes defaults it to Int (then the annotation
    // clashes). Consumed one per lambda via the cursor, exactly like the specialization seeding above,
    // and limited to the definition's curried-lambda count so body lambdas never consume a leftover.
    private IReadOnlyList<TypeRef>? _annotationParamTypes;
    private int _annotationParamCursor;
    private Expr.Lambda? _annotationTargetLambda;
    // Outer (non-accumulator) parameter names of the reuse specialization currently being lowered — e.g.
    // compare/newKey/newValue for Map.set. A constructor field whose argument is one of these is a FRESH
    // heap input (materialize it into the persistent blob so it survives the per-iteration reset); a field
    // taken from the matched accumulator (a pattern binding) is already persistent and must not be re-copied.
    private HashSet<string>? _specFreshInputNames;

    // Temps holding a value built by in-place reuse (an AllocReusing result) — already below the
    // watermark and used linearly. When such a value is the argument to an inlined helper, the
    // helper's parameter is also linear, so a match-then-rebuild on it (e.g. balance's
    // normalized = makeNode(...)) reuses the same cell rather than allocating a fresh one.
    private HashSet<int> _reuseResultTemps = new();

    // The temps NormalizePatternOwnerElement produced in the function being lowered: owned
    // reference-counted copies of a pattern-bound head, which carry their own reference and so take
    // no pattern-owner marker when stored into a cell.
    private HashSet<int> _patternOwnerNormalizedTemps = new();

    // Per-arm result-ownership facts for the innermost match being lowered: whether the arm's result
    // is runtime-RC at all, and whether it is a fresh, unowned RC value (no live binding drops it) —
    // the second bit lets the merged match result stay releasable by a consuming read when EVERY arm
    // produced a fresh value (see RecordControlFlowJoinTemp).
    private readonly record struct MatchArmResultOwnership(
        bool RuntimeManaged,
        bool NewlyProduced,
        IrInst.StoreLocal? Store = null,
        TypeRef? Type = null);

    private readonly Stack<List<MatchArmResultOwnership>?> _runtimeManagedMatchResultArms = new();
    // Accumulator names made uniquely-owned at loop entry (deep-copied) specifically so a call
    // f(acc) to a specializable function can be rewritten to f$reuse(acc). Distinct from
    // _linearReuseNames, which marks accumulators matched directly in the loop body.
    private HashSet<string> _linearSpecializationAccumulators = new(StringComparer.Ordinal);

    // The specialization accumulators of the function being lowered (and of the lambdas nested in
    // it) whose call was actually routed to an f$reuse clone. An accumulator scanned as a
    // candidate but never routed keeps no entry copy: nothing rewrites it in place.
    private HashSet<string> _routedSpecializationAccumulators = new(StringComparer.Ordinal);

    // Per-function map from a let-bound local's slot to its binding value AST. Lets the reset-safety
    // check (IsStableAccumulatorExpr) trace a `let m2 = match … in loop(m2)` accumulator back to its
    // binding: m2 is address-stable when every leaf of that match/if is itself stable. Cleared at each
    // function boundary because local slots are numbered per function.
    private Dictionary<int, Expr> _letBindingValues = new();
    private HashSet<int> _recursiveProducerResultSlots = [];
    private Dictionary<int, BuiltinRegistry.BytesOwnershipProvenance>
        _localBytesProvenance = new();

    // Inlinable-function names currently shadowed by a more-local binding (lambda param / let), so a
    // call to that name is NOT the top-level helper and must not be inlined. Counter per name (a name
    // can be shadowed at multiple nesting levels).
    private readonly Dictionary<string, int> _shadowedInlinables = new(StringComparer.Ordinal);

    // For each registered inlinable, the AST value object of its defining top-level let. Lets the
    // "is this let the helper's own definition (vs a rebinding that shadows it)?" check use reference
    // identity, which is robust to the stitcher's alias-wrapping (where the value is a `let`-chain, not
    // a bare lambda) — without it, every stitched stdlib helper would self-shadow and never inline.
    private readonly Dictionary<string, Expr> _inlinableDefiningValues = new(StringComparer.Ordinal);

    // Inlinable functions currently being inlined, to break any unforeseen inline cycle (fall back to
    // a normal call instead of looping). Non-recursive lets shouldn't form cycles, but this is cheap.
    private readonly HashSet<string> _inliningInProgress = new(StringComparer.Ordinal);

    // Substitution for type variables
    private readonly Dictionary<int, TypeRef> _subst = new();

    // Registered type and constructor symbols
    private readonly Dictionary<string, TypeSymbol> _typeSymbols = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TypeAliasDecl> _typeAliases = new(StringComparer.Ordinal);
    private readonly List<string> _typeAliasExpansionStack = [];
    private readonly HashSet<string> _reportedTypeAliasCycles = new(StringComparer.Ordinal);
    // Keyed by TypeSymbol reference identity, not name: two packages may each declare a type with
    // the same simple name (e.g. both a "Point"), and the orphan rule (ValidateOrphanRule) must not
    // confuse one package's outer-type ownership for the other's just because the unqualified name
    // collides.
    private readonly Dictionary<TypeSymbol, TraitDeclarationProvenance> _typeProvenanceBySymbol =
        new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, ConstructorSymbol> _constructorSymbols = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ConstructorSymbol> _builtinConstructorSymbols = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TypeRef.TNamedType> _resolvedTypes = new(StringComparer.Ordinal);
    private readonly HashSet<string> _externalOpaqueTypes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ExternalDecl.OpaqueType> _externalResourceTypes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IrExternalFunction> _externalResourceDestructors = new(StringComparer.Ordinal);
    private readonly HashSet<string> _invalidExternalResourceDestructors = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ExternalDecl.Function> _externalFunctionDeclarations = new(StringComparer.Ordinal);
    private readonly List<IrExternalFunction> _externalFunctions = new();

    /// <summary>The type declarations registered during lowering, keyed by type name.</summary>
    public IReadOnlyDictionary<string, TypeSymbol> TypeSymbols => _typeSymbols;
    /// <summary>The data constructors registered during lowering, keyed by constructor name.</summary>
    public IReadOnlyDictionary<string, ConstructorSymbol> ConstructorSymbols => _constructorSymbols;
    /// <summary>The resolved named types encountered during lowering, keyed by type name.</summary>
    public IReadOnlyDictionary<string, TypeRef.TNamedType> ResolvedTypes => _resolvedTypes;
    /// <summary>The inferred type of the most recently lowered expression, exposed for tooling queries.</summary>
    public TypeRef? LastLoweredType { get; private set; }

    /// <summary>Gets the declared resource contract for an external type or function.</summary>
    public ExternalOwnershipInfo? GetExternalOwnershipInfo(string name)
    {
        if (_externalResourceTypes.TryGetValue(name, out ExternalDecl.OpaqueType? resource))
        {
            return new ExternalOwnershipInfo(true, resource.DestructorName, [], false);
        }

        IrExternalFunction? function = _externalFunctions.FirstOrDefault(candidate =>
            string.Equals(candidate.Name, name, StringComparison.Ordinal));
        if (function is null)
        {
            return null;
        }

        IReadOnlyList<string> parameters = [.. function.ParameterTypes
            .Select((type, index) => type is FfiType.Opaque opaque
                && _externalResourceTypes.ContainsKey(opaque.Name)
                    ? $"#{index + 1} {opaque.Name}: {function.ParameterOwnerships[index].ToString().ToLowerInvariant()}"
                    : string.Empty)
            .Where(description => description.Length > 0)];
        bool returnsOwnedResource = function.ReturnType is FfiType.Opaque returned
            && _externalResourceTypes.ContainsKey(returned.Name);
        return parameters.Count == 0 && !returnsOwnedResource
            ? null
            : new ExternalOwnershipInfo(false, null, parameters, returnsOwnedResource);
    }

    /// <summary>
    /// Returns the narrowest recorded <see cref="HoverTypeInfo"/> whose span contains
    /// <paramref name="position"/>, or null when no recorded type covers that offset. Used by the
    /// language server for hover and type-at-cursor.
    /// </summary>
    public HoverTypeInfo? GetTypeAtPosition(int position)
    {
        HoverTypeInfo? best = null;

        foreach (var hover in _hoverTypes)
        {
            if (!ContainsPosition(hover.Span, position))
            {
                continue;
            }

            if (best is null || IsBetterHoverCandidate(hover, best.Value))
            {
                best = hover;
            }
        }

        return best;
    }

    /// <summary>Renders <paramref name="type"/> in the canonical human-readable form used for hovers and diagnostics.</summary>
    public string FormatType(TypeRef type)
    {
        return Pretty(type);
    }

    /// <summary>Renders related types with one shared type-variable naming context.</summary>
    public IReadOnlyList<string> FormatTypes(IReadOnlyList<TypeRef> types)
    {
        Dictionary<int, string> typeVariableNames = [];
        return types
            .Select(type => Pretty(type, typeVariableNames, parentPrecedence: 0))
            .ToArray();
    }

    /// <summary>Renders a constrained scheme with a canonical <c>requires</c> suffix.</summary>
    public string FormatTypeScheme(TypeScheme scheme)
    {
        Dictionary<int, string> typeVariableNames = [];
        string body = Pretty(scheme.Body, typeVariableNames, parentPrecedence: 0);
        if (scheme.Constraints.Count == 0)
        {
            return body;
        }

        string constraints = string.Join(
            ", ",
            TraitConstraint.Canonicalize(scheme.Constraints).Select(constraint =>
                $"{constraint.Trait.QualifiedName}({string.Join(", ", constraint.TypeArgs.Select(argument => Pretty(argument, typeVariableNames, parentPrecedence: 0)))})"));
        return $"{body} requires {{{constraints}}}";
    }

    /// <summary>
    /// Creates a lowering pass. <paramref name="diag"/> collects diagnostics;
    /// <paramref name="importedStdModules"/> names the standard-library modules in scope (gating, for
    /// example, the unqualified <c>Ashes.IO</c> bindings); <paramref name="moduleAliases"/> maps import
    /// aliases to their target module names for qualified-reference resolution.
    /// </summary>
    public Lowering(
        Diagnostics diag,
        IReadOnlySet<string>? importedStdModules = null,
        IReadOnlyDictionary<string, string>? moduleAliases = null,
        IReadOnlyDictionary<string, IReadOnlySet<string>>? constructorModulesByName = null,
        LoweringConfiguration? configuration = null)
        : this(
            diag,
            importedStdModules,
            moduleAliases,
            constructorModulesByName,
            configuration,
            enableInferredTraitElaboration: true,
            collectInferredTraitElaboration: false,
            enableTraitValidationPass: true,
            includeTraitValidationBindings: false,
            emitTraitDictionaries: true,
            isTraitValidationSubpass: false)
    {
    }

    private Lowering(
        Diagnostics diag,
        IReadOnlySet<string>? importedStdModules,
        IReadOnlyDictionary<string, string>? moduleAliases,
        IReadOnlyDictionary<string, IReadOnlySet<string>>? constructorModulesByName,
        LoweringConfiguration? configuration,
        bool enableInferredTraitElaboration,
        bool collectInferredTraitElaboration,
        bool enableTraitValidationPass,
        bool includeTraitValidationBindings,
        bool emitTraitDictionaries,
        bool isTraitValidationSubpass)
    {
        _diag = diag;
        _configuration = configuration ?? LoweringConfiguration.Default;
        _importedStdModules = importedStdModules is null
            ? new HashSet<string>(StringComparer.Ordinal)
            : new HashSet<string>(importedStdModules, StringComparer.Ordinal);
        _enableInferredTraitElaboration = enableInferredTraitElaboration;
        _collectInferredTraitElaboration = collectInferredTraitElaboration;
        _enableTraitValidationPass = enableTraitValidationPass;
        _includeTraitValidationBindings = includeTraitValidationBindings;
        _emitTraitDictionaries = emitTraitDictionaries;
        _isTraitValidationSubpass = isTraitValidationSubpass;
        _hasAshesIO = _importedStdModules.Contains("Ashes.IO");
        _moduleAliases = moduleAliases ?? new Dictionary<string, string>(StringComparer.Ordinal);
        _constructorModulesByName = constructorModulesByName ?? new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal);
        RegisterBuiltinSymbols();
        var rootScope = new Dictionary<string, Binding>(StringComparer.Ordinal);
        // Create the `async` binding once (it allocates a generalized type var) and reuse the same
        // instance in every lambda scope, so re-seeding it does not consume a fresh type var per lambda.
        _asyncBinding = CreateAsyncTaskBinding();
        rootScope["async"] = _asyncBinding;
        if (_hasAshesIO)
        {
            AddStdIOBindings(rootScope);
        }
        _scopes.Push(rootScope.ToImmutableSortedDictionary(StringComparer.Ordinal));
        _ownershipScopes.Push(new Dictionary<string, OwnershipInfo>(StringComparer.Ordinal));
        // Root scope: push sentinel arena watermark (no restore will happen at program exit)
        _arenaWatermarks.Push((-1, -1));
    }





    // All top-level value-binding names in the program, used to specialize the "undefined variable"
    // diagnostic into a forward-reference diagnostic (ASH014) when the name IS declared later.
    private readonly HashSet<string> _topLevelBindingNames = new(StringComparer.Ordinal);

    /// <summary>
    /// Lowers a complete parsed <see cref="Program"/> (its declarations and trailing expression) into
    /// the typed IR, running binding, Hindley-Milner inference, and ownership analysis. This is the
    /// primary entry point for compiling a source unit.
    /// </summary>
    public IrProgram Lower(Program program)
    {
        if (_enableInferredTraitElaboration)
        {
            program = ElaborateInferredTraitBindings(program);
            if (_failedImmediateEvidenceProgram is { } failed)
            {
                return failed;
            }
        }

        // External opaque names must be known before constructor fields are resolved, so an ADT field
        // naming an external handle remains concrete instead of being inferred as a type parameter.
        RegisterExternalOpaqueTypes(program.ExternalDecls);
        RegisterTypeDeclarations(program.TypeDecls, program.TypeAliasDecls, program.ZeroCostTypeDecls);
        RegisterCapabilityDeclarations(program.Items);
        RegisterExternalFunctions(program.ExternalDecls);
        RegisterProviderDeclarations(program.Items);
        program = Ashes.Frontend.CompilePhaseTiming.Measure("lower.deriving", () => ExpandDerivedImplementations(program));
        Ashes.Frontend.CompilePhaseTiming.Measure("lower.register-traits", () => RegisterTraitAndImplementationDeclarations(program.Items));
        if (_includeTraitValidationBindings)
        {
            program = AddTraitValidationBindings(program, preserveTrailingBody: true);
        }
        if (RunTraitValidationPass(program) is { } failedValidation)
        {
            return failedValidation;
        }
        // Capability dictionary passing is an independent source elaboration and must run in trait
        // discovery/validation passes too; otherwise a same-named capability operation can be
        // mistaken for a trait method before its hidden operation parameter is introduced.
        program = RegisterAndTransformDictionaryFunctions(program);
        if (_emitTraitDictionaries)
        {
            RegisterTraitDictionaryFunctions(program);

        }

        var valueItems = program.Items
            .Where(item => item is TopLevelItem.LetDecl or TopLevelItem.RecursiveGroup)
            .ToList();

        CollectTopLevelBindingNames(valueItems);
        Ashes.Frontend.CompilePhaseTiming.Measure("lower.register-inlinable", () => RegisterInlinableFunctions(valueItems));
        RegisterEntryBodyFunctions(program.Body);
        if (Environment.GetEnvironmentVariable("ASH_DBG_REUSE") is not null)
        {
            Console.Error.WriteLine($"[reuse] specializable funcs: {string.Join(", ", _specializableFunctions.Keys)}");
            Console.Error.WriteLine($"[reuse] inlinable funcs: {string.Join(", ", _inlinableFunctions.Keys.Where(k => k.Contains("Map", StringComparison.Ordinal)))}");
        }

        // Desugar the ordered value declarations into the existing nested let / let recursive forms so
        // Model-A sequential scoping falls out for free: each binding's body sees the just-bound
        // name and all enclosing ones, never a later sibling.
        var body = DesugarTopLevel(valueItems, program.Body);
        Ashes.Frontend.CompilePhaseTiming.Measure("lower.move-analysis", () => AnalyzeReuseCopyElision(body));
        return Lower(body);
    }

    /// <summary>
    /// Lowers a native program whose entry point has no caller to supply trait dictionaries.
    /// Inference clients use <see cref="Lower(Program)"/> to inspect residual requirements.
    /// </summary>
    public IrProgram LowerExecutable(Program program)
    {
        IrProgram ir = Lower(program);
        if (_diag.StructuredErrors.Count == 0 && program.Body is { } body)
        {
            foreach (TraitConstraint constraint in LastTraitConstraints)
            {
                if (!IsConcreteTraitConstraint(constraint))
                {
                    ReportAmbiguousTraitRequirement(constraint, GetSpan(body));
                    break;
                }
            }
        }
        return ir;
    }

    /// <summary>
    /// Records non-recursive top-level functions (a plain <c>let</c> whose value is a lambda chain)
    /// so a saturated call to one inside a reuse arm can be inlined, letting the helper's constructor
    /// reuse a dead cell. <c>let recursive</c> / mutually-recursive groups are excluded — they can't be
    /// inlined, and self-reference would loop.
    /// </summary>
    // True if the expression can produce a heap allocation (a constructor application or aggregate
    // literal) anywhere within it — directly or through a nested call. Used to keep non-allocating
    // accessor/arithmetic helpers out of the reuse-inline set: inlining them yields nothing for reuse
    // (they never allocate) but transitively inlining them into a specialization explodes its temp/slot
    // count and stack frame. They are instead resolved as ordinary by-label calls (see LowerVar /
    // _topLevelFunctionRefs). Unknown composite shapes default to true (conservatively inlinable), so this
    // never drops a helper a reuse arm depends on; only provably allocation-free leaves and their pure
    // compositions return false.
    private static bool ExprHasCallOrAggregate(Expr e) => e switch
    {
        Expr.Call or Expr.TupleLit or Expr.ListLit or Expr.Cons or Expr.RecordLit or Expr.RecordUpdate => true,
        Expr.IntLit or Expr.UIntLit or Expr.BigIntLit or Expr.FloatLit or Expr.StrLit or Expr.RuneLit or Expr.BoolLit or Expr.Var or Expr.QualifiedVar => false,
        Expr.Add x => ExprHasCallOrAggregate(x.Left) || ExprHasCallOrAggregate(x.Right),
        Expr.Subtract x => ExprHasCallOrAggregate(x.Left) || ExprHasCallOrAggregate(x.Right),
        Expr.Multiply x => ExprHasCallOrAggregate(x.Left) || ExprHasCallOrAggregate(x.Right),
        Expr.Divide x => ExprHasCallOrAggregate(x.Left) || ExprHasCallOrAggregate(x.Right),
        Expr.Modulo x => ExprHasCallOrAggregate(x.Left) || ExprHasCallOrAggregate(x.Right),
        Expr.BitwiseAnd x => ExprHasCallOrAggregate(x.Left) || ExprHasCallOrAggregate(x.Right),
        Expr.BitwiseOr x => ExprHasCallOrAggregate(x.Left) || ExprHasCallOrAggregate(x.Right),
        Expr.BitwiseXor x => ExprHasCallOrAggregate(x.Left) || ExprHasCallOrAggregate(x.Right),
        Expr.ShiftLeft x => ExprHasCallOrAggregate(x.Left) || ExprHasCallOrAggregate(x.Right),
        Expr.ShiftRight x => ExprHasCallOrAggregate(x.Left) || ExprHasCallOrAggregate(x.Right),
        Expr.BitwiseNot x => ExprHasCallOrAggregate(x.Operand),
        Expr.LogicalNot x => ExprHasCallOrAggregate(x.Operand),
        Expr.GreaterThan x => ExprHasCallOrAggregate(x.Left) || ExprHasCallOrAggregate(x.Right),
        Expr.LessThan x => ExprHasCallOrAggregate(x.Left) || ExprHasCallOrAggregate(x.Right),
        Expr.GreaterOrEqual x => ExprHasCallOrAggregate(x.Left) || ExprHasCallOrAggregate(x.Right),
        Expr.LessOrEqual x => ExprHasCallOrAggregate(x.Left) || ExprHasCallOrAggregate(x.Right),
        Expr.Equal x => ExprHasCallOrAggregate(x.Left) || ExprHasCallOrAggregate(x.Right),
        Expr.NotEqual x => ExprHasCallOrAggregate(x.Left) || ExprHasCallOrAggregate(x.Right),
        Expr.LogicalAnd x => ExprHasCallOrAggregate(x.Left) || ExprHasCallOrAggregate(x.Right),
        Expr.LogicalOr x => ExprHasCallOrAggregate(x.Left) || ExprHasCallOrAggregate(x.Right),
        Expr.If x => ExprHasCallOrAggregate(x.Cond) || ExprHasCallOrAggregate(x.Then) || ExprHasCallOrAggregate(x.Else),
        Expr.Let x => ExprHasCallOrAggregate(x.Value) || ExprHasCallOrAggregate(x.Body),
        Expr.LetRecursive x => ExprHasCallOrAggregate(x.Value) || ExprHasCallOrAggregate(x.Body),
        Expr.LetResult x => ExprHasCallOrAggregate(x.Value) || ExprHasCallOrAggregate(x.Body),
        Expr.Lambda x => ExprHasCallOrAggregate(x.Body),
        Expr.Await x => ExprHasCallOrAggregate(x.Task),
        Expr.Match x => ExprHasCallOrAggregate(x.Value)
            || x.Cases.Any(c => ExprHasCallOrAggregate(c.Body) || (c.Guard is not null && ExprHasCallOrAggregate(c.Guard))),
        _ => true,
    };

    /// <summary>
    /// Returns the type of the <paramref name="n"/>th curried argument of a function type (0-based),
    /// i.e. peels <paramref name="n"/> <c>-&gt;</c> arrows and returns the next argument type, or null
    /// if the type isn't curried that far.
    /// </summary>
    private TypeRef? NthCurriedArgType(TypeRef funcType, int n)
    {
        var t = Prune(funcType);
        for (int i = 0; i < n; i++)
        {
            if (t is TypeRef.TFun f)
            {
                t = Prune(f.Ret);
            }
            else
            {
                return null;
            }
        }

        return t is TypeRef.TFun last ? Prune(last.Arg) : null;
    }

    private const string DispatchWhichName = "__recgroup_which";

    /// <summary>Unwraps the first <paramref name="arity"/> parameter types of a (curried) function type.</summary>
    private bool TryGetArrowParamTypes(TypeRef type, int arity, out List<TypeRef> paramTypes)
    {
        paramTypes = new List<TypeRef>(arity);
        var current = Prune(type);
        for (int i = 0; i < arity; i++)
        {
            if (current is not TypeRef.TFun fn)
            {
                return false;
            }

            paramTypes.Add(Prune(fn.Arg));
            current = Prune(fn.Ret);
        }

        return true;
    }

    /// <summary>
    /// Conservative read-only structural type equality (no unification). Unresolved type variables
    /// only compare equal when they are the same variable, so anything uncertain is treated as
    /// unequal — keeping the mutual-recursion TCO gate safe.
    /// </summary>
    private bool TypesStructurallyEqual(TypeRef a, TypeRef b)
    {
        a = Prune(a);
        b = Prune(b);
        return (a, b) switch
        {
            (TypeRef.TInt, TypeRef.TInt) => true,
            (TypeRef.TFloat, TypeRef.TFloat) => true,
            (TypeRef.TBool, TypeRef.TBool) => true,
            (TypeRef.TStr, TypeRef.TStr) => true,
            (TypeRef.TRune, TypeRef.TRune) => true,
            (TypeRef.TBytes, TypeRef.TBytes) => true,
            (TypeRef.TNever, TypeRef.TNever) => true,
            (TypeRef.TUInt ua, TypeRef.TUInt ub) => ua.Bits == ub.Bits,
            (TypeRef.TOpaque oa, TypeRef.TOpaque ob) => string.Equals(oa.Name, ob.Name, StringComparison.Ordinal),
            (TypeRef.TList la, TypeRef.TList lb) => TypesStructurallyEqual(la.Element, lb.Element),
            (TypeRef.TPtr pa, TypeRef.TPtr pb) => TypesStructurallyEqual(pa.Pointee, pb.Pointee),
            (TypeRef.TTuple ta, TypeRef.TTuple tb) => ta.Elements.Count == tb.Elements.Count
                && ta.Elements.Zip(tb.Elements).All(pair => TypesStructurallyEqual(pair.First, pair.Second)),
            (TypeRef.TFun fa, TypeRef.TFun fb) => TypesStructurallyEqual(fa.Arg, fb.Arg) && TypesStructurallyEqual(fa.Ret, fb.Ret),
            (TypeRef.TNamedType na, TypeRef.TNamedType nb) => string.Equals(na.Symbol.Name, nb.Symbol.Name, StringComparison.Ordinal)
                && na.TypeArgs.Count == nb.TypeArgs.Count
                && na.TypeArgs.Zip(nb.TypeArgs).All(pair => TypesStructurallyEqual(pair.First, pair.Second)),
            (TypeRef.TVar va, TypeRef.TVar vb) => va.Id == vb.Id,
            _ => false,
        };
    }







    /// <summary>
    /// Lowers a bare trailing expression (a program with no top-level declarations) into the typed IR,
    /// the single-expression counterpart to <see cref="Lower(Program)"/>.
    /// </summary>
    public IrProgram Lower(Expr expr)
    {
        IrFunctionOrigin entryOrigin = PrepareFunctionOrigins(expr);

        // Async syntax may occur after a pure helper in source order. Establish the program-wide
        // boundary before lowering that helper so it cannot be admitted to synchronous-only RC.
        _usesAsync |= ExprContainsAwait(expr)
            || ContainsAsyncSpawn(expr)
            || FreeVars(expr, []).Contains("async");
        AnalyzeDirectCalleeOnlyUses(expr);
        // Entry function lowering (no env/arg params)
        PushTraitConstraintScope();
        var (resultTemp, resultType) = Ashes.Frontend.CompilePhaseTiming.Measure("lower.body", () => LowerExpr(expr));
        LastTraitConstraints = SimplifyAndResolveTraitConstraints(
            PopTraitConstraintScope(),
            GetSpan(expr));
        ReleaseEntryGeneralRcOwnedSlots(resultType);
        Emit(new IrInst.Return(resultTemp));

        Ashes.Frontend.CompilePhaseTiming.Measure("lower.entry-inference", () => FinishEntryInference(resultType));

        var entry = new IrFunction(
            Label: "_start_main",
            Instructions: _inst,
            LocalCount: _nextLocalSlot,
            TempCount: _nextTempSlot,
            HasEnvAndArgParams: false,
            LocalNames: new Dictionary<int, string>(_localNames),
            LocalTypes: SnapshotLocalTypes()
        )
        {
            Origin = entryOrigin
        };

        MarkGeneralRcOwnedResultClosures(entry);
        var loweredProgram = new IrProgram(
            EntryFunction: entry,
            Functions: _funcs,
            StringLiterals: _strings,
            ExternalFunctions: _externalFunctions,
            ExternalOpaqueTypes: new HashSet<string>(_externalOpaqueTypes, StringComparer.Ordinal),
            UsesPrintInt: _usesPrintInt,
            UsesPrintStr: _usesPrintStr,
            UsesPrintBool: _usesPrintBool,
            UsesConcatStr: _usesConcatStr,
            UsesClosures: _usesClosures,
            UsesAsync: _usesAsync
        )
        {
            // Per-capability evidence slots plus the pending-post register and the live-posts counter.
            CapabilityHandlerGlobals = CapabilityGlobalCount == 0 ? 0 : CapabilityGlobalCount + 2,
            TraitEvidence = BuildTraitEvidenceAnnotations(),
        };

        // Inference discovery consumes only the collected trait elaborations; its IR is discarded.
        // Running lifetime placement over that IR cannot affect those elaborations.
        return _collectInferredTraitElaboration
            ? loweredProgram
            : PlaceWithArenaCurryBorrows(loweredProgram);
    }

    private void FinishEntryInference(TypeRef resultType)
    {
        // A program already rejected is not placed: its types may stand in for what could not be
        // resolved (an unknown type name is `Never`), which placement cannot take for a layout.
        if (!_collectInferredTraitElaboration && _diag.StructuredErrors.Count == 0)
        {
            ResolveDeferredTcoResets();
            ResolveDeferredTupleMaterializations();
        }
        CheckUnhandledCapabilities();
        LastLoweredType = Prune(resultType);
    }

    /// <summary>
    /// True when a tail-call argument expression rebuilds its list THIS iteration: a call result
    /// (a function's list result is copied out of the callee's arena scope on return, so it is
    /// self-contained), a list literal, or a cons spine ending in one of those. Only such an arg
    /// may take the whole-list DeepAdt clone at the back-edge — the body already paid O(length)
    /// to construct it, so the clone at most doubles that. Anything else (bare var, pattern tail,
    /// cons onto the accumulator param) may share unbounded structure with the previous iteration.
    /// </summary>
    private static bool IsArenaSelfContainedListRebuildExpr(Expr expr)
        => expr switch
        {
            Expr.Call => true,
            Expr.ListLit => true,
            Expr.Cons cons => IsArenaSelfContainedListRebuildExpr(cons.Tail),
            Expr.Let let => IsArenaSelfContainedListRebuildExpr(let.Body),
            _ => false,
        };

    /// <summary>Everything a TCO back-edge arena block needs, captured at the back edge so the
    /// block can be generated later (after inference resolves the argument types and all sibling
    /// branches establish the final runtime-managed parameter set) at the exact
    /// point marked by an <see cref="IrInst.TcoResetPending"/> placeholder. The
    /// <see cref="ArgTypes"/> are live inference references — pruning them at resolution time
    /// yields the final types. The AST/scope-dependent facts (pass-through, single-fresh-cons,
    /// stable-accumulator) are evaluated eagerly, since the scope is gone by resolution time.</summary>
    private sealed record PendingTcoReset(
        TcoContext Tco,
        int[] ArgTemps,
        TypeRef[] ArgTypes,
        Expr[] ArgExpressions,
        bool[] RuntimeManagedArgResults,
        bool[] RuntimeManagedPredecessorAliases,
        bool[] PassThrough,
        bool[] SingleFreshCons,
        bool[] FreshListRebuild,
        bool[] ConsumedListTail,
        bool[] StableAccArg,
        int[] OldRuntimeParamTemps,
        TcoParamPlacementDecision?[] ParamPlacements,
        int[] RuntimeManagedParamActiveSlots,
        int[] RuntimeManagedClosureActiveSlots,
        IReadOnlyList<OwnershipInfo> IterationOwnedDrops,
        int[] ParamSlots,
        int FixedCursorSlot,
        int FixedEndSlot,
        int ArenaCursorSlot,
        int ArenaEndSlot,
        bool CoroutineLoop,
        int CompactionSizeSlot,
        int[] ArgResvStartSlots,
        int[] ArgResvEndSlots)
    {
        // Successors retained for the transfer out of an iteration-local owner: the reference the
        // parameter takes over.
        public bool[] TransferRetainedArgs { get; init; } = [];

        // Children an arena constructor successor stored as references retained for the transfer out of
        // an iteration-local owner, per argument: the field and the retained reference.
        public IReadOnlyList<(int FieldIndex, int Temp, TypeRef Type)>[] TransferDuplicatedChildren { get; init; } = [];

        // Successors consed onto their own parameter, one cell (SingleFreshCons) or a chain of them:
        // a reference-counted one took the predecessor over as its last cell's tail.
        public bool[] ConsChainOverParameter { get; init; } = [];

        // The roots of pattern bindings handed on as their own parameter's successor, released once
        // the other successors hold their own references.
        public (int Slot, int Temp)[] TransferredRootDrops { get; init; } = [];

        // Duplicates a successor's head tuple took before its parameter was placed on the
        // reference-counted heap, with the argument position they belong to.
        public LateCopiedHeadTupleDuplicate[] LateCopiedHeadTupleDuplicates { get; init; } = [];

        public bool MovesPredecessorIntoTail(int index)
            => SingleFreshCons[index] || (index < ConsChainOverParameter.Length && ConsChainOverParameter[index]);
    }

    private readonly Dictionary<int, PendingTcoReset> _pendingTcoResets = new();
    private int _nextTcoResetId;

    // A call result whose copy-out kind could not be decided at emission time because its type still
    // held an inference variable (a list whose element type a later match arm pins, say). The
    // placeholder marks where the copy-out block belongs; ResolveDeferredTcoResets replaces it once
    // the whole body has been lowered and the type is known. (The call's arena watermark slots, the
    // slot the result travels through, the result temp, its runtime-ownership flag temp or -1, and
    // the unpruned result type.)
    private sealed record PendingCallResultCopyOut(
        int CallWmCursorSlot,
        int CallWmEndSlot,
        int CallPreRestoreEndSlot,
        int ResultSlot,
        int CurrentTemp,
        int RuntimeManagedResultFlagTemp,
        TypeRef ResultType,
        bool IsDeepCopy = false,
        bool CalleeResultElementIsGeneric = false);

    private readonly Dictionary<int, PendingCallResultCopyOut> _pendingCallResultCopyOuts = new();
    // The temps holding a generic callee's list result after LowerCallDeepCopyOutListResult copied it
    // into fresh runtime-managed cells (or a placeholder that may yet resolve to that copy): the one
    // class of consumed call argument that was arena-placed and never released before that copy
    // existed. Per function: temp numbers restart with each LowerLambdaCoreResetFrame, and a lambda
    // lowered inside the function keeps its own set rather than clearing the enclosing one.
    private readonly Dictionary<object, HashSet<int>> _genericDeepCopiedListTempsByFunction =
        new(ReferenceEqualityComparer.Instance);

    private readonly HashSet<int> _sharedGenericDeepCopiedListTemps = [];

    private HashSet<int> GenericDeepCopiedListTemps
        => PatternOwnerDuplicatesPerFunction ? PatternOwnerDuplicateSet(_genericDeepCopiedListTempsByFunction) : _sharedGenericDeepCopiedListTemps;
    private int _nextCallResultCopyOutId;

    // Set while lowering the tail-call argument of an affine string accumulator (its own param
    // position): LowerAdd's Str+Str branch emits the reservation-growing ConcatStrTip for
    // `<param> + rhs` chains instead of a copying ConcatStr. (Name, the param's slot for the
    // shadow check, and the loop's reservation start/end slots.)
    private (string Name, int Slot, int ResvStart, int ResvEnd)? _affineAppendCtx;

    // Local slots bound to a single-use armed affine-append value (a ConcatStrTip result), keyed by
    // the owning function's origin (slot numbers restart per function, and the TCO reset resolution
    // replays every function's instructions with facts cleared — see ResolvePendingTcoResets). A
    // LoadLocal of such a slot inherits the ConcatStrTip producer fact so the tail-call argument is
    // recognized as the in-place reservation result and the back edge skips the predecessor drop the
    // append already consumed. Maps to the value temp that produced the binding.
    private readonly Dictionary<(IrFunctionOrigin? Origin, int Slot), int> _affineAppendResultSlots = [];

    private void RecordAffineAppendLetResultSlot(int slot, int valueTemp)
    {
        if (IsRuntimeManagedConcatStrTipResult(valueTemp))
        {
            _affineAppendResultSlots[(_activeFunctionOrigin, slot)] = valueTemp;
        }
    }

    // Stamps a load of a single-use armed affine-append binding with the bound ConcatStrTip result's
    // ownership fact: the load IS the in-place-grown accumulator (which already consumed the old
    // accumulator's reference), so the tail-call machinery must recognize the ConcatStrTip producer
    // and skip the predecessor drop. Sound only because move analysis proved the binding single-use
    // before arming (see TryArmAffineAppendForLetValue). Called both at initial lowering and from the
    // reset-resolution replay (which clears and re-derives every temp fact from the instructions).
    private bool TryStampAffineAppendLoad(int loadTemp, int slot)
    {
        if (_affineAppendResultSlots.TryGetValue((_activeFunctionOrigin, slot), out int tipValueTemp)
            && _tempOwnershipFacts.TryGetValue(tipValueTemp, out LoweredTempOwnershipFact? tipFact)
            && tipFact.Producer == LoweredTempProducerKind.ConcatStrTip)
        {
            _tempOwnershipFacts[loadTemp] = tipFact;
            return true;
        }

        return false;
    }

    // Slack added to the amortized-compaction threshold (growth > 2*live + slack): small loops with
    // tiny live sizes still batch a few KB of garbage per compaction instead of copying every
    // iteration, and loops whose live size is zero compact only once slack accumulates.
    private const long TcoCompactionSlackBytes = 4096;

    /// <summary>
    /// Emits the TCO back-edge arena block — the plain per-iteration reset, or the two-pass
    /// copy-out with the fixed/advancing watermark choice — from the captured facts. Called from
    /// <see cref="ResolveDeferredTcoResets"/> with <c>_inst</c> pointed at the splice list after
    /// inference and runtime-managed parameter discovery are complete.
    /// </summary>
    private void EmitTcoBackEdgeArenaBlock(PendingTcoReset info)
    {
        info = TcoBackEdgeRefreshRuntimeManagedParams(info);
        var argTypes = info.ArgTypes;
        int tcoPreRestoreEndSlot = NewLocal();

        if (TcoBackEdgeTryEmitRuntimeManagedReset(info, tcoPreRestoreEndSlot)
            || TcoBackEdgeTryEmitRuntimeManagedSuccessorsWithoutReset(info))
        {
            return;
        }

        // The RC-normalizing paths above must establish successor ownership before releasing these
        // locals. Every other reset path preserves the historical ordering and releases them before
        // deciding whether an arena reset can run.
        EmitDeferredTransferredRootDrops(info);
        EmitDeferredTcoBackEdgeOwnedDrops(info, successorsNormalized: false);
        EmitGeneralRcBackEdgeDrops(info, successorsNormalized: false);

        if (TcoBackEdgeTryEmitPlainReset(info, tcoPreRestoreEndSlot))
        {
            return;
        }

        bool allCopyable = TcoBackEdgeAllArgsCopyable(info);
        bool useFixedWatermark = TcoBackEdgeUseFixedWatermark(info);
        int resetCursorSlot = useFixedWatermark ? info.FixedCursorSlot : info.ArenaCursorSlot;
        int resetEndSlot = useFixedWatermark ? info.FixedEndSlot : info.ArenaEndSlot;

        if (!allCopyable) { CopyTransferRetainedSuccessorsIntoArena(info); CopyTransferDuplicatedChildrenIntoArena(info); return; } // no arena reset for complex heap types

        // Two-pass copy-out. Carrying TWO+ freshly heap-allocated args across the back-edge cannot
        // be done with a single round of copy-outs to the watermark W: each copy-out compacts its
        // arg *down* to W, but a copy whose destination block [W, …) reaches high enough overwrites
        // a later arg's still-unread source bytes.
        //
        // Phase A (BEFORE the reset): copy every heap arg UP to a fresh alloc above the current
        // cursor. Sources are all below the cursor, destinations above it → disjoint. Phase B
        // (AFTER the reset): copy each up-copy DOWN to W.
        // Skipped entirely while a one-shot capability post pushed this iteration is still pending.
        var tcoCopySkipLabel = BeginLivePostsGuard();

        string? compactSkipLabel = TcoBackEdgeEmitCompactionCheck(info, useFixedWatermark);

        var upCopyTemps = TcoBackEdgeEmitPhaseAUpCopies(info);

        TcoBackEdgeEmitResetAndZeroReservations(info, resetCursorSlot, resetEndSlot, tcoPreRestoreEndSlot);

        TcoBackEdgeEmitPhaseBDownCopies(info, upCopyTemps);

        // Free the chunks abandoned above W (including the Phase A up-copies, now fully consumed).
        Emit(new IrInst.ReclaimArenaChunks(resetEndSlot, tcoPreRestoreEndSlot) { CoroutineLoop = info.CoroutineLoop });

        if (compactSkipLabel is not null)
        {
            TcoBackEdgeEmitCompactionRecord(info, compactSkipLabel);
        }

        EndLivePostsGuard(tcoCopySkipLabel);
    }

    private PendingTcoReset TcoBackEdgeRefreshRuntimeManagedParams(PendingTcoReset info)
        => info with
        {
            RuntimeManagedArgResults = info.RuntimeManagedArgResults
                .Select((runtimeManaged, index) =>
                    runtimeManaged || IsRuntimeManagedResultTemp(info.ArgTemps[index]))
                .ToArray(),
            ParamPlacements = info.ParamSlots
                .Select(slot => info.Tco.ParamPlacements[slot].Current)
                .ToArray(),
            RuntimeManagedParamActiveSlots = info.ParamSlots
                .Select(slot => info.Tco.RuntimeManagedParamActiveSlots.GetValueOrDefault(slot, -1))
                .ToArray(),
            RuntimeManagedClosureActiveSlots = info.ParamSlots
                .Select(slot => info.Tco.RuntimeManagedClosureActiveSlots.GetValueOrDefault(slot, -1))
                .ToArray()
        };

    private bool TcoBackEdgeTryEmitRuntimeManagedReset(
        PendingTcoReset info,
        int tcoPreRestoreEndSlot)
    {
        if (info.CoroutineLoop
            || !info.ParamPlacements.Any(decision =>
                decision?.Representation == TcoPlacementRepresentation.RuntimeRc)
            || Enumerable.Range(0, info.ArgTypes.Length).Any(i =>
                !CanArenaReset(info.ArgTypes[i])
                && !IsResourceHandleType(info.ArgTypes[i])
                && !info.PassThrough[i]
                && !TcoBackEdgeConsumedInlineListTailCanReset(info, i)
                && !TcoBackEdgeRuntimeManagedArgCanReset(info, i)))
        {
            return false;
        }

        int[] normalizedTemps = TcoBackEdgeNormalizeAndReleaseRuntimeManagedArgs(info);

        int resetCursorSlot = info.FixedCursorSlot >= 0 ? info.FixedCursorSlot : info.ArenaCursorSlot;
        int resetEndSlot = info.FixedEndSlot >= 0 ? info.FixedEndSlot : info.ArenaEndSlot;

        // The reset and its reclaim are skipped while a one-shot post is pending; the successors
        // are reference-counted, so their stores in between run either way.
        string? resetSkipLabel = RuntimeManagedTcoResetPostGuardEnabled ? BeginLivePostsGuard() : null;
        TcoBackEdgeEmitResetAndZeroReservations(
            info,
            resetCursorSlot,
            resetEndSlot,
            tcoPreRestoreEndSlot);
        EndLivePostsGuard(resetSkipLabel);
        for (int i = 0; i < normalizedTemps.Length; i++)
        {
            if (normalizedTemps[i] >= 0)
            {
                Emit(new IrInst.StoreLocal(info.ParamSlots[i], normalizedTemps[i]));
                if (info.RuntimeManagedParamActiveSlots[i] >= 0)
                {
                    int activeTemp = NewTemp();
                    Emit(new IrInst.LoadConstInt(activeTemp, 1));
                    Emit(new IrInst.StoreLocal(info.RuntimeManagedParamActiveSlots[i], activeTemp));
                }
                if (info.RuntimeManagedClosureActiveSlots[i] >= 0)
                {
                    int activeTemp = NewTemp();
                    Emit(new IrInst.LoadConstInt(activeTemp, 1));
                    Emit(new IrInst.StoreLocal(info.RuntimeManagedClosureActiveSlots[i], activeTemp));
                }
            }
        }

        string? reclaimSkipLabel = RuntimeManagedTcoResetPostGuardEnabled ? BeginLivePostsGuard() : null;
        Emit(new IrInst.ReclaimArenaChunks(resetEndSlot, tcoPreRestoreEndSlot));
        EndLivePostsGuard(reclaimSkipLabel);
        return true;
    }

    private static bool RuntimeManagedTcoResetPostGuardEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_RCTCORESETGUARD") is null;

    private int[] TcoBackEdgeNormalizeAndReleaseRuntimeManagedArgs(PendingTcoReset info)
    {
        int[] normalizedTemps = Enumerable.Repeat(-1, info.ArgTypes.Length).ToArray();
        var dropPredecessor = new bool[info.ArgTypes.Length];
        for (int i = 0; i < info.ArgTypes.Length; i++)
        {
            if (info.ParamPlacements[i]?.Representation != TcoPlacementRepresentation.RuntimeRc
                || info.PassThrough[i])
            {
                continue;
            }

            TypeRef argType = Prune(info.ArgTypes[i]);
            if (!info.RuntimeManagedArgResults[i]
                && info.FreshListRebuild[i]
                && argType is TypeRef.TList { Element: TypeRef.TNamedType elementType }
                && info.RuntimeManagedParamActiveSlots[i] >= 0
                && TryGetCopyOnlyRecordConstructor(elementType, out ConstructorSymbol recordConstructor))
            {
                normalizedTemps[i] = EmitRuntimeManagedRecordListOverwriteOrNormalize(
                    info.ArgTemps[i],
                    info.OldRuntimeParamTemps[i],
                    info.RuntimeManagedParamActiveSlots[i],
                    elementType,
                    recordConstructor);
            }
            else
            {
                normalizedTemps[i] = TcoBackEdgeNormalizeSuccessor(info, i, argType);
            }
            bool movedListTail = argType is TypeRef.TList
                && info.MovesPredecessorIntoTail(i)
                && info.RuntimeManagedArgResults[i];
            bool consumedStringPredecessor = info.RuntimeManagedArgResults[i]
                && IsRuntimeManagedConcatStrTipResult(info.ArgTemps[i]);
            dropPredecessor[i] = !movedListTail && !consumedStringPredecessor;
        }

        // A tail call is a parallel assignment. Successor arguments may alias more than one
        // predecessor parameter, so releasing a predecessor while later successors are still
        // being normalized lets the exact-size free list reuse and overwrite storage that those
        // later normalizations still need. Establish ownership for every successor first.
        for (int i = 0; i < info.ArgTypes.Length; i++)
        {
            if (dropPredecessor[i])
            {
                TcoBackEdgeDropRuntimeManagedArg(info, i, Prune(info.ArgTypes[i]));
            }
        }

        // Arena successor aggregates borrow their RC children. Keep iteration-local owners alive
        // until every successor has normalized its own RC graph, then release them before the arena
        // reset invalidates the borrowed shells.
        EmitDeferredTransferredRootDrops(info);
        EmitLateCopiedHeadTupleDuplicateDrops(info);
        EmitDeferredTcoBackEdgeOwnedDrops(info, successorsNormalized: true);
        EmitGeneralRcBackEdgeDrops(info, successorsNormalized: true);

        return normalizedTemps;
    }

    // An iteration's owned value is released at the back edge, after the successors are normalized
    // where they are. Where none is, a successor that is a call's result left in the arena may share
    // the value's cells without references of its own (a generic callee rebuilds a list around the
    // tail it was given): a value such a successor reaches is left unreleased, as an owned slot of
    // the contract is in the same place.
    private void EmitDeferredTcoBackEdgeOwnedDrops(PendingTcoReset info, bool successorsNormalized)
    {
        HashSet<int>? reachedSlots = null;
        foreach (OwnershipInfo owned in info.IterationOwnedDrops)
        {
            if (ArenaSuccessorMayHoldPartOf(info, owned, successorsNormalized, ref reachedSlots))
            {
                continue;
            }

            EmitOwnedValueDrop(owned);
        }
    }

    private bool ArenaSuccessorMayHoldPartOf(PendingTcoReset info, OwnershipInfo owned, bool successorsNormalized, ref HashSet<int>? reachedSlots)
    {
        if (successorsNormalized
            || Environment.GetEnvironmentVariable("GRC_NO_ARENASUCCESSORPARTS") is not null
            || !IsPlainRuntimeManagedData(owned)
            || owned.Type is not { } type
            || NoSuccessorCanHoldPartOf(info, Prune(type), [], successorsNormalized: false, useParameterParts: false))
        {
            return false;
        }

        reachedSlots ??= LocalSlotsReachingTemps(Enumerable.Range(0, info.ArgTemps.Length)
            .Where(index => !info.PassThrough[index]
                && !CanArenaReset(Prune(info.ArgTypes[index]))
                && DefinitionOf(info.ArgTemps[index]) is IrInst.CallClosure or IrInst.CallKnown)
            .Select(index => info.ArgTemps[index]));
        return reachedSlots.Contains(owned.Slot);
    }

    /// <summary>
    /// True when the tail-consumed list parameter at <paramref name="paramIndex"/> is only inspected
    /// by the recursive body (nothing derived from it escapes — see
    /// <see cref="TcoParamStaticFacts.BorrowInspectOnly"/>) AND its element is an all-inline-copy
    /// record. Under both conditions the traversal reads only scalar fields and never retains a cell
    /// or head, so the caller's graph can be borrowed instead of RC-normalized into a private copy.
    /// </summary>
    private bool IsBorrowableInspectOnlyList(TcoContext tco, int paramIndex, TypeRef.TList list)
        => paramIndex >= 0
            && tco.ParamFacts[tco.ParamSlots[paramIndex]].BorrowInspectOnly
            && Prune(list.Element) is TypeRef.TNamedType element
            && TryGetCopyOnlyRecordConstructor(element, out _);

    private bool TryGetCopyOnlyRecordConstructor(
        TypeRef.TNamedType named,
        out ConstructorSymbol constructor)
    {
        ConstructorSymbol? candidate = named.Symbol.Constructors.Count == 1
            ? named.Symbol.Constructors[0]
            : null;
        if (candidate is null
            || candidate.DeclaringSyntax.FieldNames.Count == 0)
        {
            constructor = null!;
            return false;
        }

        for (int i = 0; i < candidate.Arity; i++)
        {
            if (!CanArenaReset(Prune(InstantiateConstructorParameterType(candidate, i, named))))
            {
                constructor = null!;
                return false;
            }
        }

        constructor = candidate;
        return true;
    }

    private int EmitRuntimeManagedRecordListOverwriteOrNormalize(
        int sourceTemp,
        int predecessorTemp,
        int predecessorActiveSlot,
        TypeRef.TNamedType elementType,
        ConstructorSymbol constructor)
    {
        int resultSlot = NewLocal();
        int sourceCursorSlot = NewLocal();
        int predecessorCursorSlot = NewLocal();
        string overwriteLabel = NewLabel("rc_list_overwrite");
        string fallbackLabel = NewLabel("rc_list_overwrite_fallback");
        string doneLabel = NewLabel("rc_list_overwrite_result");
        int zeroTemp = EmitRuntimeManagedRecordListOverwritePreflight(
            sourceTemp,
            predecessorTemp,
            predecessorActiveSlot,
            sourceCursorSlot,
            predecessorCursorSlot,
            overwriteLabel,
            fallbackLabel);
        EmitRuntimeManagedRecordListOverwrite(
            sourceTemp,
            predecessorTemp,
            predecessorActiveSlot,
            sourceCursorSlot,
            predecessorCursorSlot,
            zeroTemp,
            constructor,
            resultSlot,
            overwriteLabel,
            doneLabel);

        Emit(new IrInst.Label(fallbackLabel));
        int normalizedTemp = EmitRuntimeManagedTcoListDeepCopy(sourceTemp, elementType);
        Emit(new IrInst.StoreLocal(resultSlot, normalizedTemp));
        Emit(new IrInst.Label(doneLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        MarkRuntimeManagedTemp(resultTemp);
        return resultTemp;
    }

    private int EmitRuntimeManagedRecordListOverwritePreflight(
        int sourceTemp,
        int predecessorTemp,
        int predecessorActiveSlot,
        int sourceCursorSlot,
        int predecessorCursorSlot,
        string overwriteLabel,
        string fallbackLabel)
    {
        string preflightLabel = NewLabel("rc_list_overwrite_preflight");
        string sourceEmptyLabel = NewLabel("rc_list_overwrite_source_empty");
        int predecessorActiveTemp = NewTemp();
        Emit(new IrInst.LoadLocal(predecessorActiveTemp, predecessorActiveSlot));
        Emit(new IrInst.JumpIfFalse(predecessorActiveTemp, fallbackLabel));
        Emit(new IrInst.StoreLocal(sourceCursorSlot, sourceTemp));
        Emit(new IrInst.StoreLocal(predecessorCursorSlot, predecessorTemp));

        // Check the complete shape and every destination node before mutating anything. A late
        // mismatch or shared node therefore falls back without exposing a partially overwritten
        // predecessor graph.
        Emit(new IrInst.Label(preflightLabel));
        int preflightSourceTemp = NewTemp();
        Emit(new IrInst.LoadLocal(preflightSourceTemp, sourceCursorSlot));
        int preflightPredecessorTemp = NewTemp();
        Emit(new IrInst.LoadLocal(preflightPredecessorTemp, predecessorCursorSlot));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int sourceNonEmptyTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(sourceNonEmptyTemp, preflightSourceTemp, zeroTemp));
        int predecessorNonEmptyTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(predecessorNonEmptyTemp, preflightPredecessorTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(sourceNonEmptyTemp, sourceEmptyLabel));
        Emit(new IrInst.JumpIfFalse(predecessorNonEmptyTemp, fallbackLabel));

        int predecessorUniqueTemp = NewTemp();
        Emit(new IrInst.RcIsUnique(predecessorUniqueTemp, preflightPredecessorTemp));
        Emit(new IrInst.JumpIfFalse(predecessorUniqueTemp, fallbackLabel));
        int predecessorHeadTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(
            predecessorHeadTemp,
            preflightPredecessorTemp,
            HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListHeadIndex)));
        int predecessorHeadUniqueTemp = NewTemp();
        Emit(new IrInst.RcIsUnique(predecessorHeadUniqueTemp, predecessorHeadTemp));
        Emit(new IrInst.JumpIfFalse(predecessorHeadUniqueTemp, fallbackLabel));

        int preflightSourceTailTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(
            preflightSourceTailTemp,
            preflightSourceTemp,
            HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex)));
        int preflightPredecessorTailTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(
            preflightPredecessorTailTemp,
            preflightPredecessorTemp,
            HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex)));
        Emit(new IrInst.StoreLocal(sourceCursorSlot, preflightSourceTailTemp));
        Emit(new IrInst.StoreLocal(predecessorCursorSlot, preflightPredecessorTailTemp));
        Emit(new IrInst.Jump(preflightLabel));

        Emit(new IrInst.Label(sourceEmptyLabel));
        Emit(new IrInst.JumpIfFalse(predecessorNonEmptyTemp, overwriteLabel));
        Emit(new IrInst.Jump(fallbackLabel));
        return zeroTemp;
    }

    private void EmitRuntimeManagedRecordListOverwrite(
        int sourceTemp,
        int predecessorTemp,
        int predecessorActiveSlot,
        int sourceCursorSlot,
        int predecessorCursorSlot,
        int zeroTemp,
        ConstructorSymbol constructor,
        int resultSlot,
        string overwriteLabel,
        string doneLabel)
    {
        string overwriteDoneLabel = NewLabel("rc_list_overwrite_done");
        Emit(new IrInst.Label(overwriteLabel));
        Emit(new IrInst.StoreLocal(sourceCursorSlot, sourceTemp));
        Emit(new IrInst.StoreLocal(predecessorCursorSlot, predecessorTemp));
        string overwriteLoopLabel = NewLabel("rc_list_overwrite_loop");
        Emit(new IrInst.Label(overwriteLoopLabel));
        int overwriteSourceTemp = NewTemp();
        Emit(new IrInst.LoadLocal(overwriteSourceTemp, sourceCursorSlot));
        int overwriteSourceNonEmptyTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(overwriteSourceNonEmptyTemp, overwriteSourceTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(overwriteSourceNonEmptyTemp, overwriteDoneLabel));
        int overwritePredecessorTemp = NewTemp();
        Emit(new IrInst.LoadLocal(overwritePredecessorTemp, predecessorCursorSlot));
        int sourceHeadTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(
            sourceHeadTemp,
            overwriteSourceTemp,
            HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListHeadIndex)));
        int destinationHeadTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(
            destinationHeadTemp,
            overwritePredecessorTemp,
            HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListHeadIndex)));
        for (int field = 0; field < constructor.Arity; field++)
        {
            int fieldTemp = NewTemp();
            Emit(new IrInst.GetAdtField(fieldTemp, sourceHeadTemp, field, IsTaglessConstructor(constructor)));
            Emit(new IrInst.SetAdtField(destinationHeadTemp, field, fieldTemp, IsTaglessConstructor(constructor)));
        }

        int overwriteSourceTailTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(
            overwriteSourceTailTemp,
            overwriteSourceTemp,
            HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex)));
        int overwritePredecessorTailTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(
            overwritePredecessorTailTemp,
            overwritePredecessorTemp,
            HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex)));
        Emit(new IrInst.StoreLocal(sourceCursorSlot, overwriteSourceTailTemp));
        Emit(new IrInst.StoreLocal(predecessorCursorSlot, overwritePredecessorTailTemp));
        Emit(new IrInst.Jump(overwriteLoopLabel));

        Emit(new IrInst.Label(overwriteDoneLabel));
        Emit(new IrInst.StoreLocal(resultSlot, predecessorTemp));
        int inactiveTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(inactiveTemp, 0));
        Emit(new IrInst.StoreLocal(predecessorActiveSlot, inactiveTemp));
        Emit(new IrInst.Jump(doneLabel));
    }

    private bool IsRuntimeManagedConcatStrTipResult(int temp)
    {
        // A Borrow or RcDup of the tip result names/retains the same in-place-grown object, and the
        // tip append still consumed the predecessor's reference, so follow those chains (bounded) —
        // the let-bound accumulator form reaches the back edge as an RcDup of a Borrow of the load.
        for (int hops = 0; hops < 8; hops++)
        {
            if (!_tempOwnershipFacts.TryGetValue(temp, out LoweredTempOwnershipFact? fact)
                || fact.Representation != LoweredTempRepresentation.RuntimeRc)
            {
                return false;
            }

            if (fact.Producer == LoweredTempProducerKind.ConcatStrTip)
            {
                return true;
            }

            if (fact.Producer is LoweredTempProducerKind.RcDup or LoweredTempProducerKind.Borrow
                && fact.SourceTemp is int source
                && source != temp)
            {
                temp = source;
                continue;
            }

            return false;
        }

        return false;
    }

    private int TcoBackEdgeNormalizeRuntimeManagedArg(
        int sourceTemp,
        TypeRef argType,
        bool alreadyRuntimeManaged,
        bool aliasesPredecessor,
        bool consumedListTail,
        Expr? sourceExpression = null)
    {
        bool copies = !alreadyRuntimeManaged && !(consumedListTail && argType is TypeRef.TList);
        if (!copies || !CanTestRepresentation || CanArenaReset(argType) || argType is TypeRef.TFun)
        {
            return TcoBackEdgeNormalizeRuntimeManagedArgByCopy(
                sourceTemp, argType, alreadyRuntimeManaged, aliasesPredecessor, consumedListTail, sourceExpression);
        }

        return EmitReferenceOrCopy(
            sourceTemp,
            () => TcoBackEdgeNormalizeRuntimeManagedArgByCopy(
                sourceTemp, argType, alreadyRuntimeManaged, aliasesPredecessor, consumedListTail, sourceExpression));
    }

    // The dying arena successor OWNS the references its construction dup-transferred in, so they are
    // released (see EmitRuntimeManagedTcoConstructorDeepCopy). An aggregate of the general contract
    // only borrows them, unless the record is built at the self-call itself.
    private bool SuccessorOwnsItsChildren(TypeRef.TNamedType named, Expr? sourceExpression)
        => !NeedsRuntimeManagedAdtNormalizer(named)
            && (!IsInlineCopiedContractRecord(named) || sourceExpression is Expr.RecordLit || (sourceExpression is not null && IsConstructorExpression(sourceExpression)));

    private int TcoBackEdgeNormalizeSuccessor(PendingTcoReset info, int index, TypeRef argType)
    {
        List<(int Temp, TypeRef Type)> heldPastCopy = [];
        if (BackEdgeCopyBorrowsSuccessorChildren(info, index, argType))
        {
            WithdrawLoopParameterRetainsOfCopiedCells(info.ArgTemps[index], BackEdgeLoopParameters(info));
            heldPastCopy = RetainsHeldPastTheCopy(info.ArgTemps[index], (TypeRef.TNamedType)argType, BackEdgeLoopParameters(info));
        }
        else if (BackEdgeCopyBorrowsLiteralElements(info, index, argType))
        {
            WithdrawLoopParameterRetainsOfCopiedCells(info.ArgTemps[index], BackEdgeLoopParameters(info));
        }
        else if (BackEdgeCopyBorrowsConsHead(info, index, argType))
        {
            _consHeadWithdrawLoop = info.Tco;
            WithdrawLoopParameterRetainsOfCopiedConsHead(info.ArgTemps[index], BackEdgeLoopParameters(info));
            _consHeadWithdrawLoop = null;
        }

        int normalizedTemp = TcoBackEdgeNormalizeRuntimeManagedArg(
            info.ArgTemps[index], argType, info.RuntimeManagedArgResults[index],
            info.RuntimeManagedPredecessorAliases[index], info.ConsumedListTail[index], info.ArgExpressions[index]);
        foreach ((int temp, TypeRef type) in heldPastCopy)
        {
            EmitRuntimeManagedChildDrop(temp, type);
        }

        return normalizedTemp;
    }

    // Each loop parameter's slot beside its active flag at a back edge, -1 for one without.
    private static List<(int Slot, int ActiveSlot)> BackEdgeLoopParameters(PendingTcoReset info)
        => [.. info.ParamSlots.Select((slot, index) => (slot, Math.Max(info.RuntimeManagedParamActiveSlots[index], info.RuntimeManagedClosureActiveSlots[index])))];

    // An arena successor whose back-edge copy borrows its children rather than releasing them from
    // the dying cell: the copy takes its own references before the old parameters are released,
    // so the retains its construction made of loop-parameter reads are withdrawn.
    private bool BackEdgeCopyBorrowsSuccessorChildren(PendingTcoReset info, int index, TypeRef argType)
        => !info.RuntimeManagedArgResults[index]
            && argType is TypeRef.TNamedType named
            && !CanArenaReset(named)
            && !CanCopyOutAdt(named, out _)
            && !SuccessorOwnsItsChildren(named, info.ArgExpressions[index]);

    // A list literal successor whose arena cells the back edge copies (see
    // BackEdgeCopiesLiteralSuccessor): the copy takes its own reference to every element, and a
    // normalizer copies an arena element's children the same way, so the retains an arena element
    // was built with for loop-parameter reads are withdrawn as a copied record's are.
    private static bool BackEdgeCopyBorrowsLiteralElements(PendingTcoReset info, int index, TypeRef argType)
        => !info.RuntimeManagedArgResults[index]
            && argType is TypeRef.TList
            && info.ArgExpressions[index] is Expr.ListLit { Elements.Count: > 0 }
            && Environment.GetEnvironmentVariable("GRC_NO_COPIEDLITERALSUCCESSOR") is null;

    // A successor consing a freshly built cell onto a list (`Site(...) :: sites`): the back edge
    // copies the arena head the same way, so the retains it was built with for loop-parameter reads
    // are withdrawn; the tail is left to the list copy's own rules.
    private static bool BackEdgeCopyBorrowsConsHead(PendingTcoReset info, int index, TypeRef argType)
        => !info.RuntimeManagedArgResults[index]
            && argType is TypeRef.TList
            && info.ArgExpressions[index] is Expr.Cons
            && Environment.GetEnvironmentVariable("GRC_NO_COPIEDCONSHEAD") is null;

    private int TcoBackEdgeNormalizeRuntimeManagedArgByCopy(
        int sourceTemp,
        TypeRef argType,
        bool alreadyRuntimeManaged,
        bool aliasesPredecessor,
        bool consumedListTail,
        Expr? sourceExpression = null)
    {
        if (alreadyRuntimeManaged)
        {
            return TcoBackEdgeRetainRuntimeManagedArg(sourceTemp, argType, aliasesPredecessor);
        }

        if (consumedListTail && argType is TypeRef.TList)
        {
            return EmitRuntimeManagedNullableDup(sourceTemp);
        }

        int normalizedTemp = NewTemp();
        if (argType is TypeRef.TList list)
        {
            if (TryGetRuntimeManagedListHeadCopy(list.Element, out IrInst.ListHeadCopyKind headCopy))
            {
                Emit(new IrInst.CopyOutList(
                    normalizedTemp,
                    sourceTemp,
                    headCopy,
                    RuntimeManaged: true,
                    IrInst.CopyOutPurpose.RcNormalization));
            }
            else
            {
                return EmitRuntimeManagedTcoListDeepCopy(sourceTemp, list.Element);
            }
        }
        else if (argType is TypeRef.TFun)
        {
            Emit(new IrInst.CopyOutClosure(
                normalizedTemp,
                sourceTemp,
                RuntimeManaged: true,
                IrInst.CopyOutPurpose.RcNormalization));
        }
        else if (argType is TypeRef.TTuple tuple
            && !tuple.Elements.All(element => CanArenaReset(Prune(element))))
        {
            return ArenaTupleLiteralSuccessor(sourceTemp, tuple, sourceExpression) is { } literal
                ? EmitRuntimeManagedTcoTupleSuccessorCopy(sourceTemp, tuple, literal)
                : EmitRuntimeManagedTcoDeepCopy(sourceTemp, tuple);
        }
        else if (argType is TypeRef.TNamedType named && !CanCopyOutAdt(named, out _))
        {
            return EmitRuntimeManagedTcoDeepCopy(sourceTemp, named, releaseAdtSourceChildren: SuccessorOwnsItsChildren(named, sourceExpression), sourceExpression);
        }
        else if (!TryEmitImmortalNullaryNormalization(normalizedTemp, argType))
        {
            Emit(new IrInst.CopyOutArena(
                normalizedTemp,
                sourceTemp,
                TcoRuntimeManagedCopySize(argType),
                RuntimeManaged: true,
                IrInst.CopyOutPurpose.RcNormalization));
        }

        MarkRuntimeManagedTemp(normalizedTemp);
        return normalizedTemp;
    }

    /// <summary>
    /// Copies a tuple literal successor built in the arena, then releases the references its
    /// nested arena literals were built with. The tuple's own elements are only borrowed by a
    /// copied successor, but a literal stored in it (a cons, a record, a record update) retained
    /// what it stored, and the arena reclaims that cell right after the copy took references of
    /// its own. An element that is not an arena literal of this function is left alone.
    /// </summary>
    private int EmitRuntimeManagedTcoTupleSuccessorCopy(int sourceTemp, TypeRef.TTuple tuple, Expr.TupleLit literal)
    {
        int copiedTemp = EmitRuntimeManagedTcoDeepCopyByCopy(sourceTemp, tuple, releaseAdtSourceChildren: false, sourceExpression: null);
        bool saved = _sourceChildReleaseNeedsRetain;
        _sourceChildReleaseNeedsRetain = true;
        for (int index = 0; index < tuple.Elements.Count; index++)
        {
            Expr element = literal.Elements[index];
            if (CanArenaReset(Prune(tuple.Elements[index]))
                || !(IsFreshAggregateLiteral(element) || element is Expr.RecordUpdate)
                || ConstructionWordSource(sourceTemp, index * 8) is not int stored
                || !IsArenaCellConstruction(stored))
            {
                continue;
            }

            int elementTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(elementTemp, sourceTemp, index * 8));
            EmitRuntimeManagedTcoSourceChildRelease(elementTemp, tuple.Elements[index], element, stored);
        }

        _sourceChildReleaseNeedsRetain = saved;
        return copiedTemp;
    }

    // The tuple literal a successor is written as, when this function built it in the arena.
    private Expr.TupleLit? ArenaTupleLiteralSuccessor(int sourceTemp, TypeRef.TTuple tuple, Expr? sourceExpression)
        => sourceExpression is Expr.TupleLit literal
            && literal.Elements.Count == tuple.Elements.Count
            && Environment.GetEnvironmentVariable("GRC_NO_TUPLESUCCESSORLITERALS") is null
            && IsArenaCellConstruction(sourceTemp)
                ? literal
                : null;

    // Set while a tuple successor's nested literals are released: a child is released only where
    // the construction made a real retain of it, since a pattern owner stored in a literal of a
    // copied successor is only borrowed by the cell.
    private bool _sourceChildReleaseNeedsRetain;

    // True when temp is a runtime retain the construction made.
    private bool IsDefinedByRealizedRetain(int temp)
    {
        int index = FindLastInstruction(instruction => instruction switch
        {
            IrInst.RcDup duplicate => duplicate.Target == temp,
            IrInst.Borrow borrow => borrow.Target == temp,
            IrInst.LoadLocal load => load.Target == temp,
            IrInst.GetAdtField field => field.Target == temp,
            IrInst.LoadMemOffset load => load.Target == temp,
            _ => false,
        });
        return index >= 0 && _inst[index] is IrInst.RcDup { RuntimeManaged: true };
    }

    // True when temp is a field read of another value with no retain between, directly or through
    // the one store of a binding's slot: what a pattern binder or a field access stores.
    private bool IsBareFieldRead(int temp)
    {
        int index = FindLastInstruction(instruction => StateMachineTransform.GetDefinedTemps(instruction).Contains(temp));
        if (index < 0)
        {
            return false;
        }

        if (_inst[index] is IrInst.Borrow { SourceTemp: var borrowed })
        {
            return IsBareFieldRead(borrowed);
        }

        if (_inst[index] is IrInst.LoadLocal { Slot: var slot })
        {
            List<int> stores = [];
            for (int i = 0; i < index; i++)
            {
                if (_inst[i] is IrInst.StoreLocal store && store.Slot == slot)
                {
                    stores.Add(i);
                }
            }

            if (stores.Count != 1 || _inst[stores[0]] is not IrInst.StoreLocal { Source: var source })
            {
                return false;
            }

            int sourceIndex = _inst.FindLastIndex(stores[0], instruction => StateMachineTransform.GetDefinedTemps(instruction).Contains(source));
            return sourceIndex >= 0 && _inst[sourceIndex] is IrInst.GetAdtField or IrInst.LoadMemOffset;
        }

        return _inst[index] is IrInst.GetAdtField or IrInst.LoadMemOffset;
    }

    // True when temp is a cell this function allocated in the arena.
    private bool IsArenaCellConstruction(int temp)
    {
        int index = FindLastInstruction(instruction => instruction switch
        {
            IrInst.Alloc allocation => allocation.Target == temp,
            IrInst.AllocAdt allocation => allocation.Target == temp,
            _ => false,
        });
        return index >= 0 && _inst[index] is IrInst.Alloc { RuntimeManaged: false } or IrInst.AllocAdt { RuntimeManaged: false };
    }

    private int TcoBackEdgeRetainRuntimeManagedArg(
        int sourceTemp,
        TypeRef argType,
        bool aliasesPredecessor)
    {
        if (!aliasesPredecessor)
        {
            return sourceTemp;
        }

        if (MayUseEmptyListRepresentation(argType))
        {
            return EmitRuntimeManagedNullableDup(sourceTemp);
        }

        int duplicatedTemp = NewTemp();
        Emit(new IrInst.RcDup(duplicatedTemp, sourceTemp, RuntimeManaged: true));
        MarkRuntimeManagedTemp(duplicatedTemp);
        return duplicatedTemp;
    }

    /// <summary>
    /// Duplicates a runtime-managed value whose type admits the empty-list representation. The
    /// duplicate is identity-preserving, so an empty value is its own result and codegen skips the
    /// reference-count update rather than reading a header the null pointer does not have.
    /// </summary>
    private int EmitRuntimeManagedNullableDup(int sourceTemp)
    {
        int duplicatedTemp = NewTemp();
        Emit(new IrInst.RcDup(duplicatedTemp, sourceTemp, RuntimeManaged: true, MayBeEmpty: true));
        MarkRuntimeManagedTemp(duplicatedTemp);
        return duplicatedTemp;
    }

    private void TcoBackEdgeDropRuntimeManagedArg(PendingTcoReset info, int index, TypeRef argType)
    {
        int activeSlot = info.RuntimeManagedParamActiveSlots[index];
        if (activeSlot < 0)
        {
            TcoBackEdgeDropRuntimeManagedArgCore(info, index, argType);
            return;
        }

        int activeTemp = NewTemp();
        string skipLabel = NewLabel("rc_tco_drop_inactive");
        Emit(new IrInst.LoadLocal(activeTemp, activeSlot));
        Emit(new IrInst.JumpIfFalse(activeTemp, skipLabel));
        TcoBackEdgeDropRuntimeManagedArgCore(info, index, argType);
        Emit(new IrInst.Label(skipLabel));
    }

    private void TcoBackEdgeDropRuntimeManagedArgCore(PendingTcoReset info, int index, TypeRef argType)
    {
        int sourceTemp = info.OldRuntimeParamTemps[index];
        if (argType is TypeRef.TFun)
        {
            if (info.RuntimeManagedClosureActiveSlots[index] < 0)
            {
                return;
            }
            EmitRuntimeManagedClosureDropIfActive(
                sourceTemp,
                info.RuntimeManagedClosureActiveSlots[index]);
            return;
        }

        if (argType is TypeRef.TList list)
        {
            EmitRuntimeManagedListDrop(sourceTemp, list.Element);
            return;
        }

        if (argType is TypeRef.TTuple tuple)
        {
            EmitRuntimeManagedTupleDrop(sourceTemp, tuple);
            return;
        }

        if (argType is TypeRef.TNamedType named)
        {
            EmitRuntimeManagedAdtDrop(sourceTemp, named);
            return;
        }

        Emit(new IrInst.RcDrop(
            sourceTemp,
            TcoRuntimeManagedTypeName(argType),
            OwnerSlot: -1,
            RuntimeManaged: true));
    }

    private bool TcoBackEdgeRuntimeManagedArgCanReset(PendingTcoReset info, int index)
    {
        if (info.ParamPlacements[index]?.Representation != TcoPlacementRepresentation.RuntimeRc)
        {
            return false;
        }

        TypeRef type = Prune(info.ArgTypes[index]);
        return IsRcEligibleScalarTupleOrAdtType(type)
            || type switch
            {
                // A list of the general contract's elements normalizes whatever the successor is:
                // its new cells are copied, its heads retained, its reference-counted tail shared.
                TypeRef.TList list => IsGeneralRcTcoListElement(list.Element)
                    || CanRuntimeManageTcoListElement(list.Element)
                    && (info.PassThrough[index]
                        || info.FreshListRebuild[index]
                        || info.ConsumedListTail[index]
                        || info.MovesPredecessorIntoTail(index) && info.RuntimeManagedArgResults[index]),
                TypeRef.TFun => info.RuntimeManagedArgResults[index],
                _ => false,
            };
    }

    private int EmitRuntimeManagedTcoDeepCopy(int sourceTemp, TypeRef type, bool releaseAdtSourceChildren = false, Expr? sourceExpression = null)
    {
        // A copy that also releases the source's children is a move, which a reference cannot stand in for.
        if (releaseAdtSourceChildren || !CanTestRepresentation || CanArenaReset(Prune(type)))
        {
            return EmitRuntimeManagedTcoDeepCopyByCopy(sourceTemp, type, releaseAdtSourceChildren, sourceExpression);
        }

        return EmitReferenceOrCopy(
            sourceTemp,
            () => EmitRuntimeManagedTcoDeepCopyByCopy(sourceTemp, type, releaseAdtSourceChildren, sourceExpression));
    }

    private int EmitRuntimeManagedTcoDeepCopyByCopy(int sourceTemp, TypeRef type, bool releaseAdtSourceChildren, Expr? sourceExpression)
    {
        TypeRef valueType = Prune(type);
        if (CanArenaReset(valueType))
        {
            return sourceTemp;
        }

        int resultTemp = NewTemp();
        switch (valueType)
        {
            case TypeRef.TStr or TypeRef.TBytes or TypeRef.TBigInt:
                Emit(new IrInst.CopyOutArena(
                    resultTemp,
                    sourceTemp,
                    TcoRuntimeManagedCopySize(valueType),
                    RuntimeManaged: true,
                    IrInst.CopyOutPurpose.RcNormalization));
                break;
            case TypeRef.TList list:
                if (TryGetRuntimeManagedListHeadCopy(list.Element, out IrInst.ListHeadCopyKind headCopy))
                {
                    Emit(new IrInst.CopyOutList(
                        resultTemp,
                        sourceTemp,
                        headCopy,
                        RuntimeManaged: true,
                        IrInst.CopyOutPurpose.RcNormalization));
                }
                else
                {
                    return EmitRuntimeManagedTcoListDeepCopy(sourceTemp, list.Element);
                }
                break;
            case TypeRef.TTuple tuple:
                EmitRuntimeManagedTcoTupleDeepCopy(resultTemp, sourceTemp, tuple);
                break;
            case TypeRef.TNamedType named when CanCopyOutAdt(named, out int sizeBytes):
                EmitAdtRcNormalizationCopy(resultTemp, sourceTemp, sizeBytes, named);
                break;
            case TypeRef.TNamedType named when CanRuntimeManageTcoAdt(named) && (releaseAdtSourceChildren || !IsInlineCopiedContractRecord(named)):
                return EmitRuntimeManagedTcoAdtDeepCopy(sourceTemp, named, releaseAdtSourceChildren, sourceExpression);
            case TypeRef.TFun:
                // The environment normalizer copies each capture and attaches the new dropper.
                Emit(new IrInst.CopyOutClosure(
                    resultTemp,
                    sourceTemp,
                    RuntimeManaged: true,
                    IrInst.CopyOutPurpose.RcNormalization));
                break;
            default:
                return EmitRuntimeManagedAdtNormalizerCall(sourceTemp, valueType, releaseAdtSourceChildren);
        }

        MarkRuntimeManagedTemp(resultTemp);
        return resultTemp;
    }

    private void EmitRuntimeManagedTcoTupleDeepCopy(int resultTemp, int sourceTemp, TypeRef.TTuple tuple)
    {
        Emit(new IrInst.Alloc(resultTemp, tuple.Elements.Count * 8, RuntimeManaged: true));
        for (int i = 0; i < tuple.Elements.Count; i++)
        {
            int childTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(childTemp, sourceTemp, i * 8));
            int copiedChild = EmitRuntimeManagedTcoDeepCopy(childTemp, tuple.Elements[i]);
            Emit(new IrInst.StoreMemOffset(resultTemp, i * 8, copiedChild));
        }
    }

    private bool CanRuntimeManageTcoAdt(TypeRef.TNamedType named)
        => CanRuntimeManageAdt(named)
            || CanRuntimeManageOwnedChildAdt(named)
            || CanRuntimeManageTcoOwnedChildAdt(named)
            || CanRuntimeManagePositionalAdt(named);

    // A call result's deep copy keeps copying a reference-counted source: whether the callee handed
    // that list over or only lent it is not known there, and a retain is right for neither a
    // handed-over list (its own reference is never released) nor a copy the caller then owns alone.
    private int EmitRuntimeManagedCallResultListDeepCopy(int sourceTemp, TypeRef elementType)
        => EmitRuntimeManagedTcoListDeepCopyByCopy(sourceTemp, elementType);

    private int EmitRuntimeManagedTcoListDeepCopy(int sourceTemp, TypeRef elementType)
        => CanTestRepresentation
            ? EmitReferenceOrCopy(sourceTemp, () => EmitRuntimeManagedTcoListDeepCopyByCopy(sourceTemp, elementType, shareReferenceCountedSuffix: Environment.GetEnvironmentVariable("GRC_NO_SUFFIX") is null))
            : EmitRuntimeManagedTcoListDeepCopyByCopy(sourceTemp, elementType);

    // With `shareReferenceCountedSuffix` the copy stops at the first reference-counted cell and
    // links it, retained, as the tail: a reference-counted cell's tail is reference-counted, so
    // everything from there on is already owned whole. With `moveSharedSuffix` the link takes over
    // the reference the source's last arena cell held instead of retaining the suffix; when that
    // reference is kept in `takenOverSlot`, the slot is cleared, and a suffix the slot does not hold
    // is retained.
    private int EmitRuntimeManagedTcoListDeepCopyByCopy(int sourceTemp, TypeRef elementType, bool shareReferenceCountedSuffix = false, bool moveSharedSuffix = false, int takenOverSlot = -1)
    {
        int currentSlot = NewLocal();
        int firstSlot = NewLocal();
        int lastSlot = NewLocal();
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreLocal(currentSlot, sourceTemp));
        Emit(new IrInst.StoreLocal(firstSlot, zeroTemp));
        Emit(new IrInst.StoreLocal(lastSlot, zeroTemp));

        string loopLabel = NewLabel("rc_normalize_list");
        string endLabel = NewLabel("rc_normalize_list_end");
        Emit(new IrInst.Label(loopLabel));
        int currentTemp = NewTemp();
        Emit(new IrInst.LoadLocal(currentTemp, currentSlot));
        int nonEmptyTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(nonEmptyTemp, currentTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(nonEmptyTemp, endLabel));
        if (shareReferenceCountedSuffix)
        {
            EmitRuntimeManagedTcoListShareSuffix(currentTemp, firstSlot, lastSlot, zeroTemp, endLabel, moveSharedSuffix, takenOverSlot);
        }

        int headTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(
            headTemp,
            currentTemp,
            HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListHeadIndex)));
        int tailTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(
            tailTemp,
            currentTemp,
            HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex)));
        int copiedHead = EmitRuntimeManagedTcoDeepCopy(headTemp, elementType);
        int cellTemp = NewTemp();
        Emit(new IrInst.Alloc(cellTemp, HeapLayouts.List.FixedAllocationSizeBytes, RuntimeManaged: true));
        Emit(new IrInst.StoreMemOffset(
            cellTemp,
            HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListHeadIndex),
            copiedHead));
        Emit(new IrInst.StoreMemOffset(
            cellTemp,
            HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex),
            zeroTemp));

        EmitRuntimeManagedTcoListAppendCell(firstSlot, lastSlot, zeroTemp, cellTemp);
        Emit(new IrInst.StoreLocal(currentSlot, tailTemp));
        Emit(new IrInst.Jump(loopLabel));

        Emit(new IrInst.Label(endLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, firstSlot));
        MarkRuntimeManagedTemp(resultTemp);
        return resultTemp;
    }

    private void EmitRuntimeManagedTcoListShareSuffix(int currentTemp, int firstSlot, int lastSlot, int zeroTemp, string endLabel, bool moveSharedSuffix, int takenOverSlot)
    {
        int referenceCountedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(referenceCountedTemp, currentTemp));
        string copyCellLabel = NewLabel("rc_normalize_list_cell");
        Emit(new IrInst.JumpIfFalse(referenceCountedTemp, copyCellLabel));
        int linkedTemp = currentTemp;
        if (!moveSharedSuffix)
        {
            linkedTemp = NewTemp();
            Emit(new IrInst.RcDup(linkedTemp, currentTemp, RuntimeManaged: true));
        }
        else if (takenOverSlot >= 0)
        {
            linkedTemp = EmitTakeOverOwnedSlotSuffix(currentTemp, takenOverSlot, zeroTemp);
        }

        EmitRuntimeManagedTcoListAppendCell(firstSlot, lastSlot, zeroTemp, linkedTemp);
        Emit(new IrInst.Jump(endLabel));
        Emit(new IrInst.Label(copyCellLabel));
        RecordPossiblySharedChild();
    }

    // The suffix taken over from the owned slot that holds it, the slot cleared so its release skips
    // it; a suffix the slot does not hold is retained instead.
    private int EmitTakeOverOwnedSlotSuffix(int suffixTemp, int ownedSlot, int zeroTemp)
    {
        int linkedSlot = NewLocal();
        Emit(new IrInst.StoreLocal(linkedSlot, suffixTemp));
        int heldTemp = NewTemp();
        Emit(new IrInst.LoadLocal(heldTemp, ownedSlot));
        int heldHereTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(heldHereTemp, heldTemp, suffixTemp));
        string retainLabel = NewLabel("rc_normalize_list_retain_suffix");
        string linkLabel = NewLabel("rc_normalize_list_link_suffix");
        Emit(new IrInst.JumpIfFalse(heldHereTemp, retainLabel));
        Emit(new IrInst.StoreLocal(ownedSlot, zeroTemp));
        Emit(new IrInst.Jump(linkLabel));
        Emit(new IrInst.Label(retainLabel));
        int retainedTemp = NewTemp();
        Emit(new IrInst.RcDup(retainedTemp, suffixTemp, RuntimeManaged: true));
        Emit(new IrInst.StoreLocal(linkedSlot, retainedTemp));
        Emit(new IrInst.Label(linkLabel));
        int linkedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(linkedTemp, linkedSlot));
        return linkedTemp;
    }

    private void EmitRuntimeManagedTcoListAppendCell(
        int firstSlot,
        int lastSlot,
        int zeroTemp,
        int cellTemp)
    {
        string firstCellLabel = NewLabel("rc_normalize_list_first");
        string linkedLabel = NewLabel("rc_normalize_list_linked");
        int firstTemp = NewTemp();
        Emit(new IrInst.LoadLocal(firstTemp, firstSlot));
        int hasFirstTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(hasFirstTemp, firstTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(hasFirstTemp, firstCellLabel));
        int lastTemp = NewTemp();
        Emit(new IrInst.LoadLocal(lastTemp, lastSlot));
        Emit(new IrInst.StoreMemOffset(
            lastTemp,
            HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex),
            cellTemp));
        Emit(new IrInst.Jump(linkedLabel));
        Emit(new IrInst.Label(firstCellLabel));
        Emit(new IrInst.StoreLocal(firstSlot, cellTemp));
        Emit(new IrInst.Label(linkedLabel));
        Emit(new IrInst.StoreLocal(lastSlot, cellTemp));
    }

    private int EmitRuntimeManagedTcoAdtDeepCopy(int sourceTemp, TypeRef.TNamedType named, bool releaseSourceChildren = false, Expr? sourceExpression = null)
    {
        if (named.Symbol.Constructors.Count == 1)
        {
            return EmitRuntimeManagedTcoConstructorDeepCopy(
                sourceTemp,
                named,
                named.Symbol.Constructors[0],
                releaseSourceChildren,
                sourceExpression);
        }

        int resultSlot = NewLocal();
        int tagTemp = NewTemp();
        Emit(new IrInst.GetAdtTag(tagTemp, sourceTemp));
        List<(long Tag, string Label)> cases = named.Symbol.Constructors
            .Select(constructor => ((long)GetConstructorTag(constructor), NewLabel("rc_normalize_adt")))
            .ToList();
        string endLabel = NewLabel("rc_normalize_adt_end");
        Emit(new IrInst.SwitchTag(tagTemp, cases, cases[0].Label));
        for (int i = 0; i < named.Symbol.Constructors.Count; i++)
        {
            Emit(new IrInst.Label(cases[i].Label));
            int branchTemp = EmitRuntimeManagedTcoConstructorDeepCopy(
                sourceTemp,
                named,
                named.Symbol.Constructors[i],
                releaseSourceChildren,
                sourceExpression);
            Emit(new IrInst.StoreLocal(resultSlot, branchTemp));
            Emit(new IrInst.Jump(endLabel));
        }

        Emit(new IrInst.Label(endLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        MarkRuntimeManagedTemp(resultTemp);
        return resultTemp;
    }

    private int EmitRuntimeManagedTcoConstructorDeepCopy(
        int sourceTemp,
        TypeRef.TNamedType named,
        ConstructorSymbol constructor,
        bool releaseSourceChildren = false,
        Expr? sourceExpression = null)
    {
        int resultTemp = NewTemp();
        Emit(new IrInst.CopyOutArena(
            resultTemp,
            sourceTemp,
            AdtAllocationSizeBytes(constructor),
            RuntimeManaged: true,
            IrInst.CopyOutPurpose.RcNormalization));
        List<OrdinaryHeapLayoutChild> children =
            GetOwnedOrdinaryHeapChildren(named, constructor);
        var originalChildren = new List<(int Temp, TypeRef Type, int Index)>(children.Count);
        foreach (OrdinaryHeapLayoutChild child in children)
        {
            int childTemp = NewTemp();
            Emit(new IrInst.GetAdtField(childTemp, sourceTemp, child.Index, IsTaglessConstructor(constructor)));
            int copiedChild = EmitRuntimeManagedTcoDeepCopy(childTemp, child.Type);
            Emit(new IrInst.SetAdtField(resultTemp, child.Index, copiedChild, IsTaglessConstructor(constructor)));
            originalChildren.Add((childTemp, child.Type, child.Index));
        }

        // A dying arena source (the back-edge successor the arena reset reclaims right after this
        // copy) owns the references its construction dup-transferred into it; release them now
        // that the copy carries its own, or every iteration's copy survives one count too high.
        // Only the top level releases — a nested child's own references are handled by this
        // release's cascading walk, not by the nested copy. A child the construction built as a
        // fresh aggregate literal is an arena cell rather than a reference: its own retained
        // children are released through the literal instead (see
        // EmitRuntimeManagedTcoSourceChildRelease). A child the construction only borrowed is
        // not released.
        if (releaseSourceChildren)
        {
            IReadOnlyList<Expr>? fieldExpressions = ConstructorFieldExpressions(sourceExpression, constructor);
            foreach ((int childTemp, TypeRef childType, int index) in originalChildren)
            {
                EmitRuntimeManagedTcoSourceChildRelease(childTemp, childType, fieldExpressions?[index], ConstructionFieldSource(sourceTemp, index));
            }
        }

        MarkRuntimeManagedTemp(resultTemp);
        return resultTemp;
    }

    /// <summary>
    /// The field expressions, in field order, of the constructor application or record literal
    /// <paramref name="expression"/> builds with <paramref name="constructor"/>; null for any other
    /// expression.
    /// </summary>
    private IReadOnlyList<Expr>? ConstructorFieldExpressions(Expr? expression, ConstructorSymbol constructor)
    {
        if (expression is null
            || !TryDescribeConstructorExpression(expression, out ConstructorSymbol? found, out List<Expr>? arguments, out _)
            || found is null
            || arguments is null
            || !string.Equals(found.Name, constructor.Name, StringComparison.Ordinal)
            || arguments.Count != constructor.Arity)
        {
            return null;
        }

        return arguments;
    }

    /// <summary>
    /// A constructor application, record, tuple, list, or cons literal: built in the arena when it
    /// is a child of a back-edge successor, so the cell carries no reference count.
    /// </summary>
    private bool IsFreshAggregateLiteral(Expr expression)
        => expression is Expr.RecordLit or Expr.TupleLit or Expr.ListLit or Expr.Cons
            || TryDescribeConstructorExpression(expression, out _, out _, out _);

    /// <summary>
    /// Releases the references a fresh aggregate literal built into the dying successor holds —
    /// the retained loop-parameter reads, field reads, and owned bindings stored in its fields,
    /// and, recursively, those of a nested literal — without touching the literal's own arena
    /// cells. <paramref name="constructionTemp"/> names the cell as this function built it, when it
    /// did, so each child is paired with the retain its construction made. True when
    /// <paramref name="literal"/> matched the cell's type.
    /// </summary>
    private bool TryEmitRuntimeManagedTcoLiteralChildrenRelease(int cellTemp, TypeRef type, Expr literal, int? constructionTemp)
    {
        switch (Prune(type))
        {
            case TypeRef.TNamedType named
                when TryDescribeConstructorExpression(literal, out ConstructorSymbol? constructor, out List<Expr>? arguments, out _)
                    && constructor is not null
                    && arguments is not null:
                foreach (OrdinaryHeapLayoutChild child in GetOwnedOrdinaryHeapChildren(named, constructor))
                {
                    int childTemp = NewTemp();
                    Emit(new IrInst.GetAdtField(childTemp, cellTemp, child.Index, IsTaglessConstructor(constructor)));
                    int? stored = constructionTemp is int cell ? ConstructionFieldSource(cell, child.Index) : null;
                    EmitRuntimeManagedTcoSourceChildRelease(childTemp, child.Type, arguments[child.Index], stored);
                }

                return true;
            case TypeRef.TTuple tuple
                when literal is Expr.TupleLit tupleLiteral && tupleLiteral.Elements.Count == tuple.Elements.Count:
                EmitRuntimeManagedTcoTupleLiteralRelease(cellTemp, tuple, tupleLiteral, constructionTemp);
                return true;
            case TypeRef.TList list when literal is Expr.ListLit listLiteral:
                EmitRuntimeManagedTcoListLiteralRelease(cellTemp, list, listLiteral.Elements, constructionTemp);
                return true;
            case TypeRef.TList list when literal is Expr.Cons cons:
                EmitRuntimeManagedTcoListCellHeadRelease(cellTemp, list.Element, cons.Head, constructionTemp);
                int consTailTemp = NewTemp();
                Emit(new IrInst.LoadMemOffset(
                    consTailTemp,
                    cellTemp,
                    HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex)));
                EmitRuntimeManagedTcoSourceChildRelease(consTailTemp, list, cons.Tail, ListCellConstructionWord(constructionTemp, HeapLayouts.ListTailIndex));
                return true;
            default:
                return false;
        }
    }

    private void EmitRuntimeManagedTcoTupleLiteralRelease(int cellTemp, TypeRef.TTuple tuple, Expr.TupleLit tupleLiteral, int? constructionTemp)
    {
        for (int index = 0; index < tuple.Elements.Count; index++)
        {
            if (CanArenaReset(Prune(tuple.Elements[index])))
            {
                continue;
            }

            int elementTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(elementTemp, cellTemp, index * 8));
            int? stored = constructionTemp is int cell ? ConstructionWordSource(cell, index * 8) : null;
            EmitRuntimeManagedTcoSourceChildRelease(elementTemp, tuple.Elements[index], tupleLiteral.Elements[index], stored);
        }
    }

    private void EmitRuntimeManagedTcoListLiteralRelease(int cellTemp, TypeRef.TList list, IReadOnlyList<Expr> elements, int? constructionTemp)
    {
        int currentTemp = cellTemp;
        int? currentConstruction = constructionTemp;
        foreach (Expr element in elements)
        {
            EmitRuntimeManagedTcoListCellHeadRelease(currentTemp, list.Element, element, currentConstruction);
            int tailTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(
                tailTemp,
                currentTemp,
                HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex)));
            currentTemp = tailTemp;
            currentConstruction = ListCellConstructionWord(currentConstruction, HeapLayouts.ListTailIndex);
        }
    }

    // The temp the construction of a list cell stored in its head or tail word, when this function
    // built that cell.
    private int? ListCellConstructionWord(int? constructionTemp, int wordIndex)
        => constructionTemp is int cell
            ? ConstructionWordSource(cell, HeapLayouts.List.PayloadWordOffsetBytes(wordIndex))
            : null;

    private void EmitRuntimeManagedTcoListCellHeadRelease(int cellTemp, TypeRef elementType, Expr element, int? constructionTemp)
    {
        if (CanArenaReset(Prune(elementType)))
        {
            return;
        }

        int headTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(
            headTemp,
            cellTemp,
            HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListHeadIndex)));
        EmitRuntimeManagedTcoSourceChildRelease(headTemp, elementType, element, ListCellConstructionWord(constructionTemp, HeapLayouts.ListHeadIndex));
    }

    // A child the construction stored as a borrowed read of a binding (`State(refs = [text])` with
    // `text` matched out of the list the loop walks) took no reference: the binding's owner releases
    // the reference it holds, so the dying successor's cell only borrowed it.
    private bool IsBorrowedBindingChild(Expr? sourceExpression, int? storedTemp)
        => Environment.GetEnvironmentVariable("GRC_NO_BORROWEDBINDINGCHILDKEEP") is null
            && sourceExpression is Expr.Var
            && storedTemp is int stored
            && IsDefinedBy<IrInst.Borrow>(stored);

    private void EmitRuntimeManagedTcoSourceChildRelease(int childTemp, TypeRef childType, Expr? sourceExpression = null, int? storedTemp = null)
    {
        if ((sourceExpression is not null && _ownedSlotConstructorArguments.Contains(sourceExpression))
            || IsBorrowedBindingChild(sourceExpression, storedTemp))
        {
            return;
        }

        if (sourceExpression is not null
            && IsFreshAggregateLiteral(sourceExpression)
            && TryEmitRuntimeManagedTcoLiteralChildrenRelease(childTemp, childType, sourceExpression, storedTemp))
        {
            return;
        }

        if (sourceExpression is Expr.RecordUpdate update
            && TryEmitRuntimeManagedTcoRecordUpdateChildrenRelease(childTemp, childType, update, storedTemp))
        {
            return;
        }

        if (_sourceChildReleaseNeedsRetain && !(storedTemp is int retained && IsDefinedByRealizedRetain(retained)))
        {
            return;
        }

        // A child whose retain finalization left without effect is only borrowed by the cell.
        if (storedTemp is int stored
            && Environment.GetEnvironmentVariable("GRC_NO_BORROWEDCHILDKEEP") is null
            && IsUnrealizedConstructionRetain(stored))
        {
            return;
        }

        // A child the construction stored as a bare read of another value's field (a binder matched
        // out of a call's arena result, `Known(label) -> group(tail)(Some(label))`) is only borrowed
        // by the cell: the construction took no reference, so the copy's own retain is the only one
        // the cell's child gained.
        if (storedTemp is int read
            && Environment.GetEnvironmentVariable("GRC_NO_BORROWEDFIELDCHILDKEEP") is null
            && IsBareFieldRead(read))
        {
            return;
        }

        // A successor that is not written as a literal where it is copied (a name bound out of a
        // tuple, a join) may still hold an arena cell built this iteration: it has no reference
        // count, and a release would read and write whatever the arena holds before it.
        if (!CanTestRepresentation || Environment.GetEnvironmentVariable("GRC_NO_SOURCECHILDTEST") is not null)
        {
            EmitRuntimeManagedTcoSourceChildDrop(childTemp, Prune(childType));
            return;
        }

        int referenceCountedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(referenceCountedTemp, childTemp));
        string arenaLabel = NewLabel("rc_source_child_in_arena");
        Emit(new IrInst.JumpIfFalse(referenceCountedTemp, arenaLabel));
        EmitRuntimeManagedTcoSourceChildDrop(childTemp, Prune(childType));
        Emit(new IrInst.Label(arenaLabel));
    }

    /// <summary>
    /// Releases the references a record update built into the dying successor as a child holds.
    /// The update is an arena cell like a literal's, so its references are released field by field,
    /// each only where the construction took one: a field updated to a fresh literal through that
    /// literal, and any other field only when the construction retained what it stored. A field read
    /// out of a borrowed record, unchanged or bound to a name and stored back, is only borrowed by
    /// the cell. True when <paramref name="storedTemp"/> names the cell as this function built it.
    /// </summary>
    private bool TryEmitRuntimeManagedTcoRecordUpdateChildrenRelease(int cellTemp, TypeRef type, Expr.RecordUpdate update, int? storedTemp)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_NESTEDUPDATERELEASE") is not null
            || storedTemp is not int cell
            || Prune(type) is not TypeRef.TNamedType { Symbol.Constructors: [ConstructorSymbol constructor] } named
            || !IsDefinedBy<IrInst.AllocAdt>(cell))
        {
            return false;
        }

        Dictionary<string, Expr> updated = new(StringComparer.Ordinal);
        foreach ((string name, Expr value) in update.Updates)
        {
            updated.TryAdd(name, value);
        }

        foreach (OrdinaryHeapLayoutChild child in GetOwnedOrdinaryHeapChildren(named, constructor))
        {
            if (ConstructionFieldSource(cell, child.Index) is not int stored)
            {
                continue;
            }

            _ = updated.TryGetValue(constructor.DeclaringSyntax.FieldNames[child.Index], out Expr? value);
            bool isFreshLiteral = value is not null && IsFreshAggregateLiteral(value);
            if (!isFreshLiteral && !IsDefinedBy<IrInst.RcDup>(stored))
            {
                continue;
            }

            int childTemp = NewTemp();
            Emit(new IrInst.GetAdtField(childTemp, cellTemp, child.Index, IsTaglessConstructor(constructor)));
            EmitRuntimeManagedTcoSourceChildRelease(childTemp, child.Type, value, stored);
        }

        return true;
    }

    // True when the last instruction defining temp is a T.
    private bool IsDefinedBy<T>(int temp)
        where T : IrInst
    {
        int index = FindLastInstruction(instruction => instruction switch
        {
            IrInst.AllocAdt allocation => allocation.Target == temp,
            IrInst.RcDup duplicate => duplicate.Target == temp,
            IrInst.GetAdtField field => field.Target == temp,
            IrInst.LoadLocal load => load.Target == temp,
            IrInst.Borrow borrow => borrow.Target == temp,
            IrInst.Alloc allocation => allocation.Target == temp,
            _ => false,
        });
        return index >= 0 && _inst[index] is T;
    }

    private void EmitRuntimeManagedTcoSourceChildDrop(int childTemp, TypeRef pruned)
    {
        if (pruned is TypeRef.TList list)
        {
            EmitRuntimeManagedListDrop(childTemp, list.Element);
            return;
        }

        if (pruned is TypeRef.TTuple tuple)
        {
            EmitRuntimeManagedTupleDrop(childTemp, tuple);
            return;
        }

        if (pruned is TypeRef.TNamedType named)
        {
            EmitRuntimeManagedAdtDrop(childTemp, named);
            return;
        }

        Emit(new IrInst.RcDrop(
            childTemp,
            TcoRuntimeManagedTypeName(pruned),
            OwnerSlot: -1,
            RuntimeManaged: true));
    }

    private int TcoRuntimeManagedCopySize(TypeRef type)
        => type switch
        {
            TypeRef.TBigInt => IrInst.CopyOutArena.BigIntSize,
            TypeRef.TTuple tuple => tuple.Elements.Count * 8,
            TypeRef.TNamedType named when CanCopyOutAdt(named, out int sizeBytes) => sizeBytes,
            _ => -1,
        };

    private static string TcoRuntimeManagedTypeName(TypeRef type)
        => type switch
        {
            TypeRef.TBigInt => "BigInt",
            TypeRef.TBytes => "Bytes",
            TypeRef.TTuple => "Tuple",
            TypeRef.TNamedType named => RuntimeManagedAdtTypeName(named),
            TypeRef.TFun => "Function",
            _ => "String",
        };

    /// <summary>
    /// Emits the plain per-iteration reset when every argument is reset-safe; returns false (and
    /// emits nothing) when some argument needs a copy-out instead.
    /// </summary>
    private bool TcoBackEdgeTryEmitPlainReset(PendingTcoReset info, int tcoPreRestoreEndSlot)
    {
        var argTypes = info.ArgTypes;

        // An arg needs no copy-out at the reset if it's a copy type (inline), a resource handle
        // (a scalar fd/HANDLE — no heap reference, and a reset never Drops it), a loop-invariant
        // pass-through (holds the pre-loop value, below the watermark), or a fully-reusing
        // specialized accumulator (rewritten in place below the watermark).
        if (!Enumerable.Range(0, argTypes.Length).All(i => TcoBackEdgeArgPlainResetSafe(info, i)))
        {
            return false;
        }
        // All copy types and/or in-place-reused accumulators: plain reset. Skipped
        // while a one-shot capability post pushed this iteration is still pending — the
        // post (and its captures) lives in the iteration's allocations.
        var tcoResetSkipLabel = BeginLivePostsGuard();
        Emit(new IrInst.RestoreArenaState(info.ArenaCursorSlot, info.ArenaEndSlot, tcoPreRestoreEndSlot) { CoroutineLoop = info.CoroutineLoop });
        Emit(new IrInst.ReclaimArenaChunks(info.ArenaEndSlot, tcoPreRestoreEndSlot) { CoroutineLoop = info.CoroutineLoop });
        EndLivePostsGuard(tcoResetSkipLabel);
        return true;
    }

    private bool TcoBackEdgeArgPlainResetSafe(PendingTcoReset info, int i)
        => CanArenaReset(info.ArgTypes[i])
            || IsResourceHandleType(info.ArgTypes[i])
            || info.PassThrough[i]
            || info.StableAccArg[i];

    private bool TcoBackEdgeConsumedInlineListTailCanReset(PendingTcoReset info, int index)
        => info.ConsumedListTail[index]
            && Prune(info.ArgTypes[index]) is TypeRef.TList list
            && CanArenaReset(Prune(list.Element));

    // The whole-list DeepAdt clone is licensed per ARG, not per type: it costs O(length)
    // at every back-edge, affordable only when the body already paid O(length) rebuilding the
    // list this iteration (info.FreshListRebuild). A threaded/consumed list (a bare var, a
    // pattern-derived tail, a cons onto the accumulator) can share unbounded structure with
    // the previous iteration — cloning it per back-edge multiplies the loop's cost by the
    // list length (1brc's merge phase regressed ~400x) — so it downgrades to None here.
    private CopyOutKind TcoBackEdgeArgCopyOutKind(PendingTcoReset info, int i, out int sizeBytes, out IrInst.ListHeadCopyKind headCopy)
    {
        var argKind = GetTcoCopyOutKind(info.ArgTypes[i], out sizeBytes, out headCopy);
        if (argKind == CopyOutKind.DeepAdt
            && Prune(info.ArgTypes[i]) is TypeRef.TList
            && !info.FreshListRebuild[i])
        {
            return CopyOutKind.None;
        }

        return argKind;
    }

    // Check whether every heap-type arg can be copy-outed. The single-cell list copy-outs
    // preserve only the list's TOP cons cell across the reset, valid only for the
    // `head :: <loop accumulator param>` shape (captured in SingleFreshCons); any other list
    // shape — except a DeepAdt list, which the synthesized copier clones WHOLE — disqualifies
    // the reset (those iterations simply don't reclaim).
    private bool TcoBackEdgeAllArgsCopyable(PendingTcoReset info)
    {
        var argTypes = info.ArgTypes;
        for (int i = 0; i < argTypes.Length; i++)
        {
            if (info.PassThrough[i])
            {
                continue;
            }

            if (!CanArenaReset(argTypes[i])
                && TcoBackEdgeArgCopyOutKind(info, i, out _, out _) == CopyOutKind.None)
            {
                return false;
            }

            if (Prune(argTypes[i]) is TypeRef.TList
                && TcoBackEdgeArgCopyOutKind(info, i, out _, out _) != CopyOutKind.DeepAdt
                && !info.SingleFreshCons[i])
            {
                return false;
            }
        }

        return true;
    }

    // Reset to the FIXED loop-entry watermark (reclaiming the previous iteration's whole-value
    // accumulator copies) instead of the per-iteration one WHEN every arg is a non-sharing
    // whole-value type: a copy type, a resource handle, a String, a BigInt, a self-contained
    // DeepAdt clone (ADT/tuple/list), or a loop-invariant pass-through. A single-fresh-cons
    // list shares its tail with the prior accumulator, which sits below the per-iteration
    // watermark and would be overwritten by a fixed-mark reset — it keeps the advancing one.
    // This is what turns a growing String/BigInt accumulator from O(N^2) to O(N) resident.
    private bool TcoBackEdgeUseFixedWatermark(PendingTcoReset info)
    {
        var argTypes = info.ArgTypes;
        return info.FixedCursorSlot >= 0
            && Enumerable.Range(0, argTypes.Length).All(i =>
                info.PassThrough[i]
                || CanArenaReset(argTypes[i])
                || IsResourceHandleType(argTypes[i])
                || Prune(argTypes[i]) is TypeRef.TStr or TypeRef.TBigInt
                || (Prune(argTypes[i]) is TypeRef.TNamedType n && (CanCopyOutAdt(n, out _) || CanDeepCopyOutAdt(n)))
                || (Prune(argTypes[i]) is TypeRef.TTuple && IsDeepCopyOutSafeType(Prune(argTypes[i])))
                || (Prune(argTypes[i]) is TypeRef.TList && TcoBackEdgeArgCopyOutKind(info, i, out _, out _) == CopyOutKind.DeepAdt));
    }

    // Amortized compaction (fixed watermark only): copying the WHOLE growing accumulator at
    // every back-edge is O(N^2) TIME (each of N iterations copies O(N) live bytes). Instead,
    // skip the copy-out + reset while the arena has grown less than 2x the live size recorded
    // at the last compaction (+ slack) — the skipped iterations just keep allocating above W.
    // Each compaction then reclaims at least as much garbage as it copies live bytes, so total
    // copy work is LINEAR in bytes allocated (the doubling amortization) and resident memory
    // stays bounded by ~3x the live accumulator. Skipping is trivially safe: it is exactly the
    // no-reset behavior every non-qualifying loop already has. The advancing-mark path is NOT
    // amortized — its single-cell list copies must track the moving mark every iteration.
    // Returns the skip label when the check was emitted, null otherwise.
    private string? TcoBackEdgeEmitCompactionCheck(PendingTcoReset info, bool useFixedWatermark)
    {
        if (!useFixedWatermark || info.CompactionSizeSlot < 0)
        {
            return null;
        }

        int curCursorSlot = NewLocal();
        int curEndSlot = NewLocal();
        Emit(new IrInst.SaveArenaState(curCursorSlot, curEndSlot));
        int curTemp = NewTemp();
        Emit(new IrInst.LoadLocal(curTemp, curCursorSlot));
        int wTemp = NewTemp();
        Emit(new IrInst.LoadLocal(wTemp, info.FixedCursorSlot));
        int growthTemp = NewTemp();
        Emit(new IrInst.SubInt(growthTemp, curTemp, wTemp));
        growthTemp = TcoBackEdgeNetReservationSpans(info, growthTemp);
        int mTemp = NewTemp();
        Emit(new IrInst.LoadLocal(mTemp, info.CompactionSizeSlot));
        int oneTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(oneTemp, 1));
        int twoMTemp = NewTemp();
        Emit(new IrInst.ShlInt(twoMTemp, mTemp, oneTemp));
        int slackTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(slackTemp, TcoCompactionSlackBytes));
        int thresholdTemp = NewTemp();
        Emit(new IrInst.AddInt(thresholdTemp, twoMTemp, slackTemp));
        int growthGtTemp = NewTemp();
        Emit(new IrInst.CmpIntGt(growthGtTemp, growthTemp, thresholdTemp));
        // cursor - W is only meaningful while the cursor is still in W's chunk; once the arena
        // grew into another chunk the difference is garbage (distinct mmaps). A crossed chunk
        // also means at least a chunk's worth of allocation since W — compact unconditionally.
        int wEndTemp = NewTemp();
        Emit(new IrInst.LoadLocal(wEndTemp, info.FixedEndSlot));
        int curEndTemp = NewTemp();
        Emit(new IrInst.LoadLocal(curEndTemp, curEndSlot));
        int endsDifferTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(endsDifferTemp, curEndTemp, wEndTemp));
        int needTemp = NewTemp();
        Emit(new IrInst.OrInt(needTemp, growthGtTemp, endsDifferTemp));
        string compactSkipLabel = $"tco_compact_skip_{_nextLambdaId++}";
        Emit(new IrInst.JumpIfFalse(needTemp, compactSkipLabel));
        return compactSkipLabel;
    }

    // An active string reservation (ConcatStrTip) is LIVE capacity, not garbage — without
    // subtracting its span, a fresh doubling reservation (~2x live) plus the live data
    // always exceeds the 2M threshold, so every doubling would resonate into an immediate
    // compact -> zero -> re-reserve -> compact cycle: one full copy per append, quadratic
    // again. Netting the span out restores the intended accounting (only abandoned copies
    // and iteration scraps count), keeping compactions geometric.
    private int TcoBackEdgeNetReservationSpans(PendingTcoReset info, int growthTemp)
    {
        for (int r = 0; r < info.ArgResvStartSlots.Length; r++)
        {
            if (info.ArgResvStartSlots[r] < 0 || info.RuntimeManagedArgResults[r])
            {
                continue;
            }

            int resvStartTemp = NewTemp();
            Emit(new IrInst.LoadLocal(resvStartTemp, info.ArgResvStartSlots[r]));
            int resvEndTemp = NewTemp();
            Emit(new IrInst.LoadLocal(resvEndTemp, info.ArgResvEndSlots[r]));
            int resvSpanTemp = NewTemp();
            Emit(new IrInst.SubInt(resvSpanTemp, resvEndTemp, resvStartTemp));
            int nettedTemp = NewTemp();
            Emit(new IrInst.SubInt(nettedTemp, growthTemp, resvSpanTemp));
            growthTemp = nettedTemp;
        }

        return growthTemp;
    }

    // Phase A: copy every heap arg UP above the current cursor; -1 marks args with no up-copy.
    private int[] TcoBackEdgeEmitPhaseAUpCopies(PendingTcoReset info)
    {
        var argTypes = info.ArgTypes;
        var upCopyTemps = new int[argTypes.Length];
        for (int i = 0; i < argTypes.Length; i++)
        {
            // A loop-invariant pass-through arg lives below the fixed watermark; its slot already
            // holds it — no copy at all.
            if (info.PassThrough[i] || CanArenaReset(argTypes[i]))
            {
                upCopyTemps[i] = -1;
                continue;
            }

            var kind = TcoBackEdgeArgCopyOutKind(info, i, out int sizeBytes, out var headCopy);
            if (kind == CopyOutKind.None)
            {
                upCopyTemps[i] = -1;
                continue;
            }

            // A deep-ADT copy returns its own temp (a self-contained recursive clone), rather than
            // writing into a pre-allocated dest like the shallow kinds.
            //
            // It is cloned TWICE (a clone of the clone). Phase B writes its down-copy at [W, W+S)
            // while reading the up-copy at [W+B, W+B+S), where B is what the loop body allocated
            // this iteration — they overlap whenever B < S. The shallow kinds are safe because the
            // fresh accumulator itself was just body-allocated (B >= S), but a deep clone's size
            // includes copier env/closure overhead beyond the raw value, and a list-tail argument
            // may not be body-allocated at all (B ~ 0) — an overlapping, skewed Phase B copy then
            // reads its own partially-written output. The second clone starts at least one full
            // clone-size above W, so Phase B's destination end (W + S) never reaches its source
            // start (W + B + S): disjoint for any B >= 0, for any number of DeepAdt args.
            upCopyTemps[i] = kind == CopyOutKind.DeepAdt
                ? EmitDeepCopy(EmitDeepCopy(info.ArgTemps[i], argTypes[i]), argTypes[i])
                : NewTemp();
            if (kind != CopyOutKind.DeepAdt)
            {
                EmitTcoCopyOut(kind, upCopyTemps[i], info.ArgTemps[i], sizeBytes, headCopy);
            }
        }

        return upCopyTemps;
    }

    private void TcoBackEdgeEmitResetAndZeroReservations(PendingTcoReset info, int resetCursorSlot, int resetEndSlot, int tcoPreRestoreEndSlot)
    {
        // Reset (pointer reset only, no chunk freeing): cursor → W.
        Emit(new IrInst.RestoreArenaState(resetCursorSlot, resetEndSlot, tcoPreRestoreEndSlot) { CoroutineLoop = info.CoroutineLoop });

        // The reset reclaims any string reservations (they live above the watermark) — zero their
        // slots; the reserving Phase-B copy below writes fresh bounds for the affine args.
        if (info.ArgResvStartSlots.Any(s => s >= 0))
        {
            int resvZeroTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(resvZeroTemp, 0));
            for (int r = 0; r < info.ArgResvStartSlots.Length; r++)
            {
                if (info.ArgResvStartSlots[r] >= 0 && !info.RuntimeManagedArgResults[r])
                {
                    Emit(new IrInst.StoreLocal(info.ArgResvStartSlots[r], resvZeroTemp));
                    Emit(new IrInst.StoreLocal(info.ArgResvEndSlots[r], resvZeroTemp));
                }
            }
        }
    }

    // Phase B: copy each up-copy down to W and store into the slot.
    private void TcoBackEdgeEmitPhaseBDownCopies(PendingTcoReset info, int[] upCopyTemps)
    {
        var argTypes = info.ArgTypes;
        for (int i = 0; i < argTypes.Length; i++)
        {
            if (upCopyTemps[i] < 0)
                continue;

            var kind = TcoBackEdgeArgCopyOutKind(info, i, out int sizeBytes, out var headCopy);
            int copyDest;
            if (kind == CopyOutKind.DeepAdt)
            {
                copyDest = EmitDeepCopy(upCopyTemps[i], argTypes[i]);
            }
            else if (info.ArgResvStartSlots[i] >= 0 && kind == CopyOutKind.Shallow && sizeBytes == -1)
            {
                // An affine string accumulator's down-copy RESERVES (ConcatStrTip with an empty
                // right; the slots were just zeroed, so its fallback reserves 2x and records fresh
                // bounds). Without this, the first post-compaction append re-reserves in a fresh
                // allocation — which, for an accumulator larger than the watermark chunk's
                // remainder, lands in ANOTHER chunk and re-triggers the crossed-chunk compaction
                // every back-edge (one full copy per append). Reserving here keeps the accumulator
                // and its headroom exactly where the rebase puts the watermark.
                int emptyTemp = NewTemp();
                Emit(new IrInst.LoadConstStr(emptyTemp, InternString(string.Empty)));
                copyDest = NewTemp();
                Emit(new IrInst.ConcatStrTip(copyDest, upCopyTemps[i], emptyTemp, info.ArgResvStartSlots[i], info.ArgResvEndSlots[i]));
            }
            else
            {
                copyDest = NewTemp();
                EmitTcoCopyOut(kind, copyDest, upCopyTemps[i], sizeBytes, headCopy);
            }

            Emit(new IrInst.StoreLocal(info.ParamSlots[i], copyDest));
        }
    }

    // Record the compacted live size (cursor - W) for the next amortization trigger. When
    // the down-copy overflowed into a NEW chunk (the accumulator outgrew W's chunk), the
    // difference is garbage — instead REBASE the fixed watermark to the post-copy position
    // in the new chunk and restart the epoch (M = 0). The old chunk's region above the old
    // W is stranded, but crossings happen only when the live size doubles past a chunk
    // (the grow path gives oversized chunks 2x headroom), so the stranded generations form
    // a geometric series bounded by ~2x the final live size. After the rebase, appends and
    // compactions run entirely inside the roomy new chunk.
    private void TcoBackEdgeEmitCompactionRecord(PendingTcoReset info, string compactSkipLabel)
    {
        int afterCursorSlot = NewLocal();
        int afterEndSlot = NewLocal();
        Emit(new IrInst.SaveArenaState(afterCursorSlot, afterEndSlot));
        int afterTemp = NewTemp();
        Emit(new IrInst.LoadLocal(afterTemp, afterCursorSlot));
        int wAfterTemp = NewTemp();
        Emit(new IrInst.LoadLocal(wAfterTemp, info.FixedCursorSlot));
        int liveTemp = NewTemp();
        Emit(new IrInst.SubInt(liveTemp, afterTemp, wAfterTemp));
        int afterEndTemp = NewTemp();
        Emit(new IrInst.LoadLocal(afterEndTemp, afterEndSlot));
        int wEndAfterTemp = NewTemp();
        Emit(new IrInst.LoadLocal(wEndAfterTemp, info.FixedEndSlot));
        int sameChunkTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(sameChunkTemp, afterEndTemp, wEndAfterTemp));
        string rebaseLabel = $"tco_compact_rebase_{_nextLambdaId++}";
        string recordedLabel = $"tco_compact_recorded_{_nextLambdaId++}";
        Emit(new IrInst.JumpIfFalse(sameChunkTemp, rebaseLabel));
        Emit(new IrInst.StoreLocal(info.CompactionSizeSlot, liveTemp));
        Emit(new IrInst.Jump(recordedLabel));
        Emit(new IrInst.Label(rebaseLabel));
        // W' = the new chunk's allocation start, recovered from the chunk FOOTER (the usable
        // end holds the chunk's own base; allocations start at base + 8). The down-copy landed
        // exactly there, so the live accumulator sits AT W' — future compactions copy down to
        // W' with the accumulator's full size counted in the body-allocation term (B >= S), and
        // in-place appends see acc >= W' immediately. M restarts at the region size.
        int chunkBaseTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(chunkBaseTemp, afterEndTemp, 0));
        int eightTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(eightTemp, 8));
        int rebaseCursorTemp = NewTemp();
        Emit(new IrInst.AddInt(rebaseCursorTemp, chunkBaseTemp, eightTemp));
        Emit(new IrInst.StoreLocal(info.FixedCursorSlot, rebaseCursorTemp));
        Emit(new IrInst.StoreLocal(info.FixedEndSlot, afterEndTemp));
        int rebasedLiveTemp = NewTemp();
        Emit(new IrInst.SubInt(rebasedLiveTemp, afterTemp, rebaseCursorTemp));
        Emit(new IrInst.StoreLocal(info.CompactionSizeSlot, rebasedLiveTemp));
        Emit(new IrInst.Label(recordedLabel));
        Emit(new IrInst.Label(compactSkipLabel));
    }

    /// <summary>
    /// Replaces every <see cref="IrInst.TcoResetPending"/> placeholder with the real arena block (or
    /// with nothing, when the resolved types do not qualify).
    /// Runs at the end of lowering, after inference, so the pruned types are as concrete as they
    /// will ever be. Splices in place per function, temporarily pointing
    /// <c>_inst</c> and the temp/local counters at the target function.
    /// </summary>
    private void ResolveDeferredTcoResets()
    {
        if (_pendingTcoResets.Count == 0 && _pendingCallResultCopyOuts.Count == 0 && _pendingTakenOverSettles.Count == 0)
        {
            return;
        }

        SpliceAllDeferredPlaceholders();
        _takenOverSettleRound = true;
        SpliceAllDeferredPlaceholders();
        _takenOverSettleRound = false;
        ReportTakenOverDeclines();
        _pendingTcoResets.Clear();
        _pendingCallResultCopyOuts.Clear();
        _pendingTakenOverSettles.Clear();
        _takenOverAnchors.Clear();
    }

    private void SpliceAllDeferredPlaceholders()
    {
        // The entry instruction list (_inst) is spliced in place with the live counters.
        if (_inst.Any(x => x is IrInst.TcoResetPending or IrInst.CallResultCopyOutPending) || (_takenOverSettleRound && HasTakenOverAnchor(_inst)))
        {
            var entryOriginal = new List<IrInst>(_inst);
            _inst.Clear();
            SpliceDeferredPlaceholders(entryOriginal, inst => _inst.Add(inst));
        }

        // Lifted functions: splice each, with the counters swapped to the function's. Synthesized
        // copiers appended by the emission land after originalCount and never contain placeholders.
        int originalCount = _funcs.Count;
        for (int fi = 0; fi < originalCount; fi++)
        {
            var f = _funcs[fi];
            if (!f.Instructions.Any(x => x is IrInst.TcoResetPending or IrInst.CallResultCopyOutPending)
                && !(_takenOverSettleRound && HasTakenOverAnchor(f.Instructions)))
            {
                continue;
            }

            ResolveDeferredTcoResetsInFunction(fi, f);
        }

        _pendingTcoResets.Clear();
        _pendingCallResultCopyOuts.Clear();
    }

    // Splices one lifted function's placeholders, with the counters swapped to the function's and
    // restored afterwards.
    private void ResolveDeferredTcoResetsInFunction(int fi, IrFunction f)
    {
        List<IrInst> savedInst = _inst;
        var savedTemp = _nextTempSlot;
        var savedLocal = _nextLocalSlot;
        var savedLocalNames = new Dictionary<int, string>(_localNames);
        var savedLocalTypes = new Dictionary<int, TypeRef>(_localTypes);
        Dictionary<int, LoweredTempOwnershipFact> savedTempOwnershipFacts = _tempOwnershipFacts;
        IrFunctionOrigin? savedActiveFunctionOrigin = _activeFunctionOrigin;
        _inst = new List<IrInst>(f.Instructions.Count + 16);
        _tempOwnershipFacts = [];
        _activeFunctionOrigin = f.Origin;
        _nextTempSlot = f.TempCount;
        _nextLocalSlot = f.LocalCount;
        SpliceDeferredPlaceholders(f.Instructions, inst =>
        {
            RecordEmittedTempOwnership(inst);
            _inst.Add(inst);
        });

        _funcs[fi] = f with { Instructions = _inst, TempCount = _nextTempSlot, LocalCount = _nextLocalSlot };
        _inst = savedInst;
        _tempOwnershipFacts = savedTempOwnershipFacts;
        _activeFunctionOrigin = savedActiveFunctionOrigin;
        _nextTempSlot = savedTemp;
        _nextLocalSlot = savedLocal;
        _localNames.Clear();
        foreach (var kv in savedLocalNames)
        {
            _localNames[kv.Key] = kv.Value;
        }

        _localTypes.Clear();
        foreach (var kv in savedLocalTypes)
        {
            _localTypes[kv.Key] = kv.Value;
        }
    }


    // Patches the provisional string copy-outs emitted by MaterializeEscapingStringTupleElement for
    // tuple fields whose element type was an unresolved var at lowering time. Now that inference is
    // complete: a field that resolved to Str really is a runtime-managed string that would dangle
    // into the reused arena, so its copy-out stays. A field that resolved to a scalar (Int/Float/Bool)
    // never dangles — rewrite its copy-out to a plain Borrow alias (dest = src, no RC change, no
    // byte copy) so the scalar value is stored verbatim instead of being mis-read as a length-prefixed
    // string.
    private void ResolveDeferredTupleMaterializations()
    {
        if (!_hasDeferredTupleMaterializations)
        {
            return;
        }

        ResolveDeferredTupleMaterializationsIn(_inst);
        foreach (var func in _funcs)
        {
            ResolveDeferredTupleMaterializationsIn(func.Instructions);
        }
    }

    private void ResolveDeferredTupleMaterializationsIn(List<IrInst> instructions)
    {
        for (int i = 0; i < instructions.Count; i++)
        {
            if (instructions[i] is not IrInst.CopyOutArena { DeferredElementType: { } elementType } copy)
            {
                continue;
            }

            if (Prune(elementType) is TypeRef.TStr)
            {
                instructions[i] = copy with { DeferredElementType = null };
            }
            else
            {
                IrInst replacement = new IrInst.Borrow(copy.DestTemp, copy.SrcTemp)
                {
                    Location = copy.Location,
                };
                instructions[i] = replacement;
                if (ReferenceEquals(instructions, _inst))
                {
                    ReplaceEmittedTempOwnership(copy, replacement);
                }
            }
        }
    }

    private LoweredValue LowerExpr(
        Expr e,
        LoweredValueRequest request = default)
    {
        var previousExpr = _currentSourceExpr;
        _currentSourceExpr = e;

        // Innermost body of a helper being lowered as an async loop: emit the transparent coroutine
        // task instead of lowering the body inline (see HelperCoroutineInfo).
        if (_pendingHelperCoroutine is { } pendingHelper && ReferenceEquals(e, pendingHelper.Body))
        {
            _pendingHelperCoroutine = null;
            var helperLowered = LowerHelperCoroutineTask(pendingHelper);
            RecordExprHoverType(e, helperLowered.Item2);
            LoweredValue helperValue = CreateLoweredValue(helperLowered.Item1, helperLowered.Item2);
            _currentSourceExpr = previousExpr;
            return helperValue;
        }

        // A bare trait-method reference eta-expands to a lambda (LowerBareTraitMethodReference) and
        // needs the same early expected-type unification an ordinary Expr.Lambda argument gets
        // below, so its parameter type is pinned before its body's constraint is resolved instead of
        // staying an unconstrained variable that can never be discharged.
        // A variable reference takes the expected type too: a reference to a constrained binding
        // settles its instantiation against it before choosing among the dictionaries in scope.
        bool forwardsExpectedType = e is Expr.Var or Expr.Let or Expr.LetResult or Expr.LetRecursive or Expr.Lambda
            or RecursiveGroupExpr or Expr.If or Expr.Match or Expr.Handle or Expr.Call
            or Expr.ListLit or Expr.Cons or Expr.TupleLit
            || e is Expr.QualifiedVar qualifiedTraitMethod && TryGetTraitMethod(qualifiedTraitMethod, out _, out _);
        TypeRef? expectedType = request.ExpectedType;
        var lowered = LowerExprDispatch(
            e,
            forwardsExpectedType ? request : request.WithoutExpectedType());
        if (expectedType is not null && (!forwardsExpectedType || e is Expr.Var))
        {
            UnifyUnderRequest(expectedType, lowered.Type, request);
            lowered = (lowered.Temp, Prune(lowered.Type));
        }

        RecordExprHoverType(e, lowered.Type);
        LoweredValue value = CreateLoweredValue(lowered.Temp, lowered.Type);
        _currentSourceExpr = previousExpr;
        return value;
    }

    private (int Temp, TypeRef Type) LowerExprDispatch(
        Expr e,
        LoweredValueRequest request)
    {
        if (BindViewedBuiltinArgument(e) is Expr.Let bound)
        {
            return LowerLet(bound, request);
        }

        return e switch
        {
            Expr.IntLit lit => LowerInt(lit),
            Expr.UIntLit lit => LowerUInt(lit),
            Expr.BigIntLit lit => LowerBigIntLit(lit, request),
            Expr.FloatLit lit => LowerFloat(lit),
            Expr.StrLit str => LowerStr(str),
            Expr.RuneLit rune => LowerRune(rune),
            Expr.BoolLit b => LowerBool(b),
            Expr.Var v when Lookup(v.Name) is { CoroutineHelperArity: > 0 } helper =>
                LowerCoroutineHelperReference(v, helper.CoroutineHelperArity, request),
            Expr.Var v => LowerVar(v, request),
            Expr.QualifiedVar qv => LowerQualifiedVar(qv, request),
            Expr.Add add => LowerAdd(add, request),
            Expr.Subtract sub => LowerSubtract(sub),
            Expr.Multiply mul => LowerMultiply(mul),
            Expr.Divide div => LowerDivide(div),
            Expr.Modulo mod => LowerModulo(mod),
            Expr.BitwiseAnd bitAnd => LowerBitwiseAnd(bitAnd),
            Expr.BitwiseOr bitOr => LowerBitwiseOr(bitOr),
            Expr.BitwiseXor bitXor => LowerBitwiseXor(bitXor),
            Expr.ShiftLeft shiftLeft => LowerShiftLeft(shiftLeft),
            Expr.ShiftRight shiftRight => LowerShiftRight(shiftRight),
            Expr.BitwiseNot bitwiseNot => LowerBitwiseNot(bitwiseNot),
            Expr.LogicalNot logicalNot => LowerLogicalNot(logicalNot),
            Expr.LogicalAnd logicalAnd => LowerLogicalAnd(logicalAnd, request),
            Expr.LogicalOr logicalOr => LowerLogicalOr(logicalOr, request),
            Expr.GreaterThan gt => LowerGreaterThan(gt),
            Expr.GreaterOrEqual ge => LowerGreaterOrEqual(ge),
            Expr.LessThan lt => LowerLessThan(lt),
            Expr.LessOrEqual le => LowerLessOrEqual(le),
            Expr.Equal eq => LowerEqual(eq),
            Expr.NotEqual ne => LowerNotEqual(ne),
            Expr.ResultPipe pipe => LowerResultPipe(pipe),
            Expr.ResultMapErrorPipe pipe => LowerResultMapErrorPipe(pipe),
            Expr.Let let => LowerLet(let, request),
            Expr.LetResult letResult => LowerLetResult(letResult, request),
            Expr.LetRecursive letRecursive => LowerLetRecursive(letRecursive, request),
            RecursiveGroupExpr group => LowerRecursiveGroup(group, request),
            Expr.If iff => LowerIf(iff, request),
            Expr.Lambda lam => LowerLambda(lam, request: request),
            Expr.Call call => NoteTakenOverCallResult(call, LowerCall(call, request)),
            Expr.TupleLit tuple => LowerTupleLit(tuple, request),
            Expr.ListLit list => LowerListLit(list, request),
            Expr.Cons cons => LowerCons(cons, request),
            Expr.Match match => LowerMatchOrPerformScrutineeBinding(match, request),
            Expr.Await awaitExpr => LowerAwait(awaitExpr),
            Expr.RecordLit rl => LowerRecordLit(rl, request),
            Expr.RecordUpdate ru => LowerRecordUpdate(ru, request),
            Expr.Perform perform => LowerPerform(perform, request),
            Expr.Handle handle => LowerHandle(handle, request),
            CapabilityPostExpr capabilityPost => LowerCapabilityPost(capabilityPost, request),
            _ => throw new NotSupportedException($"Unknown expr: {e.GetType().Name}")
        };
    }

    private (int, TypeRef) LowerInt(Expr.IntLit lit)
    {
        int t = NewTemp();
        Emit(new IrInst.LoadConstInt(t, lit.Value));
        return (t, new TypeRef.TInt());
    }

    private (int, TypeRef) LowerUInt(Expr.UIntLit lit)
    {
        int t = NewTemp();
        Emit(new IrInst.LoadConstInt(t, unchecked((long)lit.Value)));
        return (t, new TypeRef.TUInt(lit.Bits));
    }

    private (int, TypeRef) LowerFloat(Expr.FloatLit lit)
    {
        int t = NewTemp();
        Emit(new IrInst.LoadConstFloat(t, lit.Value));
        return (t, new TypeRef.TFloat());
    }

    private (int, TypeRef) LowerBool(Expr.BoolLit lit)
    {
        int t = NewTemp();
        Emit(new IrInst.LoadConstBool(t, lit.Value));
        return (t, new TypeRef.TBool());
    }

    private (int, TypeRef) LowerStr(Expr.StrLit str)
    {
        var label = InternString(str.Value);
        int t = NewTemp();
        Emit(new IrInst.LoadConstStr(t, label));
        return (t, new TypeRef.TStr());
    }

    private (int, TypeRef) LowerRune(Expr.RuneLit rune)
    {
        int temp = NewTemp();
        Emit(new IrInst.LoadConstInt(temp, rune.Value));
        return (temp, new TypeRef.TRune());
    }

    /// <summary>
    /// True when a local's storage slot is one of the current TCO loop's parameters that its own
    /// static type/usage shape licenses for runtime-managed representation. This single slot-set
    /// membership test is the one fact that both a plain variable reference and a match arm's
    /// trailing-value check need to ask identically; each of those two call sites folds in further
    /// facts of its own (a variable reference also accounts for its pattern-alias and per-binding
    /// ownership state; a match arm's check is combined with a separate scan of what value the arm
    /// actually produced) that do not belong in this shared predicate.
    /// </summary>
    private bool IsRuntimeManagedTcoParamSlot(Binding.Local local) =>
        _tcoCtx?.IsRuntimeManagedSlot(local.Slot) == true;

    private (int, TypeRef) LowerVar(
        Expr.Var v,
        LoweredValueRequest request = default)
    {
        var b = Lookup(v.Name);
        if (_reuseBindingSeenBySlot.Count > 0 && b is Binding.Local seenLocal
            && _reuseBindingSeenBySlot.ContainsKey(seenLocal.Slot))
        {
            _reuseBindingSeenBySlot[seenLocal.Slot]++;
        }

        RecordInlinedFreshArgumentRead(b, v.Name, materialized: false);
        if (b is null)
        {
            return LowerVarUnbound(v, request.WithoutExpectedType());
        }

        RecordElementSpecializationRecursion(v.Name);
        var result = LowerVarBound(v, b, request);
        RecordCallbackReference(v, result.Type);

        if (b.DefinitionSpan is { } definition && _recursiveHoverSignatures.TryGetValue(definition, out TypeScheme? signature))
        {
            RecordHoverScheme(GetSpan(v), v.Name, signature, GetHoverParameterNames(b), isDefinition: false);
        }
        else
        {
            RecordHoverType(GetSpan(v), v.Name, result.Type, GetHoverParameterNames(b), GetHoverIsParameter(b));
        }

        // Compiler-inferred borrowing.
        // When an owned binding is accessed, emit a Borrow instruction.
        // This tells the IR that we're taking a non-owning reference — the
        // owning scope is still responsible for the Drop.
        var ownerInfo = LookupOwnedValue(v.Name);
        bool runtimeManagedResult = ownerInfo is { RuntimeManaged: true }
            || IsStableRuntimePatternTransfer(b)
            || b is Binding.Local runtimeLocal && IsRuntimeManagedTcoParamSlot(runtimeLocal);
        if (runtimeManagedResult)
        {
            MarkRuntimeManagedTemp(result.Temp, ownership: b is Binding.Scheme && !_tempOwnershipFacts.ContainsKey(result.Temp)
                ? LoweredTempOwnershipKind.Borrowed : null);
        }
        if (ownerInfo is not null && !ownerInfo.IsDropped)
        {
            int borrowTemp = NewTemp();
            Emit(new IrInst.Borrow(borrowTemp, result.Temp));
            ownerInfo.ActiveBorrows++;
            result = (borrowTemp, result.Type);
            if (runtimeManagedResult)
            {
                MarkRuntimeManagedTemp(borrowTemp);
            }
        }

        return result;
    }

    private bool IsStableRuntimePatternTransfer(Binding binding)
    {
        return _loweringTcoBackEdgeArguments
            && binding is Binding.Local patternLocal
            && _tcoCtx?.TryGetPatternBindingOwnership(
                patternLocal.Slot,
                out PatternBindingOwnershipFact? patternOwnership) == true
            && patternOwnership?.Ownership == PatternBindingOwnershipKind.TransferredToSameParameter
            && patternOwnership.RootParameterOrdinal >= 0
            && patternOwnership.RootParameterOrdinal < _tcoCtx.ParamSlots.Count
            && _tcoCtx.IsRuntimeManagedSlot(
                _tcoCtx.ParamSlots[patternOwnership.RootParameterOrdinal]);
    }

    private (int, TypeRef) LowerVarUnbound(
        Expr.Var v,
        LoweredValueRequest request)
    {
        if (_topLevelFunctionRefs.TryGetValue(v.Name, out var topRef))
        {
            // This name is a non-inlined top-level helper (e.g. an AVL height/max reader, or a plain
            // helper called from an inlined/specialized body) referenced from an isolated scope where its
            // generation-site slot is gone. Membership in _topLevelFunctionRefs is proof it was already
            // lowered — i.e. declared earlier — so this is a genuine backward reference, NOT the Model-A
            // forward reference the ASH014 check below would otherwise (wrongly) report. It has an empty
            // closure environment, so reconstruct its closure directly from the label with a null env, and
            // instantiate its type scheme fresh for this use (polymorphic helpers unify against the
            // concrete call). Reached only when Lookup fails; normal top-level references resolve via the
            // scope and never get here, so this cannot change well-scoped code. The rebuilt closure
            // carries the helper's own adoption bit: a caller hands a fresh argument to a helper whose
            // entry normalizes its parameter under that bit, so a closure without it would leave the
            // argument with a caller that already gave it up.
            int envTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(envTemp, 0));
            int closTemp = NewTemp();
            Emit(new IrInst.MakeClosure(
                closTemp,
                topRef.Label,
                envTemp,
                0,
                RuntimeManaged: request.EmitsRuntime(
                    LoweredValueRuntimeRepresentation.Closure),
                ReturnsRuntimeManaged: _bodyRuntimeManagedByLabel.GetValueOrDefault(topRef.Label),
                AcceptsRuntimeManagedArgument: TopLevelReferenceAdoptionRuleEnabled
                    && _runtimeNormalizedFunctionArgumentLabels.Contains(topRef.Label)));
            return (closTemp, Instantiate(topRef.Scheme));
        }

        if (TryResolveConstructorSymbol(v.Name, GetSpan(v), out var ctorSym))
        {
            return LowerConstructorReference(
                ctorSym,
                ResolveSourceLocation(AstSpans.GetOrDefault(v)),
                request);
        }

        if (_topLevelBindingNames.Contains(v.Name))
        {
            // Out of scope but declared later in the file: a forward reference under Model-A
            // sequential scoping. Self/mutual recursion needs 'let recursive' / 'let recursive ... and ...'.
            if (Environment.GetEnvironmentVariable("ASH_DBG_REUSE") is not null)
            {
                Console.Error.WriteLine($"[reuse] ASH014 on '{v.Name}' inSpec={_inSpecialization} inlinable={_inlinableFunctions.ContainsKey(v.Name)} depth={_lambdaDepth}");
            }

            ReportDiagnostic(GetSpan(v), $"Binding '{v.Name}' is not yet declared at this point.", ForwardReferenceCode);
        }
        else if (v.Name.Length > 0 && char.IsUpper(v.Name[0]))
        {
            ReportDiagnostic(GetSpan(v), $"Unknown constructor '{v.Name}'.{BuildUnknownConstructorHint(v.Name)}");
        }
        else
        {
            ReportDiagnostic(GetSpan(v), $"Undefined variable '{v.Name}'.{BuildUnknownVariableHint(v.Name)}", DiagnosticCodes.UnknownIdentifier);
        }

        return ReturnNeverWithDummyTemp();
    }

    /// <summary>
    /// Lowers a resolved data constructor reference used as a bare value (not immediately applied):
    /// a nullary constructor lowers to its singleton runtime value, an arity &gt; 0 constructor
    /// eta-expands to a curried lambda so it can be passed around like any other function. Shared by
    /// an unqualified constructor name (<see cref="LowerVarUnbound"/>) and a qualified reference
    /// through a module alias (<see cref="LowerQualifiedVar"/>) — both name the same runtime value.
    /// </summary>
    private (int, TypeRef) LowerConstructorReference(
        ConstructorSymbol ctorSym,
        SourceLocation? location = null,
        LoweredValueRequest request = default)
    {
        return ctorSym.Arity == 0
            ? LowerNullaryConstructor(ctorSym, location: location, request: request)
            : LowerExpr(BuildConstructorLambda(ctorSym)).AsPair();
    }

    private (int Temp, TypeRef Type) LowerVarBound(Expr.Var v, Binding b, LoweredValueRequest request)
    {
        if (TryLowerActiveTraitDictionaryReference(v, b, request) is { } traitReference)
        {
            return traitReference;
        }
        int temp = NewTemp();
        (int Temp, TypeRef Type) result;
        switch (b)
        {
            case Binding.Local loc:
                LoadLocalWithBytesProvenance(temp, loc.Slot, loc.Type, v);
                result = (temp, loc.Type);
                break;
            case Binding.Env env:
                Emit(new IrInst.LoadEnv(temp, env.Index));
                result = (temp, env.Type);
                break;
            case Binding.EnvScheme envSch:
                Emit(new IrInst.LoadEnv(temp, envSch.Index));
                result = (temp, Instantiate(envSch.S));
                break;
            case Binding.Self self:
                int envTemp = NewTemp();
                Emit(new IrInst.LoadLocal(envTemp, 0));
                Emit(new IrInst.MakeClosure(temp, self.FuncLabel, envTemp, self.EnvSizeBytes,
                    ReturnsRuntimeManaged: _bodyRuntimeManagedByLabel.GetValueOrDefault(self.FuncLabel)));
                RequireTraitConstraints(self.Requirements ?? []);
                result = (temp, self.Type);
                break;

            case Binding.Intrinsic intrinsic:
                ReportDiagnostic(GetSpan(v), $"Intrinsic '{v.Name}' must be called directly.");
                Emit(new IrInst.LoadConstInt(temp, 0));
                result = (temp, intrinsic.Type);
                break;

            case Binding.ExternalFunction externalFunction:
                result = LowerExternalFunctionReference(v, externalFunction, temp);
                break;

            case Binding.PreludeValue value:
                result = value.Kind switch
                {
                    PreludeValueKind.Args => LowerProgramArgs(temp, Instantiate(value.S)),
                    _ => throw new InvalidOperationException()
                };
                break;

            case Binding.Scheme sch:
                result = (temp, Instantiate(sch.S));
                LoadLocalWithBytesProvenance(temp, sch.Slot, result.Type, v, recordPlainBorrow: false);
                break;

            default:
                throw new InvalidOperationException();
        }

        return result;
    }

    private (int Temp, TypeRef Type) LowerExternalFunctionReference(
        Expr.Var variable,
        Binding.ExternalFunction externalFunction,
        int fallbackTemp)
    {
        if (!RequiresDirectExternalCall(externalFunction.Function))
        {
            return EmitExternalFunctionThunk(externalFunction.Function, externalFunction.Type, GetSpan(variable));
        }

        bool hasBuffer = externalFunction.Function.ParameterTypes.Any(type => type is FfiType.Buffer);
        bool hasOut = externalFunction.Function.ParameterTypes.Any(type => type is FfiType.Out);
        bool hasNativeString = externalFunction.Function.ReturnType is FfiType.NativeString
            || externalFunction.Function.ParameterTypes.Any(type => type is FfiType.Out { Element: FfiType.NativeString });
        string contract = hasBuffer
            ? "a call-scoped FFI buffer parameter"
            : hasNativeString
                ? "a native string conversion contract"
                : hasOut
                    ? "a compiler-owned FFI out parameter"
                : "a resource ownership contract";
        ReportDiagnostic(
            GetSpan(variable),
            $"External function '{variable.Name}' has {contract} and must be called directly.",
            hasBuffer
                ? DiagnosticCodes.InvalidFfiBuffer
                : hasNativeString
                    ? DiagnosticCodes.InvalidFfiString
                    : hasOut
                        ? DiagnosticCodes.InvalidFfiOutParameter
                    : DiagnosticCodes.InvalidExternalOwnershipMarker);
        Emit(new IrInst.LoadConstInt(fallbackTemp, 0));
        return (fallbackTemp, externalFunction.Type);
    }

    private bool HasExternalResourceOwnershipContract(IrExternalFunction function) =>
        function.ParameterOwnerships.Any(ownership => ownership != FfiParameterOwnership.Unspecified)
        || function.ReturnType is FfiType.Opaque returned
            && _externalResourceTypes.ContainsKey(returned.Name);

    private bool RequiresDirectExternalCall(IrExternalFunction function) =>
        HasExternalResourceOwnershipContract(function)
        || function.ReturnType is FfiType.NativeString
        || function.ParameterTypes.Any(type => type is FfiType.Buffer or FfiType.Out);

    private void LoadLocalWithBytesProvenance(int temp, int slot, TypeRef type, Expr.Var variable, bool recordPlainBorrow = true)
    {
        Emit(new IrInst.LoadLocal(temp, slot));
        if (TryStampAffineAppendLoad(temp, slot))
        {
            return;
        }

        bool hasProvenance = _localBytesProvenance.TryGetValue(slot, out BuiltinRegistry.BytesOwnershipProvenance provenance);
        if (!recordPlainBorrow && !hasProvenance)
        {
            return;
        }
        RecordUnknownBorrowedTemp(
            temp,
            ResolveSourceLocation(AstSpans.GetOrDefault(variable)),
            type);
        if (hasProvenance)
        {
            RefineTempBytesProvenance(temp, provenance);
        }
    }

    private (int, TypeRef) LowerProgramArgs(int target, TypeRef type)
    {
        Emit(new IrInst.LoadProgramArgs(target));
        return (target, type);
    }

    private bool TryGetStandardResultParts(out TypeSymbol resultSymbol, out ConstructorSymbol okConstructor, out ConstructorSymbol errorConstructor)
    {
        resultSymbol = null!;
        okConstructor = null!;
        errorConstructor = null!;

        if (!_typeSymbols.TryGetValue("Result", out var resolvedResultSymbol))
        {
            ReportDiagnostic(0, "Result-aware pipeline operators require a type named 'Result' in scope.");
            return false;
        }

        resultSymbol = resolvedResultSymbol;

        if (resultSymbol.TypeParameters.Count != 2)
        {
            ReportDiagnostic(0, "Result-aware pipeline operators require Result to declare exactly two type parameters.");
            return false;
        }

        okConstructor = resultSymbol.Constructors.FirstOrDefault(c => string.Equals(c.Name, "Ok", StringComparison.Ordinal))!;
        errorConstructor = resultSymbol.Constructors.FirstOrDefault(c => string.Equals(c.Name, "Error", StringComparison.Ordinal))!;
        if (okConstructor is null || errorConstructor is null || okConstructor.Arity != 1 || errorConstructor.Arity != 1)
        {
            ReportDiagnostic(0, "Result-aware pipeline operators require Result(E, A) = | Ok(A) | Error(E).");
            return false;
        }

        return true;
    }

    private static bool TryGetResultTypeArgs(TypeRef type, TypeSymbol resultSymbol, out TypeRef errorType, out TypeRef successType)
    {
        if (type is TypeRef.TNamedType named
            && string.Equals(named.Symbol.Name, resultSymbol.Name, StringComparison.Ordinal)
            && named.TypeArgs.Count == 2)
        {
            errorType = named.TypeArgs[0];
            successType = named.TypeArgs[1];
            return true;
        }

        errorType = new TypeRef.TNever();
        successType = new TypeRef.TNever();
        return false;
    }

    private static bool TryBuildMissingResultDiagnostic(TypeRef type, IReadOnlyList<string> missingConstructors, out string diagnostic)
    {
        if (type is TypeRef.TNamedType named
            && string.Equals(named.Symbol.Name, "Result", StringComparison.Ordinal)
            && missingConstructors.Count > 0)
        {
            diagnostic = missingConstructors.Count == 1
                ? $"Non-exhaustive match on Result: missing {missingConstructors[0]}."
                : $"Non-exhaustive match on Result: missing {string.Join(" and ", missingConstructors)}.";
            return true;
        }

        diagnostic = string.Empty;
        return false;
    }

    private bool TryRequireResultType(TypeRef type, TypeSymbol resultSymbol, Expr origin, string diagnosticMessage, out TypeRef errorType, out TypeRef successType)
    {
        var prunedType = Prune(type);
        if (prunedType is TypeRef.TVar)
        {
            errorType = NewTypeVar();
            successType = NewTypeVar();
            var expectedType = new TypeRef.TNamedType(resultSymbol, [errorType, successType]);
            Unify(prunedType, expectedType);
            return TryGetResultTypeArgs(Prune(expectedType), resultSymbol, out errorType, out successType);
        }

        if (TryGetResultTypeArgs(prunedType, resultSymbol, out errorType, out successType))
        {
            return true;
        }

        ReportDiagnostic(GetSpan(origin), $"{diagnosticMessage} Got {Pretty(prunedType)}.");
        errorType = new TypeRef.TNever();
        successType = new TypeRef.TNever();
        return false;
    }

    private int LowerSingleFieldConstructorValue(ConstructorSymbol constructor, int payloadTemp)
    {
        int ptrTemp = NewTemp();
        bool tagless = IsTaglessConstructor(constructor);
        Emit(new IrInst.AllocAdt(ptrTemp, GetConstructorTag(constructor), constructor.Arity, Tagless: tagless));
        Emit(new IrInst.SetAdtField(ptrTemp, 0, payloadTemp, tagless));
        return ptrTemp;
    }

    // Peel the leading argument types from a function-type annotation, one per curried parameter, up to
    // `maxCount` (the definition's lambda-chain length so a body lambda never consumes a leftover).
    private List<TypeRef> PeelAnnotationParamTypes(TypeRef annotated, int maxCount)
    {
        var args = new List<TypeRef>();
        var t = Prune(annotated);
        while (args.Count < maxCount && t is TypeRef.TFun fun)
        {
            args.Add(fun.Arg);
            t = Prune(fun.Ret);
        }

        return args;
    }

    private (int Temp, TypeRef Type) LowerTraitValidationAwareLetValue(
        Expr.Let let,
        LoweredValueRequest request,
        out IReadOnlyList<TraitConstraint> writtenRequirements)
    {
        bool validatesTraitImplementation = let.Name.StartsWith(
            "__trait_validate_implementation_",
            StringComparison.Ordinal);
        if (validatesTraitImplementation)
        {
            _traitImplementationValidationDepth++;
        }
        try
        {
            return LowerLetAnnotatedValue(let, request, out writtenRequirements);
        }
        finally
        {
            if (validatesTraitImplementation)
            {
                _traitImplementationValidationDepth--;
            }
        }
    }

    private enum SequentialBindingKind
    {
        Ordinary,
        Recursive,
    }

    private sealed record SequentialBindingFrame(
        SequentialBindingKind Kind,
        string Name,
        bool PopInlinableShadow,
        bool SuppressArenaReclaim = false,
        bool TransfersOwnedResult = false)
    {
        /// <summary>
        /// The binding this frame was pushed for, so the instructions it emits on the way out carry its
        /// own source position rather than the chain head's.
        /// </summary>
        public Expr? Binding { get; init; }
    }

    private (int, TypeRef) LowerLet(Expr.Let let, LoweredValueRequest request) =>
        LowerSequentialBindingChain(let, request);

    private (int Temp, TypeRef Type) LowerSequentialBindingChain(
        Expr first,
        LoweredValueRequest request)
    {
        List<SequentialBindingFrame> frames = [];
        Expr current = first;
        Expr? enclosingSourceExpr = _currentSourceExpr;
        // The chain is flattened here rather than recursed into, so without this every binding would
        // emit under the chain head's source position: `let a = .. in let b = ..` put b's StoreLocal on
        // a's line, and a breakpoint on b's line had nothing to bind to. Each binding is its own
        // statement, so it lowers under its own position, on the way in and on the way out.
        while (current is Expr.Let or Expr.LetRecursive)
        {
            _currentSourceExpr = current;
            if (current is Expr.Let binding)
            {
                frames.Add(PushSequentialLet(binding, request) with { Binding = binding });
                current = binding.Body;
            }
            else if (current is Expr.LetRecursive recursive)
            {
                frames.Add(PushSequentialRecursiveLet(recursive, request) with { Binding = recursive });
                current = recursive.Body;
            }
        }
        _currentSourceExpr = enclosingSourceExpr;

        (int Temp, TypeRef Type) result = frames[^1].Kind == SequentialBindingKind.Ordinary
            ? LowerEscapingResult(current, request: request)
            : LowerExpr(current, request).AsPair();
        for (int index = frames.Count - 1; index >= 0; index--)
        {
            SequentialBindingFrame frame = frames[index];
            if (frame.PopInlinableShadow)
            {
                PopInlinableShadow(frame.Name);
            }
            if (frame.Kind == SequentialBindingKind.Ordinary && frame.Binding is Expr.Let settledLet)
            {
                SettleLetScopedTakenOver(settledLet);
                result = OwnStageClosureLetResult(settledLet.Name, result);
            }

            _currentSourceExpr = frame.Binding ?? enclosingSourceExpr;
            if (frame.TransfersOwnedResult)
            {
                // Only the final forwarded read takes the outgoing reference. Earlier
                // reads from the same moved-at-exit binding still borrow it.
                MarkRuntimeManagedTemp(result.Temp, type: result.Type, ownership: LoweredTempOwnershipKind.NewlyProduced);
            }
            result = frame.Kind == SequentialBindingKind.Ordinary
                ? PopLetScope(result.Temp, result.Type, frame.SuppressArenaReclaim)
                : PopRecursiveLetScope(result);
        }
        _currentSourceExpr = enclosingSourceExpr;
        return result;
    }

    private (int Temp, TypeRef Type) PopRecursiveLetScope((int Temp, TypeRef Type) result)
    {
        _scopes.Pop();
        return result;
    }

    // The value of a `let` is consumed by its binding, not by the consumer of the let's body: the
    // body's ownership demand (a loop body's or a returned result's) does not reach it. Inherited, it
    // made a constructor in the value take its pattern-owner children as an owning consumer would,
    // retaining each into an arena cell that never releases it (`let entry = Some(part) in
    // f(entry)`, the cell copied for the call and its duplicate kept).
    private static LoweredValueRequest LetValueRequest(LoweredValueRequest request)
        => Environment.GetEnvironmentVariable("GRC_NO_LETVALUEOWNERSHIP") is null
            ? request.WithoutExpectedType() with { TransfersRuntimeManagedChildren = false, ConsumerCanOwn = false }
            : request.WithoutExpectedType() with { TransfersRuntimeManagedChildren = false };

    private SequentialBindingFrame PushSequentialLet(
        Expr.Let let,
        LoweredValueRequest request)
    {
        var savedTailPos = _tcoCtx?.InTailPosition ?? false;
        if (_tcoCtx is not null) _tcoCtx.InTailPosition = false;

        // A single-use `let acc2 = acc + rhs in ...` affine string accumulator (proven by move
        // analysis, see TryArmAffineAppendForLetValue): arm the in-place ConcatStrTip path for the
        // value, and keep the grown reservation out of this let scope's arena bracket — it is the
        // loop accumulator and is reclaimed by the TCO back-edge reset, not at this scope's exit.
        (string Name, int Slot, int ResvStart, int ResvEnd)? affineArm =
            TryArmAffineAppendForLetValue(let);

        // Save the arena watermark before the bound value so allocations from
        // both value and body belong to this let scope.
        EmitArenaWatermark();

        int depth0Before = _depth0LambdaCount;
        int abstractElementTmcDeclinesBefore = _abstractElementTmcDeclines;
        int abstractAccumulatorBackEdgesBefore = AbstractAccumulatorBackEdgeCount;

        int firstDemand = _traitDemands.Count;
        PushTraitConstraintScope();
        (int valueTemp, TypeRef valueType) value = LowerSequentialLetValueWithAffineArming(
            let,
            LetValueRequest(request),
            affineArm,
            out IReadOnlyList<TraitConstraint> writtenRequirements);
        IReadOnlyList<TraitConstraint> inferredRequirements = PopTraitConstraintScope(
            out bool needsLateTraitTypeHint);
        int slot = StoreSequentialLetValue(let, value.valueTemp, value.valueType);
        if (affineArm is not null)
        {
            RecordAffineAppendLetResultSlot(slot, value.valueTemp);
        }
        // Record the binding value so a later tail call `loop(<this name>)` can prove the accumulator
        // address-stable by tracing it back through this let into the value's match/if leaves.
        RecordLetProducerProvenance(slot, let.Value);
        TypeScheme scheme = FinalizeLetTraitScheme(
            let,
            value.valueType,
            inferredRequirements,
            writtenRequirements,
            needsLateTraitTypeHint,
            firstDemand);

        LowerLetRegisterKnownFunctionIdentity(let, slot, scheme, depth0Before);
        RegisterElementSpecializationCandidate(let.Name, let, let.Value, scheme, abstractElementTmcDeclinesBefore, abstractAccumulatorBackEdgesBefore);

        PushLetScope(let, slot, scheme);
        PushOwnershipScope();
        bool transfersOwnedResult = TrackLetOwnership(let, slot, value.valueTemp, value.valueType);

        if (_tcoCtx is not null) _tcoCtx.InTailPosition = savedTailPos;
        bool shadowed = PushSequentialLetInlinableShadow(let);
        return new SequentialBindingFrame(
            SequentialBindingKind.Ordinary,
            let.Name,
            shadowed,
            SuppressArenaReclaim: affineArm is not null,
            TransfersOwnedResult: transfersOwnedResult);
    }

    // Stores the bound value in the binding's slot, noting the name as a binder of the owned slot
    // the value reads, if any.
    private int StoreSequentialLetValue(Expr.Let let, int valueTemp, TypeRef valueType)
    {
        NoteGeneralRcOwnedSlotBinders(valueTemp, [let.Name]);
        NoteHandedOverClosureBinding(valueTemp, let.Name);
        int slot = NewLocal();
        Emit(new IrInst.StoreLocal(slot, valueTemp));
        RecordLocalBytesProvenance(slot, valueTemp);
        RecordLocalDebugInfo(slot, let.Name, valueType);
        return slot;
    }

    private TypeScheme FinalizeLetTraitScheme(
        Expr.Let binding,
        TypeRef valueType,
        IReadOnlyList<TraitConstraint> inferredRequirements,
        IReadOnlyList<TraitConstraint> writtenRequirements,
        bool needsLateTraitTypeHint,
        int firstDemand)
    {
        bool hasInferredElaboration = _inferredTraitBindingElaborations.ContainsKey(
            TraitBindingKey(binding));
        IReadOnlyList<TraitConstraint> schemeRequirements = SelectBindingConstraints(
            hasInferredElaboration ? writtenRequirements : inferredRequirements,
            writtenRequirements,
            valueType,
            GetBindingSpan(binding),
            binding.Name.StartsWith("__trait_validate_implementation_", StringComparison.Ordinal),
            SuppressSourceConstraintDiagnostics(binding.Name));
        TypeScheme scheme = GeneralizeBindingType(Prune(valueType), schemeRequirements);
        RecordGenericAdoptionBindingType(GetRegisteredFunctionKey(binding), valueType);
        scheme = FinishBindingDemands(binding, valueType, scheme, firstDemand);
        RegisterTraitDictionarySchemeForLet(binding, scheme);
        RecordInferredTraitBindingElaboration(
            binding,
            scheme,
            writtenRequirements,
            inferredRequirements,
            needsLateTraitTypeHint);
        ValidateBindingConstraintBoundary(
            scheme,
            GetSpan(binding));
        RecordHoverScheme(
            AstSpans.GetLetNameOrDefault(binding),
            binding.Name,
            scheme,
            GetDeclaredHoverParameterNames(binding.Value));
        return scheme;
    }

    // Registers a top-level, empty-env function so reuse specializations can call it by label. The
    // guard (exactly one depth-0 lambda lowered while lowering this value) means the value is this
    // function's own outer lambda — not a stale label from a sibling or a non-lambda value.
    private void LowerLetRegisterKnownFunctionIdentity(Expr.Let let, int slot, TypeScheme scheme, int depth0Before)
    {
        if (_lambdaDepth == 0 && _depth0LambdaCount == depth0Before + 1 && _lastLoweredLambdaEmptyEnv)
        {
            _topLevelFunctionRefs[let.Name] = (_lastLoweredLambdaLabel, scheme);
            _knownFunctionLabelsBySlot[slot] = _lastLoweredLambdaLabel;
            _functionNameByLabel[_lastLoweredLambdaLabel] = let.Name;
            RegisterOwnershipFunctionLabel(_lastLoweredLambdaLabel, let);
        }
        else if (_lambdaDepth == 0 && _depth0LambdaCount == depth0Before + 1)
        {
            // A capturing top-level let is not callable as a global label because it still needs its
            // environment, but the closure in this exact local slot has a statically known code label.
            // Preserve that provenance so a later closure capture can retain its result-ownership fact.
            _knownFunctionLabelsBySlot[slot] = _lastLoweredLambdaLabel;
            _functionNameByLabel[_lastLoweredLambdaLabel] = let.Name;
            RegisterOwnershipFunctionLabel(_lastLoweredLambdaLabel, let);
        }
        else if (TryResolveKnownFunctionLabel(let.Value, out string aliasedFunctionLabel))
        {
            _knownFunctionLabelsBySlot[slot] = aliasedFunctionLabel;
        }
    }

    private (int Temp, TypeRef Type) LowerEscapingResult(
        Expr body,
        bool normalizeStaticString = false,
        LoweredValueRequest request = default)
    {
        if (normalizeStaticString && body is Expr.StrLit literal)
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

        if (TryLowerRuntimeManagedBuiltinResultBody(
                body,
                request,
                out (int Temp, TypeRef Type) builtinResult))
        {
            return builtinResult;
        }

        // Every representation decision here answers the same question as the closure one below it.
        // A coroutine body given an RC escaping result while region-backed leaked it (#371) —
        // AllowsAsyncIndependentRcPlacement still guards that. AllowsOrdinaryRcPlacement stays
        // required except for the arm closure's own body (_loweringHandlerArmOwnResult),
        // which alone has a perform-site adopt/release net an ordinary reachable call lacks.
        bool placementAllowsRuntimeRc = AllowsAsyncIndependentRcPlacement
            && (AllowsOrdinaryRcPlacement || _loweringHandlerArmOwnResult);
        bool runtimeManagedString = placementAllowsRuntimeRc
            && (IsRuntimeRcStringProducer(body) || IsReconcilableFreshStringJoin(body));
        bool runtimeManagedAdt = placementAllowsRuntimeRc && ProducesFreshRuntimeManageableAdt(body);
        bool runtimeManagedList = placementAllowsRuntimeRc && ProducesFreshRuntimeManageableList(body);
        bool runtimeManagedBytes = placementAllowsRuntimeRc
            && IsRuntimeRcBytesProducer(body)
            && IsRuntimeRcClosureCaptureSafeBytesProducer(body);
        bool runtimeManagedBigInt = placementAllowsRuntimeRc && IsRuntimeRcBigIntProducer(body);
        bool runtimeManagedTuple = placementAllowsRuntimeRc && ProducesFreshTuple(body);
        bool runtimeManagedRecord = placementAllowsRuntimeRc && ProducesFreshRuntimeManageableRecord(body);
        bool runtimeManagedClosure = placementAllowsRuntimeRc && IsRuntimeRcCopyClosureProducer(body, escapes: true);
        runtimeManagedClosure &= _lambdaDepth == 0 || ClosureCapturesRuntimeManagedHeapValue(body);
        if (!runtimeManagedString && !runtimeManagedAdt && !runtimeManagedList
            && !runtimeManagedBytes && !runtimeManagedBigInt
            && !runtimeManagedTuple && !runtimeManagedRecord && !runtimeManagedClosure)
        {
            return LowerExpr(body, WithEscapingConsumerOwnership(request)).AsPair();
        }

        return LowerEscapingRuntimeManagedResult(
            body,
            runtimeManagedString,
            runtimeManagedAdt,
            runtimeManagedList,
            runtimeManagedBytes,
            runtimeManagedBigInt,
            runtimeManagedTuple,
            runtimeManagedRecord,
            runtimeManagedClosure,
            request);
    }

    private LoweredValueRequest WithEscapingConsumerOwnership(LoweredValueRequest request) =>
        request with
        {
            ConsumerCanOwn = request.ConsumerCanOwn
                || _activeFunctionOrigin is { Kind: not IrFunctionOriginKind.ProgramEntry },
            TransfersRuntimeManagedChildren =
                _activeFunctionOrigin is { Kind: not IrFunctionOriginKind.ProgramEntry },
        };

    // True when the escaping result IS a tuple (directly, or through the arms of a match/if or the
    // body of a let, walked via the shared CollectFreshEscapeTerminals engine — see
    // Lowering.TopCellFreshness.cs). A tuple built in a match arm otherwise stays arena-managed, so a
    // function like `readWord acc text = ... -> (acc, rest)` returns a tuple whose runtime-managed
    // string field lives in the callee's arena; the next call reuses that arena and overwrites it.
    // Marking the result a fresh tuple adds an explicit Tuple representation request, so LowerTupleLit
    // allocates the tuple in the RC heap (only when its elements are themselves runtime-manageable — a
    // scalar tuple stays arena), keeping it alive across calls.
    //
    // An existence check (OR across terminal arms) UNLESS a genuine passthrough hazard is present, in
    // which case it must fail outright. An earlier version of this predicate used a plain existence
    // check on the theory that tuples don't share the ADT hazard fixed in PR #299 — that theory was
    // incomplete: `if cond then existingTuple else (fresh, tuple)` (one arm a bare-Var passthrough of an
    // existing, not-provably-fresh binding, the other a genuine TupleLit) requests the RC tuple
    // representation for the WHOLE position under a plain existence check, so the fresh arm's TupleLit
    // gets allocated on the RC heap — but the join-level
    // MarkUniformRuntimeManagedResult/MarkRuntimeManagedMatchResult machinery (which decides whether the
    // joined/matched value is actually treated as owned) requires every arm independently verified
    // runtime-managed, which the passthrough arm never is. Confirmed by a compiled-binary repro: an
    // if/match alternating a passthrough tuple arm with a fresh construction arm, discarded every
    // iteration, leaks linearly (verified 5x/10x iteration count -> ~5x/10x RSS growth; flat for an
    // all-fresh or all-passthrough control of the same shape).
    //
    // A first attempted fix (requiring EVERY terminal independently fresh, mirroring the ADT engine's
    // AND) broke text_json_parser_smoke: a match/if whose arms are DIFFERENT constructors of the same
    // ADT is not automatically a tuple hazard just because one of those constructors happens not to
    // carry a tuple at all (e.g. `Error("eof")` beside `Ok((acc, tail))` — Error's own argument is a
    // Str, not a tuple). Error's own outer cell is still a fresh constructor application regardless
    // (unlike a bare Var, which allocates nothing), so it is not a competing tuple representation and
    // must not force the whole classification to false. The genuine hazard is narrower: a terminal that
    // is NEITHER itself tuple-fresh NOR a constructor application at all (a bare Var, a projected field,
    // an ordinary call) is the only thing that can alias a pre-existing, not-provably-fresh tuple at
    // this exact position — that is what must conflict with a fresh sibling, and a self-recursive tail
    // funnel (IsSelfRecursiveTailFunnelArm) is the only such non-constructing terminal that is exempt
    // (by structural induction its eventual result bottoms out at one of this same function's own
    // terminals, already governed by this same check when ITS call frame lowers).
    private bool ProducesFreshTuple(Expr body)
    {
        var terminals = new List<Expr>();
        CollectFreshEscapeTerminals(body, terminals);
        bool sawFreshTuple = false;
        foreach (Expr terminal in terminals)
        {
            if (IsProvenFreshCallFunnelArm(terminal))
            {
                continue;
            }

            if (IsTopCellFreshTupleTerminal(terminal))
            {
                sawFreshTuple = true;
                continue;
            }

            if (IsTopCellFreshAdtConstruction(terminal, out _, out _, out _))
            {
                // A fresh constructor application of a DIFFERENT shape that simply doesn't carry a
                // tuple here (e.g. Error("eof")) -- it still allocates its own outer cell, so it is not
                // a passthrough alias and does not conflict.
                continue;
            }

            return false;
        }

        return sawFreshTuple;
    }

    // A tuple literal is always top-cell-fresh at this position; a tuple wrapped in an ADT constructor
    // (e.g. `Ok((acc, tail))` from a JSON parser) carries the same dangling-string hazard: its string
    // fields live in the callee's arena. Recurse into the constructor's arguments (via the same
    // control-flow-transparent walk) so the flag is set and LowerTupleLit materializes them. Only real
    // constructor applications, not ordinary function calls (whose tuple argument is consumed, not
    // returned).
    private bool IsTopCellFreshTupleTerminal(Expr terminal)
    {
        if (terminal is Expr.TupleLit)
        {
            return true;
        }

        return IsTopCellFreshAdtConstruction(terminal, out _, out List<Expr>? ctorArgs, out _)
            && ctorArgs is not null
            && ctorArgs.Any(ProducesFreshTuple);
    }

    // Like IsFreshRuntimeManageableAdtExpression but recurses through the arms of a match/if and the
    // body of a let (via the shared CollectFreshEscapeTerminals walk — see
    // Lowering.TopCellFreshness.cs). A tail-recursive parser like `parseStringBody acc text = match
    // uncons(text) with ... | Some((h,t)) -> if h == "\"" then Ok((acc, tail)) else
    // parseStringBody(acc + head)(tail)` returns its fresh `Ok((acc, tail))` from a nested match/if
    // arm, not as the whole body. Detecting it here marks the result an escaping runtime-managed ADT,
    // so the Ok survives the arena reset AND (via LowerEscapingRuntimeManagedResult's tuple broadening)
    // the tuple's string fields are materialized out of the reused arena.
    //
    // A self-recursive ADT's arms are not independent, though: a base-case arm that is a trivially
    // "fresh" nullary constructor (e.g. `Leaf`) does not make the WHOLE function's result fresh when a
    // sibling arm builds a DIFFERENT constructor of the same type from non-fresh children (e.g.
    // `Node(make(d - 1))(make(d - 1))`, whose fields are ordinary calls, not nested constructor
    // literals). Flagging only the trivial arm's constructor as runtime-managed would let a single
    // function return a MIX of RC cells (the fresh arm) and arena cells (the non-fresh sibling) for the
    // very same type. Since an arena cell's drop is a no-op that never walks into its children, any RC
    // cell reachable through an arena-managed parent then leaks forever once the arena resets.
    // AnyArmConsistentlyFresh (grouped by parent type name) enforces exactly that: a candidate "fresh"
    // arm is refused when any OTHER arm either also constructs the same parent type but is not
    // independently fresh, OR is any other non-constructing passthrough (a bare Var, a projected field,
    // a call to another function) — the only sibling exempt from that veto is a genuine self-recursive
    // tail funnel (IsSelfRecursiveTailFunnelArm), since every execution path through it bottoms out at
    // one of this same function's own terminals, already governed by this same reconciliation.
    private bool ProducesFreshRuntimeManageableAdt(Expr body)
    {
        bool result = ProducesFreshRuntimeManageableAdtCore(body);
        return result;
    }

    // A body every terminal arm of which builds a runtime-manageable record literal (or funnels
    // into a self call that does), seen through its lets, ifs, and matches like the ADT case.
    private bool ProducesFreshRuntimeManageableRecord(Expr body)
    {
        var terminals = new List<Expr>();
        CollectFreshEscapeTerminals(body, terminals);
        return AnyArmConsistentlyFresh(
            terminals,
            IsFreshRuntimeManageableRecordTree,
            RecordLiteralGroupKey,
            IsProvenFreshCallFunnelArm);
    }

    private static string? RecordLiteralGroupKey(Expr arm)
        => arm is Expr.RecordLit record ? record.TypeName : null;

    private bool ProducesFreshRuntimeManageableAdtCore(Expr body)
    {
        var terminals = new List<Expr>();
        CollectFreshEscapeTerminals(body, terminals);
        return AnyArmConsistentlyFresh(
            terminals,
            IsFreshRuntimeManageableAdtExpression,
            AdtConstructorGroupKey,
            IsProvenFreshCallFunnelArm);
    }

    // The reconciliation group key for an ADT terminal arm: the parent type name of the constructor it
    // directly applies, or null when the arm does not directly construct anything at this position (a
    // bare Var, a projected field, or a call). AnyArmConsistentlyFresh treats every null-keyed arm as
    // conflicting with a fresh sibling UNLESS it is also a self-recursive tail funnel
    // (IsSelfRecursiveTailFunnelArm) -- a plain passthrough of an existing value is not exempt.
    private string? AdtConstructorGroupKey(Expr arm)
        => IsTopCellFreshAdtConstruction(arm, out ConstructorSymbol? constructor, out _, out _)
            && constructor is not null
                ? constructor.ParentType
                : null;

    private (int Temp, TypeRef Type) LowerEscapingRuntimeManagedResult(
        Expr body,
        bool runtimeManagedString,
        bool runtimeManagedAdt,
        bool runtimeManagedList,
        bool runtimeManagedBytes,
        bool runtimeManagedBigInt,
        bool runtimeManagedTuple,
        bool runtimeManagedRecord,
        bool runtimeManagedClosure,
        LoweredValueRequest request)
    {
        request = request
            .AddRuntime(runtimeManagedString, LoweredValueRuntimeRepresentation.String)
            .AddRuntime(runtimeManagedBytes, LoweredValueRuntimeRepresentation.Bytes)
            .AddRuntime(runtimeManagedBigInt, LoweredValueRuntimeRepresentation.BigInt)
            .AddRuntime(runtimeManagedList, LoweredValueRuntimeRepresentation.List)
            .AddRuntime(runtimeManagedAdt, LoweredValueRuntimeRepresentation.Adt)
            .AddRuntime(runtimeManagedRecord, LoweredValueRuntimeRepresentation.Record)
            .AddRuntime(runtimeManagedClosure, LoweredValueRuntimeRepresentation.Closure)
            .AddRuntime(
                runtimeManagedTuple
                    || runtimeManagedAdt
                    || runtimeManagedList
                    || runtimeManagedRecord,
                LoweredValueRuntimeRepresentation.Tuple);
        // A tuple nested inside an escaping ADT/list/record (e.g. `Ok((acc, tail))` from a JSON
        // parser) carries the same dangling-string hazard as a directly-returned tuple: its string
        // fields live in the callee's arena and the next call overwrites them. The enclosing composite
        // is RC-allocated and escapes, so mark tuples runtime-managed too, letting LowerTupleLit
        // materialize (copy out) their string fields. Restricted to string-field materialization —
        // a scalar tuple still stays arena (see IsRuntimeManageableTupleElement).
        return LowerExpr(body, request).AsPair();
    }

    private bool TryLowerRuntimeManagedBuiltinResultBody(
        Expr body,
        LoweredValueRequest request,
        out (int Temp, TypeRef Type) lowered)
    {
        bool scalarResult = IsRuntimeRcScalarResultProducer(body);
        bool bigIntParseResult = IsRuntimeRcBigIntParseResultProducer(body);
        bool textUnconsResult = IsRuntimeRcTextUnconsResultProducer(body);
        if (!scalarResult && !bigIntParseResult && !textUnconsResult)
        {
            lowered = default;
            return false;
        }

        request = request
            .AddRuntime(
                scalarResult,
                LoweredValueRuntimeRepresentation.ScalarAdtResult)
            .AddRuntime(
                bigIntParseResult,
                LoweredValueRuntimeRepresentation.BigIntParseResult)
            .AddRuntime(
                textUnconsResult,
                LoweredValueRuntimeRepresentation.TextUnconsResult);
        lowered = LowerExpr(body, request).AsPair();
        return true;
    }

    // Seed parameter types from the annotation (if any) before lowering the value, so operators on
    // annotated parameters resolve with the annotated numeric type instead of defaulting to Int.
    private (int Temp, TypeRef Type) LowerLetAnnotatedValue(
        Expr.Let let,
        LoweredValueRequest request,
        out IReadOnlyList<TraitConstraint> writtenRequirements)
    {
        ResolvedBindingSignature signature = ResolveBindingSignature(
            let.TypeAnnotation,
            let.Requires,
            GetSpan(let));
        TypeRef? annotatedLetType = signature.Type;
        TypeRef? inferenceSeedType = ResolveLetInferenceSeedType(let, annotatedLetType);
        writtenRequirements = signature.Requirements;
        var savedAnnotationSeed = (_annotationParamTypes, _annotationParamCursor, _annotationTargetLambda);
        (bool usesTraitDictionary, _, TraitDictionaryFunctionInfo? traitDictionaryInfo) =
            GetLetTraitEvidence(let);
        Expr loweredValue = usesTraitDictionary
            ? TransformTraitDictionaryLetValue(
                let,
                traitDictionaryInfo!)
            : let.Value;
        if (usesTraitDictionary)
        {
            BindTraitDictionaryParameterConstraints(
                traitDictionaryInfo!,
                signature.SourceOrderedRequirements);
        }
        SeedLetAnnotationParameterTypes(
            inferenceSeedType,
            loweredValue,
            CountSourceLambdaParameters(let.Value),
            usesTraitDictionary ? traitDictionaryInfo!.Dictionaries.Count : 0);
        LoweredValueRequest valueRequest = usesTraitDictionary
            ? WithTraitDictionaryValueType(request, let.Value, inferenceSeedType, traitDictionaryInfo!)
            : ApplyInferenceSeedType(request, inferenceSeedType);
        (int valueTemp, TypeRef runtimeValueType) = usesTraitDictionary
            ? LowerExpr(loweredValue, valueRequest).AsPair()
            : LowerLetValue(let, valueRequest);
        RestoreLetRecursiveAnnotationSeed(savedAnnotationSeed);

        TypeRef valueType = runtimeValueType;
        if (usesTraitDictionary)
        {
            (valueType, annotatedLetType, writtenRequirements) = FinalizeTraitDictionaryLetValue(
                let,
                runtimeValueType,
                traitDictionaryInfo!,
                signature);
        }

        // If the user wrote a type annotation, verify it matches the inferred type.
        if (annotatedLetType is not null)
        {
            using var annotationSpan = PushDiagnosticSpan(GetSpan(let.Value));
            Unify(annotatedLetType, valueType);
        }

        return (valueTemp, valueType);
    }

    private (TypeRef ValueType, TypeRef? AnnotatedType, IReadOnlyList<TraitConstraint> Requirements)
        FinalizeTraitDictionaryLetValue(
            Expr.Let binding,
            TypeRef runtimeValueType,
            TraitDictionaryFunctionInfo info,
            ResolvedBindingSignature stableSignature)
    {
        TypeRef cursor = runtimeValueType;
        foreach (TraitDictionaryShape _ in info.Dictionaries)
        {
            cursor = Prune(cursor);
            if (cursor is not TypeRef.TFun hiddenParameter)
            {
                ReportDiagnostic(
                    GetSpan(binding.Value),
                    $"Internal trait evidence elaboration for '{binding.Name}' did not produce a hidden dictionary parameter.",
                    InvalidTraitDeclarationCode);
                cursor = new TypeRef.TNever();
                break;
            }
            cursor = hiddenParameter.Ret;
        }
        if (stableSignature.Type is not null)
        {
            Unify(stableSignature.Type, cursor);
        }
        return (
            stableSignature.Type ?? Prune(cursor),
            stableSignature.Type,
            stableSignature.Requirements);
    }

    private TypeRef? ResolveLetInferenceSeedType(Expr.Let binding, TypeRef? annotatedType) =>
        annotatedType ?? ResolveInferredTraitBindingTypeHint(binding.Name, binding.Value);

    private static LoweredValueRequest ApplyInferenceSeedType(
        LoweredValueRequest request,
        TypeRef? inferenceSeedType) =>
        inferenceSeedType is null ? request : request.WithExpectedType(inferenceSeedType);

    private void SeedLetAnnotationParameterTypes(
        TypeRef? annotatedType,
        Expr value,
        int sourceParameterCount,
        int hiddenParameterCount)
    {
        Expr.Lambda? lambda = FindInnermostLambdaUnderLets(value);
        if (annotatedType is null || lambda is null)
        {
            return;
        }

        _annotationParamTypes = Enumerable.Range(0, hiddenParameterCount)
            .Select(_ => NewTypeVar())
            .Concat(PeelAnnotationParamTypes(annotatedType, sourceParameterCount))
            .ToArray();
        _annotationParamCursor = 0;
        _annotationTargetLambda = lambda;
    }

    private Expr TransformTraitDictionaryLetValue(
        Expr.Let let,
        TraitDictionaryFunctionInfo info)
    {
        Expr Transform(Expr value) => TransformTraitDictionaryValue(
            value,
            info,
            threadDictionaryFunctions: true);

        if (let.Value is not Expr.Call)
        {
            return Transform(let.Value);
        }

        List<Expr> arguments = [];
        Expr root = CollectCallArgs(let.Value, arguments);
        if (ResolveSpecializableCalleeName(root) is not { } callee
            || !TryGetTraitDictionaryInfo(callee, Lookup(callee), out _)
            || TryGetKnownBindingType(Lookup(callee)) is not { } calleeType
            || NthCurriedArgType(calleeType, arguments.Count) is null)
        {
            return Transform(let.Value);
        }

        // The hidden dictionary is supplied at each use. Evaluate the source arguments
        // when the partial is bound and capture their values in that dictionary closure.
        string CaptureName(int index) =>
            $"$partial{info.SourceOffset}_{index}";
        Expr application = root;
        for (int index = 0; index < arguments.Count; index++)
        {
            Expr read = new Expr.Var(CaptureName(index));
            AstSpans.Set(read, AstSpans.GetOrDefault(arguments[index]));
            application = new Expr.Call(application, read);
            AstSpans.Set(application, AstSpans.GetOrDefault(let.Value));
        }
        Expr closure = Transform(application);
        for (int index = arguments.Count - 1; index >= 0; index--)
        {
            closure = new Expr.Let(CaptureName(index), arguments[index], closure);
            AstSpans.Set(closure, AstSpans.GetOrDefault(let.Value));
        }
        return closure;
    }

    private (int Temp, TypeRef Type) LowerLetValue(
        Expr.Let let,
        LoweredValueRequest request)
    {
        // A coroutine body's stack frame does not survive its own suspension: the coroutine returns to
        // the scheduler and is re-entered later on a fresh frame. A closure or ADT that only ever
        // appears as a direct callee or scrutinee still cannot live on that stack, because the use may
        // sit after an await. Both stay region-backed inside a coroutine.
        var stackAllocateClosure = !_collectInferredTraitElaboration
            && !_inCoroutineBody
            && let.Value is Expr.Lambda
            && UsesLetNameOnlyAsDirectCallee(let);
        if (stackAllocateClosure && let.Value is Expr.Lambda lambda)
        {
            return LowerLambda(lambda, stackAllocateClosure: true);
        }

        var stackAllocateAdt = !_inCoroutineBody
            && IsConstructorExpression(let.Value)
            && IsImmediateSingleArmAdtDestructuringMatch(let.Name, let.Body);
        if (stackAllocateAdt && TryLowerConstructorExpression(let.Value, stackAllocate: true, out var loweredAdt))
        {
            return loweredAdt;
        }

        request = LoopSuccessorLetRequest(let, request);
        TcoContext? outerSuccessorLetLoop = _arenaSuccessorLetLoop;
        TcoContext? outerKeptSuccessorLetLoop = _arenaKeptSuccessorLetLoop;
        if (IsArenaLoopSuccessorLet(let))
        {
            _arenaSuccessorLetLoop = _tcoCtx;
            _arenaKeptSuccessorLetLoop = _tcoCtx is { } loop && SelfCallOrdinalPassing(let.Body, let.Name, loop.SelfName) is null
                ? loop
                : null;
        }

        Expr? outerSuccessorJoin = EnterArenaSuccessorLetJoin(let);
        (TcoContext Loop, int Index)? outerArgumentPosition = _backEdgeArgumentPosition;
        bool lateCopiedLetCell = EnterLateCopiedSuccessorLetCell(let);

        try
        {
            return TryLowerRuntimeManagedLetValue(let, request, out (int Temp, TypeRef Type) lowered)
                ? lowered
                : LowerRemainingLetValue(let, request);
        }
        finally
        {
            _arenaSuccessorLetLoop = outerSuccessorLetLoop;
            _arenaKeptSuccessorLetLoop = outerKeptSuccessorLetLoop;
            _arenaSuccessorJoin = outerSuccessorJoin;
            if (lateCopiedLetCell)
            {
                _backEdgeLateCopiedCells.Remove(let.Value);
                _backEdgeArgumentPosition = outerArgumentPosition;
            }
        }
    }

    // A `let` bound to a cons cell that the self-call in tail position of its body passes, once, to a
    // list parameter on the reference-counted heap (`let afterNode = (key :: value) :: afterLeft in
    // walk(afterNode)(right)`): the back edge copies the cell as it copies a cell written in the
    // argument itself, so the duplicates its construction takes of its head and tail are released
    // after that copy. Left in the arena cell, they were never released.
    private bool EnterLateCopiedSuccessorLetCell(Expr.Let let)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_LATECOPIEDLETCELL") is not null
            || !CopiedCellBorrowsEnabled
            || let.Value is not Expr.Cons
            || _tcoCtx is not { } tco
            || TailSelfCallOrdinalPassing(let.Body, let.Name, tco.SelfName) is not int ordinal
            || ordinal >= tco.ParamSlots.Count
            || !tco.IsRuntimeManagedSlot(tco.ParamSlots[ordinal])
            || MaxPathOccurrences(let.Name, let.Body) != 1)
        {
            return false;
        }

        _backEdgeArgumentPosition = (tco, ordinal);
        _backEdgeLateCopiedCells.Add(let.Value);
        AddLateCopiedInnerListCells(tco, ordinal);
        return true;
    }

    // The inner cells of a late-copied successor of a list of lists of copy-type values (`(key ::
    // value) :: rest`): the back edge copies an arena inner list with its outer cell and shares its
    // reference-counted suffix with a reference of its own, so the duplicate an inner cell takes of
    // its tail is released after the copy, as an outer cell's are.
    private void AddLateCopiedInnerListCells(TcoContext tco, int index)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_LATECOPIEDINNERCELL") is not null
            || !tco.ParamTypes.TryGetValue(index, out TypeRef? type)
            || Prune(type) is not TypeRef.TList { Element: var element }
            || Prune(element) is not TypeRef.TList { Element: var innerElement }
            || !CanArenaReset(Prune(innerElement)))
        {
            return;
        }

        foreach (Expr cell in _backEdgeLateCopiedCells.ToArray())
        {
            if (cell is Expr.Cons { Head: Expr.Cons inner } && GrownConsChainTail(inner) is Expr.Var)
            {
                for (Expr link = inner; link is Expr.Cons innerCell; link = innerCell.Tail)
                {
                    _backEdgeLateCopiedCells.Add(innerCell);
                }
            }
        }
    }

    // The loop whose arena successor keeps the value of the `let` being lowered through a later
    // binding (a join's arm, a cell's head or tail) rather than as the binding the self-call passes.
    private TcoContext? _arenaKeptSuccessorLetLoop;

    // A binding's owned value an aggregate built for such a successor stores: the arena keeps the
    // successor until the loop ends while the binding is released at the back edge, and no back edge
    // copy reads the aggregate. The aggregate takes an arena copy, which lives as long as the
    // successor, instead of a retain nothing would release.
    private bool StoresArenaCopyForKeptSuccessor(TypeRef type)
    {
        TypeRef pruned = Prune(type);
        return _arenaKeptSuccessorLetLoop is { } loop
            && ReferenceEquals(loop, _tcoCtx)
            && GeneralRcEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_KEPTSUCCESSORARENACOPY") is null
            && !CanArenaReset(pruned)
            && pruned is not TypeRef.TFun
            && !ContainsUnresolvedLayoutType(pruned, [])
            && IsGeneralRcAdmissible(pruned);
    }

    // A binding the loop's self-call passes on becomes the next iteration's parameter exactly like
    // an argument written in place: it escapes every binding scope of this iteration, so an
    // aggregate it builds retains the owned children it stores, whose owners are still released at
    // the back edge. A parameter on the reference-counted heap needs none of it: its back edge
    // copies the successor with references of its own before those owners are released.
    private LoweredValueRequest LoopSuccessorLetRequest(Expr.Let let, LoweredValueRequest request)
        => IsArenaLoopSuccessorLet(let) ? request with { TransfersRuntimeManagedChildren = true } : request;

    private bool IsArenaLoopSuccessorLet(Expr.Let let)
        => _tcoCtx is { } tco
            && Environment.GetEnvironmentVariable("GRC_NO_LETSUCCESSOR") is null
            && (SelfCallOrdinalPassing(let.Body, let.Name, tco.SelfName)
                ?? KeepingLetOrdinalPassing(let.Body, let.Name, tco.SelfName, KeptSuccessorLetHops)) is { } ordinal
            && ordinal < tco.ParamSlots.Count
            && !tco.IsRuntimeManagedSlot(tco.ParamSlots[ordinal]);

    // How many bindings a value may pass through on its way into a loop's successor (`let w =
    // Rec(...) in let acc2 = w :: acc in let next = if c then acc2 else acc2 in go(next)`).
    private const int KeptSuccessorLetHops = 6;

    // The position at which a self-call passes on a later binding whose value keeps the name (as a
    // join's arm, a cell's head or tail, a constructor's or tuple's field), directly or through
    // further such bindings: the name's value becomes part of the successor exactly like a binding
    // the self-call passes itself. Only the bindings on the body's path to its result are followed.
    private int? KeepingLetOrdinalPassing(Expr expression, string name, string selfName, int hops)
    {
        if (hops <= 0 || Environment.GetEnvironmentVariable("GRC_NO_KEPTLETSUCCESSOR") is not null)
        {
            return null;
        }

        switch (expression)
        {
            case Expr.Let let:
                if (!string.Equals(let.Name, name, StringComparison.Ordinal)
                    && ValueKeepsName(let.Value, name)
                    && (SelfCallOrdinalPassing(let.Body, let.Name, selfName)
                        ?? KeepingLetOrdinalPassing(let.Body, let.Name, selfName, hops - 1)) is int found)
                {
                    return found;
                }

                return string.Equals(let.Name, name, StringComparison.Ordinal)
                    ? null
                    : KeepingLetOrdinalPassing(let.Body, name, selfName, hops);
            case Expr.If iff:
                return KeepingLetOrdinalPassing(iff.Then, name, selfName, hops)
                    ?? KeepingLetOrdinalPassing(iff.Else, name, selfName, hops);
            case Expr.Match match:
                foreach (MatchCase matchCase in match.Cases)
                {
                    if (KeepingLetOrdinalPassing(matchCase.Body, name, selfName, hops) is int inArm)
                    {
                        return inArm;
                    }
                }

                return null;
            default:
                return null;
        }
    }

    // Whether the value of the expression may hold the named binding's value itself: it is the
    // result of a join arm, or stored in a cell, tuple, list or constructor built there.
    private bool ValueKeepsName(Expr expression, string name)
    {
        switch (expression)
        {
            case Expr.Var variable:
                return string.Equals(variable.Name, name, StringComparison.Ordinal);
            case Expr.Let let:
                return !string.Equals(let.Name, name, StringComparison.Ordinal) && ValueKeepsName(let.Body, name);
            case Expr.If iff:
                return ValueKeepsName(iff.Then, name) || ValueKeepsName(iff.Else, name);
            case Expr.Match match:
                return match.Cases.Any(matchCase => ValueKeepsName(matchCase.Body, name));
            case Expr.Cons cons:
                return ValueKeepsName(cons.Head, name) || ValueKeepsName(cons.Tail, name);
            case Expr.TupleLit tuple:
                return tuple.Elements.Any(element => ValueKeepsName(element, name));
            case Expr.ListLit list:
                return list.Elements.Any(element => ValueKeepsName(element, name));
            case Expr.RecordUpdate update:
                return ValueKeepsName(update.Target, name) || update.Updates.Any(field => ValueKeepsName(field.Value, name));
            default:
                return TryDescribeConstructorExpression(expression, out _, out List<Expr>? arguments, out _)
                    && arguments is not null
                    && arguments.Exists(argument => ValueKeepsName(argument, name));
        }
    }

    // The loop whose arena successor a `let` value being lowered becomes: its back edge balances the
    // retains the cells it builds hold.
    private TcoContext? _arenaSuccessorLetLoop;

    // The position at which a self-call in the expression passes the name, or null.
    private static int? SelfCallOrdinalPassing(Expr expression, string name, string selfName)
    {
        if (expression is Expr.Call { Arg: Expr.Var argument } call
            && string.Equals(argument.Name, name, StringComparison.Ordinal)
            && SelfCallArgumentOrdinal(call, selfName) is { } ordinal)
        {
            return ordinal;
        }

        foreach (Expr child in EnumerateChildren(expression))
        {
            if (SelfCallOrdinalPassing(child, name, selfName) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private static int? SelfCallArgumentOrdinal(Expr.Call call, string selfName)
    {
        int ordinal = 0;
        Expr root = call.Func;
        while (root is Expr.Call inner)
        {
            root = inner.Func;
            ordinal++;
        }

        return root is Expr.Var variable && string.Equals(variable.Name, selfName, StringComparison.Ordinal)
            ? ordinal
            : null;
    }

    private bool TryLowerRuntimeManagedLetValue(
        Expr.Let let,
        LoweredValueRequest request,
        out (int Temp, TypeRef Type) lowered)
    {
        return TryLowerRuntimeRcStringLet(let, request, out lowered)
            || TryLowerRuntimeRcBuiltinResultLet(let, request, out lowered)
            || TryLowerRuntimeRcBytesLet(let, request, out lowered)
            || TryLowerRuntimeRcRecordLet(let, request, out lowered)
            || TryLowerRuntimeRcTupleLet(let, request, out lowered)
            || TryLowerRuntimeRcListLet(let, request, out lowered)
            || TryLowerRuntimeRcAdtLet(let, request, out lowered);
    }

    private bool TryLowerRuntimeRcStringLet(
        Expr.Let let,
        LoweredValueRequest request,
        out (int Temp, TypeRef Type) lowered)
    {
        bool directEscape = IsDirectBindingResult(let.Body, let.Name);
        if (!IsRuntimeRcStringProducer(let.Value)
            || (!IsImmediateRuntimeStringUse(let.Body, let.Name) && !directEscape))
        {
            lowered = default;
            return false;
        }
        if ((IsImmediateRuntimeClosureCaptureUse(let.Body, let.Name) || directEscape)
            && !IsRuntimeRcClosureCaptureSafeStringProducer(let.Value))
        {
            lowered = default;
            return false;
        }

        lowered = LowerExpr(
            let.Value,
            request.AddRuntime(
                condition: true,
                LoweredValueRuntimeRepresentation.String)).AsPair();
        return true;
    }

    private static bool IsDirectBindingResult(Expr body, string bindingName)
    {
        return body is Expr.Var variable
            && string.Equals(variable.Name, bindingName, StringComparison.Ordinal);
    }

    private static bool IsTailForwardedBindingResult(Expr body, string bindingName)
    {
        return IsTailForwardedBindingResult(body, new HashSet<string>(StringComparer.Ordinal) { bindingName });
    }

    /// <summary>
    /// Whether the chain in tail position hands <paramref name="forwarded"/>'s value out of its scope,
    /// so the scope must not release it. The intervening values may borrow it (for example
    /// <c>spawn(async(shared))</c>) without turning the final <c>in shared</c> into a new owner.
    /// A binding whose value is just one of these names aliases the same reference, so returning the
    /// alias still returns this value: <c>let a = … in let b = a in b</c> forwards <c>a</c>. Missing that
    /// released the value at the chain's exit while the result still pointed at it. Stop at a rebinding,
    /// so lexical shadowing cannot transfer the outer value by source name.
    /// </summary>
    private static bool IsTailForwardedBindingResult(Expr body, IReadOnlySet<string> forwarded)
    {
        return body switch
        {
            Expr.Var variable => forwarded.Contains(variable.Name),
            Expr.Let nested when !forwarded.Contains(nested.Name) =>
                IsTailForwardedBindingResult(nested.Body, WithAliasOf(nested.Name, nested.Value, forwarded)),
            Expr.LetRecursive nested when !forwarded.Contains(nested.Name) =>
                IsTailForwardedBindingResult(nested.Body, WithAliasOf(nested.Name, nested.Value, forwarded)),
            _ => false,
        };

        static IReadOnlySet<string> WithAliasOf(string name, Expr value, IReadOnlySet<string> forwarded)
            => value is Expr.Var source && forwarded.Contains(source.Name)
                ? new HashSet<string>(forwarded, StringComparer.Ordinal) { name }
                : forwarded;
    }

    private bool TryLowerRuntimeRcBytesLet(
        Expr.Let let,
        LoweredValueRequest request,
        out (int Temp, TypeRef Type) lowered)
    {
        bool directEscape = IsDirectBindingResult(let.Body, let.Name);
        if (!IsRuntimeRcBytesProducer(let.Value)
            || (!IsImmediateRuntimeBytesUse(let.Body, let.Name) && !directEscape))
        {
            lowered = default;
            return false;
        }
        if ((IsImmediateRuntimeClosureCaptureUse(let.Body, let.Name) || directEscape)
            && !IsRuntimeRcClosureCaptureSafeBytesProducer(let.Value))
        {
            lowered = default;
            return false;
        }

        lowered = LowerExpr(
            let.Value,
            request.AddRuntime(
                condition: true,
                LoweredValueRuntimeRepresentation.Bytes)).AsPair();
        return true;
    }

    private bool TryLowerRuntimeRcBuiltinResultLet(
        Expr.Let let,
        LoweredValueRequest request,
        out (int Temp, TypeRef Type) lowered)
    {
        return TryLowerRuntimeRcScalarResultLet(let, request, out lowered)
            || TryLowerRuntimeRcBigIntParseResultLet(let, request, out lowered)
            || TryLowerRuntimeRcTextUnconsResultLet(let, request, out lowered);
    }

    private bool TryLowerRuntimeRcScalarResultLet(
        Expr.Let let,
        LoweredValueRequest request,
        out (int Temp, TypeRef Type) lowered)
    {
        if (!IsRuntimeRcScalarResultProducer(let.Value)
            || (!IsImmediateAdtMatchUse(let.Name, let.Body)
                && !IsDirectBindingResult(let.Body, let.Name)))
        {
            lowered = default;
            return false;
        }

        lowered = LowerExpr(
            let.Value,
            request.AddRuntime(
                condition: true,
                LoweredValueRuntimeRepresentation.ScalarAdtResult)).AsPair();
        return true;
    }

    private bool IsRuntimeRcScalarResultProducer(Expr expression)
    {
        if (expression is not Expr.Call(Expr.QualifiedVar qualified, _))
        {
            return false;
        }

        string module = ResolveModuleAlias(qualified.Module);
        return string.Equals(module, "Ashes.Text", StringComparison.Ordinal)
                && string.Equals(qualified.Name, "parseInt", StringComparison.Ordinal)
            || string.Equals(module, "Ashes.Number.BigInt", StringComparison.Ordinal)
                && string.Equals(qualified.Name, "toInt", StringComparison.Ordinal);
    }

    private bool TryLowerRuntimeRcBigIntParseResultLet(
        Expr.Let let,
        LoweredValueRequest request,
        out (int Temp, TypeRef Type) lowered)
    {
        if (!IsRuntimeRcBigIntParseResultProducer(let.Value)
            || (!IsImmediateRuntimeBigIntParseMatchUse(let.Name, let.Body)
                && !IsDirectBindingResult(let.Body, let.Name)))
        {
            lowered = default;
            return false;
        }

        lowered = LowerExpr(
            let.Value,
            request.AddRuntime(
                condition: true,
                LoweredValueRuntimeRepresentation.BigIntParseResult)).AsPair();
        return true;
    }

    private bool IsRuntimeRcBigIntParseResultProducer(Expr expression)
    {
        return expression is Expr.Call(Expr.QualifiedVar qualified, _)
            && string.Equals(ResolveModuleAlias(qualified.Module), "Ashes.Text", StringComparison.Ordinal)
            && string.Equals(qualified.Name, "parseBigInt", StringComparison.Ordinal);
    }

    private bool IsImmediateRuntimeBigIntParseMatchUse(string bindingName, Expr body)
    {
        if (!IsImmediateAdtMatchUse(bindingName, body)
            || body is not Expr.Match(_, IReadOnlyList<MatchCase> cases, _))
        {
            return false;
        }

        bool sawOk = false;
        bool sawError = false;
        foreach (MatchCase matchCase in cases)
        {
            if (matchCase.Guard is not null
                || matchCase.Pattern is not Pattern.Constructor constructor
                || constructor.Patterns.Count != 1)
            {
                return false;
            }

            if (string.Equals(constructor.Name, "Ok", StringComparison.Ordinal)
                && constructor.Patterns[0] is Pattern.Var okBinding)
            {
                sawOk = IsDirectBigIntCompareUse(matchCase.Body, okBinding.Name);
                if (!sawOk)
                {
                    return false;
                }
            }
            else if (string.Equals(constructor.Name, "Error", StringComparison.Ordinal))
            {
                sawError = matchCase.Body is Expr.IntLit;
                if (!sawError)
                {
                    return false;
                }
            }
            else
            {
                return false;
            }
        }

        return sawOk && sawError;
    }

    private bool IsDirectBigIntCompareUse(Expr expression, string bindingName)
    {
        if (expression is not Expr.Call(
                Expr.Call(Expr.QualifiedVar qualified, Expr left),
                Expr right)
            || !string.Equals(ResolveModuleAlias(qualified.Module), "Ashes.Number.BigInt", StringComparison.Ordinal)
            || !string.Equals(qualified.Name, "compare", StringComparison.Ordinal))
        {
            return false;
        }

        return left is Expr.Var leftVariable
                && string.Equals(leftVariable.Name, bindingName, StringComparison.Ordinal)
            || right is Expr.Var rightVariable
                && string.Equals(rightVariable.Name, bindingName, StringComparison.Ordinal);
    }

    private bool TryLowerRuntimeRcTextUnconsResultLet(
        Expr.Let let,
        LoweredValueRequest request,
        out (int Temp, TypeRef Type) lowered)
    {
        if (!IsRuntimeRcTextUnconsResultProducer(let.Value)
            || (!IsImmediateRuntimeTextUnconsMatchUse(let.Name, let.Body)
                && !IsDirectBindingResult(let.Body, let.Name)))
        {
            lowered = default;
            return false;
        }

        lowered = LowerExpr(
            let.Value,
            request.AddRuntime(
                condition: true,
                LoweredValueRuntimeRepresentation.TextUnconsResult)).AsPair();
        return true;
    }

    private bool IsRuntimeRcTextUnconsResultProducer(Expr expression)
    {
        return expression is Expr.Call(Expr.QualifiedVar qualified, _)
            && string.Equals(ResolveModuleAlias(qualified.Module), "Ashes.Text", StringComparison.Ordinal)
            && string.Equals(qualified.Name, "uncons", StringComparison.Ordinal);
    }

    private bool IsImmediateRuntimeTextUnconsMatchUse(string bindingName, Expr body)
    {
        if (!IsImmediateAdtMatchUse(bindingName, body)
            || body is not Expr.Match(_, var cases, _))
        {
            return false;
        }

        bool sawNone = false;
        bool sawSome = false;
        foreach (MatchCase matchCase in cases)
        {
            if (matchCase.Guard is not null)
            {
                return false;
            }

            if (matchCase.Pattern is Pattern.Var none
                && string.Equals(none.Name, "None", StringComparison.Ordinal))
            {
                sawNone = matchCase.Body is Expr.IntLit;
                if (!sawNone)
                {
                    return false;
                }
            }
            else if (matchCase.Pattern is Pattern.Constructor constructor
                && string.Equals(constructor.Name, "Some", StringComparison.Ordinal)
                && constructor.Patterns is [Pattern.Tuple { Elements: [Pattern.Var head, Pattern.Var tail] }]
                && matchCase.Body is Expr.Add add
                && TryGetDirectTextLengthBinding(add.Left, out string? leftBinding)
                && TryGetDirectTextLengthBinding(add.Right, out string? rightBinding))
            {
                sawSome = string.Equals(leftBinding, head.Name, StringComparison.Ordinal)
                        && string.Equals(rightBinding, tail.Name, StringComparison.Ordinal)
                    || string.Equals(leftBinding, tail.Name, StringComparison.Ordinal)
                        && string.Equals(rightBinding, head.Name, StringComparison.Ordinal);
                if (!sawSome)
                {
                    return false;
                }
            }
            else
            {
                return false;
            }
        }

        return sawNone && sawSome;
    }

    private bool TryGetDirectTextLengthBinding(Expr expression, out string? bindingName)
    {
        if (expression is Expr.Call(Expr.QualifiedVar qualified, Expr.Var variable)
            && string.Equals(ResolveModuleAlias(qualified.Module), "Ashes.Text", StringComparison.Ordinal)
            && (string.Equals(qualified.Name, "length", StringComparison.Ordinal)
                || string.Equals(qualified.Name, "byteLength", StringComparison.Ordinal)))
        {
            bindingName = variable.Name;
            return true;
        }

        bindingName = null;
        return false;
    }

    private (int Temp, TypeRef Type) LowerRemainingLetValue(
        Expr.Let let,
        LoweredValueRequest request)
    {
        return TryLowerRuntimeRcCopyClosureLet(
                let,
                request,
                out (int Temp, TypeRef Type) loweredClosure)
            ? loweredClosure
            : TryLowerRuntimeRcBigIntLet(
                    let,
                    request,
                    out (int Temp, TypeRef Type) loweredBigInt)
                ? loweredBigInt
                : LowerExpr(let.Value, request).AsPair();
    }

    private bool TryLowerRuntimeRcCopyClosureLet(
        Expr.Let let,
        LoweredValueRequest request,
        out (int Temp, TypeRef Type) lowered)
    {
        if (_collectInferredTraitElaboration
            || !AllowsAsyncIndependentRcPlacement
            || !AllowsOrdinaryRcPlacement
            || !IsRuntimeRcCopyClosureProducer(let.Value, escapes: IsDirectBindingResult(let.Body, let.Name)))
        {
            lowered = default;
            return false;
        }

        bool directCall = UsesLetNameOnlyAsDirectCallee(let);
        bool directEscape = IsDirectBindingResult(let.Body, let.Name);
        if ((!directCall && !directEscape)
            || directEscape && !directCall && _lambdaDepth > 0
                && !ClosureCapturesRuntimeManagedHeapValue(let.Value))
        {
            lowered = default;
            return false;
        }

        lowered = LowerExpr(
            let.Value,
            request.AddRuntime(
                condition: true,
                LoweredValueRuntimeRepresentation.Closure)).AsPair();
        return true;
    }

    private bool IsRuntimeRcCopyClosureProducer(Expr expression, bool escapes = false)
    {
        return expression switch
        {
            Expr.Lambda lambda => LambdaCapturesOnlyBorrowSafeValues(lambda, escapes),
            Expr.If conditional => IsRuntimeRcCopyClosureProducer(conditional.Then, escapes)
                && IsRuntimeRcCopyClosureProducer(conditional.Else, escapes),
            _ => false,
        };
    }

    // A closure literal a runtime-managed aggregate owns as a fresh child. Its environment holds
    // the entry-normalized parameter the capture moves into it, beside inline values only, so the
    // environment lives on the reference-counted heap with a dropper releasing that parameter when
    // the closure's last reference goes; the aggregate storing the closure releases it as a child.
    private bool IsRuntimeRcOwningClosureExpression(Expr expression)
    {
        if (ClosureOwnsEscapingCaptures(expression))
        {
            return true;
        }

        if (expression is Expr.If conditional)
        {
            return IsRuntimeRcOwningClosureExpression(conditional.Then)
                && IsRuntimeRcOwningClosureExpression(conditional.Else);
        }

        if (expression is not Expr.Lambda lambda)
        {
            return false;
        }

        HashSet<string> bound = new(StringComparer.Ordinal) { lambda.ParamName };
        bool ownsNormalizedParameter = false;
        foreach (string name in FreeVars(lambda.Body, bound))
        {
            if (IsNormalizedAlwaysReturnedStringParameterRead(new Expr.Var(name)))
            {
                ownsNormalizedParameter = true;
                continue;
            }

            Binding? binding = Lookup(name);
            if (binding is not (Binding.Local or Binding.Env or Binding.Scheme or Binding.EnvScheme)
                || !CanArenaReset(Prune(binding.Type)))
            {
                return false;
            }
        }

        return ownsNormalizedParameter;
    }

    // A closure stored into a reference-counted aggregate that captures reference-counted `let` owners:
    // the aggregate outlives the owners' scope, so the closure is reference-counted and its
    // environment takes the owners over, as a closure escaping on its own does.
    private bool ClosureOwnsEscapingCaptures(Expr expression)
        => EscapingClosureOwnsCapturesEnabled
            && ClosureCapturesRuntimeManagedHeapValue(expression)
            && IsRuntimeRcCopyClosureProducer(expression, escapes: true);

    private bool ClosureCapturesRuntimeManagedHeapValue(Expr expression)
    {
        if (expression is Expr.If conditional)
        {
            return ClosureCapturesRuntimeManagedHeapValue(conditional.Then)
                || ClosureCapturesRuntimeManagedHeapValue(conditional.Else);
        }

        if (expression is not Expr.Lambda lambda)
        {
            return false;
        }

        HashSet<string> bound = new(StringComparer.Ordinal) { lambda.ParamName };
        foreach (string name in FreeVars(lambda.Body, bound))
        {
            if (LookupOwnedValue(name) is
                {
                    RuntimeManaged: true,
                    Type: TypeRef.TStr or TypeRef.TBytes or TypeRef.TBigInt or TypeRef.TList
                        or TypeRef.TTuple or TypeRef.TNamedType,
                })
            {
                return true;
            }
        }

        return false;
    }

    private bool ClosureCapturesOnlyRuntimeManagedOrCopyValues(Expr expression)
    {
        if (expression is Expr.If conditional)
        {
            return ClosureCapturesOnlyRuntimeManagedOrCopyValues(conditional.Then)
                && ClosureCapturesOnlyRuntimeManagedOrCopyValues(conditional.Else);
        }

        if (expression is not Expr.Lambda lambda)
        {
            return false;
        }

        HashSet<string> bound = new(StringComparer.Ordinal) { lambda.ParamName };
        foreach (string name in FreeVars(lambda.Body, bound))
        {
            OwnershipInfo? owned = LookupOwnedValue(name);
            if (owned is null)
            {
                continue;
            }

            if (owned.IsResource || owned.IsResourceBearing
                || IsFunctionOwnership(owned)
                || !owned.RuntimeManaged && owned.Type is not null && !CanArenaReset(owned.Type))
            {
                return false;
            }
        }

        return true;
    }

    // A closure that escapes the scope of a reference-counted owner it captures (the result of its
    // function or let chain, or a post an operation arm stores) is made reference-counted so its
    // environment takes the owner over, whatever its body returns: an arena closure would keep a
    // borrow the owner's release frees before the closure runs.
    private bool LambdaCapturesOnlyBorrowSafeValues(Expr.Lambda lambda, bool escapes = false)
    {
        HashSet<string> bound = new(StringComparer.Ordinal) { lambda.ParamName };
        HashSet<string> free = FreeVars(lambda.Body, bound);
        bool capturesOwnedValue = false;
        bool capturesOnlyRuntimeManagedOwners = true;
        foreach (string name in free)
        {
            OwnershipInfo? owned = LookupOwnedValue(name);
            if (owned is null)
            {
                continue;
            }

            if (owned.IsResource
                || owned.IsResourceBearing
                || IsFunctionOwnership(owned))
            {
                return false;
            }
            if (owned.RuntimeManaged
                && owned.Type is not TypeRef.TStr
                && owned.Type is not TypeRef.TBytes
                && owned.Type is not TypeRef.TBigInt
                && owned.Type is not TypeRef.TList
                && owned.Type is not TypeRef.TTuple
                && owned.Type is not TypeRef.TNamedType)
            {
                return false;
            }
            capturesOwnedValue = true;
            capturesOnlyRuntimeManagedOwners &= owned.RuntimeManaged
                || owned.Type is { } ownedType && CanRuntimeNormalizeClosureCapture(ownedType);
        }

        return !capturesOwnedValue
            || IsKnownCopyClosureResult(lambda.Body)
            || escapes && capturesOnlyRuntimeManagedOwners && EscapingClosureOwnsCapturesEnabled;
    }

    private static bool EscapingClosureOwnsCapturesEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ESCAPINGCLOSUREOWNS") is null;

    // An arena-owned capture of a reference-counted closure: the arena it lives in is reclaimed
    // before the closure runs, so the environment holds a reference-counted copy its dropper
    // releases. Null for a capture the closure borrows or takes over as it is.
    private int NormalizeLambdaCapture(Expr.Lambda lambda, string capture, int captureTemp, TypeRef captureType, LoweredValueRequest request)
    {
        int storedTemp = NormalizeArenaCapture(lambda, capture, captureTemp, request);
        return _viewCopyingClosures.Contains(lambda)
            ? CopyViewCapture(lambda, capture, captureTemp, storedTemp, captureType, request)
            : storedTemp;
    }

    private int NormalizeArenaCapture(Expr.Lambda lambda, string capture, int captureTemp, LoweredValueRequest request)
    {
        if (TakesOverMovedCapture(capture, request) && LookupOwnedValue(capture) is { } movedOwner)
        {
            // The owner stays live while this closure's body lowers, so the body borrows it as
            // the first closure's did; the capture classification moves it again afterwards.
            movedOwner.ReleaseKind = ResourceReleaseKind.None;
            int retainedTemp = NewTemp();
            Emit(new IrInst.RcDup(retainedTemp, captureTemp, RuntimeManaged: true));
            return retainedTemp;
        }

        if (NormalizedArenaCaptureType(capture, request) is { } arenaCaptureType)
        {
            return EmitRuntimeManagedTcoDeepCopy(captureTemp, arenaCaptureType);
        }

        return _arenaElementClosures.Contains(lambda)
            && !request.EmitsRuntime(LoweredValueRuntimeRepresentation.Closure)
            && LookupOwnedValue(capture) is { RuntimeManaged: true, Type: { } ownedType }
                ? EmitDeepCopy(captureTemp, Prune(ownedType))
                : captureTemp;
    }

    // An owner an earlier reference-counted closure already took over: this closure's dropper
    // releases its capture too, so its environment holds a reference of its own.
    private bool TakesOverMovedCapture(string capture, LoweredValueRequest request)
        => EscapingClosureOwnsCapturesEnabled
            && request.EmitsRuntime(LoweredValueRuntimeRepresentation.Closure)
            && LookupOwnedValue(capture) is { RuntimeManaged: true, CapturedByClosure: true, ReleaseKind: ResourceReleaseKind.Moved, IsResource: false, IsResourceBearing: false };

    // Closures stored into an arena aggregate that escapes the scope of a reference-counted `let`
    // owner they capture. The arena aggregate cannot release a reference-counted closure, so each
    // such closure stays in the arena and its environment holds an arena copy of the owner, which
    // lives as long as the aggregate does.
    private readonly HashSet<Expr.Lambda> _arenaElementClosures = new(ReferenceEqualityComparer.Instance);

    private LoweredValue LowerArenaAggregateElement(Expr element, LoweredValueRequest request, bool escapingArenaParent)
    {
        List<Expr.Lambda> closures = [];
        if (escapingArenaParent)
        {
            CollectArenaElementClosures(element, closures);
        }

        // A tuple holding such a closure stays in the arena with its parent: a reference-counted
        // tuple there would be released by nothing.
        if (closures.Count > 0 && element is Expr.TupleLit)
        {
            request = request with
            {
                RuntimeRepresentation = request.RuntimeRepresentation & ~LoweredValueRuntimeRepresentation.Tuple,
            };
        }

        foreach (Expr.Lambda closure in closures)
        {
            _arenaElementClosures.Add(closure);
        }

        try
        {
            return LowerExpr(element, request);
        }
        finally
        {
            foreach (Expr.Lambda closure in closures)
            {
                _arenaElementClosures.Remove(closure);
            }
        }
    }

    private void CollectArenaElementClosures(Expr element, List<Expr.Lambda> closures)
    {
        if (element is Expr.TupleLit tuple)
        {
            foreach (Expr child in tuple.Elements)
            {
                CollectArenaElementClosures(child, closures);
            }
        }
        else if (ClosureOwnsEscapingCaptures(element))
        {
            CollectTerminalLambdas(element, closures);
        }
    }

    private static void CollectTerminalLambdas(Expr expression, List<Expr.Lambda> lambdas)
    {
        if (expression is Expr.If conditional)
        {
            CollectTerminalLambdas(conditional.Then, lambdas);
            CollectTerminalLambdas(conditional.Else, lambdas);
        }
        else if (expression is Expr.Lambda lambda)
        {
            lambdas.Add(lambda);
        }
    }

    private TypeRef? NormalizedArenaCaptureType(string capture, LoweredValueRequest request)
    {
        if (!EscapingClosureOwnsCapturesEnabled
            || !request.EmitsRuntime(LoweredValueRuntimeRepresentation.Closure)
            || LookupOwnedValue(capture) is not { RuntimeManaged: false, IsResource: false, IsResourceBearing: false, Type: { } type })
        {
            return null;
        }

        TypeRef captureType = Prune(type);
        return !CanArenaReset(captureType) && CanRuntimeNormalizeClosureCapture(captureType) ? captureType : null;
    }

    private bool IsKnownCopyClosureResult(Expr expression)
    {
        if (expression is Expr.IntLit or Expr.UIntLit or Expr.FloatLit or Expr.BoolLit)
        {
            return true;
        }

        if (expression is Expr.Match match)
        {
            return match.Cases.All(matchCase => IsKnownCopyClosureResult(matchCase.Body));
        }

        if (expression is Expr.Call(Expr.QualifiedVar qualified, _))
        {
            string module = ResolveModuleAlias(qualified.Module);
            return string.Equals(module, "Ashes.Text", StringComparison.Ordinal)
                    && (string.Equals(qualified.Name, "length", StringComparison.Ordinal)
                        || string.Equals(qualified.Name, "byteLength", StringComparison.Ordinal))
                || string.Equals(module, "Ashes.Byte", StringComparison.Ordinal)
                    && string.Equals(qualified.Name, "length", StringComparison.Ordinal)
                || string.Equals(module, "Ashes.Collection.List", StringComparison.Ordinal)
                    && string.Equals(qualified.Name, "length", StringComparison.Ordinal);
        }

        return expression is Expr.Call(
                Expr.Call(Expr.QualifiedVar bigInt, _),
                _)
            && string.Equals(ResolveModuleAlias(bigInt.Module), "Ashes.Number.BigInt", StringComparison.Ordinal)
            && string.Equals(bigInt.Name, "compare", StringComparison.Ordinal);
    }

    private bool TryLowerRuntimeRcBigIntLet(
        Expr.Let let,
        LoweredValueRequest request,
        out (int Temp, TypeRef Type) lowered)
    {
        bool directEscape = IsDirectBindingResult(let.Body, let.Name);
        if (!IsRuntimeRcBigIntProducer(let.Value)
            || (!IsImmediateRuntimeBigIntUse(let.Body, let.Name) && !directEscape))
        {
            lowered = default;
            return false;
        }
        if ((IsImmediateRuntimeClosureCaptureUse(let.Body, let.Name) || directEscape)
            && !IsRuntimeRcClosureCaptureSafeBigIntProducer(let.Value))
        {
            lowered = default;
            return false;
        }

        lowered = LowerExpr(
            let.Value,
            request.AddRuntime(
                condition: true,
                LoweredValueRuntimeRepresentation.BigInt)).AsPair();
        return true;
    }

    private bool TryLowerRuntimeRcRecordLet(
        Expr.Let let,
        LoweredValueRequest request,
        out (int Temp, TypeRef Type) lowered)
    {
        bool directFreshEscape = IsDirectBindingResult(let.Body, let.Name)
            && IsFreshRuntimeManageableRecordTree(let.Value);
        bool capturedFreshRecord = IsImmediateRuntimeClosureCaptureUse(let.Body, let.Name)
            && IsFreshRuntimeManageableRecordTree(let.Value);
        if (let.Value is not Expr.RecordLit
            || (!IsImmediateCopyUseOfRecord(let.Body, let.Name)
                && !IsImmediateRuntimeRecordMatchUse(let.Body, let.Name)
                && !IsRuntimeManagedRecordChildConsumedByImmediateParent(let.Name, let.Body)
                && !directFreshEscape
                && !capturedFreshRecord))
        {
            lowered = default;
            return false;
        }

        TryCollectRuntimeRcRecordChildBindings(let.Value, let.Body, out Dictionary<string, bool>? childBindings);
        LoweredValueRequest representationRequest = request
            .AddRuntime(
                condition: true,
                LoweredValueRuntimeRepresentation.Record)
            .WithRuntimeAdtContext(childBindings);
        lowered = LowerExpr(let.Value, representationRequest).AsPair();
        return true;
    }

    private bool TryLowerRuntimeRcTupleLet(
        Expr.Let let,
        LoweredValueRequest request,
        out (int Temp, TypeRef Type) lowered)
    {
        if (let.Value is not Expr.TupleLit
            || (!IsDirectBindingResult(let.Body, let.Name)
                && !IsImmediateRuntimeClosureCaptureUse(let.Body, let.Name)))
        {
            lowered = default;
            return false;
        }

        lowered = LowerExpr(
            let.Value,
            request.AddRuntime(
                condition: true,
                LoweredValueRuntimeRepresentation.Tuple)).AsPair();
        return true;
    }

    private bool IsImmediateRuntimeStringUse(Expr body, string bindingName)
    {
        if (body is Expr.Call(
                Expr.QualifiedVar qualified,
                Expr.Var argument)
            && string.Equals(argument.Name, bindingName, StringComparison.Ordinal))
        {
            string module = ResolveModuleAlias(qualified.Module);
            return (string.Equals(module, "Ashes.Text", StringComparison.Ordinal)
                    && (string.Equals(qualified.Name, "length", StringComparison.Ordinal)
                        || string.Equals(qualified.Name, "byteLength", StringComparison.Ordinal)))
                || (string.Equals(module, "Ashes.IO", StringComparison.Ordinal)
                    && string.Equals(qualified.Name, "print", StringComparison.Ordinal));
        }

        return IsImmediateRuntimeClosureCaptureUse(body, bindingName);
    }

    private bool IsImmediateRuntimeClosureCaptureUse(Expr body, string bindingName)
    {
        return !_collectInferredTraitElaboration
            && (ClosureBranchesCaptureForKnownCopyResult(body, bindingName)
            || body is Expr.Let closureLet
            && (UsesLetNameOnlyAsDirectCallee(closureLet)
                || IsDirectBindingResult(closureLet.Body, closureLet.Name))
            && ClosureBranchesCaptureForKnownCopyResult(closureLet.Value, bindingName));
    }

    private bool IsRuntimeRcClosureCaptureSafeStringProducer(Expr expression)
    {
        if (expression is Expr.Add)
        {
            return true;
        }

        if (expression is Expr.Call(Expr.QualifiedVar qualified, Expr argument)
            && string.Equals(qualified.Module, "Ashes.Text", StringComparison.Ordinal))
        {
            return string.Equals(qualified.Name, "fromInt", StringComparison.Ordinal)
                || string.Equals(qualified.Name, "fromFloat", StringComparison.Ordinal)
                || string.Equals(qualified.Name, "toHex", StringComparison.Ordinal)
                || string.Equals(qualified.Name, "fromBigInt", StringComparison.Ordinal)
                || (string.Equals(qualified.Name, "asciiUpper", StringComparison.Ordinal)
                    || string.Equals(qualified.Name, "asciiLower", StringComparison.Ordinal))
                    && IsArenaAllocationFreeStringOperand(argument);
        }

        if (expression is Expr.Call(Expr.Call(Expr.QualifiedVar format, _), _)
            && string.Equals(format.Module, "Ashes.Text", StringComparison.Ordinal)
            && string.Equals(format.Name, "formatFloat", StringComparison.Ordinal))
        {
            return true;
        }

        return expression is Expr.Call(
                Expr.Call(
                    Expr.Call(Expr.QualifiedVar subText, Expr bytes),
                    _),
                _)
            && string.Equals(subText.Module, "Ashes.Byte", StringComparison.Ordinal)
            && string.Equals(subText.Name, "subText", StringComparison.Ordinal)
            && IsStableBytesOperand(bytes);
    }

    private static bool IsArenaAllocationFreeStringOperand(Expr expression)
    {
        return expression switch
        {
            Expr.StrLit or Expr.Var or Expr.QualifiedVar => true,
            Expr.If conditional => IsArenaAllocationFreeStringOperand(conditional.Then)
                && IsArenaAllocationFreeStringOperand(conditional.Else),
            _ => false,
        };
    }

    private bool ClosureBranchesCaptureForKnownCopyResult(Expr expression, string bindingName)
    {
        if (expression is Expr.If conditional)
        {
            return ClosureBranchesCaptureForKnownCopyResult(conditional.Then, bindingName)
                && ClosureBranchesCaptureForKnownCopyResult(conditional.Else, bindingName);
        }

        if (expression is not Expr.Lambda lambda || !IsKnownCopyClosureResult(lambda.Body))
        {
            return false;
        }

        HashSet<string> bound = new(StringComparer.Ordinal) { lambda.ParamName };
        return FreeVars(lambda.Body, bound).Contains(bindingName);
    }

    /// <summary>
    /// Peels a fully applied qualified call — <c>Module.name(a)(b)...</c>, parsed as left-nested
    /// <see cref="Expr.Call"/> around a <see cref="Expr.QualifiedVar"/> callee — down to that callee
    /// and the number of arguments applied. Returns false when <paramref name="expression"/> is not
    /// shaped as a direct qualified call (e.g. the callee is a variable holding a partially applied
    /// function), matching how the pre-refactor whitelist predicates only recognized syntactically
    /// direct calls to a builtin.
    /// </summary>
    private static bool TryExtractFullyAppliedQualifiedCall(
        Expr expression,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Expr.QualifiedVar? qualified,
        out int argumentCount)
    {
        argumentCount = 0;
        Expr current = expression;
        while (current is Expr.Call call)
        {
            argumentCount++;
            current = call.Func;
        }

        if (current is Expr.QualifiedVar qualifiedVar)
        {
            qualified = qualifiedVar;
            return true;
        }

        qualified = null;
        return false;
    }

    /// <summary>
    /// Whether <paramref name="expression"/> is a fully applied call to a builtin declared (in
    /// <see cref="BuiltinRegistry"/>) to always produce a fresh, uniquely owned value of any kind —
    /// the overload taking an explicit <see cref="BuiltinRegistry.FreshRcResultKind"/> specializes to
    /// one specific expected kind; the ownership-provenance terminal-arm classifier uses this any-kind
    /// overload to recognize a builtin producer as fresh construction regardless of which value kind
    /// it produces.
    /// </summary>
    private bool IsRuntimeRcFreshBuiltinProducer(Expr expression)
        => TryGetFreshRcBuiltinProducerKind(expression, out var kind)
            && kind != BuiltinRegistry.FreshRcResultKind.None;

    /// <summary>
    /// Whether <paramref name="expression"/> is a fully applied call to a builtin declared (in
    /// <see cref="BuiltinRegistry"/>) to always produce a fresh, uniquely owned value of
    /// <paramref name="expectedKind"/> — the single lookup <see cref="IsRuntimeRcStringProducer"/>,
    /// <see cref="IsRuntimeRcBytesProducer"/>, and <see cref="IsRuntimeRcBigIntProducer"/> each
    /// specialize to their own result kind, replacing what used to be independent AST pattern
    /// matches over the call site's qualified name.
    /// </summary>
    private bool IsRuntimeRcFreshBuiltinProducer(Expr expression, BuiltinRegistry.FreshRcResultKind expectedKind)
        => TryGetFreshRcBuiltinProducerKind(expression, out var kind) && kind == expectedKind;

    /// <summary>
    /// The shared lookup behind both <see cref="IsRuntimeRcFreshBuiltinProducer(Expr)"/> overloads:
    /// resolves <paramref name="expression"/> to a fully applied builtin call and reports the
    /// declared <see cref="BuiltinRegistry.FreshRcResultKind"/> of its result, or
    /// <see cref="BuiltinRegistry.FreshRcResultKind.None"/> when it is not a recognized, fully
    /// applied, fresh-RC-producing builtin call.
    /// </summary>
    private bool TryGetFreshRcBuiltinProducerKind(Expr expression, out BuiltinRegistry.FreshRcResultKind kind)
    {
        kind = BuiltinRegistry.FreshRcResultKind.None;
        if (!TryExtractFullyAppliedQualifiedCall(expression, out Expr.QualifiedVar? qualified, out int argumentCount))
        {
            return false;
        }

        string moduleName = ResolveModuleAlias(qualified.Module);
        if (!BuiltinRegistry.TryGetModule(moduleName, out BuiltinRegistry.BuiltinModule module)
            || !module.Members.TryGetValue(qualified.Name, out var member)
            || member.Arity != argumentCount)
        {
            return false;
        }

        kind = member.ProducesFreshRcResult;
        return kind != BuiltinRegistry.FreshRcResultKind.None;
    }

    private bool TryGetBuiltinBytesProvenance(
        Expr expression,
        out BuiltinRegistry.BytesOwnershipProvenance provenance)
    {
        provenance = BuiltinRegistry.BytesOwnershipProvenance.Unknown;
        if (!TryExtractFullyAppliedQualifiedCall(
                expression,
                out Expr.QualifiedVar? qualified,
                out int argumentCount))
        {
            return false;
        }

        string moduleName = ResolveModuleAlias(qualified.Module);
        if (!BuiltinRegistry.TryGetModule(moduleName, out BuiltinRegistry.BuiltinModule module)
            || !module.Members.TryGetValue(qualified.Name, out var member)
            || member.Arity != argumentCount
            || member.BytesProvenance == BuiltinRegistry.BytesOwnershipProvenance.Unknown)
        {
            return false;
        }

        provenance = member.BytesProvenance;
        return true;
    }

    private bool IsRuntimeRcStringProducer(Expr expression)
    {
        return expression is Expr.Add
            || IsRuntimeRcFreshBuiltinProducer(expression, BuiltinRegistry.FreshRcResultKind.String);
    }

    private bool IsRuntimeRcBytesProducer(Expr expression)
    {
        return IsRuntimeRcFreshBuiltinProducer(expression, BuiltinRegistry.FreshRcResultKind.Bytes);
    }

    private bool IsRuntimeRcClosureCaptureSafeBytesProducer(Expr expression)
    {
        return GetBytesOwnershipProvenance(expression)
            == BuiltinRegistry.BytesOwnershipProvenance.FreshOwnedBuffer;
    }

    private BuiltinRegistry.BytesOwnershipProvenance GetBytesOwnershipProvenance(
        Expr expression)
    {
        if (TryGetBuiltinBytesProvenance(expression, out var builtinProvenance))
        {
            return builtinProvenance;
        }

        if (expression is Expr.If conditional)
        {
            BuiltinRegistry.BytesOwnershipProvenance thenProvenance =
                GetBytesOwnershipProvenance(conditional.Then);
            return thenProvenance == GetBytesOwnershipProvenance(conditional.Else)
                ? thenProvenance
                : BuiltinRegistry.BytesOwnershipProvenance.Unknown;
        }

        if (expression is Expr.Var variable
            && Lookup(variable.Name) is Binding.Local local
            && _letBindingValues.TryGetValue(local.Slot, out Expr? value)
            && !ReferenceEquals(value, expression))
        {
            return GetBytesOwnershipProvenance(value);
        }

        var arguments = new List<Expr>();
        Expr root = CollectCallArgs(expression, arguments);
        return GetOwnershipSummaryForCallRoot(root) is { } summary
            && arguments.Count == summary.Parameters.Count
                ? summary.ResultProvenance.BytesProvenance
                : BuiltinRegistry.BytesOwnershipProvenance.Unknown;
    }

    private bool IsStableBytesOperand(Expr expression)
    {
        return expression is Expr.Var or Expr.QualifiedVar
            || GetBytesOwnershipProvenance(expression)
                != BuiltinRegistry.BytesOwnershipProvenance.Unknown;
    }

    private bool CanMaterializeOwnedBytes(Expr expression)
    {
        return GetBytesOwnershipProvenance(expression) is
            BuiltinRegistry.BytesOwnershipProvenance.FreshOwnedBuffer
            or BuiltinRegistry.BytesOwnershipProvenance.BorrowedView;
    }

    private bool IsImmediateRuntimeBytesUse(Expr body, string bindingName)
    {
        if (body is Expr.Call(
                Expr.QualifiedVar qualified,
                Expr.Var argument)
            && string.Equals(argument.Name, bindingName, StringComparison.Ordinal)
            && string.Equals(ResolveModuleAlias(qualified.Module), "Ashes.Byte", StringComparison.Ordinal)
            && string.Equals(qualified.Name, "length", StringComparison.Ordinal))
        {
            return true;
        }

        return IsImmediateRuntimeClosureCaptureUse(body, bindingName);
    }

    private bool IsRuntimeRcBigIntProducer(Expr expression)
    {
        return IsRuntimeRcFreshBuiltinProducer(expression, BuiltinRegistry.FreshRcResultKind.BigInt);
    }

    private bool IsImmediateRuntimeBigIntUse(Expr body, string bindingName)
    {
        if (body is Expr.Call(
                Expr.Call(Expr.QualifiedVar qualified, Expr left),
                Expr right)
            && string.Equals(ResolveModuleAlias(qualified.Module), "Ashes.Number.BigInt", StringComparison.Ordinal)
            && string.Equals(qualified.Name, "compare", StringComparison.Ordinal)
            && (left is Expr.Var leftVariable
                    && string.Equals(leftVariable.Name, bindingName, StringComparison.Ordinal)
                || right is Expr.Var rightVariable
                    && string.Equals(rightVariable.Name, bindingName, StringComparison.Ordinal)))
        {
            return true;
        }

        return IsImmediateRuntimeClosureCaptureUse(body, bindingName);
    }

    private bool IsRuntimeRcClosureCaptureSafeBigIntProducer(Expr expression)
    {
        return IsRuntimeRcBigIntProducer(expression);
    }

    private bool TryLowerRuntimeRcAdtLet(
        Expr.Let let,
        LoweredValueRequest request,
        out (int Temp, TypeRef Type) lowered)
    {
        bool immediateMatch = IsConstructorExpression(let.Value)
            && IsImmediateSafeAdtMatchUse(let.Name, let.Value, let.Body);
        bool consumedByParent = IsConstructorExpression(let.Value)
            && IsRecursiveAdtChildConsumedByImmediateMatch(let.Name, let.Body);
        bool directOwnedEscape = IsDirectBindingResult(let.Body, let.Name)
            && IsFreshRuntimeManageableAdtExpression(let.Value);
        bool capturedOwnedAdt = IsImmediateRuntimeClosureCaptureUse(let.Body, let.Name)
            && IsFreshRuntimeManageableAdtExpression(let.Value);
        if (!immediateMatch && !consumedByParent && !directOwnedEscape && !capturedOwnedAdt)
        {
            lowered = default;
            return false;
        }

        Dictionary<string, bool>? childBindings = null;
        if (immediateMatch)
        {
            if (!TryCollectRuntimeRcAdtChildBindings(let.Name, let.Value, let.Body, out childBindings))
            {
                TryCollectRuntimeRcRecordChildBindings(let.Value, let.Body, out childBindings);
            }
        }

        LoweredValueRequest representationRequest = request
            .AddRuntime(
                condition: true,
                LoweredValueRuntimeRepresentation.Adt)
            .WithRuntimeAdtContext(childBindings);
        lowered = LowerExpr(let.Value, representationRequest).AsPair();
        return true;
    }

    private bool IsFreshRuntimeManageableAdtExpression(Expr expression)
    {
        bool result = IsFreshRuntimeManageableAdtExpressionCore(expression);
        return result;
    }

    private bool IsFreshRuntimeManageableAdtExpressionCore(Expr expression)
    {
        return IsTopCellFreshAdtConstruction(expression, out ConstructorSymbol? directConstructor, out List<Expr>? directArguments, out TypeRef.TNamedType? resultType)
            && directConstructor is not null
            && directArguments is not null
            && resultType is not null
            && (CanRuntimeManageCopyAdt(resultType)
                || CanRuntimeManageGenericCopyAdtConstructorApplication(directConstructor, directArguments, resultType)
                || CanRuntimeManageFreshHeapChildAdtConstructorApplication(directConstructor, directArguments, resultType)
                || CanRuntimeManageOwnedChildAdtConstructorApplication(directConstructor, directArguments, resultType)
                || (CanRuntimeManageRecursiveCopyAdt(resultType)
                    && IsFreshConstructorTree(expression, resultType.Symbol)));
    }

    private bool TryLowerRuntimeRcListLet(
        Expr.Let let,
        LoweredValueRequest request,
        out (int Temp, TypeRef Type) lowered)
    {
        bool freshConstruction = IsFreshListConstructionExpression(let.Value);
        bool freshRuntimeList = freshConstruction
            && (IsImmediateCopyListMatchUse(let.Name, let.Body)
                || IsTailConsumedByImmediateListMatch(let.Name, let.Body)
                || IsDirectBindingResult(let.Body, let.Name)
                || IsImmediateRuntimeClosureCaptureUse(let.Body, let.Name));
        bool extendsRuntimeList = TryGetRuntimeRcListTailExtension(let.Name, let.Value, let.Body, out string? tailBinding);
        if (!freshRuntimeList && !extendsRuntimeList)
        {
            lowered = default;
            return false;
        }

        LoweredValueRequest representationRequest = request
            .AddRuntime(
                condition: true,
                LoweredValueRuntimeRepresentation.List)
            .WithRuntimeListContext(
                extendsRuntimeList ? tailBinding : null,
                tailBinding is not null
                    && ExprReferencesName(let.Body, tailBinding, shadowed: false),
                tcoTailSlot: null);
        lowered = LowerExpr(let.Value, representationRequest).AsPair();
        return true;
    }

    private bool IsFreshListConstructionExpression(Expr expression)
    {
        bool result = IsFreshListConstructionExpressionCore(expression);
        return result;
    }

    private static bool IsFreshListConstructionExpressionCore(Expr expression)
        => expression switch
        {
            Expr.ListLit => true,
            Expr.Cons cons => IsFreshListConstructionExpressionCore(cons.Tail),
            _ => false,
        };

    private static bool IsTailConsumedByImmediateListMatch(string name, Expr body)
        => body is Expr.Let child
            && child.Value is Expr.Cons { Tail: Expr.Var tail }
            && string.Equals(tail.Name, name, StringComparison.Ordinal)
            && IsImmediateCopyListMatchUse(child.Name, child.Body);

    private bool TryGetRuntimeRcListTailExtension(string name, Expr value, Expr body, out string? tailBinding)
    {
        tailBinding = null;
        if (value is not Expr.Cons { Tail: Expr.Var tail }
            || !IsImmediateCopyListMatchUse(name, body))
        {
            return false;
        }

        OwnershipInfo? info = LookupOwnedValue(tail.Name);
        if (info is not { RuntimeManaged: true, IsDropped: false, Type: TypeRef.TList })
        {
            return false;
        }

        tailBinding = tail.Name;
        return true;
    }

    private static bool IsImmediateCopyListMatchUse(string name, Expr body)
    {
        if (!IsImmediateAdtMatchUse(name, body) || body is not Expr.Match(_, var cases, _))
        {
            return false;
        }

        foreach (MatchCase matchCase in cases)
        {
            if (MatchCaseReferencesAnyBinding(matchCase, ListTailBindings(matchCase.Pattern)))
            {
                return false;
            }
        }

        return true;
    }

    private static IEnumerable<string> ListTailBindings(Pattern pattern)
    {
        switch (pattern)
        {
            case Pattern.Var variable:
                yield return variable.Name;
                break;
            case Pattern.Cons cons:
                foreach (string name in ListTailBindings(cons.Tail))
                {
                    yield return name;
                }
                break;
        }
    }

    private bool IsImmediateSafeAdtMatchUse(string name, Expr value, Expr body)
    {
        if (!IsImmediateAdtMatchUse(name, body)
            || body is not Expr.Match(_, var cases, _)
            || !TryGetConstructorExpressionType(value, out TypeSymbol? type)
            || type is null)
        {
            return false;
        }

        bool recursiveType = type.Constructors.Any(constructor => constructor.ParameterTypes.Any(fieldType =>
            fieldType is TypeRef.TNamedType child
            && string.Equals(child.Symbol.Name, type.Name, StringComparison.Ordinal)));
        if (!recursiveType)
        {
            return true;
        }

        return TryDescribeConstructorExpression(
                value,
                out _,
                out _,
                out TypeRef.TNamedType? resultType)
            && resultType is not null
            && RuntimeReusePointerFieldsAreSafe(cases, resultType);
    }

    private static bool MatchCaseReferencesAnyBinding(MatchCase matchCase, IEnumerable<string> bindings)
    {
        foreach (string binding in bindings)
        {
            if ((matchCase.Guard is not null && ExprReferencesName(matchCase.Guard, binding, shadowed: false))
                || ExprReferencesName(matchCase.Body, binding, shadowed: false))
            {
                return true;
            }
        }

        return false;
    }

    private bool TryGetConstructorExpressionType(Expr expression, out TypeSymbol? type)
    {
        if (TryDescribeConstructorExpression(
            expression,
            out ConstructorSymbol? constructor,
            out _,
            out _)
            && constructor is not null
            && _typeSymbols.TryGetValue(constructor.ParentType, out type))
        {
            return true;
        }

        type = null;
        return false;
    }

    private bool IsRecursiveAdtChildConsumedByImmediateMatch(string name, Expr body)
    {
        if (body is not Expr.Let parent
            || !IsImmediateSafeAdtMatchUse(parent.Name, parent.Value, parent.Body)
            || !TryDescribeConstructorExpression(parent.Value, out ConstructorSymbol? constructor, out List<Expr>? arguments, out TypeRef.TNamedType? parentType)
            || constructor is null
            || arguments is null
            || parentType is null
            || !CanRuntimeManageRecursiveCopyAdt(parentType))
        {
            return false;
        }

        bool consumed = false;
        for (int i = 0; i < constructor.Arity; i++)
        {
            TypeRef fieldType = Prune(InstantiateConstructorParameterType(constructor, i, parentType));
            if (fieldType is not TypeRef.TNamedType child
                || !string.Equals(child.Symbol.Name, parentType.Symbol.Name, StringComparison.Ordinal))
            {
                continue;
            }

            if (arguments[i] is Expr.Var variable && string.Equals(variable.Name, name, StringComparison.Ordinal))
            {
                consumed = true;
            }
            else if (!IsFreshConstructorTree(arguments[i], parentType.Symbol))
            {
                return false;
            }
        }

        return consumed;
    }

    private bool IsRuntimeManagedRecordChildConsumedByImmediateParent(string name, Expr body)
    {
        if (body is not Expr.Let parent
            || !TryDescribeConstructorExpression(
                parent.Value,
                out ConstructorSymbol? constructor,
                out List<Expr>? arguments,
                out TypeRef.TNamedType? parentType)
            || constructor is null
            || arguments is null
            || parentType is null
            || (!CanRuntimeManageAdt(parentType)
                && !CanRuntimeManageOwnedChildAdt(parentType))
            || !IsImmediateRuntimeManagedParentUse(parent))
        {
            return false;
        }

        bool consumed = false;
        for (int i = 0; i < constructor.Arity; i++)
        {
            TypeRef fieldType = Prune(InstantiateConstructorParameterType(constructor, i, parentType));
            if (CanArenaReset(fieldType))
            {
                continue;
            }

            if (arguments[i] is Expr.Var variable
                && string.Equals(variable.Name, name, StringComparison.Ordinal))
            {
                consumed = true;
            }
            else if (arguments[i] is not Expr.RecordLit)
            {
                return false;
            }
        }

        return consumed;
    }

    private bool IsImmediateRuntimeManagedParentUse(Expr.Let parent)
    {
        return parent.Value is Expr.RecordLit
            ? IsImmediateCopyUseOfRecord(parent.Body, parent.Name)
                || IsImmediateRuntimeRecordMatchUse(parent.Body, parent.Name)
            : IsImmediateSafeAdtMatchUse(parent.Name, parent.Value, parent.Body);
    }

    private bool TryCollectRuntimeRcAdtChildBindings(
        string name,
        Expr value,
        Expr body,
        out Dictionary<string, bool>? bindings)
    {
        bindings = null;
        if (!IsImmediateSafeAdtMatchUse(name, value, body)
            || !TryDescribeConstructorExpression(value, out ConstructorSymbol? constructor, out List<Expr>? arguments, out TypeRef.TNamedType? resultType)
            || constructor is null
            || arguments is null
            || resultType is null
            || !CanRuntimeManageRecursiveCopyAdt(resultType))
        {
            return false;
        }

        var collected = new Dictionary<string, bool>(StringComparer.Ordinal);
        for (int i = 0; i < constructor.Arity; i++)
        {
            TypeRef fieldType = Prune(InstantiateConstructorParameterType(constructor, i, resultType));
            if (fieldType is not TypeRef.TNamedType child
                || !string.Equals(child.Symbol.Name, resultType.Symbol.Name, StringComparison.Ordinal)
                || IsFreshConstructorTree(arguments[i], resultType.Symbol))
            {
                continue;
            }

            if (arguments[i] is not Expr.Var variable
                || collected.ContainsKey(variable.Name)
                || LookupOwnedValue(variable.Name) is not { RuntimeManaged: true, IsDropped: false })
            {
                return false;
            }

            collected[variable.Name] = ExprReferencesName(body, variable.Name, shadowed: false);
        }

        bindings = collected.Count == 0 ? null : collected;
        return collected.Count > 0;
    }

    private bool TryCollectRuntimeRcRecordChildBindings(
        Expr value,
        Expr body,
        out Dictionary<string, bool>? bindings)
    {
        bindings = null;
        if (!TryDescribeConstructorExpression(
                value,
                out ConstructorSymbol? constructor,
                out List<Expr>? arguments,
                out TypeRef.TNamedType? resultType)
            || constructor is null
            || arguments is null
            || resultType is null
            || (!CanRuntimeManageAdt(resultType)
                && !CanRuntimeManageOwnedChildAdt(resultType)))
        {
            return false;
        }

        Dictionary<string, bool> collected = new(StringComparer.Ordinal);
        HashSet<string> referencedNames = FreeVars(body, []);
        for (int i = 0; i < constructor.Arity; i++)
        {
            TypeRef fieldType = Prune(InstantiateConstructorParameterType(constructor, i, resultType));
            if (CanArenaReset(fieldType) || arguments[i] is Expr.RecordLit)
            {
                continue;
            }

            if (fieldType is not TypeRef.TNamedType child
                || arguments[i] is not Expr.Var variable
                || collected.ContainsKey(variable.Name)
                || LookupOwnedValue(variable.Name) is not
                {
                    RuntimeManaged: true,
                    IsDropped: false,
                    Type: TypeRef.TNamedType ownedChild,
                }
                || !ReferenceEquals(ownedChild.Symbol, child.Symbol))
            {
                return false;
            }

            collected[variable.Name] = referencedNames.Contains(variable.Name);
        }

        bindings = collected.Count == 0 ? null : collected;
        return collected.Count > 0;
    }

    private bool TryDescribeConstructorExpression(
        Expr expression,
        out ConstructorSymbol? constructor,
        out List<Expr>? arguments,
        out TypeRef.TNamedType? resultType)
    {
        if (expression is Expr.RecordLit record
            && _constructorSymbols.TryGetValue(record.TypeName, out constructor)
            && constructor is not null
            && constructor.DeclaringSyntax.FieldNames.Count == constructor.Arity)
        {
            Dictionary<string, Expr> providedFields = new(StringComparer.Ordinal);
            foreach ((string name, Expr value) in record.Fields)
            {
                if (!providedFields.TryAdd(name, value))
                {
                    arguments = null;
                    resultType = null;
                    return false;
                }
            }

            arguments = [];
            foreach (string fieldName in constructor.DeclaringSyntax.FieldNames)
            {
                if (!providedFields.TryGetValue(fieldName, out Expr? value))
                {
                    arguments = null;
                    resultType = null;
                    return false;
                }

                arguments.Add(value);
            }

            resultType = InstantiateAdtType(constructor);
            return arguments.Count == record.Fields.Count;
        }

        arguments = [];
        Expr root = CollectCallArgs(expression, arguments);
        if (root is Expr.Var variable
            && _constructorSymbols.TryGetValue(variable.Name, out constructor)
            && constructor is not null)
        {
            resultType = InstantiateAdtType(constructor);
            return arguments.Count == constructor.Arity;
        }

        constructor = null;
        arguments = null;
        resultType = null;
        return false;
    }

    private static bool IsImmediateAdtMatchUse(string name, Expr body)
    {
        if (body is not Expr.Match(Expr.Var value, var cases, _)
            || !string.Equals(value.Name, name, StringComparison.Ordinal)
            || cases.Count < 2)
        {
            return false;
        }

        foreach (MatchCase matchCase in cases)
        {
            bool shadowed = PatternBindings(matchCase.Pattern)
                .Any(boundName => string.Equals(boundName, name, StringComparison.Ordinal));
            if ((matchCase.Guard is not null && ExprReferencesName(matchCase.Guard, name, shadowed))
                || ExprReferencesName(matchCase.Body, name, shadowed))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsImmediateRuntimeRecordMatchUse(Expr body, string recordName)
    {
        return body is Expr.Match(Expr.Var value, [MatchCase matchCase], _)
            && string.Equals(value.Name, recordName, StringComparison.Ordinal)
            && matchCase.Pattern is Pattern.Constructor
            && matchCase.Guard is null
            && !ExprReferencesName(matchCase.Body, recordName, shadowed: false);
    }

    /// <summary>
    /// Proves the deliberately small source boundary for the first RC-managed records. The record
    /// itself may only appear as a qualified field receiver in an immediate scalar expression.
    /// Binder, aggregate, control-flow, async, and handler forms stay on the arena path until RC
    /// ownership is represented across those boundaries.
    /// </summary>
    private static bool IsImmediateCopyUseOfRecord(Expr expr, string recordName)
    {
        return expr switch
        {
            Expr.IntLit or Expr.UIntLit or Expr.BigIntLit or Expr.FloatLit or Expr.StrLit or Expr.RuneLit or Expr.BoolLit => true,
            Expr.Var value => !string.Equals(value.Name, recordName, StringComparison.Ordinal),
            Expr.QualifiedVar => true,
            Expr.Add value => Both(value.Left, value.Right),
            Expr.Subtract value => Both(value.Left, value.Right),
            Expr.Multiply value => Both(value.Left, value.Right),
            Expr.Divide value => Both(value.Left, value.Right),
            Expr.Modulo value => Both(value.Left, value.Right),
            Expr.BitwiseAnd value => Both(value.Left, value.Right),
            Expr.BitwiseOr value => Both(value.Left, value.Right),
            Expr.BitwiseXor value => Both(value.Left, value.Right),
            Expr.ShiftLeft value => Both(value.Left, value.Right),
            Expr.ShiftRight value => Both(value.Left, value.Right),
            Expr.BitwiseNot value => IsImmediateCopyUseOfRecord(value.Operand, recordName),
            Expr.LogicalNot value => IsImmediateCopyUseOfRecord(value.Operand, recordName),
            Expr.GreaterThan value => Both(value.Left, value.Right),
            Expr.GreaterOrEqual value => Both(value.Left, value.Right),
            Expr.LessThan value => Both(value.Left, value.Right),
            Expr.LessOrEqual value => Both(value.Left, value.Right),
            Expr.Equal value => Both(value.Left, value.Right),
            Expr.NotEqual value => Both(value.Left, value.Right),
            Expr.Call value => Both(value.Func, value.Arg),
            _ => false,
        };

        bool Both(Expr left, Expr right)
            => IsImmediateCopyUseOfRecord(left, recordName)
                && IsImmediateCopyUseOfRecord(right, recordName);
    }

    private void PushLetScope(Expr.Let let, int slot, TypeScheme scheme)
    {
        _scopes.Push(_scopes.Peek().SetItem(
            let.Name,
            new Binding.Scheme(slot, scheme, AstSpans.GetLetNameOrDefault(let))));
    }

    private void SetCurrentScopeBinding(string name, Binding binding)
    {
        ImmutableSortedDictionary<string, Binding> scope = _scopes.Pop();
        _scopes.Push(scope.SetItem(name, binding));
    }

    /// <summary>
    /// Records <c>let y = x</c> as an alias of an already-owned <c>x</c> rather than a second owner, so
    /// only the original emits the drop. Only a plain variable reference aliases; anything else (a call,
    /// a constructor, an <c>if</c>/<c>match</c>) produces a fresh value tracked as a new owner.
    /// <para>
    /// An owner recorded in an enclosing function is nothing this frame can release — local slots are
    /// frame-local, so aliasing a capture read inside a lambda aimed the scope-exit drop at a slot this
    /// frame does not have, which the IR verifier reports as an out-of-range owner slot. Such a binding
    /// borrows: the closure's environment holds the reference and its dropper releases it, so the binding
    /// is recorded as neither an alias nor an owner.
    /// </para>
    /// </summary>
    private void TrackLetOwnershipAlias(string name, string aliasSourceName, OwnershipInfo aliasedOwner)
    {
        if (aliasedOwner.FrameDepth != _lambdaDepth)
        {
            return;
        }

        SetScopedOwnershipAlias(name, ResolveOwnershipAlias(aliasSourceName));
    }

    private bool TrackLetOwnership(Expr.Let let, int slot, int valueTemp, TypeRef valueType)
    {
        if (_collectInferredTraitElaboration
            || _borrowedTraitDictionaryBindings.Contains(let.Name))
        {
            return false;
        }
        var prunedValueType = Prune(valueType);
        RefineTempOwnershipType(valueTemp, prunedValueType);
        var ownedTypeName = GetOwnedTypeName(prunedValueType);
        if (ownedTypeName is not null)
        {
            if (let.Value is Expr.Var aliasSource && LookupOwnedValue(aliasSource.Name) is { } aliasedOwner)
            {
                TrackLetOwnershipAlias(let.Name, aliasSource.Name, aliasedOwner);
            }
            else
            {
                var isResource = GetResourceTypeName(prunedValueType) is not null;
                bool runtimeManaged = IsRuntimeManagedResultTemp(valueTemp) && !IsBorrowedOwnershipTemp(valueTemp);
                ConstructorSymbol? runtimeConstructor = null;
                if (runtimeManaged
                    && TryDescribeConstructorExpression(let.Value, out ConstructorSymbol? constructor, out _, out _))
                {
                    runtimeConstructor = constructor;
                }

                bool runtimeDeepUnique = runtimeManaged && !CanTestRepresentation && prunedValueType switch
                {
                    TypeRef.TList => IsFreshListConstructionExpression(let.Value),
                    TypeRef.TNamedType named when CanRuntimeManageRecursiveCopyAdt(named)
                        => IsFreshConstructorTree(let.Value, named.Symbol),
                    _ => false,
                };

                TrackOwnedValue(
                    let.Name,
                    slot,
                    ownedTypeName,
                    isResource,
                    AstSpans.GetLetNameOrDefault(let),
                    prunedValueType,
                    runtimeManaged,
                    runtimeConstructor,
                    runtimeDeepUnique);
                MarkOwnerViewedByResult(let, prunedValueType, runtimeManaged);
                if (runtimeManaged && IsTailForwardedBindingResult(let.Body, let.Name))
                {
                    LookupOwnedValue(let.Name)!.ReleaseKind = ResourceReleaseKind.Moved;
                    return true;
                }
                else if (!runtimeManaged && LookupOwnedValue(let.Name) is { } arenaOwner)
                {
                    arenaOwner.BorrowedRuntimeOwners = CollectBorrowedRuntimeOwners(let.Value);
                }
            }
        }
        return false;
    }


    // Records on the binding whether the scope's result can end up naming its bytes, so the scope
    // exit copies the result before releasing it.
    private void MarkOwnerViewedByResult(Expr.Let let, TypeRef valueType, bool runtimeManaged)
    {
        if (runtimeManaged
            && TypeCarriesTextBytes(valueType, [])
            && ResultMayViewCallArgument(let.Body, let.Name)
            && LookupOwnedValue(let.Name) is { } owner)
        {
            owner.ResultMayViewValue = true;
            RegisterViewCopyingClosures(owner, let.Body, valueType);
        }
    }

    private static bool ViewCopyingClosuresEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_VIEWCOPYINGCLOSURE") is null;

    // The closure literals that are every result of a scope returning a closure. Each copies the
    // text captures it may hold as views of the owner, so the owner is released at the scope exit.
    private readonly HashSet<Expr.Lambda> _viewCopyingClosures = new(ReferenceEqualityComparer.Instance);

    // The registered closures one of whose captures could not be copied into its environment: a
    // reference-counted closure, or a capture whose type the arena deep copy cannot reproduce.
    private readonly HashSet<Expr.Lambda> _viewCopyingClosureFailures = new(ReferenceEqualityComparer.Instance);

    private void RegisterViewCopyingClosures(OwnershipInfo owner, Expr body, TypeRef valueType)
    {
        List<Expr.Lambda> closures = [];
        if (!ViewCopyingClosuresEnabled
            || Prune(valueType) is not (TypeRef.TStr or TypeRef.TBytes)
            || !CollectResultClosureLiterals(body, closures, 0)
            || closures.Count == 0)
        {
            return;
        }

        owner.ViewCopyingClosures = closures;
        foreach (Expr.Lambda closure in closures)
        {
            _viewCopyingClosures.Add(closure);
        }
    }

    // Whether every result of this expression is a closure literal, collecting them.
    private static bool CollectResultClosureLiterals(Expr body, List<Expr.Lambda> closures, int depth)
    {
        if (depth > 16)
        {
            return false;
        }

        switch (body)
        {
            case Expr.Lambda lambda:
                closures.Add(lambda);
                return true;
            case Expr.Let let:
                return CollectResultClosureLiterals(let.Body, closures, depth + 1);
            case Expr.If conditional:
                return CollectResultClosureLiterals(conditional.Then, closures, depth + 1)
                    && CollectResultClosureLiterals(conditional.Else, closures, depth + 1);
            case Expr.Match match:
                return match.Cases.All(matchCase => CollectResultClosureLiterals(matchCase.Body, closures, depth + 1));
            default:
                return false;
        }
    }

    // A capture of a registered closure that may be a view of the owner is copied into the arena
    // closure's environment, which lives exactly as long as the copy. A capture the arena closure's
    // own normalization already copied is kept as it is, and so is an owned reference-counted value,
    // which never holds a view.
    private int CopyViewCapture(Expr.Lambda lambda, string capture, int captureTemp, int storedTemp, TypeRef captureType, LoweredValueRequest request)
    {
        TypeRef pruned = Prune(captureType);
        bool unresolved = ContainsUnresolvedLayoutType(pruned, []);
        if ((!unresolved && pruned is not TypeRef.TFun && !TypeCarriesTextBytes(pruned, []))
            || (pruned is TypeRef.TStr or TypeRef.TBytes && LookupOwnedValue(capture) is { RuntimeManaged: true }))
        {
            return storedTemp;
        }

        if (unresolved
            || request.EmitsRuntime(LoweredValueRuntimeRepresentation.Closure)
            || !CanNormalizeRuntimeManagedResultIntoArena(pruned))
        {
            _viewCopyingClosureFailures.Add(lambda);
            return storedTemp;
        }

        return storedTemp != captureTemp ? storedTemp : EmitDeepCopy(captureTemp, pruned);
    }

    // Whether every live owner the scope result may view returns only closures that copied their
    // text captures, so none of them needs its backing kept alive.
    private bool ScopeViewsCopiedIntoClosures()
    {
        foreach (var (_, info) in _ownershipScopes.Peek())
        {
            if (info is { IsDropped: false, ResultMayViewValue: true }
                && (info.ViewCopyingClosures is not { } closures
                    || closures.Any(closure => _viewCopyingClosureFailures.Contains(closure))))
            {
                return false;
            }
        }

        return true;
    }

    // Whether a value of this type can hold bytes another value owns: only a string or a bytes value
    // is ever a view, so only a type that reaches one can carry a released backing out. A recursive
    // type reaches itself, so each type name is answered once.
    private bool TypeCarriesTextBytes(TypeRef type, HashSet<string> visited)
        => Prune(type) switch
        {
            TypeRef.TStr or TypeRef.TBytes => true,
            TypeRef.TTuple tuple => tuple.Elements.Any(element => TypeCarriesTextBytes(element, visited)),
            TypeRef.TList list => TypeCarriesTextBytes(list.Element, visited),
            TypeRef.TNamedType named => visited.Add(named.Symbol.Name)
                && (named.TypeArgs.Any(argument => TypeCarriesTextBytes(argument, visited))
                    || named.Symbol.Constructors.Any(constructor =>
                        constructor.ParameterTypes.Any(parameter => TypeCarriesTextBytes(parameter, visited)))),
            _ => false,
        };

    // A `let` binding a call the owner is handed (`let parts = Ashes.Text.unconsText(s)`), read by its
    // body: the binding may name the owner's bytes, and whatever the body takes out of it (a later
    // match of `parts`) reaches the result as a call's destructured result does.
    private bool LetBindsCallOfOwner(Expr.Let let, string ownerName)
        => Environment.GetEnvironmentVariable("GRC_NO_LETBOUNDVIEW") is null
            && let.Value is Expr.Call
            && FreeVars(let.Value, new HashSet<string>(StringComparer.Ordinal)).Contains(ownerName)
            && FreeVars(let.Body, new HashSet<string>(StringComparer.Ordinal)).Contains(let.Name);

    // Whether this body can return something a callee read out of the binding's own bytes. A callee
    // is free to hand an argument's bytes back inside its result rather than copy them — a string
    // split, a byte range — so a result destructured from a call the binding was handed may name the
    // binding's allocation. A result that reaches the binding itself, or a value built beside it,
    // needs nothing here: it is already retained or cloned where it escapes.
    private bool ResultMayViewCallArgument(Expr body, string ownerName, int depth = 0)
    {
        if (depth > 16)
        {
            return false;
        }

        switch (body)
        {
            case Expr.Let let:
                return LetBindsCallOfOwner(let, ownerName)
                    || ResultMayViewCallArgument(let.Body, ownerName, depth + 1);
            case Expr.If conditional:
                return ResultMayViewCallArgument(conditional.Then, ownerName, depth + 1)
                    || ResultMayViewCallArgument(conditional.Else, ownerName, depth + 1);
            case Expr.Match match:
                return (match.Value is Expr.Call
                        && FreeVars(match.Value, new HashSet<string>(StringComparer.Ordinal)).Contains(ownerName))
                    || match.Cases.Any(matchCase =>
                        ResultMayViewCallArgument(matchCase.Body, ownerName, depth + 1));
            default:
                return false;
        }
    }

    private bool IsRuntimeManagedResultTemp(int valueTemp)
    {
        return _tempOwnershipFacts.TryGetValue(valueTemp, out LoweredTempOwnershipFact? fact)
            && fact.Representation == LoweredTempRepresentation.RuntimeRc;
    }

    /// <summary>
    /// Whether <paramref name="valueTemp"/> is a borrowed read rather than a reference its consumer
    /// may own. A `let` bound to such a temp — a plain read of an RC-normalized slot (a TCO loop
    /// parameter no <see cref="OwnershipInfo"/> tracks, an env capture, a pattern field) — must not
    /// become a runtime-managed owner: the read never retained, and the slot's own owner (the
    /// back-edge parameter release, the capture, the scrutinee) still releases the reference, so an
    /// owning scope-exit drop for the let would release it a second time (a use-after-free once a
    /// TCO loop iterates). Only a fresh producer or a transferred value confers ownership.
    /// </summary>
    private bool IsBorrowedOwnershipTemp(int valueTemp)
    {
        return _tempOwnershipFacts.TryGetValue(valueTemp, out LoweredTempOwnershipFact? fact)
            && fact.Ownership == LoweredTempOwnershipKind.Borrowed;
    }

    private (int Temp, TypeRef Type) PopLetScope(
        int bodyTemp,
        TypeRef bodyType,
        bool suppressArenaReclaim = false)
    {
        // An armed affine-append let never reclaims its scope: the bound value is the in-place loop
        // accumulator (reservation), released by the TCO back-edge reset, and its body is the tail
        // call itself, so there is no copy-out result to preserve.
        if (suppressArenaReclaim)
        {
            PopOwnershipScope(bodyType, bodyTemp, suppressArenaReclaim: true);
            _scopes.Pop();
            return (bodyTemp, bodyType);
        }

        // Preserve the result only when the scope has drops that could otherwise
        // invalidate or overwrite the temp holding the body result.
        if (!_collectInferredTraitElaboration && HasAliveOwnedValuesInCurrentScope())
        {
            int resultSlot = NewLocal();
            Emit(new IrInst.StoreLocal(resultSlot, bodyTemp));
            int finalTemp = PopOwnershipScope(bodyType, bodyTemp);
            _scopes.Pop();
            if (finalTemp != bodyTemp)
            {
                // Copy-out occurred: finalTemp is the freshly allocated copy.
                return (finalTemp, bodyType);
            }

            int resultTemp = NewTemp();
            Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
            RecordFrameRestoreTemp(resultTemp, bodyTemp, Prune(bodyType));
            return (resultTemp, bodyType);
        }

        int finalScopeTemp = PopOwnershipScope(bodyType, bodyTemp);
        _scopes.Pop();
        return (finalScopeTemp, bodyType);
    }

    private (int, TypeRef) LowerLetResult(
        Expr.LetResult letResult,
        LoweredValueRequest request)
    {
        using var diagnosticSpan = PushDiagnosticSpan(letResult);
        if (!TryGetStandardResultParts(out var resultSymbol, out var okConstructor, out _))
        {
            return ReturnNeverWithDummyTemp();
        }

        var savedTailPos = _tcoCtx?.InTailPosition ?? false;
        if (_tcoCtx is not null) _tcoCtx.InTailPosition = false;

        var (valueTemp, valueType) = LowerExpr(
            letResult.Value,
            request.WithoutExpectedType());
        if (!TryRequireResultType(valueType, resultSymbol, letResult.Value, "let? requires a Result(E, A) expression.", out var errorType, out var successType))
        {
            if (_tcoCtx is not null) _tcoCtx.InTailPosition = savedTailPos;
            return ReturnNeverWithDummyTemp();
        }

        var resultSlot = NewLocal();
        var errorLabel = NewLabel("let_result_error");
        var endLabel = NewLabel("let_result_end");

        LowerLetResultOkBinding(letResult, valueTemp, okConstructor, successType, errorLabel);

        if (_tcoCtx is not null) _tcoCtx.InTailPosition = savedTailPos;
        var (bodyTemp, bodyType) = LowerExpr(letResult.Body, request);
        _scopes.Pop();
        if (_tcoCtx is not null) _tcoCtx.InTailPosition = false;

        TypeRef resultType;
        if (!TryRequireResultType(bodyType, resultSymbol, letResult.Body, "let? body must produce a Result(E, A) expression.", out var bodyErrorType, out var bodySuccessType))
        {
            resultType = new TypeRef.TNamedType(resultSymbol, [Prune(errorType), NewTypeVar()]);
        }
        else
        {
            Unify(errorType, bodyErrorType);
            resultType = new TypeRef.TNamedType(resultSymbol, [Prune(errorType), Prune(bodySuccessType)]);
        }

        Emit(new IrInst.StoreLocal(resultSlot, bodyTemp));
        Emit(new IrInst.Jump(endLabel));
        Emit(new IrInst.Label(errorLabel));
        Emit(new IrInst.StoreLocal(resultSlot, valueTemp));
        Emit(new IrInst.Label(endLabel));

        var resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        return (resultTemp, Prune(resultType));
    }

    // Emits the Ok-tag test (jumping to errorLabel otherwise) and binds the Ok payload for the
    // let? body, pushing a child scope the caller pops after lowering the body.
    private void LowerLetResultOkBinding(Expr.LetResult letResult, int valueTemp, ConstructorSymbol okConstructor, TypeRef successType, string errorLabel)
    {
        var tagTemp = NewTemp();
        var expectedOkTagTemp = NewTemp();
        var isOkTemp = NewTemp();
        Emit(new IrInst.GetAdtTag(tagTemp, valueTemp));
        Emit(new IrInst.LoadConstInt(expectedOkTagTemp, GetConstructorTag(okConstructor)));
        Emit(new IrInst.CmpIntEq(isOkTemp, tagTemp, expectedOkTagTemp));
        Emit(new IrInst.JumpIfFalse(isOkTemp, errorLabel));

        var payloadTemp = NewTemp();
        Emit(new IrInst.GetAdtField(payloadTemp, valueTemp, 0));

        var boundSlot = NewLocal();
        Emit(new IrInst.StoreLocal(boundSlot, payloadTemp));
        RecordLocalDebugInfo(boundSlot, letResult.Name, successType);
        _scopes.Push(_scopes.Peek().SetItem(
            letResult.Name,
            new Binding.Local(boundSlot, Prune(successType), AstSpans.GetLetResultNameOrDefault(letResult))));
        RecordHoverType(AstSpans.GetLetResultNameOrDefault(letResult), letResult.Name, successType);
    }

    private (int, TypeRef) LowerLetRecursive(
        Expr.LetRecursive letRecursive,
        LoweredValueRequest request) =>
        LowerSequentialBindingChain(letRecursive, request);

    private SequentialBindingFrame PushSequentialRecursiveLet(
        Expr.LetRecursive letRecursive,
        LoweredValueRequest request)
    {
        RegisterHoverParameterNames(AstSpans.GetLetRecursiveNameOrDefault(letRecursive), letRecursive.Value);
        RecursiveTraitEvidenceElaboration evidence = PrepareRecursiveTraitEvidence(letRecursive);
        ResolvedBindingSignature signature = ResolveRecursiveTraitSignature(letRecursive, evidence);
        bool usesTraitDictionary = evidence.UsesDictionary;
        TraitDictionaryFunctionInfo? traitDictionaryInfo = evidence.DictionaryInfo;
        Expr.LetRecursive runtimeBinding = evidence.RuntimeBinding;
        int slot = NewLocal();
        // The module system may wrap a lambda in alias lets: let alias = mangled in given (x) -> ...
        // Unwrap let-chains to find the innermost lambda for type and TCO purposes.
        var innerLambda = FindInnermostLambdaUnderLets(runtimeBinding.Value);
        var recursiveType = LowerLetRecursiveBindSelf(runtimeBinding, innerLambda, slot);

        TypeRef? inferenceSeedType = SeedRecursiveTraitInferenceType(
            letRecursive,
            signature,
            usesTraitDictionary,
            recursiveType);

        var savedAnnotationSeed = LowerLetRecursiveSeedAnnotation(innerLambda, inferenceSeedType,
            CountSourceLambdaParameters(letRecursive.Value),
            usesTraitDictionary ? traitDictionaryInfo!.Dictionaries.Count : 0);

        int abstractElementTmcDeclinesBefore = _abstractElementTmcDeclines;
        int abstractAccumulatorBackEdgesBefore = AbstractAccumulatorBackEdgeCount;
        PushTraitConstraintScope();
        (int valTemp, TypeRef valType) valueAndType = LowerLetRecursiveValue(
            runtimeBinding,
            innerLambda,
            recursiveType,
            request.WithoutExpectedType(), usesTraitDictionary ? signature : null);
        IReadOnlyList<TraitConstraint> inferredRequirements = PopTraitConstraintScope(
            out bool needsLateTraitTypeHint);
        (inferredRequirements, needsLateTraitTypeHint) = NormalizeRecursiveTraitRequirements(
            signature,
            usesTraitDictionary,
            inferredRequirements,
            needsLateTraitTypeHint);

        RestoreLetRecursiveAnnotationSeed(savedAnnotationSeed);

        LowerLetRecursiveFinalizeValue(
            letRecursive,
            slot,
            recursiveType,
            valueAndType,
            inferredRequirements,
            signature.Requirements,
            usesTraitDictionary ? signature.Type : null,
            usesTraitDictionary ? traitDictionaryInfo!.Dictionaries.Count : 0,
            needsLateTraitTypeHint);
        RegisterRecursiveElementSpecializationCandidate(
            letRecursive,
            usesTraitDictionary,
            abstractElementTmcDeclinesBefore,
            abstractAccumulatorBackEdgesBefore);
        return new SequentialBindingFrame(
            SequentialBindingKind.Recursive,
            letRecursive.Name,
            PopInlinableShadow: false);
    }

    private ResolvedBindingSignature ResolveRecursiveTraitSignature(
        Expr.LetRecursive binding,
        RecursiveTraitEvidenceElaboration evidence) =>
        _generatedTraitRecursiveTypes.TryGetValue(binding.Name, out TypeRef? generatedTraitType)
            ? new ResolvedBindingSignature(generatedTraitType, [], [])
            : evidence.Signature;

    private static (IReadOnlyList<TraitConstraint> Requirements, bool NeedsLateTypeHint)
        NormalizeRecursiveTraitRequirements(
            ResolvedBindingSignature signature,
            bool usesTraitDictionary,
            IReadOnlyList<TraitConstraint> inferredRequirements,
            bool needsLateTraitTypeHint) =>
        usesTraitDictionary
            ? (signature.Requirements, false)
            : (inferredRequirements, needsLateTraitTypeHint);

    private TypeRef? SeedRecursiveTraitInferenceType(
        Expr.LetRecursive binding,
        ResolvedBindingSignature signature,
        bool usesTraitDictionary,
        TypeRef recursiveType)
    {
        TypeRef? seedType = signature.Type
            ?? ResolveInferredTraitBindingTypeHint(binding.Name, binding.Value);
        if (seedType is not null && !usesTraitDictionary)
        {
            int helperArity = Lookup(binding.Name)?.CoroutineHelperArity ?? 0;
            Unify(recursiveType, helperArity == 0 ? seedType : CoroutineHelperFactoryType(seedType, helperArity));
        }
        return seedType;
    }

    // The declaration describes the logical function, while its recursive slot contains
    // the factory. Only its fully applied body is represented by a transparent task.
    private TypeRef CoroutineHelperFactoryType(TypeRef source, int arity)
    {
        if (arity == 0)
        {
            return CreateStringTaskType(source);
        }
        if (Prune(source) is TypeRef.TFun function)
        {
            return function with { Ret = CoroutineHelperFactoryType(function.Ret, arity - 1) };
        }
        TypeRef.TFun arrow = new(NewTypeVar(), NewTypeVar()) { Row = NewTypeVar() };
        Unify(source, arrow);
        return arrow with { Ret = CoroutineHelperFactoryType(arrow.Ret, arity - 1) };
    }

    private sealed record RecursiveTraitEvidenceElaboration(
        Expr.LetRecursive RuntimeBinding,
        ResolvedBindingSignature Signature,
        TraitDictionaryFunctionInfo? DictionaryInfo,
        bool UsesDictionary);

    private RecursiveTraitEvidenceElaboration PrepareRecursiveTraitEvidence(Expr.LetRecursive binding)
    {
        ResolvedBindingSignature signature = ResolveBindingSignature(
            binding.TypeAnnotation,
            binding.Requires,
            GetSpan(binding));
        bool hasDictionary = _traitDictionaryFunctionsByRecursiveBinding.TryGetValue(
            TraitBindingKey(binding),
            out TraitDictionaryFunctionInfo? info);
        bool usesDictionary = hasDictionary;
        Expr.LetRecursive runtimeBinding = usesDictionary
            ? CopyLetRecursiveSpans(
                binding,
                new Expr.LetRecursive(
                    binding.Name,
                    TransformTraitDictionaryValue(binding.Value, info!, threadRecursiveSelf: true),
                    binding.Body))
            : binding;
        if (usesDictionary)
        {
            BindTraitDictionaryParameterConstraints(info!, signature.SourceOrderedRequirements);
        }
        return new RecursiveTraitEvidenceElaboration(runtimeBinding, signature, info, usesDictionary);
    }

    private (int, TypeRef) LowerLetRecursiveValueCore(
        Expr.LetRecursive letRecursive,
        Expr.Lambda? innerLambda,
        TypeRef recursiveType,
        LoweredValueRequest request)
    {
        if (letRecursive.Value is Expr.Lambda coroutineLambda
            && Lookup(letRecursive.Name) is { CoroutineHelperArity: > 0 })
        {
            return LowerLetRecursiveCoroutineHelperValue(
                letRecursive,
                coroutineLambda,
                recursiveType,
                request);
        }
        if (letRecursive.Value is Expr.Lambda lambda)
        {
            return LowerLetRecursiveLambdaValue(letRecursive, lambda, recursiveType, request);
        }
        // `let recursive outer = (let recursive inner = <lambda> in inner) in ...`: the outer
        // binding's whole value is just a nested recursive definition immediately returned by
        // name — "outer" and "inner" denote the exact same closure under two names (the shape a
        // trait method's self-tie wrapper produces around a stdlib helper like List's `equal =
        // let recursive equalLists = ... in equalLists`, when nothing in that helper's own body
        // happens to reference the trait method by name). Lower the inner lambda as an ordinary
        // recursive value under "inner"'s own name (preserving its own TCO/tail-call detection,
        // keyed off that name) and bind "outer" as an ADDITIONAL alias of the SAME
        // environment-relative self-closure via extraSelfAliases — never as a plain, separately
        // finalized local slot: that slot is only written by StoreLocal after this whole call
        // returns, so any nested construction that captures "outer" while still inside this call
        // (exactly the scenario this whole shape exists to support) would capture that slot's
        // uninitialized contents instead of the real closure.
        if (letRecursive.Value is Expr.LetRecursive innerRecursive
            && innerRecursive.Body is Expr.Var innerSelfReference
            && string.Equals(innerSelfReference.Name, innerRecursive.Name, StringComparison.Ordinal)
            && innerRecursive.Value is Expr.Lambda innerRecursiveLambda)
        {
            return LowerLetRecursiveLambdaValue(
                innerRecursive,
                innerRecursiveLambda,
                recursiveType,
                request,
                extraSelfAliases: [letRecursive.Name]);
        }
        if (innerLambda is not null)
        {
            return LowerLetRecursiveAliasChainValue(letRecursive, innerLambda, recursiveType, request);
        }

        ReportDiagnostic(GetSpan(letRecursive.Value), "let recursive currently requires a function value.");
        return LowerExpr(letRecursive.Value, request).AsPair();
    }

    // Binds the recursive name to its slot in a child scope (popped by the caller after the body).
    private TypeRef LowerLetRecursiveBindSelf(Expr.LetRecursive letRecursive, Expr.Lambda? innerLambda, int slot)
    {
        // The self-type's arrow must carry an OPEN row variable, not a null (pure) row: a recursive
        // helper that performs a capability — or captures a capability-performing parameter it applies, as
        // `List.map`'s `mapGo` applies `f` — has an open latent row, and unifying the real open row
        // against a null one would force it closed (`{}`), which then rejects passing any
        // capability-performing function to that helper (or to a combinator like `serve` built on
        // one). The inner arrows of a curried function carry their own rows via the return var.
        var recursiveType = innerLambda is not null
            ? (TypeRef)new TypeRef.TFun(NewTypeVar(), NewTypeVar()) { Row = NewTypeVar() }
            : NewTypeVar();
        RecordLocalDebugInfo(slot, letRecursive.Name, recursiveType);

        int helperArity = 0;
        if (_inCoroutineBody && letRecursive.Value is Expr.Lambda lambda)
        {
            Expr body = GetInnermostBody(lambda);
            if (!IsAsyncIntrinsicCall(body) && ContainsAwaitOutsideNestedLambda(body))
            {
                helperArity = CollectLambdaParams(lambda).Count;
            }
        }
        var self = new Binding.Local(slot, recursiveType, AstSpans.GetLetRecursiveNameOrDefault(letRecursive))
        {
            CoroutineHelperArity = helperArity,
        };
        _letRecursiveSelfLocals.Add(self);
        _scopes.Push(_scopes.Peek().SetItem(letRecursive.Name, self));
        return recursiveType;
    }

    // Seed the recursive function's parameter types from its declared annotation BEFORE lowering
    // the body, so that operator-overload resolution inside the body (e.g. `a * b` on Float
    // params) sees the annotated types rather than defaulting an unresolved type var to Int.
    // Resolving the annotation against recursiveType up front also makes self-calls type-check
    // against the declared arrow. Restored after the value branches so nested lets don't inherit it.
    // Returns the previous seed state for the caller to restore.
    private (IReadOnlyList<TypeRef>? SavedTypes, int SavedCursor, Expr.Lambda? SavedTarget)
        LowerLetRecursiveSeedAnnotation(
        Expr.Lambda? innerLambda,
        TypeRef? annotationType,
        int sourceParameterCount,
        int hiddenParameterCount)
    {
        var savedAnnotationParamTypes = _annotationParamTypes;
        var savedAnnotationParamCursor = _annotationParamCursor;
        Expr.Lambda? savedAnnotationTarget = _annotationTargetLambda;
        _annotationParamTypes = null;
        _annotationParamCursor = 0;
        _annotationTargetLambda = innerLambda;
        if (annotationType is not null && innerLambda is not null)
        {
            _annotationParamTypes = Enumerable.Range(0, hiddenParameterCount)
                .Select(_ => NewTypeVar())
                .Concat(PeelAnnotationParamTypes(annotationType, sourceParameterCount))
                .ToArray();
            _annotationParamCursor = 0;
        }

        return (savedAnnotationParamTypes, savedAnnotationParamCursor, savedAnnotationTarget);
    }

    private static int CountSourceLambdaParameters(Expr value) =>
        FindInnermostLambdaUnderLets(value) is { } lambda ? CountLambdaChain(lambda) : 0;

    private bool TryGetTcoLambdaContinuation(Expr body, out Expr.Lambda continuation)
    {
        Expr current = body;
        while (true)
        {
            if (current is Expr.Lambda lambda)
            {
                continuation = lambda;
                return true;
            }
            if (current is Expr.Match
                {
                    Value: Expr.Var { Name: var dictionaryName },
                    Cases.Count: 1,
                } match
                && _traitDictionaryParameterMetadata.ContainsKey(dictionaryName))
            {
                current = match.Cases[0].Body;
                continue;
            }
            if (current is Expr.Let binding
                && _borrowedTraitDictionaryBindings.Contains(binding.Name))
            {
                current = binding.Body;
                continue;
            }
            continuation = null!;
            return false;
        }
    }

    private (List<string> Parameters, Expr Body) DescribeTcoLambdaChain(Expr.Lambda first)
    {
        List<string> parameters = [];
        Expr.Lambda current = first;
        while (true)
        {
            parameters.Add(current.ParamName);
            if (!TryGetTcoLambdaContinuation(current.Body, out Expr.Lambda continuation))
            {
                return (parameters, current.Body);
            }
            current = continuation;
        }
    }

    private void RestoreLetRecursiveAnnotationSeed(
        (IReadOnlyList<TypeRef>? SavedTypes, int SavedCursor, Expr.Lambda? SavedTarget) saved)
    {
        _annotationParamTypes = saved.SavedTypes;
        _annotationParamCursor = saved.SavedCursor;
        _annotationTargetLambda = saved.SavedTarget;
    }

    // Async tail-recursive loop: the helper's body awaits and it is defined inside a coroutine
    // body, so lower it as a task-returning closure around a transparent coroutine (awaits
    // suspend on the enclosing run; self tail calls restart the coroutine in place). Without
    // this, every await in the helper would compile to a nested blocking scheduler run.
    private (int, TypeRef) LowerLetRecursiveCoroutineHelperValue(
        Expr.LetRecursive letRecursive,
        Expr.Lambda lam,
        TypeRef recursiveType,
        LoweredValueRequest request)
    {
        var savedPending = _pendingHelperCoroutine;
        var savedHelperTco = _tcoCtx;
        _tcoCtx = null;
        _pendingHelperCoroutine = new HelperCoroutineInfo(letRecursive.Name, CollectLambdaParams(lam), GetInnermostBody(lam));

        var valueAndType = LowerLambdaRecursive(
            letRecursive.Name,
            recursiveType,
            lam,
            request: request);
        _pendingHelperCoroutine = savedPending;
        _tcoCtx = savedHelperTco;
        return valueAndType;
    }

    private (int, TypeRef) LowerLetRecursiveLambdaValue(
        Expr.LetRecursive letRecursive,
        Expr.Lambda lam2,
        TypeRef recursiveType,
        LoweredValueRequest request,
        IReadOnlyList<string>? extraSelfAliases = null,
        string? forcedLabel = null,
        IrFunctionOriginSeed? originSeed = null)
    {
        // Detect lambda chain for TCO: given (x) -> given (y) -> body
        (List<string> tcoParamNames, Expr innermostBody) = DescribeTcoLambdaChain(lam2);
        var paramCount = tcoParamNames.Count;
        var hasTailSelfCalls = HasTailSelfCalls(innermostBody, letRecursive.Name, paramCount);
        // A `head :: self(...)` producer has no tail self-call, but its recursive result is consumed by
        // exactly one constructor field, so the same loop can build the spine iteratively and fill that
        // field one iteration late (LowerConsTmc). It needs the same loop scaffold — parameter slots,
        // body label, back edge — so the context is created for that shape too.
        var hasTmcConsSelfCalls = HasTmcConsSelfCalls(innermostBody, letRecursive.Name, paramCount);

        var savedTcoCtx = _tcoCtx;
        if (hasTailSelfCalls || hasTmcConsSelfCalls)
        {
            _tcoCtx = CreateRecursiveTcoContext(letRecursive, tcoParamNames, paramCount);
            _tcoCtx.Body = innermostBody;
            RecomputeTcoParameterFlow(_tcoCtx, routed: false);
            _tcoCtx.TmcShapePresent = hasTmcConsSelfCalls;
        }
        else
        {
            _tcoCtx = null;
        }

        var valueAndType = LowerLambdaCore(
            lam2,
            letRecursive.Name,
            recursiveType,
            stackAllocateClosure: false,
            extraSelfAliases,
            forcedLabel: forcedLabel,
            originSeed: originSeed,
            request: request);

        _tcoCtx = savedTcoCtx;
        return valueAndType;
    }

    private TcoContext CreateRecursiveTcoContext(
        Expr.LetRecursive binding,
        List<string> parameterNames,
        int parameterCount)
        => CreateRecursiveTcoContext(binding.Name, GetRegisteredFunctionKey(binding), parameterNames, parameterCount);

    private TcoContext CreateRecursiveTcoContext(
        string selfName,
        FuncKey? ownershipFunction,
        List<string> parameterNames,
        int parameterCount)
    {
        var facts = GetTcoParameterOrdinalFacts(ownershipFunction);
        int evidenceCount = parameterNames.TakeWhile(parameter =>
            _traitDictionaryParameterMetadata.ContainsKey(parameter)
            || _opParamMeta.ContainsKey(parameter)).Count();
        IReadOnlySet<int> Shift(IReadOnlySet<int> ordinals) => ordinals
            .Select(ordinal => ordinal + evidenceCount)
            .ToHashSet();
        HashSet<int> loopInvariant = Enumerable.Range(0, evidenceCount)
            .Concat(Shift(facts.LoopInvariant))
            .ToHashSet();
        PatternBindingOwnershipFact[] patternBindings = GetPatternBindingOwnershipFacts(ownershipFunction)
            .Select(fact => fact.RootParameterOrdinal < 0
                ? fact
                : fact with { RootParameterOrdinal = fact.RootParameterOrdinal + evidenceCount })
            .ToArray();
        return new TcoContext(
            selfName, parameterCount, parameterNames, loopInvariant,
            Shift(facts.ArenaSelfContainedListRebuild),
            Shift(facts.FreshClosureRebuild),
            Shift(facts.BytesProvenanceSafeListRebuild),
            Shift(facts.AffineConsList),
            Shift(facts.ConsumedListTail),
            Shift(facts.BorrowInspectOnly),
            Shift(facts.AffineSelfAppendOnly),
            patternBindings)
        {
            InTailPosition = false,
            OwnershipFunction = ownershipFunction,
        };
    }

    // Value is a let-chain of alias bindings (injected by the module system) wrapping a lambda.
    // Process each alias let into scope first, then lower the innermost lambda with the
    // self-reference (selfName) set so that recursive calls use Binding.Self rather than
    // capturing the uninitialized slot value (which would be 0 at closure-creation time).
    //
    // Self-aliases (let unmangledName = mangledSelf) must NOT be processed as regular lets
    // because the mangled slot is uninitialized at this point. Instead, they are collected
    // as selfAliases and given Binding.Self treatment inside LowerLambdaCore.
    private (int, TypeRef) LowerLetRecursiveAliasChainValue(
        Expr.LetRecursive letRecursive,
        Expr.Lambda innerLambda,
        TypeRef recursiveType,
        LoweredValueRequest request)
    {
        var savedTcoCtx = _tcoCtx;
        _tcoCtx = null;

        int aliasCount = 0;
        List<string>? selfAliases = null;
        var aliasExpr = letRecursive.Value;
        while (aliasExpr is Expr.Let aliasLet)
        {
            if (aliasLet.Value is Expr.Var selfVar && string.Equals(selfVar.Name, letRecursive.Name, StringComparison.Ordinal))
            {
                // Self-alias: let unmangledName = mangledSelf — skip slot capture, pass as Binding.Self alias.
                selfAliases ??= new List<string>();
                selfAliases.Add(aliasLet.Name);
            }
            else
            {
                var (aliasValueTemp, aliasValueType) = LowerExpr(
                    aliasLet.Value,
                    request);
                int aliasSlot = NewLocal();
                Emit(new IrInst.StoreLocal(aliasSlot, aliasValueTemp));
                RecordLocalDebugInfo(aliasSlot, aliasLet.Name, aliasValueType);
                var aliasScheme = Generalize(Prune(aliasValueType));
                RecordHoverScheme(AstSpans.GetLetNameOrDefault(aliasLet), aliasLet.Name, aliasScheme);
                PushLetScope(aliasLet, aliasSlot, aliasScheme);
                aliasCount++;
            }

            aliasExpr = aliasLet.Body;
        }

        var valueAndType = LowerLambdaRecursive(
            letRecursive.Name,
            recursiveType,
            innerLambda,
            selfAliases: selfAliases,
            request: request);

        for (int i = 0; i < aliasCount; i++)
        {
            _scopes.Pop();
        }

        _tcoCtx = savedTcoCtx;
        return valueAndType;
    }

    // Unifies the lowered value with the self-type (and the declared annotation, if any), records
    // hover info, and stores the closure into the recursive slot.
    private void LowerLetRecursiveFinalizeValue(
        Expr.LetRecursive letRecursive,
        int slot,
        TypeRef recursiveType,
        (int valTemp, TypeRef valType) valueAndType,
        IReadOnlyList<TraitConstraint> inferredRequirements,
        IReadOnlyList<TraitConstraint> writtenRequirements,
        TypeRef? exposedType,
        int hiddenDictionaryCount,
        bool needsLateTraitTypeHint)
    {
        TypeRef schemeType;
        using (PushDiagnosticSpan(GetSpan(letRecursive.Value)))
        {
            Unify(recursiveType, valueAndType.valType);
            schemeType = recursiveType;
            if (exposedType is not null)
            {
                TypeRef cursor = PeelRecursiveTraitDictionaryParameters(
                    letRecursive,
                    recursiveType,
                    hiddenDictionaryCount);
                Unify(exposedType, cursor);
                schemeType = exposedType;
            }
        }
        IReadOnlyList<TraitConstraint> requirements = SelectBindingConstraints(
            IsInferredTraitBinding(letRecursive) ? writtenRequirements : inferredRequirements,
            writtenRequirements,
            schemeType,
            GetBindingSpan(letRecursive),
            letRecursive.Name.StartsWith("__trait_validate_implementation_", StringComparison.Ordinal)
                || letRecursive.Name.StartsWith("__trait_impl_", StringComparison.Ordinal),
            SuppressSourceConstraintDiagnostics(letRecursive.Name));
        ImmutableSortedDictionary<string, Binding> selfScope = _scopes.Pop();
        TypeScheme recursiveScheme = GeneralizeBindingType(Prune(schemeType), requirements);
        TypeScheme sourceScheme = RecursiveSourceScheme(selfScope[letRecursive.Name], recursiveScheme);
        RegisterRecursiveBindingSchemes(letRecursive, recursiveScheme, schemeType);
        RecordInferredTraitBindingElaboration(
            letRecursive,
            sourceScheme,
            writtenRequirements,
            inferredRequirements,
            needsLateTraitTypeHint);
        if (hiddenDictionaryCount > 0)
        {
            TraitDictionaryFunctionInfo? dictionaryInfo =
                _traitDictionaryFunctionsByRecursiveBinding.GetValueOrDefault(TraitBindingKey(letRecursive));
            RegisterTraitDictionaryScheme(recursiveScheme, dictionaryInfo);
        }
        _scopes.Push(selfScope.SetItem(
            letRecursive.Name,
            new Binding.Scheme(
                slot,
                recursiveScheme,
                AstSpans.GetLetRecursiveNameOrDefault(letRecursive))
            {
                CoroutineHelperArity = selfScope[letRecursive.Name].CoroutineHelperArity,
            }));
        ValidateBindingConstraintBoundary(
            recursiveScheme,
            GetSpan(letRecursive));
        RecordHoverScheme(
            AstSpans.GetLetRecursiveNameOrDefault(letRecursive),
            letRecursive.Name,
            sourceScheme,
            GetDeclaredHoverParameterNames(letRecursive.Value));
        Emit(new IrInst.StoreLocal(slot, valueAndType.valTemp));
        RegisterLoweredRecursiveFunctionIdentity(letRecursive, slot, recursiveScheme);
        RegisterNestedRecursiveFunctionLabel(letRecursive, slot, valueAndType.valTemp);
    }

    // Replay uses an inferred signature exactly like a written source annotation. A
    // coroutine factory's physical Task result must stay private to its closure slot.
    private TypeScheme RecursiveSourceScheme(Binding binding, TypeScheme scheme) =>
        binding.CoroutineHelperArity > 0 && CoroutineHelperSourceType(scheme.Body, binding.CoroutineHelperArity) is { } body
            ? new TypeScheme(scheme.Quantified, body, scheme.Constraints)
            : scheme;

    // A `let recursive` helper declared inside a function body is called through its local slot,
    // whose closure has a statically known code label just as a top-level one does. Registering it
    // lets a call to the helper resolve the helper's compiled result ownership; without it, a
    // helper that returns a reference-counted result hands it to a caller that treats it as an
    // arena value and never releases it.
    private void RegisterNestedRecursiveFunctionLabel(Expr.LetRecursive letRecursive, int slot, int valueTemp)
    {
        if (_lambdaDepth == 0
            || letRecursive.Value is not Expr.Lambda
            || Environment.GetEnvironmentVariable("GRC_NO_NESTEDRECURSIVELABEL") is not null)
        {
            return;
        }

        string? label = _inst.LastOrDefault(instruction => instruction is IrInst.MakeClosure { Target: var target } && target == valueTemp) switch
        {
            IrInst.MakeClosure closure => closure.FuncLabel,
            _ => null,
        };
        if (label is not null)
        {
            _knownFunctionLabelsBySlot[slot] = label;
        }
    }

    private void RegisterLoweredRecursiveFunctionIdentity(
        Expr.LetRecursive letRecursive,
        int slot,
        TypeScheme recursiveScheme)
    {
        // Register an empty-env recursive top-level function so a specialization generated later (in an
        // isolated scope) can reference it by-label — as static code with a null env — rather than
        // capturing it. Its self-recursion already goes through Binding.Self, so it captures nothing.
        // This is what lets a parallel specialization call the module's list helpers across a fork
        // boundary without materializing an arena closure a worker could race. Guarded like the
        // non-recursive registration below: exactly this function's own depth-0 lambda was lowered last.
        // Generalize against the parent scope (pop the self-binding first) so the scheme quantifies the
        // function's own type vars — otherwise the self-binding keeps them in the environment and two
        // specializations at different element types would share (and conflict on) one monotype.
        if (_lambdaDepth == 0 && _lastLoweredLambdaEmptyEnv && letRecursive.Value is Expr.Lambda)
        {
            var helperScheme = FreshenScheme(recursiveScheme);
            CopyTraitDictionarySchemeRegistration(recursiveScheme, helperScheme);
            _topLevelFunctionRefs[letRecursive.Name] = (_lastLoweredLambdaLabel, helperScheme);
            _knownFunctionLabelsBySlot[slot] = _lastLoweredLambdaLabel;
            _functionNameByLabel[_lastLoweredLambdaLabel] = letRecursive.Name;
            RegisterOwnershipFunctionLabel(_lastLoweredLambdaLabel, letRecursive);
        }
        else if (_lambdaDepth == 0 && letRecursive.Value is Expr.Lambda)
        {
            // A capturing top-level `let recursive` (one whose body calls another top-level helper, so
            // its own closure environment is non-empty) still has a statically known code label at this
            // declaration site — mirrors LowerLetRegisterKnownFunctionIdentity's own fallback for a
            // plain, non-recursive top-level let. Without this, a recursive function's result is never
            // resolvable by TryResolveKnownFunctionResultOwnership at any of its call sites (the
            // resultLabel -> function name reverse lookup always misses), silently discarding
            // FunctionOwnershipSummary.ResultProvenance for every non-trivial recursive function in a
            // program — not just an unresolved edge case, but the common case, since a recursive helper
            // calling any sibling top-level function is the ordinary shape, not the exception.
            _knownFunctionLabelsBySlot[slot] = _lastLoweredLambdaLabel;
            _functionNameByLabel[_lastLoweredLambdaLabel] = letRecursive.Name;
            RegisterOwnershipFunctionLabel(_lastLoweredLambdaLabel, letRecursive);
        }
    }

    private TypeRef PeelRecursiveTraitDictionaryParameters(
        Expr.LetRecursive binding,
        TypeRef runtimeType,
        int dictionaryCount)
    {
        TypeRef cursor = runtimeType;
        for (int index = 0; index < dictionaryCount; index++)
        {
            cursor = Prune(cursor);
            if (cursor is TypeRef.TFun function)
            {
                cursor = function.Ret;
                continue;
            }
            ReportDiagnostic(
                GetSpan(binding.Value),
                $"Internal trait evidence elaboration for recursive binding '{binding.Name}' lost a dictionary parameter.",
                InvalidTraitDeclarationCode);
            break;
        }
        return cursor;
    }



































    private (int, TypeRef) LowerIf(
        Expr.If iff,
        LoweredValueRequest request)
    {
        using var diagnosticSpan = PushDiagnosticSpan(iff);
        // Condition is NOT in tail position
        var savedTailPos = _tcoCtx?.InTailPosition ?? false;
        if (_tcoCtx is not null) _tcoCtx.InTailPosition = false;

        var (cTemp, cType) = LowerExpr(iff.Cond);
        var ct = Prune(cType);
        Unify(ct, new TypeRef.TBool());

        var elseLabel = NewLabel("else");
        var endLabel = NewLabel("endif");

        Emit(new IrInst.JumpIfFalse(cTemp, elseLabel));

        // Both branches ARE in tail position (if the if itself is)
        if (_tcoCtx is not null) _tcoCtx.InTailPosition = savedTailPos;

        // In-place reuse: only one branch runs at a time, so a live reuse token is available to each
        // independently. Snapshot before Then, restore before Else, so both branches may reuse the
        // same dead cell (at runtime only one does).
        var reuseTokensAtIf = new List<ReuseToken>(_reuseTokens);
        request = WithReconcilableFreshStringJoinRequest(iff, request);
        bool normalizeStaticStringBranches = ShouldNormalizeStaticStringIfBranches(iff, request);

        List<(OwnershipInfo Info, ResourceReleaseKind ReleaseKind)>? releaseKindsAtIf = SnapshotForClosureBranches(request);
        int slot = NewLocal();
        EnterGeneralRcBranch(endLabel, 0);
        var (tTemp, thenType) = LowerIfBranchIntoSlot(iff.Then, iff.Else, request, null, normalizeStaticStringBranches, slot, out IrInst.StoreLocal thenStore);
        LeaveGeneralRcBranch();

        Emit(new IrInst.Jump(endLabel));
        Emit(new IrInst.Label(elseLabel));

        _reuseTokens.Clear();
        _reuseTokens.AddRange(reuseTokensAtIf);
        ClosureBranchMoves? closureMoves = UndoClosureMovesForElse(releaseKindsAtIf, _inst.Count - 2);

        if (_tcoCtx is not null) _tcoCtx.InTailPosition = savedTailPos;
        EnterGeneralRcBranch(endLabel, 1);
        var (eTemp, elseType) = LowerIfBranchIntoSlot(iff.Else, iff.Then, request, thenType, normalizeStaticStringBranches, slot, out IrInst.StoreLocal elseStore);
        LeaveGeneralRcBranch();
        SettleClosureBranchMoves(closureMoves, endLabel);

        // if expression result: put into a temp (phi) by storing chosen into target
        int target = NewTemp();
        Emit(new IrInst.Label(endLabel));
        Emit(new IrInst.LoadLocal(target, slot));

        if (_tcoCtx is not null) _tcoCtx.InTailPosition = false;

        var resultType = thenType is TypeRef.TNever ? elseType : thenType;
        MarkIfJoinResult(target, iff, (tTemp, thenType, thenStore), (eTemp, elseType, elseStore), Prune(resultType));
        return (target, Prune(resultType));
    }

    // Whether a branch of a control-flow join contributes a runtime-managed value even though its
    // temp carries no such fact: it returns a runtime-managed TCO parameter (RC but owned by the
    // parameter's own release machinery), or it is the empty list literal of a list-typed join (nil is
    // a valid runtime-managed list value; every list retain and release is nil-guarded). Without this a
    // loop such as `match xs with | [] -> [] | h :: t -> if small(h) then loop(t) else xs` loses the
    // join's RC marking, the exit transfer never engages, and the parameter it returns is released.
    private bool BranchJoinsRuntimeManagedResult(Expr branch, TypeRef resultType)
    {
        Expr result = branch;
        while (result is Expr.Let let)
        {
            result = let.Body;
        }

        return result switch
        {
            Expr.Var variable => Lookup(variable.Name) is Binding.Local local && IsRuntimeManagedTcoParamSlot(local)
                || IsRuntimeManagedPatternOwnerOfTcoParameter(variable),
            Expr.ListLit { Elements.Count: 0 } => Prune(resultType) is TypeRef.TList,
            _ => false,
        };
    }

    // A pattern binding destructured from a runtime-managed TCO parameter: RC, owned by the pattern
    // owner's own release.
    private bool IsRuntimeManagedPatternOwnerOfTcoParameter(Expr.Var variable)
        => LookupOwnedValue(variable.Name) is
        { PerceusPatternOwner: true, IsDropped: false, PerceusRootParameterSlot: >= 0 } owner
            && _tcoCtx is { } tco
            && tco.IsRuntimeManagedSlot(owner.PerceusRootParameterSlot);

    // A pattern binding of a loop parameter whose type is still unresolved when the branch returning
    // it is lowered (a generic walk whose element type a later arm fixes), when its owner requires a
    // protective reference and belongs to the scope the branch closes, whose exit releases it right
    // after the branch (`| last :: [] -> last`; a binding of an enclosing arm is handed to the result
    // by that arm's own exit). Once the type resolves FinalizePerceusPatternBindingOwners places the
    // owner's reference whenever the parameter is on the reference-counted heap or the binding is a
    // string, with the owner's release cancelling it unless the branch returning the binding keeps
    // a reference of its own (TransferDeferredPatternOwnerResult): the loop's exit then releases the
    // parameter, and the value the function returns with it. Returns the owner.
    private OwnershipInfo? DeferredProtectedPatternOwner(Expr.Var variable)
    {
        if (LookupOwnedValue(variable.Name) is not
            { PerceusPatternOwner: true, IsDropped: false, PerceusRootParameterSlot: >= 0, Type: { } bindingType } owner
            || _tcoCtx is not { } tco
            || !AllowsParallelWorkerIndependentRcPlacement
            || Prune(bindingType) is not TypeRef.TVar
            || _ownershipScopes.Count == 0
            || !_ownershipScopes.Peek().TryGetValue(variable.Name, out OwnershipInfo? scoped)
            || !ReferenceEquals(scoped, owner))
        {
            return null;
        }

        bool protectedBinding = tco.PatternBindingOwnershipFacts.Any(fact =>
            string.Equals(fact.BindingName, variable.Name, StringComparison.Ordinal) && fact.RequiresProtectiveDup);
        return protectedBinding ? owner : null;
    }

    // An owned reference to the binding a branch returns under DeferredProtectedPatternOwner: a retain
    // of a value inside the reference-counted region, a copy of one outside it (the parameter walked
    // is an arena list, and a string of its the caller's arena reset after the call would reclaim
    // under a result handed over as owned). The retain is the owner's marker, made a runtime retain
    // with the owner's protective reference once the binding's type is known; the copy is a string
    // copy that ResolveDeferredTupleMaterializations makes an alias when the type resolves to
    // anything else. The join reads the result as a reference of its own once the type is a string.
    private int TransferDeferredPatternOwnerResult(int branchTemp, OwnershipInfo owner)
    {
        int referenceCountedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(referenceCountedTemp, branchTemp));
        int resultSlot = NewLocal();
        string copyLabel = NewLabel("deferred_owner_copy");
        string doneLabel = NewLabel("deferred_owner_done");
        Emit(new IrInst.JumpIfFalse(referenceCountedTemp, copyLabel));
        int retainedTemp = NewTemp();
        Emit(new IrInst.RcDup(retainedTemp, branchTemp));
        Emit(new IrInst.StoreLocal(resultSlot, retainedTemp));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(copyLabel));
        int copiedTemp = NewTemp();
        Emit(new IrInst.CopyOutArena(
            copiedTemp, branchTemp, StaticSizeBytes: -1, RuntimeManaged: true,
            IrInst.CopyOutPurpose.RcNormalization, DeferredElementType: owner.Type));
        _hasDeferredTupleMaterializations = true;
        Emit(new IrInst.StoreLocal(resultSlot, copiedTemp));
        Emit(new IrInst.Label(doneLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        RecordDeferredPatternOwnerArmTemp(resultTemp, owner);
        return resultTemp;
    }

    // An if-branch that returns a Perceus pattern owner keeps a reference of its own. The owner's
    // release is emitted once after the whole if (the loop-continuing branch has already re-consed or
    // dropped it), so unlike a match arm, whose scope exit can transfer the owner into the result,
    // the branch must retain; the marker becomes a runtime retain when the root parameter is
    // runtime-managed. Every other returned binding transfers exactly as a match arm's would, except
    // that only a match arm (`matchArm`) owns bindings of its own: an `if` branch outside tail
    // position returning an owner bound before the `if` takes a reference of its own, since the
    // binding's release follows the whole `if` and code after it may read the binding.
    private int TransferDirectRuntimeManagedBranchResult(Expr branch, int branchTemp, bool tailPosition, bool matchArm)
    {
        Expr result = branch;
        while (result is Expr.Let let)
        {
            result = let.Body;
        }

        if (result is Expr.Var variable && IsRuntimeManagedPatternOwnerOfTcoParameter(variable))
        {
            int retainedTemp = DuplicatePerceusPatternOwnerForAggregate(result, branchTemp);
            if (retainedTemp != branchTemp)
            {
                RecordRetainedPatternOwnerArmTemp(retainedTemp);
            }

            return retainedTemp;
        }

        if (result is Expr.Var deferred
            && Environment.GetEnvironmentVariable("GRC_NO_DEFERREDPATTERNOWNER") is null
            && DeferredProtectedPatternOwner(deferred) is { } deferredOwner)
        {
            return TransferDeferredPatternOwnerResult(branchTemp, deferredOwner);
        }

        // A loop exit returning a heap field of a loop parameter hands out a child the exit's
        // release of that parameter would free, so the read takes a reference of its own.
        if (tailPosition
            && result is Expr.QualifiedVar field
            && _tcoCtx is { } tco
            && Lookup(field.Module) is Binding.Local receiver
            && tco.ParamSlots.Contains(receiver.Slot)
            && IsHeapTemp(branchTemp)
            && _tempOwnershipFacts[branchTemp].Type is { } fieldType)
        {
            return DuplicateTcoParameterReadForAggregate(receiver, branchTemp, fieldType);
        }

        if (result is Expr.Var borrowing && BorrowsLiveRuntimeOwner(borrowing))
        {
            return NormalizeBranchResultBorrowingRuntimeOwner(branchTemp);
        }

        if (!matchArm)
        {
            int armOwnerCopy = NormalizeIfBranchBorrowingArmOwner(branch, result, branchTemp);
            if (armOwnerCopy != branchTemp)
            {
                return armOwnerCopy;
            }
        }

        return TransferDirectRuntimeManagedMatchResult(branch, branchTemp, matchArm, tailPosition);
    }

    // An arena binding that stores children of a reference-counted owner still alive in this frame:
    // the owner's scope releases it, so the binding cannot leave that scope as it is.
    private bool BorrowsLiveRuntimeOwner(Expr.Var variable)
        => LookupOwnedValue(variable.Name) is
        { RuntimeManaged: false, IsDropped: false, BorrowedRuntimeOwners: { Count: > 0 } borrowed }
            && borrowed.Exists(owner => owner is { IsDropped: false, RuntimeManaged: true }
                && owner.FrameDepth == _lambdaDepth);

    // A branch returning such a binding copies it onto the reference-counted heap. The copy takes
    // its own reference to every reference-counted child it shares, so the owners' releases at
    // their scope exits leave it intact, and the branch result is owned like any other.
    private int NormalizeBranchResultBorrowingRuntimeOwner(int branchTemp)
    {
        if (!_tempOwnershipFacts.TryGetValue(branchTemp, out LoweredTempOwnershipFact? fact)
            || fact.Type is not { } type
            || _inCoroutineBody)
        {
            return branchTemp;
        }

        TypeRef resultType = Prune(type);
        if (!CanNormalizeIntoOwnedRuntimeValue(resultType))
        {
            return branchTemp;
        }

        int ownedTemp = EmitRuntimeManagedTcoParamCopy(branchTemp, resultType);
        MarkRuntimeManagedTemp(ownedTemp);
        return ownedTemp;
    }

    // The value types the guarded normalization turns into an owned reference-counted value: a
    // reference-counted source is retained, an arena one copied with its reference-counted parts
    // shared and retained.
    private bool CanNormalizeIntoOwnedRuntimeValue(TypeRef type)
        => Prune(type) switch
        {
            TypeRef.TList list => TryGetRuntimeManagedListHeadCopy(list.Element, out _)
                || (Environment.GetEnvironmentVariable("GRC_NO_WIDELISTRESULT") is null && CanRuntimeManageTcoListElement(list.Element)),
            TypeRef.TNamedType named => IsRuntimeNormalizableParameterType(named) && CanDeepCopyOutAdt(named),
            TypeRef.TStr => true,
            _ => false,
        };

    private (int Temp, TypeRef Type) LowerIfElseBranch(
        Expr expression,
        LoweredValueRequest request,
        TypeRef expectedType,
        bool normalizeStaticString)
    {
        using var diagnosticContext = PushDiagnosticContext("in if branches");
        return LowerIfBranch(expression, request.WithExpectedType(expectedType), normalizeStaticString);
    }

    private (int Temp, TypeRef Type) LowerIfBranch(
        Expr branch,
        LoweredValueRequest request,
        bool normalizeStaticString)
        => (normalizeStaticString ? TryLowerStaticStringNormalizedBranch(branch, request) : null)
            ?? LowerExpr(branch, request).AsPair();

    // One branch of an if, lowered exclusively of its sibling (the then branch without an expected
    // type, the else branch expected to have the then branch's type), its owner reference
    // transferred to the join, and stored into the join slot.
    private (int Temp, TypeRef Type) LowerIfBranchIntoSlot(
        Expr branch,
        Expr sibling,
        LoweredValueRequest request,
        TypeRef? expectedType,
        bool normalizeStaticString,
        int slot,
        out IrInst.StoreLocal store)
    {
        var credits = BeginExclusiveBranch([sibling]);
        var (temp, type) = expectedType is null
            ? LowerIfBranch(branch, request, normalizeStaticString)
            : LowerIfElseBranch(branch, request, expectedType, normalizeStaticString);
        EndExclusiveBranch(credits);
        temp = NormalizeParameterPassthroughBranch(branch, temp);
        temp = TransferDirectRuntimeManagedBranchResult(branch, temp, _tcoCtx?.InTailPosition ?? false, matchArm: false);
        Emit(new IrInst.StoreLocal(slot, temp));
        store = (IrInst.StoreLocal)_inst[^1];
        return (temp, Prune(type));
    }

    private void MarkUniformRuntimeManagedResult(
        int resultTemp,
        Expr leftBranch,
        int leftTemp,
        Expr rightBranch,
        int rightTemp,
        TypeRef resultType)
    {
        bool runtimeManaged =
            (IsRuntimeManagedResultTemp(leftTemp) || BranchJoinsRuntimeManagedResult(leftBranch, resultType))
            && (IsRuntimeManagedResultTemp(rightTemp) || BranchJoinsRuntimeManagedResult(rightBranch, resultType));
        RecordControlFlowJoinTemp(
            resultTemp,
            resultType,
            runtimeManaged,
            IsNewlyProducedRcTemp(leftTemp) && IsNewlyProducedRcTemp(rightTemp));
    }

    private (int, TypeRef) LowerLambda(
        Expr.Lambda lam,
        bool stackAllocateClosure = false,
        LoweredValueRequest request = default)
    {
        return LowerLambdaCore(
            lam,
            null,
            null,
            stackAllocateClosure,
            request: request);
    }

    private (int, TypeRef) LowerLambdaRecursive(
        string selfName,
        TypeRef selfType,
        Expr.Lambda lam,
        bool stackAllocateClosure = false,
        IReadOnlyList<string>? selfAliases = null,
        LoweredValueRequest request = default)
    {
        return LowerLambdaCore(
            lam,
            selfName,
            selfType,
            stackAllocateClosure,
            selfAliases,
            request: request);
    }

    private (int, TypeRef) LowerLambdaCore(
        Expr.Lambda lam,
        string? selfName,
        TypeRef? selfType,
        bool stackAllocateClosure,
        IReadOnlyList<string>? selfAliases = null,
        RecursiveGroupContext? recursiveGroup = null,
        string? forcedLabel = null,
        IrFunctionOriginSeed? originSeed = null,
        LoweredValueRequest request = default)
    {
        _usesClosures = true;

        // The row variable becomes the body's ambient row: every operation performed and capability-performing call made while
        // lowering the body inserts its capabilities there, so the arrow ends up carrying exactly the
        // capabilities the body performs (open, generalized at the enclosing let).
        var (paramTy, retTy, rowTy, funTy) = CreateLambdaTypes();
        LowerLambdaCoreApplyExpectedType(request, funTy);
        LowerLambdaCoreSeedParamType(lam, paramTy);

        // Compute free variables for capture, then allocate and fill the env at the creation site.
        var (free, captures, envPtrTemp, knownCaptureLabels, captureAllocIndex, captureFillRanges) =
            LowerLambdaCoreBuildEnv(lam, selfName, recursiveGroup, stackAllocateClosure, request);

        string? sharedTraitMethodKey = LowerLambdaCoreClaimSharedTraitMethodKey(selfName, selfAliases);
        if (LowerLambdaCoreReuseSharedTraitMethod(sharedTraitMethodKey, captures, envPtrTemp, stackAllocateClosure, request) is { } sharedClosureTemp) return (sharedClosureTemp, funTy);

        string label = MarkGeneralRcInProgress(forcedLabel ?? $"lambda_{_nextLambdaId++}", retTy);
        LinkLambdaLabel(label, lam);
        var (placementFrame, savedFrame, argSlot) = LowerLambdaCoreEnterFunction(
            lam, label, paramTy, free, captures, knownCaptureLabels, selfName, selfType, selfAliases, recursiveGroup, originSeed);

        var (isChainLambda, isInnermostTco, reuseEntryCopies, specElidedAccs, reuseInsertIndex) =
            LowerLambdaCoreSetupTco(lam, label, captures);

        var outerTcoCtx = LowerLambdaCoreSuspendOuterTco(isChainLambda, lam);
        var savedTcoCtx = isInnermostTco ? outerTcoCtx : null;
        if (savedTcoCtx is not null) savedTcoCtx.ResultType = retTy;
        var (bodyTemp, bodyType) = LowerLambdaCoreLowerBodyWithNormalizedParameter(lam, label, paramTy, argSlot, rowTy, retTy, selfName);
        if (isInnermostTco && savedTcoCtx is not null) savedTcoCtx.InTailPosition = false;

        LowerLambdaCoreFinalizeTcoOwnership(
            lam, reuseEntryCopies, savedTcoCtx, reuseInsertIndex, specElidedAccs, bodyTemp);
        LowerLambdaCoreNormalizeAlwaysReturnedParameter(lam, label, argSlot, paramTy);

        _tcoCtx = outerTcoCtx;
        if (isChainLambda) _tcoCtx!.DescendingChain = isChainLambda;

        bodyTemp = savedTcoCtx is { TmcActivated: true } tmc ? LowerLambdaCoreCloseTmcChain(tmc, bodyTemp) : bodyTemp;
        bodyTemp = FinishLoopFunctionResult(label, ReleaseNormalizedParameterBehindResult(lam, label, argSlot, paramTy, KeepPredictedRuntimeManagedResult(label, FinalizeLambdaBodyOwnership(lam.Body, bodyTemp, bodyType, retTy), bodyType), bodyType, savedTcoCtx is null && !isChainLambda), bodyType, savedTcoCtx is { TmcActivated: true }, savedTcoCtx);
        RecordReturnedClosureLabel(label, bodyTemp);
        // Accurate regardless of *why* the result is RuntimeManaged (fresh construction, TCO accumulator
        // representation, closure capture — see _bodyRuntimeManagedByLabel's own doc). Threaded to this
        // lambda's own MakeClosure call below (read before RestoreFrame restores the enclosing temp facts)
        // and persisted by label for LowerVarUnbound/Binding.Self, which reconstruct a reference to this
        // same already-compiled function from a different scope later.
        bool bodyRuntimeManaged = LambdaBodyResultRuntimeManaged(label, argSlot, bodyTemp, savedTcoCtx is null && !isChainLambda);
        _bodyRuntimeManagedByLabel[label] = bodyRuntimeManaged;
        BackfillSelfClosureResultOwnership(label, bodyRuntimeManaged);
        RecordTrivialParameterFieldAccessorLabel(label, argSlot, bodyTemp, bodyType);
        LowerLambdaCoreEmitTcoExitReleases(lam, savedTcoCtx, bodyTemp, bodyType, bodyRuntimeManaged);
        Emit(new IrInst.Return(LowerLambdaCoreFinishStageResult(lam, bodyTemp, bodyType, bodyRuntimeManaged)));

        IrFunction loweredFunction = LowerLambdaCoreFinishFunction(label, placementFrame.Origin);
        LowerLambdaCoreRestoreFrame(savedFrame);
        LowerLambdaCoreLeaveFunctionPlacement(placementFrame);

        return LowerLambdaCoreFinalize(
            selfName, captures, captureAllocIndex, captureFillRanges, loweredFunction,
            label, envPtrTemp, stackAllocateClosure, bodyRuntimeManaged, request, funTy, sharedTraitMethodKey);
    }

    // Records the TCO parameter identity and placement frame of the function about to be built,
    // saves the enclosing function's lowering state, and opens the new function's scope with its
    // parameter, captures, and self bindings.
    private (LambdaFunctionPlacementFrame Placement, LowerLambdaCoreFrame Saved, int ArgSlot) LowerLambdaCoreEnterFunction(
        Expr.Lambda lam,
        string label,
        TypeRef paramTy,
        HashSet<string> free,
        IReadOnlyList<string> captures,
        IReadOnlyDictionary<int, string> knownCaptureLabels,
        string? selfName,
        TypeRef? selfType,
        IReadOnlyList<string>? selfAliases,
        RecursiveGroupContext? recursiveGroup,
        IrFunctionOriginSeed? originSeed)
    {
        RecordTcoParamIdentity(lam, paramTy, label);
        EnterElementSpecializationFunction(label);
        LambdaFunctionPlacementFrame placementFrame =
            LowerLambdaCoreEnterFunctionPlacement(lam, label, originSeed);
        LowerLambdaCoreFrame savedFrame = LowerLambdaCoreSaveFrame(label, captures);
        _enclosingScopesByLabel[label] = savedFrame.Scopes;
        NoteLetBoundFunction(label);
        int argSlot = LowerLambdaCoreResetFrame();
        RecordLocalDebugInfo(argSlot, lam.ParamName, paramTy);
        LowerLambdaCoreBuildScope(lam, label, paramTy, argSlot, free, captures, knownCaptureLabels, selfName, selfType, selfAliases, recursiveGroup, savedFrame.Scopes);
        PushAdoptionStage(lam, label, paramTy, captures, selfName is not null || recursiveGroup is not null, placementFrame.Origin);
        return (placementFrame, savedFrame, argSlot);
    }

    // A concrete trait instance method's implementation lambda is compiled once per sharing key;
    // every later construction of that dictionary in the same context reuses the function and
    // emits only its environment and closure object, provided the site captures the same names.
    private int? LowerLambdaCoreReuseSharedTraitMethod(
        string? sharedTraitMethodKey,
        IReadOnlyList<string> captures,
        int envPtrTemp,
        bool stackAllocateClosure,
        LoweredValueRequest request)
    {
        if (sharedTraitMethodKey is null
            || !_sharedTraitMethodLambdas.TryGetValue(sharedTraitMethodKey, out SharedTraitMethodLambda? shared)
            || shared.StackAllocateClosure != stackAllocateClosure
            || !shared.Captures.SequenceEqual(captures, StringComparer.Ordinal))
        {
            return null;
        }

        return LowerLambdaCoreMakeClosure(
            shared.Label, envPtrTemp, captures, stackAllocateClosure, shared.BodyRuntimeManaged, request);
    }

    // Claims the pending shared-lambda key when this lambda is the one bound to the instance's
    // self-tie, by its own recursive name or by an alias of it (a `let recursive helper = ... in
    // helper` implementation value binds the tie as an alias of the helper), so nested lambdas
    // keep their own functions.
    private string? LowerLambdaCoreClaimSharedTraitMethodKey(string? selfName, IReadOnlyList<string>? selfAliases)
    {
        _claimedSharedTraitMethodLambda = false;
        if (_pendingSharedTraitMethodLambda is not { } pending)
        {
            return null;
        }

        bool bindsTie = string.Equals(selfName, pending.SelfName, StringComparison.Ordinal)
            || (selfAliases is not null && selfAliases.Contains(pending.SelfName, StringComparer.Ordinal));
        if (!bindsTie)
        {
            return null;
        }

        _pendingSharedTraitMethodLambda = null;
        _claimedSharedTraitMethodLambda = true;
        return pending.Key;
    }

    // True when this function's ENTIRE instruction stream — read directly off _inst, which
    // LowerLambdaCoreResetFrame cleared for this function alone — is exactly a borrowed field read
    // of its own parameter: LoadLocal(argSlot), an optional Borrow forwarding that same value, then
    // GetAdtField reading bodyTemp from it. Nothing else may appear; a call, an allocation, or any
    // further transformation before the field read means the returned reference cannot be assumed
    // to be that field's own, unmodified value.
    private bool IsTrivialParameterFieldAccessorBody(int argSlot, int bodyTemp)
    {
        if (_inst.Count is not (2 or 3)
            || _inst[0] is not IrInst.LoadLocal { Slot: var loadedSlot } load
            || loadedSlot != argSlot)
        {
            return false;
        }

        int fieldPtrTemp = load.Target;
        int fieldInstructionIndex = 1;
        if (_inst.Count == 3)
        {
            if (_inst[1] is not IrInst.Borrow { SourceTemp: var borrowSource } borrow
                || borrowSource != load.Target)
            {
                return false;
            }

            fieldPtrTemp = borrow.Target;
            fieldInstructionIndex = 2;
        }

        return _inst[fieldInstructionIndex] is IrInst.GetAdtField { Ptr: var fieldPtr } field
            && fieldPtr == fieldPtrTemp
            && field.Target == bodyTemp;
    }

    // Restricted to a Shallow-copyable field (Str/Bytes/a copy-type-field ADT): the call-site
    // retain this enables (LowerAppliedClosureCall) emits a plain (non-nullable) RcDup, which a
    // List field's possible empty/null (0) representation would corrupt.
    private void RecordTrivialParameterFieldAccessorLabel(string label, int argSlot, int bodyTemp, TypeRef bodyType)
    {
        if (IsTrivialParameterFieldAccessorBody(argSlot, bodyTemp)
            && GetCopyOutKind(bodyType, out _) == CopyOutKind.Shallow)
        {
            _isTrivialParameterFieldAccessorByLabel.Add(label);
        }
    }

    private (int, TypeRef) LowerLambdaCoreFinalize(
        string? selfName,
        IReadOnlyList<string> captures,
        int captureAllocIndex,
        List<CaptureFillRange>? captureFillRanges,
        IrFunction loweredFunction,
        string label,
        int envPtrTemp,
        bool stackAllocateClosure,
        bool bodyRuntimeManaged,
        LoweredValueRequest request,
        TypeRef funTy,
        string? sharedTraitMethodKey = null)
    {
        captures = LowerLambdaCorePruneDeadCaptures(
            selfName, captures, captureAllocIndex, captureFillRanges, loweredFunction);
        PatchAdoptionRecordReads(loweredFunction, label, captures.Count);
        int recordCount = EmitAdoptionRecordStores(label, envPtrTemp, captureAllocIndex, captures.Count);
        if (sharedTraitMethodKey is not null)
        {
            _sharedTraitMethodLambdas[sharedTraitMethodKey] = new SharedTraitMethodLambda(
                label, [.. captures], stackAllocateClosure, bodyRuntimeManaged);
        }

        return (
            LowerLambdaCoreMakeClosure(
                label, envPtrTemp, captures, stackAllocateClosure, bodyRuntimeManaged, request, recordCount),
            funTy);
    }

    // A capture's instruction range at the creation site: from right before the value is produced
    // (LowerVar(captures[i])) through right after its StoreMemOffset fill, recorded so a capture the
    // body never reads (no LoadEnv at its index) can be excised once the body's own usage is known —
    // it isn't known yet when the fill is emitted, since the env is built before the body is lowered.
    private readonly record struct CaptureFillRange(int Start, int End);

    // Deletes the fill for any capture the lowered body never reads via LoadEnv (including a
    // LoadEnv emitted through the trait-dictionary reference path, which uses the same instruction),
    // shrinks the env allocation, and renumbers the survivors to a compact 0..k-1 range so
    // MakeClosure/resource-capture/runtime-managed-dropper bookkeeping — all of which recompute their
    // own env offsets from `captures`' enumeration order — stay self-consistent with no further
    // patching. Declines a self-referential lambda (its own Binding.Self reconstructs a closure over
    // this exact env using a size recorded before pruning could run) and a mutual-recursion group
    // (the env is shared and filled once at the group site, not per-member).
    private IReadOnlyList<string> LowerLambdaCorePruneDeadCaptures(
        string? selfName,
        IReadOnlyList<string> captures,
        int captureAllocIndex,
        List<CaptureFillRange>? fillRanges,
        IrFunction loweredFunction)
    {
        if (selfName is not null
            || fillRanges is null
            || captureAllocIndex < 0
            || _collectInferredTraitElaboration)
        {
            return captures;
        }

        var usedIndices = new HashSet<int>();
        foreach (IrInst inst in loweredFunction.Instructions)
        {
            if (inst is IrInst.LoadEnv loadEnv && !IsAdoptionRecordPlaceholder(loadEnv.Index))
            {
                usedIndices.Add(loadEnv.Index);
            }
        }

        if (usedIndices.Count >= captures.Count)
        {
            return captures;
        }

        List<int> survivors = [.. Enumerable.Range(0, captures.Count).Where(usedIndices.Contains)];
        var remap = new Dictionary<int, int>(survivors.Count);
        for (int k = 0; k < survivors.Count; k++)
        {
            remap[survivors[k]] = k;
        }

        LowerLambdaCoreRenumberSurvivingFills(captures.Count, fillRanges, remap);
        LowerLambdaCoreRemoveDeadFills(captures, fillRanges, remap);

        // The env alloc always precedes every capture-fill range, so captureAllocIndex is unaffected
        // by the removals above.
        _inst[captureAllocIndex] = _inst[captureAllocIndex] switch
        {
            IrInst.Alloc alloc => alloc with { SizeBytes = survivors.Count * 8 },
            IrInst.AllocStack allocStack => allocStack with { SizeBytes = survivors.Count * 8 },
            var other => other,
        };
        LowerLambdaCoreRenumberLoadEnv(loweredFunction, remap);

        return [.. survivors.Select(i => captures[i])];
    }

    // Renumbers surviving fills' StoreMemOffset targets first, while the original recorded indices
    // into _inst are still valid (before LowerLambdaCoreRemoveDeadFills shifts the list).
    private void LowerLambdaCoreRenumberSurvivingFills(
        int captureCount, List<CaptureFillRange> fillRanges, Dictionary<int, int> remap)
    {
        for (int i = 0; i < captureCount; i++)
        {
            if (!remap.TryGetValue(i, out int newIndex) || newIndex == i)
            {
                continue;
            }

            CaptureFillRange range = fillRanges[i];
            if (_inst[range.End - 1] is IrInst.StoreMemOffset store)
            {
                _inst[range.End - 1] = store with { OffsetBytes = newIndex * 8 };
            }
        }
    }

    // Removes dead fills last-to-first so earlier ranges' recorded indices stay valid. A capture that
    // required a Borrow (an owned outer value) needs its ActiveBorrows accounting undone — otherwise
    // the outer scope's later drop/borrow-release placement would assume a borrow that no longer has
    // a corresponding instruction.
    private void LowerLambdaCoreRemoveDeadFills(
        IReadOnlyList<string> captures, List<CaptureFillRange> fillRanges, Dictionary<int, int> remap)
    {
        for (int i = captures.Count - 1; i >= 0; i--)
        {
            if (remap.ContainsKey(i))
            {
                continue;
            }

            CaptureFillRange range = fillRanges[i];
            bool hadBorrow = false;
            for (int j = range.Start; j < range.End; j++)
            {
                if (_inst[j] is IrInst.Borrow)
                {
                    hadBorrow = true;
                    break;
                }
            }
            if (hadBorrow && LookupOwnedValue(captures[i]) is { } owner)
            {
                owner.ActiveBorrows--;
            }
            _inst.RemoveRange(range.Start, range.End - range.Start);
        }
    }

    private static void LowerLambdaCoreRenumberLoadEnv(IrFunction loweredFunction, Dictionary<int, int> remap)
    {
        for (int i = 0; i < loweredFunction.Instructions.Count; i++)
        {
            if (loweredFunction.Instructions[i] is IrInst.LoadEnv loadEnv
                && remap.TryGetValue(loadEnv.Index, out int newIndex)
                && newIndex != loadEnv.Index)
            {
                loweredFunction.Instructions[i] = loadEnv with { Index = newIndex };
            }
        }
    }

    // A function whose parameter always reaches its result keeps the argument past the call, so it
    // must take ownership of a runtime-managed argument: it advertises that it accepts one (the
    // caller then hands over a retained reference) and copies a borrowed argument into an owned
    // value otherwise. Without this, a caller that keeps its own reference drops it after the call
    // and the result holds a dangling pointer.
    private void LowerLambdaCoreNormalizeAlwaysReturnedParameter(
        Expr.Lambda lambda,
        string label,
        int argumentSlot,
        TypeRef argumentType)
    {
        if (!NormalizesAlwaysReturnedParameter(lambda, label, argumentType))
        {
            return;
        }

        TypeRef parameterType = Prune(argumentType);
        int generatedStart = _inst.Count;
        int sourceTemp = NewTemp();
        Emit(new IrInst.LoadLocal(sourceTemp, argumentSlot));
        int normalizedTemp = EmitRuntimeManagedTcoArgumentNormalization(sourceTemp, parameterType);
        Emit(new IrInst.StoreLocal(argumentSlot, normalizedTemp));
        List<IrInst> generated = _inst.GetRange(generatedStart, _inst.Count - generatedStart);
        _inst.RemoveRange(generatedStart, generated.Count);
        _inst.InsertRange(0, generated);
        _runtimeNormalizedFunctionArgumentLabels.Add(label);
    }

    // The results a copy turns into an owned value that keeps nothing of the parameter alive but
    // references of its own: a record or variant, and a tuple of those and of scalars, which a
    // function returning its rebuilt value beside a second result hands back.
    private bool CanOwnResultBehindNormalizedParameter(TypeRef resultType)
        => resultType switch
        {
            TypeRef.TNamedType named => IsRuntimeNormalizableParameterType(named) && CanDeepCopyOutAdt(named),
            TypeRef.TTuple tuple => Environment.GetEnvironmentVariable("GRC_NO_TUPLEBEHINDPARAM") is null
                && !ContainsUnresolvedLayoutType(tuple, [])
                && tuple.Elements.All(element => CanArenaReset(Prune(element))
                    || (Prune(element) is TypeRef.TNamedType part && CanOwnResultBehindNormalizedParameter(part))),
            _ => false,
        };

    // A function whose entry normalizes its always-returned parameter owns that parameter, and a
    // result other than the parameter itself only borrows what it reaches of it: a record update
    // shares the parameter's unchanged children, a cons shares its list. Nothing else releases the
    // parameter, so every call would leak it. The result is therefore made reference-counted
    // first (retained when it already is, copied out otherwise, which retains every
    // reference-counted child it reaches) and the parameter released after it; the closure then
    // advertises a runtime-managed result the caller adopts instead of copying.
    private int ReleaseNormalizedParameterBehindResult(
        Expr.Lambda lambda,
        string label,
        int argumentSlot,
        TypeRef parameterType,
        int bodyTemp,
        TypeRef bodyType,
        bool plainFunction)
    {
        TypeRef resultType = Prune(bodyType);
        if (plainFunction
            && !_inCoroutineBody
            && OwnedParameterResultRuleEnabled
            && ReturnsNormalizedAlwaysReturnedParameter(label, argumentSlot, bodyTemp))
        {
            _generalRcOwnedParameterResultTemp = bodyTemp;
        }

        if (!plainFunction
            || _inCoroutineBody
            || !_runtimeNormalizedFunctionArgumentLabels.Contains(label)
            || ReturnsNormalizedAlwaysReturnedParameter(label, argumentSlot, bodyTemp)
            || !ReleasesNormalizedParameterOfType(Prune(parameterType)))
        {
            return bodyTemp;
        }

        // A reference-counted result owns its children, so it keeps nothing of the parameter alive
        // unless the parameter itself went into it, which only a bare read of the parameter in a
        // position other than a call argument can do. A bare read the function returns is the one
        // exception: a reference-counted join with such an arm retained the parameter there (see
        // NormalizeMixedJoinArms), so the release below hands that reference to the result. A tuple
        // element or record field reading the parameter retains it too, unless the aggregate took the
        // owned parameter over as it is, which a reference-counted aggregate always does with a string
        // parameter (IsNormalizedAlwaysReturnedStringParameterRead).
        if (IsRuntimeManagedResultTemp(bodyTemp))
        {
            bool aggregatesRetain = !_normalizedParameterMovedLabels.Contains(label);
            if ((Prune(parameterType) is TypeRef.TStr && !StringParameterOnlyCopiedByLiterals(lambda))
                || !ParameterReadOnlyThroughFieldsOrCalls(lambda.Body, lambda.ParamName, 0, returned: true, aggregatesRetain))
            {
                return bodyTemp;
            }

            EmitNormalizedParameterRelease(argumentSlot, parameterType);
            return bodyTemp;
        }

        if (ReachesResultOnlyAsClonedTupleElement(lambda, label, parameterType))
        {
            EmitNormalizedParameterRelease(argumentSlot, parameterType);
            return bodyTemp;
        }

        if (!CanOwnResultBehindNormalizedParameter(resultType))
        {
            ReleaseNormalizedParameterAfterContractResult(argumentSlot, parameterType, ResolvePhantomResultLayout(label, resultType));
            return bodyTemp;
        }

        int ownedTemp = EmitRuntimeManagedTcoParamCopy(bodyTemp, resultType);
        EmitNormalizedParameterRelease(argumentSlot, parameterType);
        MarkRuntimeManagedTemp(ownedTemp);
        return ownedTemp;
    }

    // A string parameter is released behind the result like a record parameter: a result that
    // copies it out holds references of its own.
    private static bool ReleasesNormalizedParameterOfType(TypeRef parameterType)
        => parameterType is TypeRef.TNamedType
            || (parameterType is TypeRef.TStr && StringParameterBehindResultEnabled);

    private static bool StringParameterBehindResultEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_STRPARAMBEHINDRESULT") is null;

    // An arena tuple the function returns stores an independent copy of a string parameter read as
    // one of its elements (MaterializeEscapingArenaTupleElements), so the owned parameter the entry
    // normalization made is referenced by nothing once the tuple is built. Only a body that is that
    // tuple, with every other element and every let value before it not mentioning the parameter,
    // qualifies: any other path could store the parameter itself.
    private bool ReachesResultOnlyAsClonedTupleElement(Expr.Lambda lambda, string label, TypeRef parameterType)
    {
        if (!StringParameterBehindResultEnabled
            || Prune(parameterType) is not TypeRef.TStr
            || !_normalizedParameterClonedLabels.Contains(label))
        {
            return false;
        }

        string name = lambda.ParamName;
        if (ReachesResultOnlyAsClonedConstructorField(lambda.Body, name))
        {
            return true;
        }

        Expr body = lambda.Body;
        while (body is Expr.Let let)
        {
            if (string.Equals(let.Name, name, StringComparison.Ordinal) || ExprMentionsName(let.Value, name, 0))
            {
                return false;
            }

            body = let.Body;
        }

        return body is Expr.TupleLit tuple
            && tuple.Elements.All(element => IsVariableNamed(element, name) || !ExprMentionsName(element, name, 0));
    }

    // The same for an arena constructor cell of a type with no layout yet, which stores an arena copy
    // of the parameter read as one of its fields (CloneNormalizedStringParameterIntoArenaCell): a
    // body that is that constructor, after lets that only read the parameter (a call borrowing it).
    private bool ReachesResultOnlyAsClonedConstructorField(Expr body, string name)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_UNRESOLVEDCELLPARAMCLONE") is not null)
        {
            return false;
        }

        while (body is Expr.Let let)
        {
            if (string.Equals(let.Name, name, StringComparison.Ordinal)
                || (ExprMentionsName(let.Value, name, 0) && !ParameterReadOnlyThroughFieldsOrCalls(let.Value, name, 0)))
            {
                return false;
            }

            body = let.Body;
        }

        List<Expr> arguments = [];
        return body is Expr.Call
            && CollectCallArgs(body, arguments) is Expr.Var constructor
            && _constructorSymbols.ContainsKey(constructor.Name)
            && arguments.TrueForAll(argument => IsVariableNamed(argument, name) || !ExprMentionsName(argument, name, 0));
    }

    // A result of the contract's types the copy above does not express (a generic wrapper such as
    // `Ok(state with ...)`) is still normalized into an owned value at the function's return, which
    // retains whatever it keeps of the parameter: the parameter becomes an owned slot released
    // there, after that normalization.
    private void ReleaseNormalizedParameterAfterContractResult(int argumentSlot, TypeRef parameterType, TypeRef resultType)
    {
        if (GeneralRcEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_CONTRACTPARAMRESULT") is null
            && IsGeneralRcValueType(resultType))
        {
            RegisterGeneralRcOwnedSlot(argumentSlot, Prune(parameterType));
        }
    }

    // A string parameter the result reaches only through tuple elements and list literals
    // (`Payload([(value, Borrowed)])`): those arena aggregates hold the read borrowed and the
    // result's normalization retains the string of its own, so the parameter's reference is
    // released behind the result. A direct constructor or record field read moves the owned
    // string into the aggregate instead (`GRC_NO_STRINGPARAMLITERALCOPY`).
    private bool StringParameterOnlyCopiedByLiterals(Expr.Lambda lambda)
        => Environment.GetEnvironmentVariable("GRC_NO_STRINGPARAMLITERALCOPY") is null
            && ParameterReadOnlyThroughFieldsOrCalls(lambda.Body, lambda.ParamName, 0, returned: false, aggregatesRetain: true)
            && !StringParameterMovedIntoAggregate(lambda.Body, lambda.ParamName, 0);

    private bool StringParameterMovedIntoAggregate(Expr expression, string name, int depth)
    {
        if (depth > 256)
        {
            return true;
        }

        switch (expression)
        {
            case Expr.Call:
                List<Expr> arguments = [];
                Expr root = CollectCallArgs(expression, arguments);
                if (root is Expr.Var constructor
                    && _constructorSymbols.ContainsKey(constructor.Name)
                    && arguments.Exists(argument => IsVariableNamed(argument, name)))
                {
                    return true;
                }

                break;
            case Expr.RecordLit record when record.Fields.Any(field => IsVariableNamed(field.Value, name)):
                return true;
        }

        return EnumerateChildren(expression).Any(child => StringParameterMovedIntoAggregate(child, name, depth + 1));
    }

    private void EmitNormalizedParameterRelease(int argumentSlot, TypeRef parameterType)
    {
        int parameterTemp = NewTemp();
        Emit(new IrInst.LoadLocal(parameterTemp, argumentSlot));
        EmitRuntimeManagedResultDrop(parameterTemp, Prune(parameterType));
    }

    // Whether every use of the parameter in the body reads it without storing it: a field read,
    // the target of a record update or a match, or an argument of a call (a callee borrows it or
    // takes its own reference). With `returned`, a bare read in the position the body returns is
    // allowed as well. A closure mentioning it at all, and anything unrecognized, fails.
    private static bool ParameterReadOnlyThroughFieldsOrCalls(Expr expression, string name, int depth, bool returned = false, bool aggregatesRetain = false)
    {
        if (depth > 256)
        {
            return false;
        }

        int next = depth + 1;
        switch (expression)
        {
            case Expr.Var variable:
                return returned || !string.Equals(variable.Name, name, StringComparison.Ordinal);
            case Expr.QualifiedVar or Expr.IntLit or Expr.UIntLit or Expr.BigIntLit or Expr.FloatLit
                or Expr.StrLit or Expr.RuneLit or Expr.BoolLit:
                return true;
            case Expr.Call:
                var arguments = new List<Expr>();
                Expr root = CollectCallArgs(expression, arguments);
                return ParameterReadOnlyThroughFieldsOrCalls(root, name, next, aggregatesRetain: aggregatesRetain)
                    && arguments.TrueForAll(argument =>
                        IsVariableNamed(argument, name) || ParameterReadOnlyThroughFieldsOrCalls(argument, name, next, aggregatesRetain: aggregatesRetain));
            case Expr.RecordUpdate update:
                return (IsVariableNamed(update.Target, name) || ParameterReadOnlyThroughFieldsOrCalls(update.Target, name, next, aggregatesRetain: aggregatesRetain))
                    && update.Updates.All(field => ParameterReadOnlyThroughFieldsOrCalls(field.Value, name, next, aggregatesRetain: aggregatesRetain));
            case Expr.Let let:
                return ParameterReadOnlyThroughFieldsOrCalls(let.Value, name, next, aggregatesRetain: aggregatesRetain)
                    && (string.Equals(let.Name, name, StringComparison.Ordinal) || ParameterReadOnlyThroughFieldsOrCalls(let.Body, name, next, returned, aggregatesRetain));
            case Expr.If conditional:
                return ParameterReadOnlyThroughFieldsOrCalls(conditional.Cond, name, next, aggregatesRetain: aggregatesRetain)
                    && ParameterReadOnlyThroughFieldsOrCalls(conditional.Then, name, next, returned, aggregatesRetain)
                    && ParameterReadOnlyThroughFieldsOrCalls(conditional.Else, name, next, returned, aggregatesRetain);
            case Expr.Match match:
                return (IsVariableNamed(match.Value, name) || ParameterReadOnlyThroughFieldsOrCalls(match.Value, name, next, aggregatesRetain: aggregatesRetain))
                    && match.Cases.All(matchCase => PatternBinds(matchCase.Pattern, name)
                        || ((matchCase.Guard is null || ParameterReadOnlyThroughFieldsOrCalls(matchCase.Guard, name, next, aggregatesRetain: aggregatesRetain))
                            && ParameterReadOnlyThroughFieldsOrCalls(matchCase.Body, name, next, returned, aggregatesRetain)));
            case Expr.TupleLit tuple when aggregatesRetain:
                return tuple.Elements.All(element =>
                    IsVariableNamed(element, name) || ParameterReadOnlyThroughFieldsOrCalls(element, name, next, aggregatesRetain: aggregatesRetain));
            case Expr.RecordLit record when aggregatesRetain:
                return record.Fields.All(field =>
                    IsVariableNamed(field.Value, name) || ParameterReadOnlyThroughFieldsOrCalls(field.Value, name, next, aggregatesRetain: aggregatesRetain));
            case Expr.Lambda lambda:
                return string.Equals(lambda.ParamName, name, StringComparison.Ordinal)
                    || !ExprMentionsName(lambda.Body, name, 0);
            case Expr.Add or Expr.Subtract or Expr.Multiply or Expr.Divide or Expr.Modulo
                or Expr.BitwiseAnd or Expr.BitwiseOr or Expr.BitwiseXor or Expr.ShiftLeft
                or Expr.ShiftRight or Expr.BitwiseNot or Expr.LogicalNot or Expr.LogicalAnd or Expr.LogicalOr
                or Expr.GreaterThan or Expr.LessThan or Expr.GreaterOrEqual or Expr.LessOrEqual
                or Expr.Equal or Expr.NotEqual or Expr.Cons
                or Expr.TupleLit or Expr.ListLit or Expr.RecordLit:
                return EnumerateChildren(expression).All(child => ParameterReadOnlyThroughFieldsOrCalls(child, name, next, aggregatesRetain: aggregatesRetain));
            default:
                return !ExprMentionsName(expression, name, 0);
        }
    }

    private static bool IsVariableNamed(Expr expression, string name)
        => expression is Expr.Var variable && string.Equals(variable.Name, name, StringComparison.Ordinal);

    // Whether the name occurs at all, as a variable or as the record of a field read; shadowing is
    // ignored, which only errs towards reporting a mention.
    private static bool ExprMentionsName(Expr expression, string name, int depth)
        => depth > 256
            || ExprReferencesName(expression, name)
            || (expression is Expr.QualifiedVar qualified && string.Equals(qualified.Module, name, StringComparison.Ordinal))
            || ExprMentionsNameInChildren(expression, name, depth + 1);

    private static bool ExprMentionsNameInChildren(Expr expression, string name, int depth)
        => expression switch
        {
            Expr.Call call => ExprMentionsName(call.Func, name, depth) || ExprMentionsName(call.Arg, name, depth),
            Expr.Let let => ExprMentionsName(let.Value, name, depth) || ExprMentionsName(let.Body, name, depth),
            Expr.LetResult let => ExprMentionsName(let.Value, name, depth) || ExprMentionsName(let.Body, name, depth),
            Expr.LetRecursive let => ExprMentionsName(let.Value, name, depth) || ExprMentionsName(let.Body, name, depth),
            Expr.If conditional => ExprMentionsName(conditional.Cond, name, depth)
                || ExprMentionsName(conditional.Then, name, depth)
                || ExprMentionsName(conditional.Else, name, depth),
            Expr.Lambda lambda => ExprMentionsName(lambda.Body, name, depth),
            Expr.Match match => ExprMentionsName(match.Value, name, depth)
                || match.Cases.Any(matchCase => ExprMentionsName(matchCase.Body, name, depth)
                    || (matchCase.Guard is not null && ExprMentionsName(matchCase.Guard, name, depth))),
            Expr.Var or Expr.QualifiedVar or Expr.IntLit or Expr.UIntLit or Expr.BigIntLit or Expr.FloatLit
                or Expr.StrLit or Expr.RuneLit or Expr.BoolLit => false,
            Expr.Add or Expr.Subtract or Expr.Multiply or Expr.Divide or Expr.Modulo
                or Expr.BitwiseAnd or Expr.BitwiseOr or Expr.BitwiseXor or Expr.ShiftLeft
                or Expr.ShiftRight or Expr.BitwiseNot or Expr.LogicalNot or Expr.LogicalAnd or Expr.LogicalOr
                or Expr.GreaterThan or Expr.LessThan or Expr.GreaterOrEqual or Expr.LessOrEqual
                or Expr.Equal or Expr.NotEqual or Expr.Cons or Expr.ResultPipe or Expr.ResultMapErrorPipe or Expr.Await
                or Expr.TupleLit or Expr.ListLit or Expr.RecordLit or Expr.RecordUpdate
                => EnumerateChildren(expression).Any(child => ExprMentionsName(child, name, depth)),
            _ => true,
        };

    // A function whose entry normalizes its always-returned parameter returns that owned value
    // whenever its body's result is a plain read of the parameter's slot: the adopted argument or
    // the entry copy, reference-counted either way. Its closure advertises a runtime-managed
    // result, so a caller adopts the value instead of copying it and orphaning the original, and
    // a caller asking for an arena result gets the boundary copy with the original released.
    private bool LambdaBodyResultRuntimeManaged(string label, int argumentSlot, int bodyTemp, bool plainFunction)
        => IsRuntimeManagedResultTemp(bodyTemp)
            || (plainFunction && ReturnsNormalizedAlwaysReturnedParameter(label, argumentSlot, bodyTemp));

    private bool ReturnsNormalizedAlwaysReturnedParameter(string label, int argumentSlot, int bodyTemp)
    {
        if (!_runtimeNormalizedFunctionArgumentLabels.Contains(label))
        {
            return false;
        }

        for (int i = _inst.Count - 1; i >= 0; i--)
        {
            if (_inst[i] is IrInst.LoadLocal { Target: int target, Slot: int slot } && target == bodyTemp)
            {
                return slot == argumentSlot;
            }
        }

        return false;
    }

    // Lowers the body with the entry-normalized parameter (if any) visible to the body's
    // aggregate placement decisions, restoring the enclosing function's own afterwards.
    private (int, TypeRef) LowerLambdaCoreLowerBodyWithNormalizedParameter(
        Expr.Lambda lam,
        string label,
        TypeRef paramTy,
        int argSlot,
        TypeRef rowTy,
        TypeRef resultType,
        string? selfName)
    {
        (string, int, TypeRef)? outerNormalizedParameter = _normalizedAlwaysReturnedParameter;
        PassthroughParameter? outerPassthroughParameter = _passthroughParameter;
        _normalizedAlwaysReturnedParameter = NormalizesAlwaysReturnedParameter(lam, label, paramTy)
            ? (lam.ParamName, argSlot, paramTy)
            : null;
        _passthroughParameter = ResolvePassthroughParameter(lam, label, argSlot, paramTy);
        PredictRuntimeManagedResult(label, paramTy);
        BeginCurryStage(label, lam);
        bool outerParameterMoved = _normalizedParameterMovedIntoAggregate;
        _normalizedParameterMovedIntoAggregate = false;
        bool outerParameterCloned = _normalizedParameterClonedIntoArenaTuple;
        _normalizedParameterClonedIntoArenaTuple = false;
        (int, TypeRef) body = LowerLambdaCoreLowerBody(lam, rowTy, resultType, selfName);
        if (_normalizedParameterMovedIntoAggregate)
        {
            _normalizedParameterMovedLabels.Add(label);
        }

        if (_normalizedParameterClonedIntoArenaTuple)
        {
            _normalizedParameterClonedLabels.Add(label);
        }

        _normalizedParameterMovedIntoAggregate = outerParameterMoved;
        _normalizedParameterClonedIntoArenaTuple = outerParameterCloned;
        _normalizedAlwaysReturnedParameter = outerNormalizedParameter;
        _passthroughParameter = outerPassthroughParameter;
        return body;
    }

    // Whether the function's entry normalizes its parameter into an owned runtime-managed value.
    // Decided before the body is lowered (so the body's aggregates can count a read of the
    // parameter as a fresh owned child) and again after it, when the parameter's type may have
    // resolved further; the later decision can only add the normalization, never withdraw it.
    // A curried stage whose body is the next stage never normalizes: its parameter reaches the
    // result only as a capture of that stage's closure, whose environment normalizer copies or
    // retains it once the closure escapes. An owned entry copy would instead sit in an arena
    // closure environment that is never released.
    // A parameter the result reaches only as a list cell's head or element is not normalized: the
    // cell is built in the arena and keeps nothing of the owned copy alive, so the copy would be
    // released by nothing (an owned copy stored into a record or tuple is taken over by the
    // aggregate instead).
    private bool NormalizesAlwaysReturnedParameter(Expr.Lambda lambda, string label, TypeRef argumentType)
        => !_runtimeNormalizedFunctionArgumentLabels.Contains(label)
            && lambda.Body is not Expr.Lambda
            && IsRuntimeNormalizableParameterType(Prune(argumentType))
            && ResultAlwaysReachesVariable(lambda.Body, lambda.ParamName, throughCells: Environment.GetEnvironmentVariable("GRC_NO_CELLHEADPARAM") is not null);

    // A read of the string parameter the entry normalization owns: the read moves the owned copy
    // (or the adopted argument) into the aggregate storing it, so that aggregate can live on the
    // RC heap and release the string with itself. The parameter's own slot holds nothing else to
    // release, since its result always reaches the value.
    private bool IsNormalizedAlwaysReturnedStringParameterRead(Expr expression)
        => _normalizedAlwaysReturnedParameter is (string name, int slot, TypeRef type)
            && expression is Expr.Var variable
            && string.Equals(variable.Name, name, StringComparison.Ordinal)
            && Prune(type) is TypeRef.TStr
            && Lookup(variable.Name) is Binding.Local { Slot: int readSlot }
            && readSlot == slot;

    // A callee whose result is reference-counted can be invoked from a body that cannot own such
    // a result: a generic function applying a closure parameter has no static layout for the
    // result, stores it wherever an arena value goes, and its own caller later deep-copies the
    // whole result out, so the reference-counted original would never be released. Such a call
    // site requests an arena result (bit 1 of the hidden ownership word), and the callee honors
    // it here by deep-copying its result into the arena and releasing the original. Only result
    // types the arena deep copy reproduces completely qualify; a closure or resource result keeps
    // its reference-counted form.
    private int LowerLambdaCoreNormalizeRequestedArenaResult(int bodyTemp, TypeRef bodyType, bool bodyRuntimeManaged)
    {
        TypeRef resultType = Prune(bodyType);
        if (!bodyRuntimeManaged
            || _inCoroutineBody
            || !CanNormalizeRuntimeManagedResultIntoArena(resultType))
        {
            return bodyTemp;
        }

        int ownershipWordTemp = NewTemp();
        Emit(new IrInst.LoadArgumentOwnership(ownershipWordTemp));
        int requestShiftTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(requestShiftTemp, 1));
        int shiftedTemp = NewTemp();
        Emit(new IrInst.ShrInt(shiftedTemp, ownershipWordTemp, requestShiftTemp));
        int requestedTemp = shiftedTemp;
        if (ArenaResultRequestMaskEnabled)
        {
            requestedTemp = NewTemp();
            Emit(new IrInst.AndInt(requestedTemp, shiftedTemp, requestShiftTemp));
        }

        int resultSlot = NewLocal();
        string ownedLabel = NewLabel("rc_result_owned");
        string doneLabel = NewLabel("rc_result_done");
        Emit(new IrInst.JumpIfFalse(requestedTemp, ownedLabel));
        int arenaCopyTemp = EmitDeepCopy(bodyTemp, resultType, IrInst.CopyOutPurpose.ArenaResultBoundary);
        EmitRuntimeManagedResultDrop(bodyTemp, resultType);
        Emit(new IrInst.StoreLocal(resultSlot, arenaCopyTemp));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(ownedLabel));
        Emit(new IrInst.StoreLocal(resultSlot, bodyTemp));
        Emit(new IrInst.Label(doneLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        return resultTemp;
    }

    // Bit 1 of the hidden ownership word is read on its own, so a request for a tuple result's parts
    // (bit 2) is never taken for a request for an arena result.
    private static bool ArenaResultRequestMaskEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ARENAREQUESTMASK") is null;

    // The result types EmitDeepCopy clones completely into the arena: strings and bytes, tuples
    // and lists over such values or copy types, and the ADTs with an arena deep copy.
    private bool CanNormalizeRuntimeManagedResultIntoArena(TypeRef resultType)
        => Prune(resultType) switch
        {
            TypeRef.TStr or TypeRef.TBytes => true,
            TypeRef.TTuple tuple => tuple.Elements.All(element =>
                CanArenaReset(Prune(element)) || CanNormalizeRuntimeManagedResultIntoArena(element)),
            TypeRef.TList list => Prune(list.Element) switch
            {
                TypeRef.TStr => true,
                TypeRef.TList inner => CanArenaReset(Prune(inner.Element)),
                TypeRef element => CanArenaReset(element) || IsDeepCopyOutSafeType(element),
            },
            TypeRef.TNamedType named => !BuiltinRegistry.IsResourceTypeName(named.Symbol.Name)
                && CanDeepCopyOutAdt(named),
            _ => false,
        };

    private void EmitRuntimeManagedResultDrop(int resultTemp, TypeRef resultType)
    {
        switch (Prune(resultType))
        {
            case TypeRef.TNamedType named:
                EmitRuntimeManagedAdtDrop(resultTemp, named);
                break;
            case TypeRef.TTuple tuple:
                EmitRuntimeManagedTupleDrop(resultTemp, tuple);
                break;
            case TypeRef.TList list:
                EmitRuntimeManagedListDrop(resultTemp, list.Element);
                break;
            default:
                Emit(new IrInst.RcDrop(
                    resultTemp,
                    TcoRuntimeManagedTypeName(resultType),
                    OwnerSlot: -1,
                    RuntimeManaged: true));
                break;
        }
    }

    // The parameter types the entry normalization can turn into an owned runtime-managed value:
    // strings, and the records and ADTs the runtime RC layer copies out or deep-copies.
    private bool IsRuntimeNormalizableParameterType(TypeRef parameterType)
        => parameterType switch
        {
            TypeRef.TStr => true,
            TypeRef.TNamedType named => CanCopyOutAdt(named, out _) || CanRuntimeManageTcoAdt(named),
            TypeRef.TList list when OwnsKeptPiece(1) => CanRuntimeManageTcoListElement(list.Element),
            _ => false,
        };

    // Stage 1 of the arena-aggregate ownership design: a callee that keeps a
    // parameter whole owns it.
    private static bool OwnsKeptParameters => Environment.GetEnvironmentVariable("GRC_OWN_KEPT") is not null;

    private static bool OwnsKeptPiece(int piece) => OwnsKeptParameters && Environment.GetEnvironmentVariable("GRC_OWN_KEPT_NO" + piece) is null;

    // A record or variant with a closure field stays outside the reference-counted contract: it is
    // built in the arena and releases nothing, so a parameter the result reaches only through such
    // a value is left the caller's, as a list cell's head is (`GRC_NO_CLOSURERECORDPARAM`).
    private bool IsClosureFieldConstructor(string constructorName)
        => Environment.GetEnvironmentVariable("GRC_NO_CLOSURERECORDPARAM") is null
            && _constructorSymbols.TryGetValue(constructorName, out ConstructorSymbol? constructor)
            && constructor.ParameterTypes.Any(field => Prune(field) is TypeRef.TFun);

    private bool ResultAlwaysReachesVariable(
        Expr expression,
        string variableName,
        int callDepth = 0,
        bool throughCells = true)
    {
        if (callDepth > 32)
        {
            return false;
        }

        switch (expression)
        {
            case Expr.Var variable:
                return string.Equals(variable.Name, variableName, StringComparison.Ordinal);
            case Expr.Lambda nested:
                return !string.Equals(nested.ParamName, variableName, StringComparison.Ordinal)
                    && ResultAlwaysReachesVariable(nested.Body, variableName, callDepth, throughCells);
            case Expr.Let let:
                return !string.Equals(let.Name, variableName, StringComparison.Ordinal)
                    && ResultAlwaysReachesVariable(let.Body, variableName, callDepth, throughCells);
            case Expr.If conditional:
                return ResultAlwaysReachesVariable(conditional.Then, variableName, callDepth, throughCells)
                    && ResultAlwaysReachesVariable(conditional.Else, variableName, callDepth, throughCells);
            case Expr.Match match:
                return match.Cases.Count > 0
                    && match.Cases.All(matchCase =>
                        !PatternBinds(matchCase.Pattern, variableName)
                        && ResultAlwaysReachesVariable(matchCase.Body, variableName, callDepth, throughCells));
            case Expr.RecordLit record when IsClosureFieldConstructor(record.TypeName):
                return false;
            case Expr.RecordLit record:
                return record.Fields.Any(field =>
                    ResultAlwaysReachesVariable(field.Value, variableName, callDepth, throughCells));
            // The rebuilt cell carries the target's unchanged fields and every updated value, so
            // the variable reaches the result through either.
            case Expr.RecordUpdate update:
                return ResultAlwaysReachesVariable(update.Target, variableName, callDepth, throughCells)
                    || update.Updates.Any(field =>
                        ResultAlwaysReachesVariable(field.Value, variableName, callDepth, throughCells));
            case Expr.TupleLit tuple:
                return tuple.Elements.Any(element =>
                    ResultAlwaysReachesVariable(element, variableName, callDepth, throughCells));
            case Expr.ListLit list:
                return throughCells && list.Elements.Any(element =>
                    ResultAlwaysReachesVariable(element, variableName, callDepth, throughCells));
            case Expr.Cons cons:
                return throughCells
                    && (ResultAlwaysReachesVariable(cons.Head, variableName, callDepth, throughCells)
                        || ResultAlwaysReachesVariable(cons.Tail, variableName, callDepth, throughCells));
            case Expr.Call:
                return CallResultAlwaysReachesVariable(
                    expression,
                    variableName,
                    callDepth);
            default:
                return false;
        }
    }

    private bool CallResultAlwaysReachesVariable(
        Expr expression,
        string variableName,
        int callDepth)
    {
        var arguments = new List<Expr>();
        Expr root = CollectCallArgs(expression, arguments);
        if (root is Expr.Var constructor
            && _constructorSymbols.ContainsKey(constructor.Name))
        {
            return !IsClosureFieldConstructor(constructor.Name)
                && arguments.Any(argument =>
                    ResultAlwaysReachesVariable(argument, variableName, callDepth));
        }

        if (!TryResolveKnownFunctionLabel(root, out string label)
            || !_functionKeyByLabel.TryGetValue(label, out FuncKey function)
            || !_maFuncs.TryGetValue(function, out var callee)
            || arguments.Count != callee.Params.Count)
        {
            return false;
        }

        // The callee's own answer comes from the must-reach table, which already followed its
        // calls to their fixpoint, a recursive or mutually recursive callee included.
        for (int index = 0; index < arguments.Count; index++)
        {
            if (CalleeResultMustReachParameter(label, index)
                && ResultAlwaysReachesVariable(arguments[index], variableName, callDepth))
            {
                return true;
            }
        }

        return false;
    }

    private int FinalizeLambdaBodyOwnership(
        Expr body,
        int bodyTemp,
        TypeRef bodyType,
        TypeRef resultType)
    {
        Unify(bodyType, resultType);
        return RetainDirectCapturedRuntimeManagedLambdaResult(body, bodyTemp);
    }

    private int RetainDirectCapturedRuntimeManagedLambdaResult(Expr body, int bodyTemp)
    {
        Expr result = body;
        while (result is Expr.Let let)
        {
            result = let.Body;
        }

        if (result is not Expr.Var variable
            || Lookup(variable.Name) is not (Binding.Env or Binding.EnvScheme)
            || LookupOwnedValue(variable.Name) is not
            { IsDropped: false, RuntimeManaged: true } owner)
        {
            return bodyTemp;
        }

        int retainedTemp = NewTemp();
        Emit(new IrInst.RcDup(
            retainedTemp,
            bodyTemp,
            RuntimeManaged: true,
            MayBeEmpty: owner.Type is TypeRef.TList));
        MarkRuntimeManagedTemp(retainedTemp);
        return retainedTemp;
    }

    private readonly record struct LambdaFunctionPlacementFrame(
        IrFunctionOrigin Origin,
        IrFunctionOrigin? SavedOrigin,
        OwnershipPlacementContext SavedPlacement);

    private LambdaFunctionPlacementFrame LowerLambdaCoreEnterFunctionPlacement(
        Expr.Lambda lambda,
        string label,
        IrFunctionOriginSeed? originSeed)
    {
        IrFunctionOrigin origin = CreateLambdaOrigin(lambda, label, originSeed);
        var frame = new LambdaFunctionPlacementFrame(
            origin,
            _activeFunctionOrigin,
            _ownershipPlacementContext);
        _activeFunctionOrigin = origin;
        _ownershipPlacementContext = EnterFunctionOwnershipPlacement(
            origin,
            label,
            frame.SavedPlacement);
        return frame;
    }

    private void LowerLambdaCoreLeaveFunctionPlacement(
        LambdaFunctionPlacementFrame frame)
    {
        _activeFunctionOrigin = frame.SavedOrigin;
        _ownershipPlacementContext = frame.SavedPlacement;
    }

    private (TypeRef Param, TypeRef Ret, TypeRef Row, TypeRef.TFun Function)
        CreateLambdaTypes()
    {
        TypeRef param = NewTypeVar();
        TypeRef ret = NewTypeVar();
        TypeRef row = NewTypeVar();
        return (param, ret, row, new TypeRef.TFun(param, ret) { Row = row });
    }

    private void LowerLambdaCoreApplyExpectedType(
        LoweredValueRequest request,
        TypeRef.TFun functionType)
    {
        if (request.ExpectedType is not null)
        {
            Unify(request.ExpectedType, functionType);
        }
    }

    // TCO: for the innermost lambda in a recursive chain, create local copies of captured params and
    // emit a loop start label so tail self-calls can jump back (see LowerLambdaCoreEnterTcoLoop).
    private (bool IsChainLambda, bool IsInnermostTco,
        List<ReuseEntryCopyCandidate> ReuseEntryCopies,
        HashSet<string> SpecElidedAccs,
        int ReuseInsertIndex)
        LowerLambdaCoreSetupTco(Expr.Lambda lam, string label, IReadOnlyList<string> captures)
    {
        bool isChainLambda = _tcoCtx?.DescendingChain ?? false;
        if (isChainLambda && _tcoCtx!.SelfLabel.Length == 0)
        {
            // The curried self reference captured by inner chain lambdas resolves back to this
            // outermost label. Keep that stable identity so a same-named lexical binding cannot be
            // mistaken for the recursive root at a live back edge.
            _tcoCtx.SelfLabel = label;
        }

        bool continuesChain = TryGetTcoLambdaContinuation(lam.Body, out _);
        var isInnermostTco = isChainLambda && !continuesChain;
        var reuseEntryCopies = new List<ReuseEntryCopyCandidate>();
        var specElidedAccs = new HashSet<string>(StringComparer.Ordinal);
        int reuseInsertIndex = -1;
        if (isInnermostTco)
        {
            reuseInsertIndex = LowerLambdaCoreEnterTcoLoop(
                lam,
                label,
                captures,
                reuseEntryCopies,
                specElidedAccs);
        }

        return (
            isChainLambda,
            isInnermostTco,
            reuseEntryCopies,
            specElidedAccs,
            reuseInsertIndex);
    }

    private void LowerLambdaCoreFinalizeTcoOwnership(
        Expr.Lambda lam,
        List<ReuseEntryCopyCandidate> reuseEntryCopies,
        TcoContext? tco,
        int reuseInsertIndex,
        HashSet<string> specElidedAccs,
        int bodyTemp)
    {
        LowerLambdaCoreRefreshRuntimeManagedTcoParams(tco);
        FinalizePerceusPatternBindingOwners(tco);
        SettleLateCopiedHeadTupleDuplicates(tco);
        FinalizeTcoParameterAggregateRetains(tco);
        FinalizeAccessorResultRetains(tco);
        ResolvePendingRuntimeArgumentFlags(tco);
        WithdrawBorrowedScrutineeRetains(tco);
        WithdrawLetCopiedCellTailDuplicates(tco);
        WithdrawLetCopiedAggregateDuplicates(tco);
        SettlePendingArmCellHeadWrites();
        LowerLambdaCoreSpliceTcoEntryOwnership(
            reuseEntryCopies,
            tco,
            reuseInsertIndex);
        LowerLambdaCoreRecordAccStableFold(lam, tco, specElidedAccs);
        LowerLambdaCoreRefreshRuntimeManagedTcoResult(tco, bodyTemp);
        SettleHandedOverMarkerSlots();
    }

    private void FinalizePerceusPatternBindingOwners(TcoContext? tco)
    {
        if (tco is null || _patternBindingPlacementSites.Count == 0)
        {
            _patternBindingPlacementSites.Clear();
            return;
        }

        List<PatternBindingPlacementSite> placed = [];
        foreach (PatternBindingPlacementSite site in _patternBindingPlacementSites)
        {
            PatternBindingPlacementOutcome outcome = ResolvePatternBindingPlacementOutcome(site, tco);
            PatternBindingOwnershipFact ownership = site.Ownership;
            _patternBindingOwnershipDecisions.Add(new PatternBindingOwnershipDecision(
                ownership.Function,
                ownership.BindingOrdinal,
                ownership.BindingName,
                site.LocalSlot,
                ownership.RootParameterOrdinal,
                ownership.RootParameterName,
                ownership.ParentBindingOrdinal,
                ownership.ExtractionDepth,
                ownership.Uses,
                ownership.Ownership,
                ownership.Location,
                outcome));
            if (outcome == PatternBindingPlacementOutcome.ProtectiveOwnerPlaced)
            {
                PromotePatternBindingOwnerMarkers(site);
                placed.Add(site);
            }
        }

        foreach (PatternBindingPlacementSite site in placed
            .OrderByDescending(candidate => candidate.InsertIndex)
            .ThenByDescending(candidate => candidate.Ownership.BindingOrdinal))
        {
            SplicePerceusPatternBindingOwnerDup(
                site.LocalSlot,
                site.InsertIndex,
                Prune(site.Type));
        }

        _patternBindingPlacementSites.Clear();
    }

    // Str/Bytes/BigInt values are RC-managed independent of the containing structure's own
    // placement (Arena spines routinely hold RC-managed Str elements). A pattern-owner binding of
    // one of these types therefore needs protection even when its root TCO parameter's own slot is
    // Arena-placed. This is safe to protect with a plain RcDup even when the binding turns out to
    // still be a direct reference to a static string-literal constant: see EmitRuntimeRcDup in the
    // backend, which no-ops on a literal's immortal sentinel header instead of touching memory that
    // has no real refcount.
    //
    // This widens protection to fire on an Arena-placed root for the first time ever, and that root
    // can be a structured-parallelism worker's own result (Ashes.Collection.List.reduce/map reuse-
    // specialized into IrInst.ParallelQueueStart or a fork-tree specialization, see
    // LowerParallelReduceQueuedEmit/TryLowerParallelSpecializedCall in Lowering.Reuse.cs) whose
    // backing arena is torn down once that worker's thread exits — RcDup on such a value reads a
    // dangling pointer (see project_ownership_provenance_arena_corruption_bug memory: reproduced in
    // LinuxBackendCoverageTests.Linux_backend_llvm_one_brc_memory_stays_bounded_as_rows_scale). The
    // caller below excludes this via AllowsParallelWorkerIndependentRcPlacement, computed by the same
    // whole-program call-graph pre-pass shape as the pre-existing async/coroutine exclusion — see
    // Lowering.ParallelWorkerEffects.cs.
    private static bool IsUnconditionallyRcManagedType(TypeRef type) =>
        type is TypeRef.TStr or TypeRef.TBytes or TypeRef.TBigInt;

    private PatternBindingPlacementOutcome ResolvePatternBindingPlacementOutcome(
        PatternBindingPlacementSite site,
        TcoContext tco)
    {
        TypeRef prunedType = Prune(site.Type);
        if (CanArenaReset(prunedType))
        {
            return PatternBindingPlacementOutcome.CopyType;
        }

        if (!site.Ownership.RequiresProtectiveDup)
        {
            return site.Ownership.Ownership == PatternBindingOwnershipKind.TransferredToSameParameter
                ? PatternBindingPlacementOutcome.TransferredToSameParameter
                : PatternBindingPlacementOutcome.Borrowed;
        }

        bool widenedProtectionSafeHere = IsUnconditionallyRcManagedType(prunedType)
            && AllowsParallelWorkerIndependentRcPlacement;
        return tco.IsRuntimeManagedSlot(site.RootParameterSlot) || widenedProtectionSafeHere || site.HeldByReferenceCountedTuple
            ? PatternBindingPlacementOutcome.ProtectiveOwnerPlaced
            : PatternBindingPlacementOutcome.RootNotRuntimeManaged;
    }

    private void PromotePatternBindingOwnerMarkers(PatternBindingPlacementSite site)
    {
        string typeName = GetOwnedTypeName(Prune(site.Type)) ?? "PatternBinding";
        bool mayBeEmpty = MayUseEmptyListRepresentation(site.Type);
        // The marker drop is placed as one instruction, so a value whose release reaches past its own
        // allocation names a helper here rather than expanding the walk inline. Synthesized before the
        // rewrite below, which is scanning the instruction list this would otherwise mutate.
        string? structuralDropperLabel = SynthesizeStructuralOwnerDropper(site.Type);
        HashSet<int> aliases = [];
        bool changed;
        do
        {
            changed = false;
            for (int i = 0; i < _inst.Count; i++)
            {
                switch (_inst[i])
                {
                    case IrInst.LoadLocal load when load.Slot == site.LocalSlot:
                        changed |= aliases.Add(load.Target);
                        break;
                    case IrInst.GetAdtField field when aliases.Contains(field.Ptr):
                        changed |= aliases.Add(field.Target);
                        break;
                    case IrInst.Borrow borrow when aliases.Contains(borrow.SourceTemp):
                        changed |= aliases.Add(borrow.Target);
                        break;
                    case IrInst.RcDup duplicate when aliases.Contains(duplicate.SourceTemp):
                        if (!duplicate.RuntimeManaged)
                        {
                            _inst[i] = duplicate with { RuntimeManaged = true, MayBeEmpty = mayBeEmpty || duplicate.MayBeEmpty };
                        }
                        changed |= aliases.Add(duplicate.Target);
                        break;
                    case IrInst.RcDrop { RuntimeManaged: false } release when ReleasedPatternOwnerDuplicates.Contains(release.SourceTemp) && aliases.Contains(release.SourceTemp):
                        _inst[i] = release with { RuntimeManaged = true, MayBeEmpty = mayBeEmpty, StructuralDropperLabel = structuralDropperLabel };
                        break;
                    case IrInst.RcDrop drop when drop.OwnerSlot == site.LocalSlot:
                        _inst[i] = drop with
                        {
                            TypeName = typeName,
                            RuntimeManaged = true,
                            MayBeEmpty = mayBeEmpty,
                            StructuralDropperLabel = structuralDropperLabel,
                        };
                        break;
                }
            }
        }
        while (changed);

        foreach (int temp in aliases)
        {
            MarkRuntimeManagedTemp(
                temp,
                LoweredTempOwnershipReason.OwnershipTransfer,
                type: Prune(site.Type),
                location: site.Ownership.Location);
        }
    }

    private void SplicePerceusPatternBindingOwnerDup(int localSlot, int insertIndex, TypeRef type)
    {
        int generatedStart = _inst.Count;
        EmitPerceusPatternBindingOwnerDup(localSlot, type);
        int generatedCount = _inst.Count - generatedStart;
        List<IrInst> generated = _inst.GetRange(generatedStart, generatedCount);
        _inst.RemoveRange(generatedStart, generatedCount);
        _inst.InsertRange(insertIndex, generated);
    }

    private void EmitPerceusPatternBindingOwnerDup(int localSlot, TypeRef type)
    {
        int valueTemp = NewTemp();
        Emit(new IrInst.LoadLocal(valueTemp, localSlot));
        int protectedTemp = NewTemp();
        // A plain RcDup returns the same pointer with an incremented count, so rebinding the slot via
        // StoreLocal below is a value-preserving no-op as far as every other consumer of this slot is
        // concerned (the "locals are never reassigned after their initial binding" invariant several
        // other passes rely on stays intact). This is safe even for a value that is still a direct
        // reference to a static string-literal constant: see EmitRuntimeRcDup/EmitRuntimeRcDrop in the
        // backend, which recognize a literal's immortal sentinel header and treat the dup/drop as a
        // no-op rather than touching memory that does not have a real refcount.
        Emit(new IrInst.RcDup(protectedTemp, valueTemp, RuntimeManaged: true, MayBeEmpty: MayUseEmptyListRepresentation(type)));
        Emit(new IrInst.StoreLocal(localSlot, protectedTemp));
    }

    /// <summary>
    /// True when the resolved type's values can be the empty list, whose representation is the null
    /// pointer rather than a cell carrying a reference-count header. Reference-count updates on such
    /// a value must be skipped rather than applied to a header that does not exist.
    /// </summary>
    private bool MayUseEmptyListRepresentation(TypeRef type) => Prune(type) is TypeRef.TList;

    private void LowerLambdaCoreRefreshRuntimeManagedTcoParams(TcoContext? tco)
    {
        if (tco is null)
        {
            return;
        }

        // The first scan runs before the body has constrained every parameter type. A list whose
        // head comes from another inferred function can therefore still be a TVar at loop entry
        // and miss RC eligibility. Re-run the scan after lowering the complete body, when the
        // self-call has resolved those types, so entry normalization and deferred back-edge
        // lowering see the final ownership shape.
        LowerLambdaCoreIdentifyRuntimeManagedTcoParams(
            _scopes.Peek(),
            tco,
            TcoPlacementResolutionPoint.PostBodyRefresh,
            includeFreshClosures: true);
        foreach (int slot in tco.RuntimeManagedSlotsInOrder)
        {
            if (tco.GetRuntimeManagedType(slot) is TypeRef.TFun)
            {
                if (!tco.RuntimeManagedClosureActiveSlots.ContainsKey(slot))
                {
                    tco.RuntimeManagedClosureActiveSlots[slot] = NewLocal();
                    tco.RuntimeManagedClosureSlotsNeedingEntryInitialization.Add(slot);
                }
            }
            else if (!tco.RuntimeManagedParamActiveSlots.ContainsKey(slot))
            {
                tco.RuntimeManagedParamActiveSlots[slot] = NewLocal();
            }
        }

        RecordTcoPlacementSnapshot(tco);
    }

    private void ResolvePendingRuntimeArgumentFlags(TcoContext? tco)
    {
        foreach ((int flagTemp, int parameterSlot) in _pendingRuntimeArgumentFlags)
        {
            bool runtimeManaged = tco?.IsRuntimeManagedSlot(parameterSlot) == true;
            if (runtimeManaged)
            {
                continue;
            }

            int definitionIndex = _inst.FindIndex(instruction => instruction switch
            {
                IrInst.AndInt { Target: var target } => target == flagTemp,
                IrInst.LoadConstInt { Target: var target } => target == flagTemp,
                IrInst.CmpIntNe { Target: var target } => target == flagTemp,
                _ => false,
            });
            if (definitionIndex >= 0)
            {
                _inst[definitionIndex] = new IrInst.LoadConstInt(flagTemp, 0)
                {
                    Location = _inst[definitionIndex].Location,
                };
            }
        }
    }

    private void LowerLambdaCoreRefreshRuntimeManagedTcoResult(TcoContext? tco, int bodyTemp)
    {
        if (tco is null || tco.RuntimeManagedSlotCount == 0)
        {
            return;
        }

        bool[] reachableInstructions = FindReachableInstructions(_inst);
        HashSet<int> managedTemps = SnapshotRuntimeManagedTemps();
        var managedLocals = new HashSet<int>();
        bool changed;
        do
        {
            changed = false;
            for (int instructionIndex = 0; instructionIndex < _inst.Count; instructionIndex++)
            {
                if (!reachableInstructions[instructionIndex])
                {
                    continue;
                }

                IrInst instruction = _inst[instructionIndex];
                changed |= instruction switch
                {
                    IrInst.LoadLocal load
                        when tco.IsRuntimeManagedSlot(load.Slot)
                            || managedLocals.Contains(load.Slot)
                        => managedTemps.Add(load.Target),
                    IrInst.Borrow borrow when managedTemps.Contains(borrow.SourceTemp)
                        => managedTemps.Add(borrow.Target),
                    IrInst.RcDup duplicate when managedTemps.Contains(duplicate.SourceTemp)
                        => managedTemps.Add(duplicate.Target),
                    IrInst.ConcatStr concat when managedTemps.Contains(concat.Left)
                        || managedTemps.Contains(concat.Right)
                        => managedTemps.Add(concat.Target),
                    IrInst.ConcatStrTip concat when managedTemps.Contains(concat.Left)
                        => managedTemps.Add(concat.Target),
                    _ => false,
                };
            }

            foreach (IGrouping<int, IrInst.StoreLocal> stores in _inst
                         .Where((_, instructionIndex) => reachableInstructions[instructionIndex])
                         .OfType<IrInst.StoreLocal>()
                         .GroupBy(store => store.Slot))
            {
                if (stores.All(store => managedTemps.Contains(store.Source)))
                {
                    changed |= managedLocals.Add(stores.Key);
                }
            }
        }
        while (changed);

        PromoteLoopBoundStringConcats(tco, managedTemps, managedLocals, reachableInstructions, bodyTemp);
    }

    // The concatenations the walk reached become reference-counted when their value ends at a loop
    // parameter's store or the body's result, outside any mixed join; the body's result itself is
    // then runtime-managed when the walk reached it.
    private void PromoteLoopBoundStringConcats(
        TcoContext tco,
        HashSet<int> managedTemps,
        HashSet<int> managedLocals,
        bool[] reachableInstructions,
        int bodyTemp)
    {
        HashSet<int> mixedJoinSources = MixedJoinSources(tco, managedTemps, managedLocals, reachableInstructions);
        HashSet<int> loopBound = TempsFlowingToLoopParameters(tco, reachableInstructions, bodyTemp);
        PromoteRuntimeManagedStringConcats(
            managedTemps,
            temp => loopBound.Contains(temp) && !mixedJoinSources.Contains(temp) && !IsJoinNormalizedArmSource(temp));

        if (managedTemps.Contains(bodyTemp))
        {
            MarkRuntimeManagedTemp(bodyTemp);
        }
    }

    // The temps whose value reaches a loop parameter's store or the body's result, through the
    // locals they are stored into and the borrows and duplicates read back out of them: the only
    // values a promoted concatenation may become, since the back edge releases the parameter's
    // old value and the caller releases the result. A concatenation that flows anywhere else (an
    // inlined callee's parameter slot, a value a builtin reads) has no release of its own and stays
    // in the arena the iteration reclaims.
    private HashSet<int> TempsFlowingToLoopParameters(TcoContext tco, bool[] reachableInstructions, int bodyTemp)
    {
        (Dictionary<int, List<int>> storesByTemp, Dictionary<int, List<int>> loadsBySlot, Dictionary<int, List<int>> aliasesBySource) =
            CollectLoopFlowEdges(reachableInstructions);
        var flowing = new HashSet<int>();
        if (bodyTemp >= 0)
        {
            flowing.Add(bodyTemp);
        }

        bool changed;
        do
        {
            changed = false;
            foreach ((int temp, List<int> slots) in storesByTemp)
            {
                if (flowing.Contains(temp))
                {
                    continue;
                }

                foreach (int slot in slots)
                {
                    if (tco.IsRuntimeManagedSlot(slot)
                        || loadsBySlot.TryGetValue(slot, out List<int>? loads) && loads.Any(flowing.Contains))
                    {
                        changed |= flowing.Add(temp);
                        break;
                    }
                }
            }

            foreach ((int source, List<int> aliases) in aliasesBySource)
            {
                if (!flowing.Contains(source) && aliases.Any(flowing.Contains))
                {
                    changed |= flowing.Add(source);
                }
            }
        }
        while (changed);

        return flowing;
    }

    // The value flow the promotion walk follows: each temp's stores by slot, each slot's loads, and
    // each temp's borrows and duplicates.
    private (Dictionary<int, List<int>> StoresByTemp, Dictionary<int, List<int>> LoadsBySlot, Dictionary<int, List<int>> AliasesBySource)
        CollectLoopFlowEdges(bool[] reachableInstructions)
    {
        var storesByTemp = new Dictionary<int, List<int>>();
        var loadsBySlot = new Dictionary<int, List<int>>();
        var aliasesBySource = new Dictionary<int, List<int>>();
        for (int index = 0; index < _inst.Count; index++)
        {
            if (!reachableInstructions[index])
            {
                continue;
            }

            switch (_inst[index])
            {
                case IrInst.StoreLocal store:
                    AddEdge(storesByTemp, store.Source, store.Slot);
                    break;
                case IrInst.LoadLocal load:
                    AddEdge(loadsBySlot, load.Slot, load.Target);
                    break;
                case IrInst.Borrow borrow:
                    AddEdge(aliasesBySource, borrow.SourceTemp, borrow.Target);
                    break;
                case IrInst.RcDup duplicate:
                    AddEdge(aliasesBySource, duplicate.SourceTemp, duplicate.Target);
                    break;
                default:
                    break;
            }
        }

        return (storesByTemp, loadsBySlot, aliasesBySource);
    }

    private static void AddEdge(Dictionary<int, List<int>> edges, int from, int to)
    {
        if (!edges.TryGetValue(from, out List<int>? targets))
        {
            targets = [];
            edges[from] = targets;
        }

        targets.Add(to);
    }

    // The temps stored into a join slot that also receives a value the walk did not reach (a
    // literal beside a concatenation of the parameter): the slot stays an arena join the back edge
    // copies out, so a concatenation feeding it must stay in the arena too, or the copy-out would
    // orphan its reference-counted value.
    private HashSet<int> MixedJoinSources(
        TcoContext tco,
        IReadOnlySet<int> managedTemps,
        IReadOnlySet<int> managedLocals,
        bool[] reachableInstructions)
    {
        var sources = new HashSet<int>();
        foreach (IGrouping<int, IrInst.StoreLocal> stores in _inst
                     .Where((_, instructionIndex) => reachableInstructions[instructionIndex])
                     .OfType<IrInst.StoreLocal>()
                     .GroupBy(store => store.Slot))
        {
            // A loop parameter's own slot receives every successor, arena ones normalized by the
            // back edge at their store: it is a parameter, not a join.
            if (tco.IsRuntimeManagedSlot(stores.Key)
                || managedLocals.Contains(stores.Key)
                || !stores.Any(store => managedTemps.Contains(store.Source)))
            {
                continue;
            }

            foreach (IrInst.StoreLocal store in stores)
            {
                sources.Add(store.Source);
            }
        }

        return sources;
    }

    private void PromoteRuntimeManagedStringConcats(IReadOnlySet<int> managedTemps, Func<int, bool> promotable)
    {
        HashSet<int> promotedConcats = [];
        for (int index = 0; index < _inst.Count; index++)
        {
            if (_inst[index] is IrInst.ConcatStr { RuntimeManaged: false } concat
                && managedTemps.Contains(concat.Target)
                && promotable(concat.Target))
            {
                IrInst promoted = concat with { RuntimeManaged = true };
                _inst[index] = promoted;
                ReplaceEmittedTempOwnership(concat, promoted);
                promotedConcats.Add(concat.Target);
            }
            else if (_inst[index] is IrInst.ConcatStrTip { RuntimeManaged: false } concatTip
                && managedTemps.Contains(concatTip.Target))
            {
                IrInst promoted = concatTip with { RuntimeManaged = true };
                _inst[index] = promoted;
                ReplaceEmittedTempOwnership(concatTip, promoted);
            }
        }

        PromoteConcatLetOwnerReleases(promotedConcats);
    }

    // A `let` bound to a concatenation promoted here was tracked as an arena owner when it was
    // lowered, so its releases are erased markers and every consumer that keeps the value (the
    // back edge normalizing it into the loop parameter) took a reference of its own. The binding
    // now holds the concatenation's own reference, so its releases become real ones; left erased,
    // each iteration's string was never released. The back edges emit their releases after this
    // point, so the binding's slot is recorded and its markers are settled again when the function
    // is finished.
    private readonly Dictionary<List<IrInst>, HashSet<int>> _promotedConcatOwnerSlotsByBody =
        new(ReferenceEqualityComparer.Instance);

    private void PromoteConcatLetOwnerReleases(HashSet<int> promotedConcats)
    {
        if (promotedConcats.Count == 0 || Environment.GetEnvironmentVariable("GRC_NO_PROMOTEDCONCATOWNER") is not null)
        {
            return;
        }

        HashSet<int> ownerSlots = [];
        foreach (IrInst instruction in _inst)
        {
            if (instruction is IrInst.StoreLocal store && promotedConcats.Contains(store.Source))
            {
                ownerSlots.Add(store.Slot);
            }
        }

        if (ownerSlots.Count == 0)
        {
            return;
        }

        if (!_promotedConcatOwnerSlotsByBody.TryGetValue(_inst, out HashSet<int>? recorded))
        {
            recorded = [];
            _promotedConcatOwnerSlotsByBody[_inst] = recorded;
        }

        recorded.UnionWith(ownerSlots);
        SettlePromotedConcatOwnerReleases();
    }

    private void SettlePromotedConcatOwnerReleases()
    {
        if (!_promotedConcatOwnerSlotsByBody.TryGetValue(_inst, out HashSet<int>? ownerSlots))
        {
            return;
        }

        for (int index = 0; index < _inst.Count; index++)
        {
            if (_inst[index] is IrInst.RcDrop { RuntimeManaged: false, OwnerSlot: >= 0 } marker
                && ownerSlots.Contains(marker.OwnerSlot))
            {
                _inst[index] = marker with { TypeName = "String", RuntimeManaged = true };
            }
        }
    }

    private static bool[] FindReachableInstructions(IReadOnlyList<IrInst> instructions)
    {
        var labels = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int index = 0; index < instructions.Count; index++)
        {
            if (instructions[index] is IrInst.Label label)
            {
                labels[label.Name] = index;
            }
        }

        var reachable = new bool[instructions.Count];
        var pending = new Queue<int>();
        if (instructions.Count > 0)
        {
            pending.Enqueue(0);
        }

        void Enqueue(int index)
        {
            if (index >= 0 && index < instructions.Count && !reachable[index])
            {
                pending.Enqueue(index);
            }
        }

        while (pending.Count > 0)
        {
            int index = pending.Dequeue();
            if (reachable[index])
            {
                continue;
            }

            reachable[index] = true;
            switch (instructions[index])
            {
                case IrInst.Jump jump:
                    Enqueue(labels[jump.Target]);
                    break;
                case IrInst.JumpIfFalse jumpIfFalse:
                    Enqueue(index + 1);
                    Enqueue(labels[jumpIfFalse.Target]);
                    break;
                case IrInst.SwitchTag switchTag:
                    foreach ((long _, string label) in switchTag.Cases)
                    {
                        Enqueue(labels[label]);
                    }
                    Enqueue(labels[switchTag.DefaultLabel]);
                    break;
                case IrInst.Return:
                    break;
                default:
                    Enqueue(index + 1);
                    break;
            }
        }

        return reachable;
    }

    private void RecordTcoParamIdentity(Expr.Lambda lambda, TypeRef parameterType, string label)
    {
        if (_tcoCtx is not { DescendingChain: true } tco)
        {
            return;
        }

        int ordinal = tco.ParamCount - DescribeTcoLambdaChain(lambda).Parameters.Count;
        if (ordinal < 0
            || ordinal >= tco.ParamNames.Count
            || !string.Equals(tco.ParamNames[ordinal], lambda.ParamName, StringComparison.Ordinal))
        {
            return;
        }

        tco.ParamLabels[ordinal] = label;
        tco.ParamTypes[ordinal] = parameterType;
        tco.ParamLocations[ordinal] =
            ResolveSourceLocation(AstSpans.GetLambdaParameterOrDefault(lambda));
    }

    private void LowerLambdaCoreSpliceTcoEntryOwnership(
        List<ReuseEntryCopyCandidate> reuseEntryCopies,
        TcoContext? tco,
        int insertIndex)
    {
        LowerLambdaCoreSpliceReuseCopies(reuseEntryCopies, insertIndex);
        LowerLambdaCoreSpliceRuntimeManagedTcoParams(tco, insertIndex);
    }

    // Curried functions return the next lambda as a closure. This records THAT chain only (consumed
    // solely by IsKnownRuntimeNormalizedFunctionArgument's TCO-argument-normalization question) —
    // result-ownership resolution now goes through GetOwnershipSummary(name).ResultProvenance instead
    // (see LowerLambdaCore's caller of this method for the per-body freshness fact used there).
    private void RecordReturnedClosureLabel(string label, int bodyTemp)
    {
        string? returnedLabel = _inst.LastOrDefault(instruction => instruction switch
        {
            IrInst.MakeClosure { Target: var target } => target == bodyTemp,
            IrInst.MakeClosureStack { Target: var target } => target == bodyTemp,
            _ => false,
        }) switch
        {
            IrInst.MakeClosure closure => closure.FuncLabel,
            IrInst.MakeClosureStack closure => closure.FuncLabel,
            _ => null,
        };
        if (returnedLabel is not null)
        {
            _functionReturnedClosureLabels[label] = returnedLabel;
        }
    }

    // Monomorphize a reuse specialization: bind this curried parameter to the concrete type from
    // the routed call, so the body (and the heap-field key materialization) sees concrete types.
    // Then seed the parameter from the enclosing annotation forms.
    private void LowerLambdaCoreSeedParamType(Expr.Lambda lam, TypeRef paramTy)
    {
        if (_specializationConcreteParamTypes is { } concreteParamTypes
            && _specializationParamCursor < concreteParamTypes.Count)
        {
            Unify(paramTy, concreteParamTypes[_specializationParamCursor]);
            _specializationParamCursor++;
        }

        // Seed this parameter from the enclosing let's type annotation before lowering the body, so an
        // operator on an annotated-Float parameter resolves against Float instead of defaulting to Int.
        if (_annotationParamTypes is { } annotationParamTypes
            && _annotationParamCursor < annotationParamTypes.Count
            && (_annotationTargetLambda is null
                || ReferenceEquals(_annotationTargetLambda, lam)
                || _annotationParamCursor > 0))
        {
            Unify(paramTy, annotationParamTypes[_annotationParamCursor]);
            _annotationParamCursor++;
        }

        // An inline parameter annotation (`given (x: T) ->`, or the lambda a `let f (x: T) = ...`
        // sugar parameter desugars to) pins the parameter's type before the body is lowered.
        EnterInlineAnnotationTypeVariables(lam);
        if (lam.ParamAnnotation is { } inlineAnnotation)
        {
            // An unknown type name in the annotation is reported at the parameter it annotates.
            using IDisposable parameterSpan = PushDiagnosticSpan(AstSpans.GetLambdaParameterOrDefault(lam));
            Unify(paramTy, WithTypeReferenceSpan(AstSpans.GetLambdaParameterOrDefault(lam), () => ResolveInlineParameterAnnotation(inlineAnnotation)));
        }

        LowerLambdaCoreSeedParamTypeFromConstructorFields(lam, paramTy);
    }

    // An un-annotated parameter whose type is still a variable takes the declared type of the first
    // constructor field it is passed to directly anywhere in the body (the bare parameter as a
    // record literal field or a positional constructor argument, outside any binder that shadows
    // it), when that field holds a string or a named type: the unification the body performs
    // later, made before the body so the entry normalization decided ahead of the body
    // (NormalizesAlwaysReturnedParameter) sees the resolved type and the aggregate storing the
    // parameter is placed accordingly. Inference is interleaved with lowering, so without the seed
    // the decision saw a variable, the record stayed in the arena, and the owned copy the later
    // decision added was orphaned in it.
    private void LowerLambdaCoreSeedParamTypeFromConstructorFields(Expr.Lambda lam, TypeRef paramTy)
    {
        if (Prune(paramTy) is TypeRef.TVar)
        {
            SeedParameterTypeFromConstructorFields(lam.Body, lam.ParamName, paramTy);
        }
    }

    private void SeedParameterTypeFromConstructorFields(Expr expression, string parameterName, TypeRef paramTy)
    {
        if (Prune(paramTy) is not TypeRef.TVar)
        {
            return;
        }

        if (TryDescribeConstructorExpression(expression, out ConstructorSymbol? constructor, out List<Expr>? arguments, out TypeRef.TNamedType? resultType)
            && constructor is not null
            && arguments is not null
            && resultType is not null)
        {
            for (int index = 0; index < arguments.Count; index++)
            {
                if (arguments[index] is Expr.Var variable
                    && string.Equals(variable.Name, parameterName, StringComparison.Ordinal)
                    && Prune(InstantiateConstructorParameterType(constructor, index, resultType)) is TypeRef.TStr or TypeRef.TNamedType)
                {
                    Unify(paramTy, InstantiateConstructorParameterType(constructor, index, resultType));
                    return;
                }
            }
        }

        foreach (Expr child in ParameterSeedChildren(expression, parameterName))
        {
            SeedParameterTypeFromConstructorFields(child, parameterName, paramTy);
        }
    }

    // The sub-expressions in which the parameter is still the lambda's own: a binder reusing its
    // name shadows it in the scope the binder covers.
    private static IEnumerable<Expr> ParameterSeedChildren(Expr expression, string parameterName)
    {
        switch (expression)
        {
            case Expr.Call call:
                yield return call.Func;
                yield return call.Arg;
                break;
            case Expr.If conditional:
                yield return conditional.Cond;
                yield return conditional.Then;
                yield return conditional.Else;
                break;
            case Expr.Match match:
                yield return match.Value;
                foreach (MatchCase matchCase in match.Cases)
                {
                    if (PatternBinds(matchCase.Pattern, parameterName))
                    {
                        continue;
                    }

                    if (matchCase.Guard is not null)
                    {
                        yield return matchCase.Guard;
                    }

                    yield return matchCase.Body;
                }

                break;
            case Expr.Perform perform:
                yield return perform.Operation;
                break;
            case Expr.Let or Expr.LetResult or Expr.LetRecursive or Expr.Lambda:
                foreach (Expr child in ParameterSeedBinderChildren(expression, parameterName))
                {
                    yield return child;
                }

                break;
            default:
                foreach (Expr child in EnumerateChildren(expression))
                {
                    yield return child;
                }

                break;
        }
    }

    private static IEnumerable<Expr> ParameterSeedBinderChildren(Expr expression, string parameterName)
    {
        switch (expression)
        {
            case Expr.Let let:
                yield return let.Value;
                if (!string.Equals(let.Name, parameterName, StringComparison.Ordinal))
                {
                    yield return let.Body;
                }

                break;
            case Expr.LetResult letResult:
                yield return letResult.Value;
                if (!string.Equals(letResult.Name, parameterName, StringComparison.Ordinal))
                {
                    yield return letResult.Body;
                }

                break;
            case Expr.LetRecursive letRecursive:
                if (!string.Equals(letRecursive.Name, parameterName, StringComparison.Ordinal))
                {
                    yield return letRecursive.Value;
                    yield return letRecursive.Body;
                }

                break;
            case Expr.Lambda lambda:
                if (!string.Equals(lambda.ParamName, parameterName, StringComparison.Ordinal))
                {
                    yield return lambda.Body;
                }

                break;
            default:
                break;
        }
    }

    private (HashSet<string> Free, IReadOnlyList<string> Captures, int EnvPtrTemp, Dictionary<int, string> KnownCaptureLabels, int CaptureAllocIndex, List<CaptureFillRange>? CaptureFillRanges) LowerLambdaCoreBuildEnv(
        Expr.Lambda lam,
        string? selfName,
        RecursiveGroupContext? recursiveGroup,
        bool stackAllocateClosure,
        LoweredValueRequest request)
    {
        HashSet<string> free = LowerLambdaCoreCollectFreeVariables(lam, selfName);

        // For a mutual-recursion group member, every member shares one identical environment so a
        // sibling's closure can be reconstructed (via Binding.Self) using the current member's env.
        // Otherwise compute this lambda's own captures and build its env. Remove vars that are not in
        // scope (should not happen if earlier checks).
        var captures = recursiveGroup is not null
            ? recursiveGroup.SharedCaptures
            : free.Where(n => Lookup(n) is Binding.Local or Binding.Env or Binding.EnvScheme or Binding.Self or Binding.Scheme).Distinct(StringComparer.Ordinal).ToList();
        var knownCaptureLabels = new Dictionary<int, string>();
        for (int i = 0; i < captures.Count; i++)
        {
            if (TryResolveKnownFunctionLabel(captures[i], out string knownLabel))
            {
                knownCaptureLabels[i] = knownLabel;
            }
        }

        var (envPtrTemp, captureAllocIndex, captureFillRanges) = LowerLambdaCoreBuildEnvAllocation(
            lam,
            captures,
            recursiveGroup,
            stackAllocateClosure,
            request);
        return (free, captures, envPtrTemp, knownCaptureLabels, captureAllocIndex, captureFillRanges);
    }

    private HashSet<string> LowerLambdaCoreCollectFreeVariables(Expr.Lambda lam, string? selfName)
    {
        var bound = new HashSet<string>(StringComparer.Ordinal) { lam.ParamName };
        if (selfName is not null)
        {
            bound.Add(selfName);
        }

        var free = FreeVars(lam.Body, bound);
        // Capture every currently active trait-implementation self-tie, even when this lambda is
        // itself a recursive binding's own value (selfName != null) and even when nothing in
        // lam.Body's own syntax visibly references it. A self-tie only becomes reachable through
        // lowering, not through source-level syntax: a lambda whose body calls an unrelated
        // trait-dictionary construction (an operator like `x == y`, or a call needing a
        // completely different instance) can, several BuildTraitDictionary calls deeper, land
        // back inside a DERIVED implementation that references THIS outer instance again (e.g. a
        // self-referential ADT's own Eq/Show dispatching, through a List(Self) field, back to the
        // Eq(List(Self))/Show(List(Self)) instance one level up) — a need no scan of lam.Body's
        // own AST can see, since it is discovered only once that nested construction actually
        // runs. Capturing every active self-tie unconditionally is safe: an active tie that turns
        // out unused just costs an unused environment slot, and the Lookup-based filter in
        // LowerLambdaCoreBuildEnv still drops any name that is not actually in scope. Only
        // selfName itself (already in `bound`, handled by the dedicated environment-relative
        // self-closure mechanism) must be excluded — capturing a lambda's own recursive name as
        // an ordinary environment slot would capture it before its own closure is constructed.
        free.UnionWith(_activeTraitImplementationMethods
            .Select(active => active.BindingName)
            .Where(name => !bound.Contains(name)));
        free.UnionWith(CollectActiveTraitDictionaryOperatorCaptures(lam.Body));
        foreach (string parameter in _activeTraitDictionaryParameters
                     .OrderBy(item => item.Key, StringComparer.Ordinal)
                     .SelectMany(item => item.Value)
                     .Select(active => active.ParameterName))
        {
            if (!bound.Contains(parameter))
            {
                free.Add(parameter);
            }
        }
        ExpandFreshInlinableCaptures(free, bound);
        return free;
    }

    private (int EnvPtrTemp, int CaptureAllocIndex, List<CaptureFillRange>? CaptureFillRanges) LowerLambdaCoreBuildEnvAllocation(
        Expr.Lambda lam,
        IReadOnlyList<string> captures,
        RecursiveGroupContext? recursiveGroup,
        bool stackAllocateClosure,
        LoweredValueRequest request)
    {
        int envPtrTemp;
        int captureAllocIndex = -1;
        List<CaptureFillRange>? fillRanges = null;
        if (recursiveGroup is not null)
        {
            // The group's shared env was already allocated and filled once at the group site.
            envPtrTemp = recursiveGroup.SharedEnvPtrTemp;
        }
        else if (captures.Count == 0)
        {
            envPtrTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(envPtrTemp, 0)); // null env
        }
        else
        {
            // alloc env: captures.Count * 8
            envPtrTemp = NewTemp();
            captureAllocIndex = _inst.Count;
            if (stackAllocateClosure)
            {
                Emit(new IrInst.AllocStack(envPtrTemp, captures.Count * 8));
            }
            else
            {
                Emit(new IrInst.Alloc(
                    envPtrTemp,
                    captures.Count * 8,
                    request.EmitsRuntime(
                        LoweredValueRuntimeRepresentation.Closure)));
            }

            fillRanges = new List<CaptureFillRange>(captures.Count);
            for (int i = 0; i < captures.Count; i++)
            {
                int rangeStart = _inst.Count;
                bool wasSuppressingTraitConstraints = _suppressTraitConstraintCollection;
                _suppressTraitConstraintCollection = true;
                _suppressActiveTraitDictionaryReferenceDepth++;
                (int capTemp, TypeRef capTy) capture;
                _elementSpecializationCaptureFillDepth++;
                try
                {
                    capture = LowerVar(new Expr.Var(captures[i]));
                }
                finally
                {
                    _elementSpecializationCaptureFillDepth--;
                    _suppressActiveTraitDictionaryReferenceDepth--;
                    _suppressTraitConstraintCollection = wasSuppressingTraitConstraints;
                }
                // store capTemp into [envPtr + i*8]
                Emit(new IrInst.StoreMemOffset(envPtrTemp, i * 8, NormalizeLambdaCapture(lam, captures[i], capture.capTemp, capture.capTy, request)));
                // Constrain types: the captured binding type should match capTy; already does.
                fillRanges.Add(new CaptureFillRange(rangeStart, _inst.Count));
            }
        }

        return (envPtrTemp, captureAllocIndex, fillRanges);
    }

    // A saturated call to a fresh-result helper is only ever spliced into this lambda's own body
    // (needing the helper's transitive captures visible here too) inside a reuse arm or a
    // specialization body — `_reuseTokens.Count > 0` / `_inSpecialization`, both ambient state
    // already current by the time captures are computed. Outside both, a call this lambda makes to
    // such a helper stays an ordinary closure call: the helper keeps its own environment, so its
    // transitive dependencies must not be duplicated into this lambda's — each redundant slot
    // doubles up memory the helper's own closure already owns (e.g. Ord's `compareComposite`
    // capturing its own `strCompare` reference, which an ordinary caller like `get` never needs).
    //
    // A TCO loop's own back-edge argument is a third splice site (`_loweringTcoBackEdgeArguments`),
    // but that flag is only live once BODY lowering reaches the self-call's arguments — captures for
    // the loop's own closure are computed once, up front, before body lowering starts, so it is
    // always false here even for a loop that does splice a helper into a back-edge argument.
    // Recovering that case needs predicting which self-tail-call argument will inline before body
    // lowering runs; an earlier attempt at that static prediction changed which of the two lowering
    // passes ends up determining the final capture set (order-sensitive in a way not tied to this
    // function's own logic), regressing a passing reuse-specialization test through a channel this
    // function does not otherwise touch. Left unhandled: reuse-specialization through a TCO-inlined
    // intermediate helper falls back to an ordinary (still correct, just not list-reusing) call.
    private void ExpandFreshInlinableCaptures(HashSet<string> free, IReadOnlySet<string> outerBound)
    {
        if (!_inSpecialization && _reuseTokens.Count == 0)
        {
            return;
        }

        foreach (string helperName in free.ToArray())
        {
            if (!_inlinableFunctions.TryGetValue(helperName, out var helper)
                || GetOwnershipSummary(helperName) is not { ResultFresh: true })
            {
                continue;
            }

            var helperBound = new HashSet<string>(helper.Params, StringComparer.Ordinal);
            foreach (string helperFree in FreeVars(helper.Body, helperBound))
            {
                if (!outerBound.Contains(helperFree))
                {
                    free.Add(helperFree);
                }
            }
        }
    }

    // The enclosing function's lowering state snapshotted around a lambda body (restored by
    // LowerLambdaCoreRestoreFrame).
    private sealed record LowerLambdaCoreFrame(
        List<IrInst> Inst,
        int TempSlot,
        int LocalSlot,
        ImmutableSortedDictionary<string, Binding>[] Scopes,
        bool InCoroutineBody,
        Dictionary<int, string> LocalNames,
        Dictionary<int, TypeRef> LocalTypes,
        HashSet<string> LinearReuseNames,
        List<ReuseToken> ReuseTokens,
        HashSet<string> SpecAccumulators,
        HashSet<string> RoutedSpecAccumulators,
        HashSet<string> ResetSafe,
        HashSet<int> ReuseResultTemps,
        HashSet<int> PatternOwnerNormalizedTemps,
        Dictionary<int, LoweredTempOwnershipFact> TempOwnershipFacts,
        Dictionary<int, int> PendingRuntimeArgumentFlags,
        List<PatternBindingPlacementSite> PatternBindingPlacementSites,
        Dictionary<int, string> KnownFunctionLabelsBySlot,
        Dictionary<int, string> KnownFunctionLabelsByEnvIndex,
        Dictionary<int, Expr> LetBindingValues,
        HashSet<int> RecursiveProducerResultSlots,
        Dictionary<int, BuiltinRegistry.BytesOwnershipProvenance> LocalBytesProvenance);

    // The enclosing function's per-frame collections move into the frame as they are and fresh
    // empty ones take their place, since the new function starts from empty state anyway;
    // LowerLambdaCoreRestoreFrame reinstalls the very same objects.
    private LowerLambdaCoreFrame LowerLambdaCoreSaveFrame(string label, IReadOnlyList<string> captures)
    {
        var savedInst = _inst;
        _inst = [];
        var savedTemp = _nextTempSlot;
        var savedLocal = _nextLocalSlot;
        var savedScopes = _scopes.ToArray();
        // The enclosing scope of a top-level declaration's lambda has every prior top-level binding
        // (all stdlib helper functions). Snapshot it so a reuse specialization generated later, deep
        // in a loop body, can still resolve those helpers as globals (see the scope build below).
        if (_lambdaDepth == 0)
        {
            _topLevelScopeStack = savedScopes;
            // Record this top-level function's outer-lambda label and whether it captures nothing, so
            // LowerLet can register empty-env functions for by-label calls from reuse specializations.
            _lastLoweredLambdaLabel = label;
            _lastLoweredLambdaEmptyEnv = captures.Count == 0;
            _depth0LambdaCount++;
        }

        _lambdaDepth++;

        // A lambda body is its own function and is NOT run through StateMachineTransform, so an `await`
        // inside it must lower to a blocking RunTask, not a coroutine-split AwaitTask. Only the body of
        // an `async(E)` (lowered via EmitCoroutineBody) is a suspending coroutine. Without this reset,
        // `_inCoroutineBody` leaks from an enclosing async into nested lambdas, emitting AwaitTask into a
        // never-split function — which corrupts heap results across the un-split await (segfault).
        var savedInCoroutineBody = _inCoroutineBody;
        _inCoroutineBody = false;

        return LowerLambdaCoreTakeFrameCollections(savedInst, savedTemp, savedLocal, savedScopes, savedInCoroutineBody);
    }

    // Moves the enclosing function's remaining per-frame collections into the frame record and
    // installs empty ones for the new function. In-place reuse state is per-frame: a nested
    // lambda must not see this frame's reuse tokens (frame-local temps) or linear accumulators,
    // and vice versa.
    private LowerLambdaCoreFrame LowerLambdaCoreTakeFrameCollections(
        List<IrInst> savedInst,
        int savedTemp,
        int savedLocal,
        ImmutableSortedDictionary<string, Binding>[] savedScopes,
        bool savedInCoroutineBody)
    {
        var savedLocalNames = _localNames;
        _localNames = [];
        var savedLocalTypes = _localTypes;
        _localTypes = [];
        var savedLinearReuseNames = _linearReuseNames;
        _linearReuseNames = new HashSet<string>(StringComparer.Ordinal);
        var savedReuseTokens = _reuseTokens;
        _reuseTokens = [];
        var savedSpecAccumulators = _linearSpecializationAccumulators;
        _linearSpecializationAccumulators = new HashSet<string>(StringComparer.Ordinal);
        var savedRoutedSpecAccumulators = _routedSpecializationAccumulators;
        _routedSpecializationAccumulators = new HashSet<string>(StringComparer.Ordinal);
        var savedResetSafe = _resetSafeAccumulators;
        _resetSafeAccumulators = new HashSet<string>(StringComparer.Ordinal);
        var savedReuseResultTemps = _reuseResultTemps;
        _reuseResultTemps = [];
        var savedPatternOwnerNormalizedTemps = _patternOwnerNormalizedTemps;
        _patternOwnerNormalizedTemps = [];
        Dictionary<int, LoweredTempOwnershipFact> savedTempOwnershipFacts = _tempOwnershipFacts;
        _tempOwnershipFacts = [];
        var savedPendingRuntimeArgumentFlags = _pendingRuntimeArgumentFlags;
        _pendingRuntimeArgumentFlags = [];
        var savedPatternBindingPlacementSites = _patternBindingPlacementSites;
        _patternBindingPlacementSites = [];
        var savedKnownFunctionLabelsBySlot = _knownFunctionLabelsBySlot;
        _knownFunctionLabelsBySlot = [];
        var savedKnownFunctionLabelsByEnvIndex = _knownFunctionLabelsByEnvIndex;
        _knownFunctionLabelsByEnvIndex = [];
        var savedLetBindingValues = _letBindingValues;
        _letBindingValues = [];
        HashSet<int> savedRecursiveProducerResultSlots = _recursiveProducerResultSlots;
        _recursiveProducerResultSlots = [];
        var savedLocalBytesProvenance = _localBytesProvenance;
        _localBytesProvenance = [];

        return new LowerLambdaCoreFrame(
            savedInst, savedTemp, savedLocal, savedScopes, savedInCoroutineBody,
            savedLocalNames, savedLocalTypes, savedLinearReuseNames, savedReuseTokens,
            savedSpecAccumulators, savedRoutedSpecAccumulators, savedResetSafe, savedReuseResultTemps,
            savedPatternOwnerNormalizedTemps,
            savedTempOwnershipFacts, savedPendingRuntimeArgumentFlags,
            savedPatternBindingPlacementSites, savedKnownFunctionLabelsBySlot,
            savedKnownFunctionLabelsByEnvIndex, savedLetBindingValues,
            savedRecursiveProducerResultSlots,
            savedLocalBytesProvenance);
    }


    private int LowerLambdaCoreResetFrame()
    {
        // new function state
        _inst.Clear();
        _nextTempSlot = 0;
        _nextLocalSlot = 0;
        _localNames.Clear();
        _localTypes.Clear();
        GenericDeepCopiedListTemps.Clear();

        // Lambda function gets implicit locals for env and arg at slots 0 and 1
        int envSlot = NewLocal(); // 0
        int argSlot = NewLocal(); // 1

        // In function prologue, backend will store RDI(env) to envSlot and RSI(arg) to argSlot.
        // Our LoadEnv instruction implicitly uses envSlot; backend knows envSlot is 0.
        // We'll enforce envSlot==0.
        if (envSlot != 0)
        {
            throw new InvalidOperationException("envSlot must be 0");
        }

        return argSlot;
    }

    // Lambda bodies are lowered as separate functions with a fresh scope. Slot/env bindings are
    // captured elsewhere, but scope-independent bindings must be re-seeded so direct calls to
    // intrinsics, externals, and prelude values still resolve inside helper functions.
    // The outermost enclosing scope's intrinsic, external, and prelude bindings, filtered once per
    // distinct scope instance: every lambda under the same top-level scope reseeds the same subset.
    private ImmutableSortedDictionary<string, Binding>? _reseedScopeSource;
    private List<KeyValuePair<string, Binding>> _reseedScopeBindings = [];

    private void LowerLambdaCoreReseedScopeIndependentBindings(
        Dictionary<string, Binding> scope,
        ImmutableSortedDictionary<string, Binding>[] enclosingScopes)
    {
        if (enclosingScopes.Length == 0)
        {
            return;
        }

        ImmutableSortedDictionary<string, Binding> source = enclosingScopes[0];
        if (!ReferenceEquals(source, _reseedScopeSource))
        {
            var filtered = new List<KeyValuePair<string, Binding>>();
            foreach (var (bindingName, binding) in source)
            {
                if (binding is Binding.Intrinsic or Binding.ExternalFunction or Binding.PreludeValue)
                {
                    filtered.Add(new KeyValuePair<string, Binding>(bindingName, binding));
                }
            }

            _reseedScopeSource = source;
            _reseedScopeBindings = filtered;
        }

        foreach (var (bindingName, binding) in _reseedScopeBindings)
        {
            scope[bindingName] = binding;
        }
    }

    private void LowerLambdaCoreBuildScope(Expr.Lambda lam, string label, TypeRef paramTy, int argSlot, HashSet<string> free, IReadOnlyList<string> captures, IReadOnlyDictionary<int, string> knownCaptureLabels, string? selfName, TypeRef? selfType, IReadOnlyList<string>? selfAliases, RecursiveGroupContext? recursiveGroup, ImmutableSortedDictionary<string, Binding>[] enclosingScopes)
    {
        // Bind param name as local slot
        var scope = new Dictionary<string, Binding>(StringComparer.Ordinal);
        LowerLambdaCoreReseedScopeIndependentBindings(scope, enclosingScopes);
        LowerLambdaCoreSeedScopeBindings(scope, lam, label, paramTy, argSlot);

        for (int i = 0; i < captures.Count; i++)
        {
            var capBinding = Lookup(captures[i]);
            if (capBinding is null)
            {
                continue;
            }

            scope[captures[i]] = CreateCapturedBinding(capBinding, i);

            if (knownCaptureLabels.TryGetValue(i, out string? knownLabel))
            {
                _knownFunctionLabelsByEnvIndex[i] = knownLabel;
            }
        }
        if (recursiveGroup is not null)
        {
            // Bind every group member (this one and its siblings) so each resolves to its own IR
            // function. Reconstructing a sibling's closure uses this member's env (LoadLocal 0), which
            // is correct precisely because the whole group shares one identical environment layout.
            foreach (var member in recursiveGroup.Members)
            {
                scope[member.Name] = new Binding.Self(
                    member.Label,
                    member.Type,
                    captures.Count * 8,
                    member.Span,
                    member.Requirements);
            }
        }
        else if (selfName is not null && selfType is not null)
        {
            Binding? selfBinding = Lookup(selfName);
            scope[selfName] = new Binding.Self(label, selfType, captures.Count * 8, selfBinding?.DefinitionSpan)
            {
                CoroutineHelperArity = selfBinding?.CoroutineHelperArity ?? 0,
            };
            if (selfAliases is not null)
            {
                foreach (var alias in selfAliases)
                {
                    scope[alias] = scope[selfName];
                }
            }
        }

        LowerLambdaCoreBindSpecializationGlobals(scope, free);

        _scopes.Clear();
        _scopes.Push(scope.ToImmutableSortedDictionary(StringComparer.Ordinal));
    }

    private Binding CreateCapturedBinding(Binding binding, int environmentIndex)
    {
        // A constrained polymorphic binding can cross more than one nested closure boundary.
        // Preserve its complete scheme rather than degrading a later capture to the body type,
        // otherwise applying it in the innermost closure silently loses its evidence.
        Binding captured = binding switch
        {
            Binding.Scheme scheme => new Binding.EnvScheme(
                environmentIndex,
                scheme.S,
                scheme.DefinitionSpan),
            Binding.EnvScheme scheme => new Binding.EnvScheme(
                environmentIndex,
                scheme.S,
                scheme.DefinitionSpan),
            _ => new Binding.Env(environmentIndex, binding.Type, binding.DefinitionSpan),
        };
        if (binding.CoroutineHelperArity > 0)
        {
            captured = captured with { CoroutineHelperArity = binding.CoroutineHelperArity };
        }

        // A capture of a function's own name (its `let recursive` local or its self binding) is that
        // function too.
        if (binding is Binding.Self || _letRecursiveSelfLocals.Contains(binding))
        {
            _letRecursiveSelfLocals.Add(captured);
        }

        if (binding is Binding.Self self)
        {
            _selfCaptureLabels[captured] = self.FuncLabel;
        }
        else if (_selfCaptureLabels.TryGetValue(binding, out string? capturedLabel))
        {
            _selfCaptureLabels[captured] = capturedLabel;
        }

        return captured;
    }

    private void LowerLambdaCoreSeedScopeBindings(Dictionary<string, Binding> scope, Expr.Lambda lam, string label, TypeRef paramTy, int argSlot)
    {
        // Re-seed the always-available root-scope intrinsic `async` (like AddStdIOBindings below) so a
        // function body may itself build a task with `async(E)` — e.g. a `serve`/handler combinator.
        // Without this, `async` (an unqualified root-scope binding) is invisible inside any lambda body.
        // Reuse the cached instance so no fresh type var is consumed per lambda.
        if (_asyncBinding is not null)
        {
            scope["async"] = _asyncBinding;
        }
        if (_hasAshesIO)
        {
            AddStdIOBindings(scope);
        }
        var paramSpan = AstSpans.GetLambdaParameterOrDefault(lam);
        RecordHoverType(paramSpan, lam.ParamName, paramTy, isParameter: true);
        scope[lam.ParamName] = new Binding.Local(argSlot, paramTy, paramSpan);
        // Reuse specialization: treat this parameter as a linear reuse root so a match-then-rebuild
        // on it overwrites the node in place. Consume the request so nested lambdas don't inherit it.
        if (string.Equals(_specializingLinearParam, lam.ParamName, StringComparison.Ordinal))
        {
            _linearReuseNames.Add(lam.ParamName);
            _specializingReuseLabel = label;
            _specializingLinearParam = null;
        }
    }

    // Reuse specialization: a stdlib helper this body references (Ashes_Map_makeNode, ...) is a
    // top-level function not present in the generation-site scope (we are deep inside a loop body).
    // Bind each such free reference to its top-level Binding.Self — a direct global reference that
    // needs no env capture (the helper is inlined at its call sites, or called by label). Added to
    // the scope only, never to `captures`, so the closure construction does not try to fill it.
    private void LowerLambdaCoreBindSpecializationGlobals(Dictionary<string, Binding> scope, HashSet<string> free)
    {
        if (!_inSpecialization || _topLevelScopeStack.Length == 0)
        {
            return;
        }

        foreach (var name in free)
        {
            if (scope.ContainsKey(name))
            {
                continue;
            }

            foreach (var topScope in _topLevelScopeStack)
            {
                if (topScope.TryGetValue(name, out var topBinding) && topBinding is Binding.Self)
                {
                    scope[name] = topBinding;
                    break;
                }
            }
        }
    }

    // TCO: For the innermost lambda in a recursive chain, create local copies of captured params
    // and emit a loop start label so tail self-calls can jump back.
    // A lambda only belongs to the recursive chain while we are still descending the binding's
    // curried lambda chain. A nested let-bound lambda inside the body (e.g.
    // `let recursive f n = let helper x = x + n in ...`) is a separate frame: if treated as the
    // innermost chain lambda it would emit the loop label into its own frame while the outer
    // self-call jumps to a label that frame never contains (KeyNotFoundException in codegen).
    // Returns reuseInsertIndex — the instruction index (before the loop body label) where the
    // one-time defensive deep copies are spliced in after the body is lowered.
    private int LowerLambdaCoreEnterTcoLoop(
        Expr.Lambda lam,
        string label,
        IReadOnlyList<string> captures,
        List<ReuseEntryCopyCandidate> reuseEntryCopies,
        HashSet<string> specElidedAccs)
    {
        var tco = _tcoCtx!;
        var scope = _scopes.Peek();
        tco.ParamSlots.Clear();

        scope = LowerLambdaCoreBindTcoParamSlots(lam, captures, scope, tco);
        _scopes.Pop();
        _scopes.Push(scope);
        RecordGeneralRcSpecializationAccumulators(lam, tco);
        LowerLambdaCoreIdentifyRuntimeManagedTcoParams(
            scope,
            tco,
            TcoPlacementResolutionPoint.ProvisionalLoopEntry,
            includeFreshClosures: true);

        var reuseParamNames = new HashSet<string>(tco.ParamNames, StringComparer.Ordinal) { lam.ParamName };
        int reuseInsertIndex = LowerLambdaCoreScanDirectReuse(
            lam,
            tco,
            reuseParamNames,
            reuseEntryCopies,
            specElidedAccs);
        LowerLambdaCoreScanSpecializationReuse(
            lam,
            tco,
            reuseParamNames,
            reuseEntryCopies,
            specElidedAccs);
        RecomputeTcoParameterFlow(tco, routed: true);
        PrepareExitParameterOwnFields(lam, tco);
        LowerLambdaCoreEmitTcoLoopEntry(label, tco);

        tco.InTailPosition = true;
        return reuseInsertIndex;
    }

    private void LowerLambdaCoreIdentifyRuntimeManagedTcoParams(
        IReadOnlyDictionary<string, Binding> scope,
        TcoContext tco,
        TcoPlacementResolutionPoint resolutionPoint,
        bool includeFreshClosures)
    {
        EvaluateTcoParamPlacements(
            tco,
            ResolveTcoParamTypes(scope, tco),
            resolutionPoint,
            includeFreshClosures,
            applyReuseRestrictions: false);
    }

    /// <summary>
    /// Canonical scalar/tuple/ADT layout predicate shared by placement and classifier B.
    /// </summary>
    // A byte buffer is one flat reference-counted block like a string: a loop that hands it to
    // itself (through set or copyRange) keeps it on the heap, where an update writes in place while
    // the buffer is unique, instead of copying it out of the arena every iteration.
    private bool IsRcEligibleScalarTupleOrAdtType(TypeRef type)
        => type is TypeRef.TStr or TypeRef.TBigInt
            || type is TypeRef.TBytes && Environment.GetEnvironmentVariable("GRC_NO_BYTESLOOPRC") is null
            || type is TypeRef.TTuple tuple && CanRuntimeManageOwnedTupleType(tuple)
            || type is TypeRef.TNamedType named
                && (CanCopyOutAdt(named, out _)
                    || CanRuntimeManageTcoAdt(named)
                    || IsGeneralRcTcoParameterType(named));

    private ImmutableSortedDictionary<string, Binding> LowerLambdaCoreBindTcoParamSlots(
        Expr.Lambda lam,
        IReadOnlyList<string> captures,
        ImmutableSortedDictionary<string, Binding> scope,
        TcoContext tco)
    {
        // Only create mutable local copies for captured params that are PART OF
        // the recursive function's lambda chain (not arbitrary outer captures).
        var tcoParamNames = new HashSet<string>(tco.ParamNames, StringComparer.Ordinal);
        tcoParamNames.Remove(lam.ParamName); // the current param is already in argSlot

        for (int i = 0; i < captures.Count; i++)
        {
            var capName = captures[i];
            if (!tcoParamNames.Contains(capName))
            {
                continue;
            }

            var envIdx = -1;
            foreach (var (name, binding) in scope)
            {
                if (string.Equals(name, capName, StringComparison.Ordinal) && binding is Binding.Env env)
                {
                    envIdx = env.Index;
                    break;
                }
            }
            if (envIdx >= 0)
            {
                var localSlot = NewLocal();
                // Load from env into local at function start
                int loadTemp = NewTemp();
                Emit(new IrInst.LoadEnv(loadTemp, envIdx));
                Emit(new IrInst.StoreLocal(localSlot, loadTemp));
                RecordLocalDebugInfo(localSlot, capName, scope[capName].Type);
                // Override binding to use local slot
                scope = scope.SetItem(
                    capName,
                    new Binding.Local(localSlot, scope[capName].Type, scope[capName].DefinitionSpan));
            }
        }

        LowerLambdaCoreBuildTcoParamSlots(scope, tco);
        tco.BuildParamStaticFacts();
        return scope;
    }

    private void LowerLambdaCoreBuildTcoParamSlots(
        IReadOnlyDictionary<string, Binding> scope,
        TcoContext tco)
    {
        // Build in declaration/application order, not capture-discovery order. The innermost scope
        // exposes the last binding for a duplicated source name; join that binding to its ordinal
        // exactly once and retain distinct synthetic slots for the binders no expression observes:
        // a shadowed earlier occurrence of a duplicated name, and a chain parameter the loop body
        // never reads (the innermost lambda captured nothing for it, so it has no local of its own
        // while the back edge still stores the next iteration's argument).
        for (int ordinal = 0; ordinal < tco.ParamNames.Count; ordinal++)
        {
            string parameterName = tco.ParamNames[ordinal];
            bool visibleBinding = tco.IsVisibleParameterOrdinal(ordinal);
            if (visibleBinding
                && scope.TryGetValue(parameterName, out Binding? parameterBinding)
                && parameterBinding is Binding.Local parameterLocal)
            {
                tco.ParamSlots.Add(parameterLocal.Slot);
            }
            else
            {
                int hiddenSlot = NewLocal();
                tco.ParamSlots.Add(hiddenSlot);
                tco.UnreadParamSlots.Add(hiddenSlot);
                int emptyValue = NewTemp();
                Emit(new IrInst.LoadConstInt(emptyValue, 0));
                Emit(new IrInst.StoreLocal(hiddenSlot, emptyValue));
                if (tco.ParamTypes.TryGetValue(ordinal, out TypeRef? hiddenType))
                {
                    RecordLocalDebugInfo(hiddenSlot, parameterName, hiddenType);
                }
            }
        }
    }

    // In-place reuse: mark accumulators that are deconstructed in the loop body as
    // linear (so the body's match→construct lowering reuses their nodes in place) and record
    // them for a one-time deep copy at loop entry. The copy makes the loop-local accumulator
    // region uniquely owned regardless of whether the caller still holds the initial value —
    // which is what makes the per-iteration in-place reuse sound (no runtime refcounting;
    // Ground Rule 6). The copy IR is generated after the body (resolved types) and spliced in
    // here. Type comes from the matched constructor — the param's own type var isn't unified
    // until the body is lowered.
    private sealed record ReuseEntryCopyCandidate(
        IrFunctionOrigin Function,
        int Slot,
        TypeRef Type,
        string Parameter,
        ReuseDecisionMechanism Mechanism,
        bool OwnershipProvesUnique,
        ParameterMoveSafetyCause MoveSafetyCauses,
        SourceLocation? Location);

    private ReuseEntryCopyCandidate CreateReuseEntryCopyCandidate(
        TcoContext tco,
        int slot,
        TypeRef type,
        string parameter,
        ReuseDecisionMechanism mechanism,
        bool ownershipProvesUnique,
        ParameterMoveSafetyCause moveSafetyCauses)
    {
        int parameterOrdinal = tco.ParamSlots.IndexOf(slot);
        SourceLocation? location = parameterOrdinal >= 0
            && tco.ParamLocations.TryGetValue(
                parameterOrdinal,
                out SourceLocation? parameterLocation)
                ? parameterLocation
                : null;
        return new ReuseEntryCopyCandidate(
            _activeFunctionOrigin
                ?? throw new InvalidOperationException(
                    "A reuse entry-copy candidate must belong to an active function."),
            slot,
            type,
            parameter,
            mechanism,
            ownershipProvesUnique,
            moveSafetyCauses,
            location);
    }

    private void RecordReuseEntryCopyDecision(
        ReuseEntryCopyCandidate candidate,
        ReuseDecisionOutcome outcome,
        ReuseDecisionReason reason)
    {
        _reuseDecisions.Add(
            new ReuseDecision(
                candidate.Function,
                ReuseDecisionKind.EntryCopy,
                candidate.Mechanism,
                outcome,
                reason,
                new ReuseDecisionCandidate(
                    ReuseCandidateKind.Parameter,
                    candidate.Parameter,
                    LocalSlot: candidate.Slot),
                RelatedGeneratedLabel: null,
                candidate.Location,
                candidate.MoveSafetyCauses));
    }

    private int LowerLambdaCoreScanDirectReuse(
        Expr.Lambda lam,
        TcoContext tco,
        HashSet<string> reuseParamNames,
        List<ReuseEntryCopyCandidate> reuseEntryCopies,
        HashSet<string> specElidedAccs)
    {
        _linearReuseNames.Clear();
        var reuseScan = new Dictionary<string, string>(StringComparer.Ordinal);
        CollectCtorMatchedScrutinees(lam.Body, reuseParamNames, reuseScan);
        int reuseInsertIndex = _inst.Count;
        foreach (var (accName, ctorName) in reuseScan)
        {
            if (_scopes.Peek().TryGetValue(accName, out var accBinding)
                && accBinding is Binding.Local accLocal
                && !tco.IsRuntimeManagedSlot(accLocal.Slot)
                && _constructorSymbols.TryGetValue(ctorName, out var accCtor)
                && Prune(InstantiateAdtType(accCtor)) is TypeRef.TNamedType accNamed
                && !BuiltinRegistry.IsResourceTypeName(accNamed.Symbol.Name)
                && !IsResourceBearing(accNamed)
                && !(GeneralRcEnabled && IsGeneralRcValueType(accNamed))
                // Only pointer-bearing/recursive ADTs benefit: copy-type ADTs are already bounded
                // by the existing shallow copy-out, so reuse there is redundant and the entry deep
                // copy would be wasted.
                && !CanCopyOutAdt(accNamed, out _)
                && TrySynthesizeAdtCopier(accNamed) is not null)
            {
                _linearReuseNames.Add(accName);

                // Move/linearity elision, symmetric to the specialization path below: the
                // direct-reuse entry deep-copy exists only to make the accumulator uniquely owned
                // so the loop body may overwrite its matched cells in place. When the whole-program
                // move analysis proves the accumulator is already uniquely owned at every external
                // call site of this fold, the copy is redundant (and, when the fold is called from
                // an outer loop, re-executes per re-entry). Skip it only when provably safe; the
                // conservative default keeps the copy. The slot is still tracked in
                // decision candidate so the non-structural-reuse revert below still governs it — a
                // move-safe *pure reader* (nullary-only reuse, result type ≠ accumulator) must
                // still fall back to a fresh allocation so its returned cell is not a reused
                // accumulator cell. When the reuse is structural, the AllocReusing fires in place
                // against the already-unique accumulator with no copy — the actual win.
                ParameterMoveSafetyCause moveSafetyCauses =
                    ParameterMoveSafetyCause.ConservativeUnknown;
                bool elideDirect = tco.SelfName.Length > 0
                    && ReuseAccumulatorIsUnique(
                        tco.OwnershipFunction,
                        tco.SelfName,
                        accName,
                        out moveSafetyCauses);
                reuseEntryCopies.Add(
                    CreateReuseEntryCopyCandidate(
                        tco,
                        accLocal.Slot,
                        accLocal.T,
                        accName,
                        ReuseDecisionMechanism.DirectInPlace,
                        elideDirect,
                        moveSafetyCauses));
                if (elideDirect)
                {
                    specElidedAccs.Add(accName);
                }
            }
        }

        return reuseInsertIndex;
    }

    // Indirect reuse: an accumulator passed to a specializable recursive function f(acc) is
    // also deep-copied once here (so f$reuse can rewrite it in place) and tracked so the call
    // is routed to f$reuse. Eligibility from f's parameter type (a non-resource recursive ADT).
    private void LowerLambdaCoreScanSpecializationReuse(
        Expr.Lambda lam,
        TcoContext tco,
        HashSet<string> reuseParamNames,
        List<ReuseEntryCopyCandidate> reuseEntryCopies,
        HashSet<string> specElidedAccs)
    {
        _linearSpecializationAccumulators.Clear();
        var specScan = new Dictionary<string, string>(StringComparer.Ordinal);
        CollectSpecializableCallArgs(lam.Body, reuseParamNames, specScan);
        foreach (var (accName, funcName) in specScan)
        {
            if (_linearReuseNames.Contains(accName) || _linearSpecializationAccumulators.Contains(accName))
            {
                continue;
            }

            if (_scopes.Peek().TryGetValue(accName, out var accB)
                && accB is Binding.Local accL
                && !tco.IsRuntimeManagedSlot(accL.Slot)
                && !ReserveGenericVariantLoopRoot(tco, accL)
                && Lookup(funcName) is { } funcBinding
                && _specializableFunctions.TryGetValue(funcName, out var funcSpec)
                && NthCurriedArgType(Prune(funcBinding.Type), funcSpec.ArgCount - 1) is { } accumulatorType
                && IsSpecializationAccumulatorShape(accumulatorType))
            {
                AdmitSpecializationAccumulator(
                    tco, accName, accL, funcName, funcSpec.Lambda, accumulatorType, reuseEntryCopies, specElidedAccs);
            }
        }
    }

    private void AdmitSpecializationAccumulator(
        TcoContext tco,
        string accName,
        Binding.Local accL,
        string funcName,
        Expr.Lambda funcLambda,
        TypeRef accumulatorType,
        List<ReuseEntryCopyCandidate> reuseEntryCopies,
        HashSet<string> specElidedAccs)
    {
        // Move/linearity elision: the entry deep-copy exists only to make the
        // accumulator uniquely owned so f$reuse may overwrite it in place. When the
        // whole-program move analysis proves the accumulator is already uniquely owned
        // at every external call site of this fold (moved, unaliased, seeded from a
        // never-overwritable value), the copy is redundant and re-executes on every
        // re-entry (the nested-reuse leak). Skip it only when provably safe; the
        // conservative default keeps the copy.
        ParameterMoveSafetyCause moveSafetyCauses =
            ParameterMoveSafetyCause.ConservativeUnknown;
        bool elide = tco.SelfName.Length > 0
            && ReuseAccumulatorIsUnique(
                tco.OwnershipFunction,
                tco.SelfName,
                accName,
                out moveSafetyCauses);

        // The copy is worth its whole-accumulator cost only when the clone's in-place pass
        // rewrites a comparable share of it. A clone that rebuilds one path of a multi-way tree
        // (a map insert) saves a logarithmic rebuild per call, so an unproven accumulator would
        // pay a linear copy at every entry of the loop for that; the plain call, which shares
        // the untouched subtrees, is the better deal.
        if (!elide && SpecializationRebuildsOnlyAPath(funcName, funcLambda, accumulatorType))
        {
            RecordReuseEntryCopyDecision(
                CreateReuseEntryCopyCandidate(
                    tco,
                    accL.Slot,
                    accL.T,
                    accName,
                    ReuseDecisionMechanism.Specialization,
                    ownershipProvesUnique: false,
                    moveSafetyCauses),
                ReuseDecisionOutcome.Omitted,
                ReuseDecisionReason.PathRebuildNotAmortized);
            return;
        }

        if (!CanSynthesizeSpecializationAccumulatorCopier(accumulatorType))
        {
            return;
        }

        _linearSpecializationAccumulators.Add(accName);
        reuseEntryCopies.Add(
            CreateReuseEntryCopyCandidate(
                tco,
                accL.Slot,
                accL.T,
                accName,
                ReuseDecisionMechanism.Specialization,
                elide,
                moveSafetyCauses));
        if (elide)
        {
            specElidedAccs.Add(accName);
        }
    }

    // Whether the specializable function's recursive body descends into at most one child of the
    // accumulator on any path, over an accumulator whose constructors hold two or more children of
    // their own type: an in-place clone of it rewrites one root-to-leaf path per call rather than
    // the structure. The recursive body is the nested `go` of the Map.set shape or the function's
    // own innermost body.
    private bool SpecializationRebuildsOnlyAPath(string functionName, Expr.Lambda lambda, TypeRef accumulatorType)
    {
        if (!HasMultipleSelfTypedFields(accumulatorType))
        {
            return false;
        }

        Expr body = lambda;
        while (body is Expr.Lambda inner)
        {
            body = inner.Body;
        }

        while (body is Expr.Let { Body: var letBody })
        {
            body = letBody;
        }

        (string selfName, Expr recursiveBody) = body is Expr.LetRecursive { Value: Expr.Lambda recursiveValue } letRecursive
            && letRecursive.Body is Expr.Var recursiveRef
            && string.Equals(letRecursive.Name, recursiveRef.Name, StringComparison.Ordinal)
                ? (letRecursive.Name, recursiveValue.Body)
                : (functionName, body);
        return MaxPathOccurrences(selfName, recursiveBody) == 1;
    }

    private bool HasMultipleSelfTypedFields(TypeRef accumulatorType)
    {
        if (Prune(accumulatorType) is not TypeRef.TNamedType named || named.Symbol.Constructors.Count == 0)
        {
            return false;
        }

        var sym = named.Symbol;
        Dictionary<TypeParameterSymbol, TypeRef>? typeParamMap = null;
        if (sym.TypeParameters.Count > 0 && named.TypeArgs.Count == sym.TypeParameters.Count)
        {
            typeParamMap = new Dictionary<TypeParameterSymbol, TypeRef>();
            for (int i = 0; i < sym.TypeParameters.Count; i++)
            {
                typeParamMap[sym.TypeParameters[i]] = named.TypeArgs[i];
            }
        }

        foreach (var constructor in sym.Constructors)
        {
            int selfFields = 0;
            foreach (var fieldType in constructor.ParameterTypes)
            {
                if (Prune(ResolveFieldType(fieldType, typeParamMap)) is TypeRef.TNamedType fieldNamed
                    && ReferenceEquals(fieldNamed.Symbol, sym))
                {
                    selfFields++;
                }
            }

            if (selfFields >= 2)
            {
                return true;
            }
        }

        return false;
    }

    // The shape half of the accumulator check, with no side effect: a list of deep-copyable
    // elements, or a non-resource recursive ADT the shallow copy-out cannot bound. Whether the
    // ADT's copier can be synthesized is asked separately, once the copy is known to be wanted,
    // so a declined copy leaves no dead copier behind.
    private bool IsSpecializationAccumulatorShape(TypeRef? type)
    {
        TypeRef? accumulator = type is null ? null : Prune(type);
        return accumulator switch
        {
            TypeRef.TList list => IsDeepCopyOutSafeType(Prune(list.Element)),
            TypeRef.TNamedType named => !BuiltinRegistry.IsResourceTypeName(named.Symbol.Name)
                && !IsResourceBearing(named)
                && !CanCopyOutAdt(named, out _),
            _ => false,
        };
    }

    private bool CanSynthesizeSpecializationAccumulatorCopier(TypeRef type)
        => Prune(type) is not TypeRef.TNamedType named || TrySynthesizeAdtCopier(named) is not null;

    private void LowerLambdaCoreEmitTcoLoopEntry(string label, TcoContext tco)
    {
        // Save a FIXED loop-entry watermark BEFORE the loop label (runs once). A back-edge whose
        // accumulators are all non-sharing whole-value types resets here instead of the per-iteration
        // mark, so the previous iteration's whole-value copy is reclaimed rather than stranded below
        // an advancing watermark (the growing-accumulator O(N^2) leak). Same cursor position as the
        // first per-iteration save below (nothing is emitted between them).
        tco.FixedCursorSlot = NewLocal();
        tco.FixedEndSlot = NewLocal();
        Emit(new IrInst.SaveArenaState(tco.FixedCursorSlot, tco.FixedEndSlot));
        // Live-size slot for the amortized fixed-watermark compaction (see TcoContext), starts 0
        // so the first qualifying back-edge compacts and records the true live size.
        tco.CompactionSizeSlot = NewLocal();
        int compactionZero = NewTemp();
        Emit(new IrInst.LoadConstInt(compactionZero, 0));
        Emit(new IrInst.StoreLocal(tco.CompactionSizeSlot, compactionZero));

        // Reservation slots for the affine string accumulators (see ConcatStrTip): start/end,
        // zeroed here so no string matches until the loop's first fallback reserves.
        foreach (int affineParamSlot in tco.AffineSelfAppendParamSlots)
        {
            int resvStart = NewLocal();
            int resvEnd = NewLocal();
            Emit(new IrInst.StoreLocal(resvStart, compactionZero));
            Emit(new IrInst.StoreLocal(resvEnd, compactionZero));
            tco.AffineResvSlots[affineParamSlot] = (resvStart, resvEnd);
        }

        foreach (int closureSlot in tco.RuntimeManagedClosureSlotsInOrder)
        {
            int activeSlot = NewLocal();
            Emit(new IrInst.StoreLocal(activeSlot, compactionZero));
            tco.RuntimeManagedClosureActiveSlots[closureSlot] = activeSlot;
        }

        foreach (int slot in tco.RuntimeManagedSlotsInOrder)
        {
            if (!tco.IsRuntimeManagedClosureSlot(slot))
            {
                tco.RuntimeManagedParamActiveSlots[slot] = NewLocal();
            }
        }

        EmitTmcChainSlots(tco, compactionZero);

        // Emit loop start label
        tco.BodyLabel = $"{label}_body";
        Emit(new IrInst.Label(tco.BodyLabel));

        // Save arena watermark at loop body start so per-iteration heap
        // allocations can be reclaimed before jumping back to the next iteration.
        tco.ArenaCursorSlot = NewLocal();
        tco.ArenaEndSlot = NewLocal();
        Emit(new IrInst.SaveArenaState(tco.ArenaCursorSlot, tco.ArenaEndSlot));
        // Save the stack pointer too: dynamic stack allocations in the loop body (per-iteration string /
        // syscall scratch) must be freed at each back-edge, or they accumulate across iterations and
        // overflow the stack at scale. Restored in the back-edge alongside the arena reset.
        tco.StackPtrSlot = NewLocal();
        Emit(new IrInst.SaveStackPointer(tco.StackPtrSlot));
        tco.OwnershipDepthAtEntry = _ownershipScopes.Count;
    }

    // Decide what TCO context the body sees:
    //  - a chain link whose body is the next curried lambda keeps descending,
    //  - the chain's innermost lambda stops descending so nested lambdas in the body don't
    //    re-trigger TCO,
    //  - a non-chain nested lambda suspends the outer TCO entirely (it is a separate frame, and
    //    tail-call back-edges can't cross frames).
    private TcoContext? LowerLambdaCoreSuspendOuterTco(bool isChainLambda, Expr.Lambda lam)
    {
        var outerTcoCtx = _tcoCtx;
        if (isChainLambda)
        {
            _tcoCtx!.DescendingChain = TryGetTcoLambdaContinuation(lam.Body, out _);
        }
        else if (_tcoCtx is not null)
        {
            _tcoCtx = null;
        }

        return outerTcoCtx;
    }

    private (int Temp, TypeRef Type) LowerLambdaCoreLowerBody(Expr.Lambda lam, TypeRef rowTy, TypeRef resultType, string? selfName)
    {
        if (lam.Body is not Expr.Lambda)
        {
            DecideModeRecords();
        }

        bool paramShadowsInlinable = PushInlinableShadow(lam.ParamName);
        // If this lambda parameter is a capability op-parameter, mark it active so a call at a
        // still-abstract instance inside the body threads it.
        var opParamScope = EnterOpParamScope(lam.ParamName);
        IReadOnlyList<string>? traitDictionaryScope = EnterTraitDictionaryParameterScope(lam.ParamName);
        bool pushedDictShadow = PushDictFnShadow(lam.ParamName, selfName);
        var savedAmbientRow = _ambientRow;
        _ambientRow = rowTy;
        // Mirrors LowerEscapingResult's own gate: only the operation arm closure's own body
        // (_loweringHandlerArmOwnResult) may route through LowerEscapingResult without
        // AllowsOrdinaryRcPlacement — every other function reachable from a live handler post keeps
        // the plain LowerExpr fallback it always had, since LowerEscapingResult's WithEscapingConsumerOwnership
        // treatment is not just an RC-placement question.
        // A hidden dictionary parameter's body is the binding's own value: once the binding's source
        // type is known it is the type that value is lowered against, so a reference to another
        // constrained binding there is settled before its evidence is chosen.
        LoweredValueRequest bodyRequest = traitDictionaryScope is not null && Prune(resultType) is not TypeRef.TVar
            ? default(LoweredValueRequest).WithExpectedType(resultType)
            : default;
        var (bodyTemp, bodyType) = AllowsAsyncIndependentRcPlacement
            && (AllowsOrdinaryRcPlacement || _loweringHandlerArmOwnResult)
            ? LowerEscapingResult(lam.Body, normalizeStaticString: true, request: bodyRequest)
            : LowerExpr(lam.Body, bodyRequest).AsPair();
        _ambientRow = savedAmbientRow;
        PopDictFnShadow(lam.ParamName, pushedDictShadow);
        ExitTraitDictionaryParameterScope(traitDictionaryScope);
        ExitOpParamScope(opParamScope);
        if (paramShadowsInlinable) PopInlinableShadow(lam.ParamName);
        return (bodyTemp, bodyType);
    }

    // In-place reuse: now that the body is lowered and the accumulators' types are
    // resolved, generate the one-time defensive deep copies and splice them in at loop entry
    // (before the body label, recorded as reuseInsertIndex). Generated at the end of _inst, then
    // moved up — the block is self-contained (loads the slot, deep-copies, stores it back).
    // Run for retained and elided candidates alike: a direct-reuse candidate whose copy was elided
    // still needs the non-structural-reuse revert below to protect a move-safe pure reader.
    private void LowerLambdaCoreSpliceReuseCopies(
        List<ReuseEntryCopyCandidate> reuseEntryCopies,
        int reuseInsertIndex)
    {
        if (reuseEntryCopies.Count == 0 || reuseInsertIndex < 0)
        {
            return;
        }

        // A direct-reuse defensive copy (O(size)) is only worth it if reuse rebuilds the
        // accumulator's recursive *structure* — i.e. an AllocReusing with fields. A function that
        // matches the accumulator but only reads it — a tree lookup like Map.get, whose arms
        // return a different type (None/Some) — at most reuses a dead nullary leaf (Lf -> None),
        // an O(1) saving that does not justify the O(size) copy. Without a non-nullary rebuild,
        // copying the recursive argument turns an O(depth) traversal into an O(size) deep copy per
        // call (the 1BRC get/set O(N·K) leak). So: keep the copy only when a field-bearing
        // AllocReusing fired; otherwise skip the direct-reuse copies AND revert this body's
        // (now unbacked-by-a-copy, hence unsound) nullary reuses to fresh allocations.
        // Specialization copies (reuse lives in a $reuse clone) are unaffected.
        bool structuralReuse = PrepareDirectReuseBody(reuseInsertIndex);

        int genStart = _inst.Count;
        foreach (ReuseEntryCopyCandidate candidate in reuseEntryCopies)
        {
            if (ReuseEntryCopyUnneeded(candidate, structuralReuse) is { } unneededReason)
            {
                RecordReuseEntryCopyDecision(candidate, ReuseDecisionOutcome.Omitted, unneededReason);
                continue;
            }

            if (candidate.OwnershipProvesUnique)
            {
                RecordReuseEntryCopyDecision(
                    candidate,
                    ReuseDecisionOutcome.Elided,
                    ReuseDecisionReason.OwnershipMoveSafe);
                continue;
            }

            int loaded = NewTemp();
            Emit(new IrInst.LoadLocal(loaded, candidate.Slot));
            int copied = EmitDeepCopy(loaded, Prune(candidate.Type));
            Emit(new IrInst.StoreLocal(candidate.Slot, copied));
            RecordReuseEntryCopyDecision(
                candidate,
                ReuseDecisionOutcome.Retained,
                ReuseDecisionReason.OwnershipMoveSafetyRejected);
        }

        int genCount = _inst.Count - genStart;
        var generated = _inst.GetRange(genStart, genCount);
        _inst.RemoveRange(genStart, genCount);
        _inst.InsertRange(reuseInsertIndex, generated);
    }

    // The reason an entry copy does no work at all, or null when a reuse may rewrite the
    // accumulator in place. A specialization copy exists only so an f$reuse clone may rewrite the
    // accumulator; when every call that scanned as specializable was qualified away (a pure reader
    // such as a map lookup, whose result is not the accumulator), no clone runs on this
    // accumulator and the copy would only duplicate the whole value on every entry.
    private ReuseDecisionReason? ReuseEntryCopyUnneeded(ReuseEntryCopyCandidate candidate, bool structuralReuse)
    {
        if (candidate.Mechanism == ReuseDecisionMechanism.DirectInPlace && !structuralReuse)
        {
            return ReuseDecisionReason.NoStructuralReuse;
        }

        if (candidate.Mechanism == ReuseDecisionMechanism.Specialization
            && !_routedSpecializationAccumulators.Contains(candidate.Parameter))
        {
            return ReuseDecisionReason.NoSpecializedCall;
        }

        return null;
    }

    private bool PrepareDirectReuseBody(int reuseInsertIndex)
    {
        bool structuralReuse = false;
        for (int i = reuseInsertIndex; i < _inst.Count; i++)
        {
            if (_inst[i] is IrInst.AllocReusing { FieldCount: > 0 })
            {
                structuralReuse = true;
                break;
            }
        }

        if (structuralReuse)
        {
            return true;
        }

        for (int i = reuseInsertIndex; i < _inst.Count; i++)
        {
            if (_inst[i] is IrInst.AllocReusing allocation)
            {
                ReclassifyRevertedReuseAllocation(allocation);
                // A reverted cell is a fresh arena allocation from here on; no decision may keep
                // treating it as one sitting below its scope's watermark.
                _reuseResultTemps.Remove(allocation.Target);
                IrInst replacement = new IrInst.AllocAdt(
                    allocation.Target,
                    allocation.Tag,
                    allocation.FieldCount,
                    Tagless: allocation.Tagless)
                {
                    Location = allocation.Location
                };
                _inst[i] = replacement;
                ReplaceEmittedTempOwnership(allocation, replacement);
            }
        }

        return false;
    }

    private void ReclassifyRevertedReuseAllocation(IrInst.AllocReusing allocation)
    {
        int dispositionIndex = _reuseDecisions.FindLastIndex(decision =>
            decision.Decision == ReuseDecisionKind.TokenDisposition
            && decision.Outcome == ReuseDecisionOutcome.Consumed
            && decision.TokenLifecycle?.AllocationTemp == allocation.Target
            && Equals(decision.Function, _activeFunctionOrigin));
        if (dispositionIndex < 0)
        {
            return;
        }

        ReuseDecision consumed = _reuseDecisions[dispositionIndex];
        _reuseDecisions[dispositionIndex] = consumed with
        {
            Outcome = ReuseDecisionOutcome.Discarded,
            Reason = ReuseDecisionReason.NoStructuralReuse,
        };
        _reuseDecisions.RemoveAll(decision =>
            decision.Decision == ReuseDecisionKind.FallbackAllocation
            && decision.Outcome == ReuseDecisionOutcome.Available
            && decision.TokenLifecycle?.AllocationTemp == allocation.Target
            && Equals(decision.Function, _activeFunctionOrigin));
        _reuseDecisions.Add(
            consumed with
            {
                Decision = ReuseDecisionKind.FallbackAllocation,
                Outcome = ReuseDecisionOutcome.Allocated,
                Reason = ReuseDecisionReason.NoStructuralReuse,
                Location = allocation.Location ?? consumed.Location,
                TokenLifecycle = consumed.TokenLifecycle! with
                {
                    FallbackKind = ReuseFallbackAllocationKind.Arena,
                },
            });
    }

    private void LowerLambdaCoreSpliceRuntimeManagedTcoParams(TcoContext? tco, int insertIndex)
    {
        if (tco is null || insertIndex < 0 || tco.RuntimeManagedSlotCount == 0)
        {
            return;
        }

        int generatedStart = _inst.Count;
        foreach (int slot in tco.RuntimeManagedSlotsInOrder)
        {
            RecordRuntimeNormalizedTcoParamLabel(tco, slot);
            if (tco.IsRuntimeManagedClosureSlot(slot))
            {
                if (tco.RuntimeManagedClosureSlotsNeedingEntryInitialization.Remove(slot)
                    && tco.RuntimeManagedClosureActiveSlots.TryGetValue(slot, out int activeSlot))
                {
                    int inactiveTemp = NewTemp();
                    Emit(new IrInst.LoadConstInt(inactiveTemp, 0));
                    Emit(new IrInst.StoreLocal(activeSlot, inactiveTemp));
                }
                continue;
            }

            // An unread parameter's slot holds no argument (zero) until the first back edge stores
            // its successor, so it starts inactive: nothing to normalize, nothing to release.
            if (tco.UnreadParamSlots.Contains(slot) && UnreadParamSlotsStartInactive)
            {
                int inactiveTemp = NewTemp();
                Emit(new IrInst.LoadConstInt(inactiveTemp, 0));
                Emit(new IrInst.StoreLocal(tco.RuntimeManagedParamActiveSlots[slot], inactiveTemp));
                continue;
            }

            int sourceTemp = NewTemp();
            Emit(new IrInst.LoadLocal(sourceTemp, slot));
            int normalizedTemp = slot == 1
                ? EmitRuntimeManagedTcoArgumentNormalization(sourceTemp, tco.GetRuntimeManagedType(slot))
                : EmitRuntimeManagedTcoParamCopy(sourceTemp, tco.GetRuntimeManagedType(slot));
            MarkRuntimeManagedTemp(
                normalizedTemp,
                LoweredTempOwnershipReason.TcoParameterInstall,
                sourceTemp,
                tco.GetRuntimeManagedType(slot));
            Emit(new IrInst.StoreLocal(slot, normalizedTemp));
            int activeTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(activeTemp, 1));
            Emit(new IrInst.StoreLocal(tco.RuntimeManagedParamActiveSlots[slot], activeTemp));
        }

        int generatedCount = _inst.Count - generatedStart;
        List<IrInst> generated = _inst.GetRange(generatedStart, generatedCount);
        _inst.RemoveRange(generatedStart, generatedCount);
        _inst.InsertRange(insertIndex, generated);
    }

    private static bool UnreadParamSlotsStartInactive
        => Environment.GetEnvironmentVariable("GRC_NO_UNREADPARAMINACTIVE") is null;

    private int EmitRuntimeManagedTcoArgumentNormalization(int sourceTemp, TypeRef type)
    {
        int resultSlot = NewLocal();
        int ownershipWordTemp = NewTemp();
        Emit(new IrInst.LoadArgumentOwnership(ownershipWordTemp));
        int ownershipMaskTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(ownershipMaskTemp, 1));
        int ownershipTemp = NewTemp();
        Emit(new IrInst.AndInt(ownershipTemp, ownershipWordTemp, ownershipMaskTemp));
        string copyLabel = NewLabel("rc_arg_normalize_copy");
        string doneLabel = NewLabel("rc_arg_normalize_done");
        Emit(new IrInst.JumpIfFalse(ownershipTemp, copyLabel));
        Emit(new IrInst.StoreLocal(resultSlot, sourceTemp));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(copyLabel));
        int copiedTemp = EmitRuntimeManagedTcoParamCopy(sourceTemp, type);
        Emit(new IrInst.StoreLocal(resultSlot, copiedTemp));
        Emit(new IrInst.Label(doneLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        return resultTemp;
    }

    private int EmitRuntimeManagedTcoParamCopy(int sourceTemp, TypeRef type)
        => CanTestRepresentation && !CanArenaReset(Prune(type))
            ? EmitReferenceOrCopy(sourceTemp, () => EmitRuntimeManagedTcoParamCopyByCopy(sourceTemp, type))
            : EmitRuntimeManagedTcoParamCopyByCopy(sourceTemp, type);

    private int EmitRuntimeManagedTcoParamCopyByCopy(int sourceTemp, TypeRef type)
    {
        int normalizedTemp = NewTemp();
        if (type is TypeRef.TList list)
        {
            if (TryGetRuntimeManagedListHeadCopy(list.Element, out IrInst.ListHeadCopyKind headCopy))
            {
                Emit(new IrInst.CopyOutList(
                    normalizedTemp, sourceTemp, headCopy, RuntimeManaged: true,
                    IrInst.CopyOutPurpose.RcNormalization));
            }
            else
            {
                normalizedTemp = EmitRuntimeManagedTcoListDeepCopyByCopy(sourceTemp, list.Element);
            }
        }
        else if (type is TypeRef.TTuple tuple
            && !tuple.Elements.All(element => CanArenaReset(Prune(element))))
        {
            normalizedTemp = EmitRuntimeManagedTcoDeepCopyByCopy(sourceTemp, tuple, releaseAdtSourceChildren: false, sourceExpression: null);
        }
        else if (type is TypeRef.TNamedType named
            && !CanCopyOutAdt(named, out _))
        {
            normalizedTemp = EmitRuntimeManagedTcoDeepCopyByCopy(sourceTemp, named, releaseAdtSourceChildren: false, sourceExpression: null);
        }
        else
        {
            int copySize = TcoRuntimeManagedCopySize(type);
            Emit(new IrInst.CopyOutArena(
                normalizedTemp, sourceTemp, copySize, RuntimeManaged: true,
                IrInst.CopyOutPurpose.RcNormalization));
        }
        return normalizedTemp;
    }

    private void RecordRuntimeNormalizedTcoParamLabel(TcoContext tco, int slot)
    {
        // Only the lifted lambda's direct argument (local slot 1) can observe the hidden
        // ownership flag. Earlier arguments in a curried chain have already been captured in an
        // environment by the time the innermost TCO body normalizes them.
        if (slot != 1)
        {
            return;
        }

        int paramIndex = tco.ParamSlots.IndexOf(slot);
        if (paramIndex >= 0
            && tco.ParamLabels.TryGetValue(paramIndex, out string? paramLabel))
        {
            _runtimeNormalizedFunctionArgumentLabels.Add(paramLabel);
        }
    }

    // A heap result may still be one of the parameters the syntactic walk cannot see through (a
    // mutual-recursion group's dispatcher body, say), so the exit compares at run time before
    // releasing each parameter: releasing the returned one would hand out freed memory. A result
    // the general contract normalized, one just produced, or a join every arm of which hands over
    // a reference of its own holds its own reference, so every parameter goes.
    private bool TcoExitResultMayBeParameter(Expr.Lambda lam, TcoContext tco, int bodyTemp)
        => bodyTemp != _generalRcIndependentResultTemp
            && !IsNormalizedJoinTemp(bodyTemp)
            && !IsRetainedArmJoinTemp(bodyTemp)
            && !(ExitResultOwnsItsReference && (IsNewlyProducedRcTemp(bodyTemp) || IsOwnedScopeJoinTemp(bodyTemp)))
            && (IsRuntimeManagedResultTemp(bodyTemp)
                || ResultReachesRuntimeManagedLoopParameter(lam, tco)
                || (tco.ResultType is { } resultType
                    && !CanArenaReset(Prune(resultType))
                    && tco.RuntimeManagedSlotsInOrder.Any(slot => tco.TryGetRuntimeManagedActiveSlot(slot, out _))));

    private static bool ExitResultOwnsItsReference
        => Environment.GetEnvironmentVariable("GRC_NO_FRESHEXITRESULT") is null;

    private void LowerLambdaCoreEmitRuntimeManagedTcoExitDrops(Expr.Lambda lam, TcoContext? tco, int bodyTemp)
    {
        if (tco is null)
        {
            return;
        }

        int transferSelectedSlot = -1;
        int zeroTemp = -1;
        if (TcoExitResultMayBeParameter(lam, tco, bodyTemp))
        {
            transferSelectedSlot = NewLocal();
            zeroTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(zeroTemp, 0));
            Emit(new IrInst.StoreLocal(transferSelectedSlot, zeroTemp));
        }

        foreach (int slot in tco.RuntimeManagedSlotsInOrder)
        {
            if (!tco.TryGetRuntimeManagedActiveSlot(slot, out int activeSlot))
            {
                continue;
            }
            int sourceTemp = NewTemp();
            Emit(new IrInst.LoadLocal(sourceTemp, slot));
            if (transferSelectedSlot < 0)
            {
                EmitRuntimeManagedTcoExitParamDrop(tco, slot, sourceTemp, activeSlot);
                continue;
            }

            int activeTemp = NewTemp();
            Emit(new IrInst.LoadLocal(activeTemp, activeSlot));
            int matchesResultTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(matchesResultTemp, sourceTemp, bodyTemp));
            int transferSelectedTemp = NewTemp();
            Emit(new IrInst.LoadLocal(transferSelectedTemp, transferSelectedSlot));
            int transferAvailableTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(transferAvailableTemp, transferSelectedTemp, zeroTemp));
            int activeMatchTemp = NewTemp();
            Emit(new IrInst.AndInt(activeMatchTemp, activeTemp, matchesResultTemp));
            int canTransferTemp = NewTemp();
            Emit(new IrInst.AndInt(canTransferTemp, activeMatchTemp, transferAvailableTemp));
            string dropLabel = NewLabel("rc_tco_exit_transfer_not_selected");
            string doneLabel = NewLabel("rc_tco_exit_transfer_done");
            Emit(new IrInst.JumpIfFalse(canTransferTemp, dropLabel));
            int oneTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(oneTemp, 1));
            Emit(new IrInst.StoreLocal(transferSelectedSlot, oneTemp));
            Emit(new IrInst.Jump(doneLabel));
            Emit(new IrInst.Label(dropLabel));
            EmitRuntimeManagedTcoExitParamDrop(tco, slot, sourceTemp, activeSlot);
            Emit(new IrInst.Label(doneLabel));
        }
    }

    // Whether the loop can return one of the parameters it owns, read out bare. The exit has to hand
    // such a result over rather than release it, and the temp facts do not always say so: a join of
    // the parameter with a bare nullary constructor reads as an arena value while the parameter is
    // still reference-counted. Placement is settled by the time the exit is emitted, so the slot's
    // representation is reliable here in a way it is not at the syntactic predicates further up.
    private bool ResultReachesRuntimeManagedLoopParameter(Expr.Lambda lam, TcoContext tco)
    {
        var terminals = new List<Expr>();
        CollectFreshEscapeTerminals(GetInnermostBody(lam), terminals);
        foreach (Expr terminal in terminals)
        {
            if (terminal is not Expr.Var variable)
            {
                continue;
            }

            for (int ordinal = 0; ordinal < tco.ParamNames.Count && ordinal < tco.ParamSlots.Count; ordinal++)
            {
                if (string.Equals(tco.ParamNames[ordinal], variable.Name, StringComparison.Ordinal)
                    && tco.IsVisibleParameterOrdinal(ordinal)
                    && tco.IsRuntimeManagedSlot(tco.ParamSlots[ordinal]))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private void EmitRuntimeManagedTcoExitParamDrop(
        TcoContext tco,
        int slot,
        int sourceTemp,
        int activeSlot)
    {
        if (tco.IsRuntimeManagedClosureSlot(slot))
        {
            EmitRuntimeManagedClosureDropIfActive(sourceTemp, activeSlot);
        }
        else
        {
            EmitRuntimeManagedTcoParamDropIfActive(tco, slot, sourceTemp, activeSlot);
        }
    }

    private void EmitRuntimeManagedTcoParamDropIfActive(
        TcoContext tco,
        int slot,
        int sourceTemp,
        int activeSlot)
    {
        int activeTemp = NewTemp();
        string skipLabel = NewLabel("rc_tco_exit_drop_inactive");
        Emit(new IrInst.LoadLocal(activeTemp, activeSlot));
        Emit(new IrInst.JumpIfFalse(activeTemp, skipLabel));
        TypeRef type = tco.GetRuntimeManagedType(slot);
        if (tco.IsRuntimeManagedListSlot(slot) && type is TypeRef.TList list)
        {
            EmitRuntimeManagedListDrop(sourceTemp, list.Element);
        }
        else if (type is TypeRef.TTuple tuple)
        {
            EmitRuntimeManagedTupleDrop(sourceTemp, tuple);
        }
        else if (type is TypeRef.TNamedType named)
        {
            EmitRuntimeManagedAdtDrop(sourceTemp, named);
        }
        else
        {
            Emit(new IrInst.RcDrop(
                sourceTemp,
                TcoRuntimeManagedTypeName(type),
                OwnerSlot: -1,
                RuntimeManaged: true));
        }
        Emit(new IrInst.Label(skipLabel));
    }

    private void EmitRuntimeManagedClosureDropIfActive(int closureTemp, int activeSlot)
    {
        int activeTemp = NewTemp();
        string skipLabel = NewLabel("rc_closure_drop_inactive");
        Emit(new IrInst.LoadLocal(activeTemp, activeSlot));
        Emit(new IrInst.JumpIfFalse(activeTemp, skipLabel));
        Emit(new IrInst.CleanupResource(closureTemp, "Function"));
        Emit(new IrInst.RcDrop(closureTemp, "Function", RuntimeManaged: true));
        Emit(new IrInst.Label(skipLabel));
    }

    // Address-stable-fold recording: with the body lowered (its in-place reuse calls now recorded),
    // decide whether calling this fold returns its accumulator at a stable address, so a caller
    // threading it across a loop back-edge can keep the plain arena reset. The accumulator is the
    // last curried param; require its spec-path entry copy to have been elided AND every tail leaf
    // to preserve its address. Recorded by definition span → param count. Skip inside a
    // specialization clone (it re-lowers the same AST/spans; the primary lowering already records).
    private void LowerLambdaCoreRecordAccStableFold(Expr.Lambda lam, TcoContext? savedTcoCtx, HashSet<string> specElidedAccs)
    {
        if (savedTcoCtx is not null
            && !_inSpecialization
            && !_inParallelSpecialization
            && savedTcoCtx.ParamNames.Count > 0
            && specElidedAccs.Contains(savedTcoCtx.ParamNames[^1])
            && Lookup(savedTcoCtx.SelfName)?.DefinitionSpan is { } foldSpan)
        {
            string accName = savedTcoCtx.ParamNames[^1];
            int paramCount = savedTcoCtx.ParamNames.Count;
            if (TailLeavesStable(lam.Body, accName, foldSpan, paramCount, new HashSet<string>(StringComparer.Ordinal)))
            {
                _accStableFolds[foldSpan] = paramCount;
            }
        }
    }

    /// <summary>
    /// A recursive function's own call sites build their callee closure from <see cref="Binding.Self"/>
    /// while the body is still being lowered, so <see cref="_bodyRuntimeManagedByLabel"/> has no entry
    /// for the label yet and every self-closure is emitted with <c>ReturnsRuntimeManaged: false</c>.
    /// The call site then reads that bit at run time and takes the copy-out branch of
    /// <see cref="LowerCallConditionalCopyOutResult"/> — for a non-tail recursive producer, one copy of
    /// the whole result per recursion level. The bit is a compile-time constant in an instruction this
    /// function already owns, so once the verdict is known it is written back rather than re-lowered.
    /// Callers-side only: the callee reads the caller's intent from LoadArgumentOwnership, not from here.
    /// </summary>
    private void BackfillSelfClosureResultOwnership(string label, bool bodyRuntimeManaged)
    {
        if (!bodyRuntimeManaged || _collectInferredTraitElaboration)
        {
            return;
        }

        BackfillClosureResultOwnership(_inst, label);
        // A member of a recursive group is captured into its siblings' environments by their own
        // outermost stages, lowered before this body, so the closures in those are written back too.
        if (label.StartsWith("recgroup_", StringComparison.Ordinal))
        {
            foreach (IrFunction lowered in _funcs)
            {
                if (lowered.Label.StartsWith("recgroup_", StringComparison.Ordinal))
                {
                    BackfillClosureResultOwnership(lowered.Instructions, label);
                }
            }
        }
    }

    private static void BackfillClosureResultOwnership(List<IrInst> instructions, string label)
    {
        for (int i = 0; i < instructions.Count; i++)
        {
            if (instructions[i] is IrInst.MakeClosure { ReturnsRuntimeManaged: false } closure
                && string.Equals(closure.FuncLabel, label, StringComparison.Ordinal))
            {
                instructions[i] = closure with { ReturnsRuntimeManaged = true };
            }
        }
    }

    private IrFunction LowerLambdaCoreFinishFunction(string label, IrFunctionOrigin origin)
    {
        _elementSpecializationActiveLabels.Remove(label);
        SettlePromotedConcatOwnerReleases();
        _promotedConcatOwnerSlotsByBody.Remove(_inst);
        var func = new IrFunction(
            Label: label,
            Instructions: _collectInferredTraitElaboration ? [] : new List<IrInst>(_inst),
            LocalCount: _nextLocalSlot,
            TempCount: _nextTempSlot,
            HasEnvAndArgParams: true,
            LocalNames: _collectInferredTraitElaboration
                ? new Dictionary<int, string>()
                : new Dictionary<int, string>(_localNames),
            LocalTypes: _collectInferredTraitElaboration
                ? new Dictionary<int, TypeRef>()
                : SnapshotLocalTypes()
        );

        AddFunction(func, origin);
        return func;
    }

    // restore state
    private void LowerLambdaCoreRestoreFrame(LowerLambdaCoreFrame frame)
    {
        PopAdoptionStage();
        _inst = frame.Inst;
        _nextTempSlot = frame.TempSlot;
        _nextLocalSlot = frame.LocalSlot;
        _localNames = frame.LocalNames;
        _localTypes = frame.LocalTypes;
        _scopes.Clear();
        foreach (var s in frame.Scopes.Reverse())
        {
            _scopes.Push(s);
        }

        _lambdaDepth--;
        _inCoroutineBody = frame.InCoroutineBody;

        _linearReuseNames = frame.LinearReuseNames;
        _linearSpecializationAccumulators = frame.SpecAccumulators;
        // A call routed inside a nested lambda rewrites the enclosing function's accumulator too,
        // so the nested routings join the enclosing function's set.
        frame.RoutedSpecAccumulators.UnionWith(_routedSpecializationAccumulators);
        _routedSpecializationAccumulators = frame.RoutedSpecAccumulators;
        _resetSafeAccumulators = frame.ResetSafe;
        _reuseResultTemps = frame.ReuseResultTemps;
        _patternOwnerNormalizedTemps = frame.PatternOwnerNormalizedTemps;
        _tempOwnershipFacts = frame.TempOwnershipFacts;
        _pendingRuntimeArgumentFlags = frame.PendingRuntimeArgumentFlags;
        _patternBindingPlacementSites = frame.PatternBindingPlacementSites;
        _knownFunctionLabelsBySlot = frame.KnownFunctionLabelsBySlot;
        _knownFunctionLabelsByEnvIndex = frame.KnownFunctionLabelsByEnvIndex;
        _reuseTokens = frame.ReuseTokens;
        _letBindingValues = frame.LetBindingValues;
        _recursiveProducerResultSlots = frame.RecursiveProducerResultSlots;
        _localBytesProvenance = frame.LocalBytesProvenance;
    }


    private int LowerLambdaCoreMakeClosure(
        string label,
        int envPtrTemp,
        IReadOnlyList<string> captures,
        bool stackAllocateClosure,
        bool bodyRuntimeManaged,
        LoweredValueRequest request,
        int recordCount = 0)
    {
        // Produce the closure object and its optional lifecycle metadata. The result-ownership bit
        // records what the compiled body returns, decided under the body's own placement context;
        // the creating function's placement context does not change the callee's result, so a
        // caller reading the bit adopts exactly the reference-counted results the body produces.
        int closureTemp = NewTemp();
        int envSizeBytes = (captures.Count + recordCount) * 8;
        bool returnsRuntimeManaged = bodyRuntimeManaged;
        bool acceptsRuntimeManagedArgument = _runtimeNormalizedFunctionArgumentLabels.Contains(label);
        EmitLambdaClosureObject(
            closureTemp, label, envPtrTemp, envSizeBytes, stackAllocateClosure,
            returnsRuntimeManaged, acceptsRuntimeManagedArgument, request);

        (List<(int EnvOffset, string Name, TypeRef Type)> resourceCaptures,
            List<(int EnvOffset, TypeRef Type)> runtimeManagedCaptures) =
            ClassifyLambdaClosureCaptures(captures, request);

        if (resourceCaptures.Count > 0)
        {
            _closureResourceCaptures[closureTemp] = resourceCaptures;
        }
        if (runtimeManagedCaptures.Count > 0)
        {
            _runtimeManagedCaptureLambdaLabels.Add(label);
            string dropperLabel = SynthesizeRuntimeManagedClosureDropper(runtimeManagedCaptures);
            int dropperTemp = NewTemp();
            Emit(new IrInst.LoadFuncAddr(dropperTemp, dropperLabel));
            Emit(new IrInst.StoreMemOffset(closureTemp, 24, dropperTemp));
        }

        AttachRuntimeManagedClosureNormalizer(label, captures, recordCount > 0 ? AdoptionRecordOffsets(label, captures.Count) : null);

        return closureTemp;
    }

    // Records any resource captured by this closure, with its env offset (capture i lives at
    // env+i*8) and type, and every owned runtime-managed value the environment takes over.
    // Ownership scopes are separate from binding scopes, so the captured names still resolve to
    // their owning bindings here.
    private (List<(int EnvOffset, string Name, TypeRef Type)> ResourceCaptures,
        List<(int EnvOffset, TypeRef Type)> RuntimeManagedCaptures) ClassifyLambdaClosureCaptures(
        IReadOnlyList<string> captures,
        LoweredValueRequest request)
    {
        var resourceCaptures = new List<(int EnvOffset, string Name, TypeRef Type)>();
        var runtimeManagedCaptures = new List<(int EnvOffset, TypeRef Type)>();
        bool runtimeManagedClosure = request.EmitsRuntime(LoweredValueRuntimeRepresentation.Closure);
        for (int ci = 0; ci < captures.Count; ci++)
        {
            var owned = LookupOwnedValue(captures[ci]);
            if (owned is not null && (owned.IsResource || owned.IsResourceBearing))
            {
                // The resource now lives inside this closure's environment. If the closure outlives
                // the owning scope — directly, via an aggregate, or through a chain of closures — the
                // scope must not close the resource at exit. Mark the owner so scope-exit drop
                // transfers ownership to the closure instead (see OwnershipInfo.CapturedByClosure).
                owned.CapturedByClosure = true;
                if (owned.IsResource && owned.Type is not null)
                {
                    resourceCaptures.Add((ci * 8, ResolveOwnershipAlias(captures[ci]), owned.Type));
                }
            }
            else if (runtimeManagedClosure && owned is { RuntimeManaged: true, Type: not null })
            {
                owned.CapturedByClosure = true;
                owned.ReleaseKind = ResourceReleaseKind.Moved;
                runtimeManagedCaptures.Add((ci * 8, owned.Type));
            }
            else if (NormalizedArenaCaptureType(captures[ci], request) is { } arenaCaptureType)
            {
                runtimeManagedCaptures.Add((ci * 8, arenaCaptureType));
            }
            else if (runtimeManagedClosure
                && owned is null
                && IsNormalizedAlwaysReturnedStringParameterRead(new Expr.Var(captures[ci])))
            {
                // The entry-normalized parameter is an owned string with no scope owner of its own:
                // the capture moved it into this environment, so the closure's dropper releases it.
                runtimeManagedCaptures.Add((ci * 8, new TypeRef.TStr()));
            }
        }

        return (resourceCaptures, runtimeManagedCaptures);
    }

    private void EmitLambdaClosureObject(
        int closureTemp,
        string label,
        int envPtrTemp,
        int envSizeBytes,
        bool stackAllocateClosure,
        bool returnsRuntimeManaged,
        bool acceptsRuntimeManagedArgument,
        LoweredValueRequest request)
    {
        if (stackAllocateClosure)
        {
            Emit(new IrInst.MakeClosureStack(
                closureTemp,
                label,
                envPtrTemp,
                envSizeBytes,
                returnsRuntimeManaged,
                acceptsRuntimeManagedArgument));
        }
        else
        {
            Emit(new IrInst.MakeClosure(closureTemp, label, envPtrTemp, envSizeBytes,
                request.EmitsRuntime(LoweredValueRuntimeRepresentation.Closure),
                returnsRuntimeManaged,
                acceptsRuntimeManagedArgument));
        }
    }

    // Collect the names a pattern binds (Var subpatterns), recursively.
    private static void CollectPatternBinders(Pattern pattern, HashSet<string> into)
    {
        switch (pattern)
        {
            case Pattern.Var v:
                into.Add(v.Name);
                break;
            case Pattern.Cons cons:
                CollectPatternBinders(cons.Head, into);
                CollectPatternBinders(cons.Tail, into);
                break;
            case Pattern.Tuple tuple:
                foreach (var p in tuple.Elements)
                {
                    CollectPatternBinders(p, into);
                }

                break;
            case Pattern.Constructor ctor:
                foreach (var p in ctor.Patterns)
                {
                    CollectPatternBinders(p, into);
                }

                break;
            case Pattern.Record record:
                foreach ((string _, Pattern fieldPattern) in record.Fields)
                {
                    CollectPatternBinders(fieldPattern, into);
                }

                break;
            case Pattern.As asPattern:
                CollectPatternBinders(asPattern.Inner, into);
                into.Add(asPattern.Name);
                break;
            case Pattern.Or { Alternatives.Count: > 0 } orPattern:
                CollectPatternBinders(orPattern.Alternatives[0], into);
                break;
        }
    }

    private bool TryGetExactFunctionArity(TypeRef type, out int arity)
    {
        arity = 0;
        var current = Prune(type);

        while (current is TypeRef.TFun funType)
        {
            arity++;
            current = Prune(funType.Ret);
        }

        if (current is TypeRef.TVar resultVar)
        {
            // A trait-constrained result is a value selected by static evidence, not another
            // function arrow. This keeps oversaturated-call diagnostics exact for generic operator
            // helpers without relying on the removed overload-specific type-variable registries.
            if (_traitConstraintScopes.SelectMany(scope => scope.Constraints).Any(constraint =>
                    TraitTypeOperations.FreeVariables(
                        new TypeScheme([], new TypeRef.TTuple(constraint.TypeArgs))).Contains(resultVar.Id)))
            {
                return true;
            }

            arity = 0;
            return false;
        }

        return true;
    }

    private static string? TryGetCalleeDisplayName(Expr expr)
    {
        return expr switch
        {
            Expr.Var v => v.Name,
            Expr.QualifiedVar qv => $"{qv.Module}.{qv.Name}",
            _ => null
        };
    }


















    private (int, TypeRef) LowerCall(
        Expr.Call call,
        LoweredValueRequest request)
    {
        using var diagnosticSpan = PushDiagnosticSpan(call);
        // Collect all args from the call chain to support multi-arg constructor application:
        //   Pair(1, 2) is parsed as Call(Call(Var("Pair"), 1), 2) — collect [1, 2] with root Var("Pair")
        var collectedArgs = new List<Expr>();
        var rootExpr = CollectCallArgs(call, collectedArgs);

        if (TryLowerMapFoldLeftFusion(rootExpr, collectedArgs, request) is { } fusedResult)
        {
            return fusedResult;
        }

        if (LowerCallTryDirectForms(call, rootExpr, collectedArgs, request) is { } directResult)
        {
            return directResult;
        }

        // A proven tail self-call is already on its most specialized path: update the loop
        // parameters and jump to the current function's body. The general reuse router must not
        // interpret a unique back-edge argument as a request to clone the recursive function.
        // Such a clone reconstructs and calls its own closure recursively, losing the stack bound
        // that TCO guarantees and relying on a later LLVM optimization to recover it.
        if (TryLowerTcoSelfCall(rootExpr, collectedArgs) is { } tailCallResult)
        {
            return tailCallResult;
        }

        if (TryLowerCoroutineHelperCall(call, rootExpr, collectedArgs, request) is { } helperResult)
        {
            return helperResult;
        }

        if (LowerCallTryParallelAndReuseForms(call, rootExpr, collectedArgs) is { } routedResult)
        {
            return routedResult;
        }

        if (LowerCallTryGenericInlineForm(rootExpr, collectedArgs, request) is { } genericInlineResult)
        {
            return genericInlineResult;
        }

        if (LowerCallTryReuseInlineForm(rootExpr, collectedArgs, request) is { } reuseInlineResult)
        {
            return reuseInlineResult;
        }

        if (LowerCallDirectNamedBinding(rootExpr, collectedArgs, request) is { } namedBindingResult)
        {
            return namedBindingResult;
        }

        // Qualified intrinsic call: Ashes.IO.print(...), Ashes.IO.panic(...)
        if (rootExpr is Expr.QualifiedVar qv
            && LowerCallQualifiedBuiltin(rootExpr, qv, collectedArgs, request) is { } builtinResult)
        {
            return builtinResult;
        }

        return TryLowerAppliedClosureAsLet(call, rootExpr, collectedArgs, request) ?? LowerCallGeneral(call, rootExpr, collectedArgs, request);
    }

    // A known function's reference-counted closure result applied where it is made (`make(n)("a")`)
    // is lowered as the `let` it stands for (`let f = make(n) in f("a")`): the binding owns the
    // closure and releases it once its use is settled, whatever the use returns. Only a call
    // whose result is a value the closure hands over qualifies: a task or a closure it returns can
    // still read the environment the release frees.
    private (int, TypeRef)? TryLowerAppliedClosureAsLet(
        Expr.Call call,
        Expr rootExpr,
        List<Expr> collectedArgs,
        LoweredValueRequest request)
    {
        if (!EscapingClosureOwnsCapturesEnabled
            || Environment.GetEnvironmentVariable("GRC_NO_APPLIEDCLOSURELET") is not null
            || rootExpr is not Expr.Var)
        {
            return null;
        }

        for (int applied = 1; applied < collectedArgs.Count; applied++)
        {
            if (AppliedClosureResultIsSettled(rootExpr, collectedArgs.Count)
                && ResolveUncopyableResultRuntimeManaged(
                    rootExpr, applied, new TypeRef.TFun(NewTypeVar(), NewTypeVar()), CopyOutKind.None, runtimeManagedResult: false))
            {
                Expr.Let appliedLet = AppliedClosureLet(call, rootExpr, collectedArgs, applied);
                _appliedClosureOrigins[appliedLet.Name] = (rootExpr, applied);
                return LowerExpr(appliedLet, request).AsPair();
            }
        }

        return null;
    }

    private bool AppliedClosureResultIsSettled(Expr rootExpr, int argumentCount)
    {
        if (rootExpr is not Expr.Var variable || Lookup(variable.Name) is not { } binding)
        {
            return false;
        }

        TypeRef type = Prune(binding.Type);
        for (int i = 0; i < argumentCount; i++)
        {
            if (type is not TypeRef.TFun function)
            {
                return false;
            }

            type = Prune(function.Ret);
        }

        return type switch
        {
            TypeRef.TInt or TypeRef.TUInt or TypeRef.TFloat or TypeRef.TBool or TypeRef.TStr or TypeRef.TList or TypeRef.TTuple => true,
            TypeRef.TNamedType named => !string.Equals(named.Symbol.Name, "Task", StringComparison.Ordinal),
            _ => false,
        };
    }

    private static Expr.Let AppliedClosureLet(Expr.Call call, Expr rootExpr, List<Expr> collectedArgs, int applied)
    {
        TextSpan span = GetSpan(call);
        string name = $"__applied_closure_{span.Start}_{applied}";
        Expr closure = rootExpr;
        for (int i = 0; i < applied; i++)
        {
            closure = new Expr.Call(closure, collectedArgs[i]);
            AstSpans.Set(closure, span);
        }

        Expr body = new Expr.Var(name);
        AstSpans.Set(body, span);
        for (int i = applied; i < collectedArgs.Count; i++)
        {
            body = new Expr.Call(body, collectedArgs[i]);
            AstSpans.Set(body, span);
        }

        Expr.Let let = new(name, closure, body);
        AstSpans.Set(let, span);
        return let;
    }

    private (int, TypeRef)? LowerCallDirectNamedBinding(
        Expr rootExpression,
        List<Expr> arguments,
        LoweredValueRequest request)
    {
        if (rootExpression is not Expr.Var variable)
        {
            return null;
        }

        if (Lookup(variable.Name) is Binding.Intrinsic intrinsic)
        {
            RecordHoverScheme(GetSpan(rootExpression), variable.Name, intrinsic.S, isDefinition: false);
            return LowerCallIntrinsic(rootExpression, intrinsic, arguments, request);
        }
        if (Lookup(variable.Name) is Binding.ExternalFunction externalFunction)
        {
            RecordHoverType(GetSpan(rootExpression), variable.Name, externalFunction.Type);
            return LowerExternalCall(
                rootExpression,
                externalFunction.Function,
                externalFunction.Type,
                arguments);
        }
        return null;
    }

    private (int Temp, TypeRef Type)? TryLowerTcoSelfCall(
        Expr rootExpression,
        List<Expr> arguments)
    {
        return _tcoCtx is { InTailPosition: true } tco
            && IsTcoSelfCallRoot(rootExpression, tco)
            && arguments.Count == tco.ParamCount
                ? LowerCallTcoSelfCall(tco, rootExpression, HandTupleBindersBackAsParameters(tco, arguments))
                : null;
    }

    // A binder matched out of a reference-counted tuple scrutinee at a parameter's own position and
    // handed back to that position is the parameter's value: it is passed as the parameter itself.
    // Passed as the binder, the successor is the tuple's reference-counted copy of the parameter,
    // retained for a slot that, left in the arena, never releases it.
    private List<Expr> HandTupleBindersBackAsParameters(TcoContext tco, List<Expr> arguments)
    {
        if (_tupleBinderParameterSlots.Count == 0
            || Environment.GetEnvironmentVariable("GRC_NO_TUPLEBINDERPASSTHROUGH") is not null)
        {
            return arguments;
        }

        List<Expr>? rewritten = null;
        for (int i = 0; i < arguments.Count && i < tco.ParamSlots.Count && i < tco.ParamNames.Count; i++)
        {
            if (arguments[i] is Expr.Var binder
                && Lookup(binder.Name) is Binding.Local binderLocal
                && _tupleBinderParameterSlots.TryGetValue((tco, binderLocal.Slot), out int parameterSlot)
                && parameterSlot == tco.ParamSlots[i]
                && Lookup(tco.ParamNames[i]) is Binding.Local parameterLocal
                && parameterLocal.Slot == parameterSlot)
            {
                rewritten ??= [.. arguments];
                rewritten[i] = new Expr.Var(tco.ParamNames[i]);
            }
        }

        return rewritten ?? arguments;
    }

    // Records the binders of a tuple-scrutinee arm that stand at a loop parameter's own position.
    private void NoteTupleBinderParameterSlots(Expr matchValue, Pattern armPattern, bool referenceCountedTuple)
    {
        if (!referenceCountedTuple
            || _tcoCtx is not { } tco
            || matchValue is not Expr.TupleLit tuple
            || armPattern is not Pattern.Tuple parts
            || tuple.Elements.Count != parts.Elements.Count)
        {
            return;
        }

        for (int i = 0; i < tuple.Elements.Count; i++)
        {
            if (tuple.Elements[i] is Expr.Var source
                && parts.Elements[i] is Pattern.Var binder
                && Lookup(source.Name) is Binding.Local sourceLocal
                && tco.ParamSlots.Contains(sourceLocal.Slot)
                && Lookup(binder.Name) is Binding.Local binderLocal)
            {
                _tupleBinderParameterSlots[(tco, binderLocal.Slot)] = sourceLocal.Slot;
            }
        }
    }

    // Ordinary curried recursion must resolve back to the outermost generated label. A synthesized
    // coroutine loop instead transports its captured self slot; a few intrinsic restart loops
    // deliberately leave the marker name unbound, which is the final fallback.
    private bool IsTcoSelfCallRoot(Expr rootExpr, TcoContext tco)
    {
        if (rootExpr is not Expr.Var selfVar
            || !string.Equals(selfVar.Name, tco.SelfName, StringComparison.Ordinal))
        {
            return false;
        }

        if (TryResolveKnownFunctionLabel(rootExpr, out string selfLabel))
        {
            return string.Equals(selfLabel, tco.SelfLabel, StringComparison.Ordinal);
        }

        return Lookup(selfVar.Name) switch
        {
            Binding.Local local => tco.SelfSlot == local.Slot,
            null => true,
            _ => false,
        };
    }

    // Direct call forms resolved from the root expression alone: constructor application, the
    // built-in Stop.stop, a capability operation call, and a dictionary-passing generic function.
    private (int, TypeRef)? LowerCallTryDirectForms(
        Expr.Call call,
        Expr rootExpr,
        List<Expr> collectedArgs,
        LoweredValueRequest request)
    {
        if (rootExpr is Expr.Var varCtor
            && TryResolveConstructorSymbol(varCtor.Name, GetSpan(varCtor), out var ctorSym))
        {
            return LowerConstructorCallWithExpectedType(call, ctorSym, collectedArgs, request);
        }

        // Constructor application through a module alias: json.JsonInt(42) where `json` is
        // `Ashes.Text.Json`. Resolved directly (rather than falling through to a generic closure
        // call) so it compiles identically to the unqualified form.
        if (rootExpr is Expr.QualifiedVar ctorQv
            && !_capabilitySymbols.ContainsKey(ctorQv.Module)
            && TryResolveQualifiedConstructor(ctorQv.Name, ResolveModuleAlias(ctorQv.Module), out var qualifiedCtorSym))
        {
            return LowerConstructorCallWithExpectedType(
                call,
                qualifiedCtorSym,
                collectedArgs,
                request);
        }

        // Capability operation call: Clock.now(x) — the implicit form of `perform Clock.now(x)`.
        if (rootExpr is Expr.QualifiedVar stopQv
            && string.Equals(stopQv.Module, "Stop", StringComparison.Ordinal)
            && string.Equals(stopQv.Name, "stop", StringComparison.Ordinal)
            && collectedArgs.Count > 0)
        {
            return LowerBuiltinStopCall(collectedArgs, GetSpan(stopQv));
        }

        if (rootExpr is Expr.QualifiedVar capabilityQv && TryGetCapabilityOperationReference(capabilityQv, out CapabilitySymbol capabilitySym))
        {
            return LowerCapabilityOperationCall(capabilitySym, capabilityQv, collectedArgs);
        }

        (int Temp, TypeRef Type)? traitCall = TryLowerTraitDirectCall(call, rootExpr, collectedArgs, request);
        if (traitCall is not null)
        {
            return traitCall;
        }

        // Call to a generic function compiled to dictionary-passing form: supply its leading operation
        // arguments (provider or threaded op-parameter) before the real arguments.
        // Calls inside a dictionary function's body were threaded syntactically (an op-parameter is in
        // scope). Only an *external* call — none in scope — resolves its operations from providers. The
        // callee may be a plain `Var` (same file) or a qualified `Module.fn` cross-module reference,
        // which resolves to the stitched flat name.
        if (_activeOpParams.Count == 0
            && collectedArgs.Count > 0
            && ResolveSpecializableCalleeName(rootExpr) is { } dictFnName
            && (rootExpr is not Expr.Var dfv || !_shadowedDictFns.Contains(dfv.Name))
            && _dictFunctions.TryGetValue(dictFnName, out var dictInfo))
        {
            return LowerDictionaryFunctionCall(dictInfo, rootExpr, dictFnName, collectedArgs, GetSpan(call));
        }

        return null;
    }

    private (int Temp, TypeRef Type) LowerConstructorCallWithExpectedType(
        Expr.Call call,
        ConstructorSymbol constructor,
        List<Expr> arguments,
        LoweredValueRequest request)
    {
        (int Temp, TypeRef Type) result = LowerConstructorApplication(
            constructor,
            arguments,
            location: ResolveSourceLocation(AstSpans.GetOrDefault(call)),
            request: request.WithoutExpectedType());
        if (request.ExpectedType is not null)
        {
            Unify(result.Type, request.ExpectedType);
        }
        return result;
    }

    private (int Temp, TypeRef Type)? TryLowerTraitDirectCall(
        Expr.Call call,
        Expr rootExpression,
        List<Expr> arguments,
        LoweredValueRequest request)
    {
        if (rootExpression is Expr.QualifiedVar traitMethod
            && TryGetTraitMethod(traitMethod, out TraitSymbol trait, out TraitMethodSymbol method))
        {
            return LowerTraitMethodCall(trait, method, arguments, GetSpan(call), request);
        }
        if (rootExpression is Expr.QualifiedVar missingCapabilityOperation
            && TryGetReferencedCapability(
                missingCapabilityOperation.Module,
                out CapabilitySymbol declaredCapability))
        {
            return LowerCapabilityOperationCall(
                declaredCapability,
                missingCapabilityOperation,
                arguments);
        }
        if (IsConstrainedSpecializationSelfCall(rootExpression))
        {
            return null;
        }
        if (TryLowerConstrainedSpecializedCall(call, rootExpression, arguments, request) is { } constrained)
        {
            return constrained;
        }
        if (TryLowerTraitDictionaryReuseSpecialization(call, rootExpression, arguments) is { } reuse)
        {
            return reuse;
        }
        return TryLowerTraitDictionaryFunctionCall(rootExpression, arguments, GetSpan(call), request.ExpectedType);
    }

    // A reuse specialization rebuilds its accumulator in place as arena cells: an accumulator a call
    // hands over owned on the reference-counted heap would have its cells rewritten without its
    // references being released, and the specialization's arena-placed result is never owned by the
    // caller. Such a call takes the ordinary path, which releases the argument behind its result.
    private bool HandsReuseSpecializationOwnedAccumulator(List<Expr> arguments)
        => GeneralRcEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_OWNEDACCUMULATORREUSEDECLINE") is null
            && arguments.Count > 0
            && arguments[^1] is Expr.Call accumulatorCall
            && IsOwnedResultCall(accumulatorCall);

    private (int, TypeRef)? LowerCallTryParallelAndReuseForms(Expr.Call call, Expr rootExpr, List<Expr> collectedArgs)
    {
        // Work-conserving parallel reduce: a saturated `Parallel.reduce` call at a concrete result
        // type routes to the runtime chunk queue (workers pull element indexes from a shared atomic
        // counter; the caller merges per-index results in fixed list order), which packs workers
        // tighter than the static fork tree below. Grained calls keep the fork-tree path — an
        // explicit grain requests the divide-and-conquer shape.
        if (!_inParallelSpecialization
            && ResolveSpecializableCalleeName(rootExpr) is { } queueCalleeName
            && string.Equals(queueCalleeName, ParallelReduceName, StringComparison.Ordinal)
            && collectedArgs.Count == 4
            && _parallelSpecializable.ContainsKey(ParallelReduceGrainedName))
        {
            return LowerParallelReduceQueued(collectedArgs);
        }

        // Data-parallel map/reduce: a saturated call to a parallel combinator at a concrete result type
        // is monomorphized into a self-recursive specialization whose `both` splits fork genuinely. A
        // `map`/`reduce` call is rewritten to its grained form (grain = 1) first. A self-recursive call
        // from inside such a specialization (Binding.Self) must NOT re-specialize — it already runs the
        // concrete body — so skip while generating one.
        if (!_inParallelSpecialization
            && TryResolveParallelCombinatorCall(rootExpr, collectedArgs) is { } parCall
            && TryLowerParallelSpecializedCall(parCall.GrainedName, parCall.Lambda, parCall.Args) is { } parResult)
        {
            return parResult;
        }

        if (!_configuration.EnableReuse)
        {
            return null;
        }

        ReuseSpecializationQualification? qualification =
            QualifyReuseSpecializationCall(rootExpr, collectedArgs);
        if (qualification is null)
        {
            return null;
        }

        if (qualification.Accepted && !CannotAttemptHigherOrderReuse(collectedArgs, qualification.FunctionType)
            && !HandsReuseSpecializationOwnedAccumulator(collectedArgs)
            && !SpecializationHandsResultOverCounted(qualification.TargetFunction, qualification.FunctionType!, collectedArgs.Count, call))
        {
            return LowerReuseSpecializedCall(
                qualification.TargetFunction,
                qualification.FunctionType!,
                collectedArgs,
                call);
        }

        if (ShouldRecordReuseSpecializationCandidateRejection(
                rootExpr,
                qualification.TargetFunction))
        {
            RecordReuseSpecializationCandidateRejection(qualification, call);
        }

        return null;
    }

    // Capability monomorphization: a saturated call to a capability-generic function is inlined so
    // the body lowers with the call's concrete argument types, letting a parameterized capability
    // operation resolve to its provider. Guarded against recursion and re-entrancy.
    private (int, TypeRef)? LowerCallTryGenericInlineForm(
        Expr rootExpr,
        List<Expr> collectedArgs,
        LoweredValueRequest request)
    {
        if (Environment.GetEnvironmentVariable("ASH_DBG_REUSE") is not null
            && rootExpr is Expr.Var dbgFn && _inlinableFunctions.TryGetValue(dbgFn.Name, out var dbgInl)
            && dbgFn.Name.Contains("Map", StringComparison.Ordinal))
        {
            Console.Error.WriteLine($"[reuse] call {dbgFn.Name}: inSpec={_inSpecialization} tokens={_reuseTokens.Count} shadowed={_shadowedInlinables.ContainsKey(dbgFn.Name)} inProgress={_inliningInProgress.Contains(dbgFn.Name)} params={dbgInl.Params.Count} args={collectedArgs.Count}");
        }

        if (rootExpr is Expr.Var capGenVar)
        {
            string capGenName = capGenVar.Name;
            if (_capabilityGenericInline.Contains(capGenName)
                && !_shadowedInlinables.ContainsKey(capGenVar.Name)
                && !_inliningInProgress.Contains(capGenName)
                && Lookup(capGenVar.Name) is not (Binding.Local or Binding.Env or Binding.EnvScheme)
                && _inlinableFunctions.TryGetValue(capGenName, out var capGenInlinable)
                && capGenInlinable.Params.Count == collectedArgs.Count)
            {
                return InlineCall(
                    capGenName,
                    capGenInlinable.Params,
                    capGenInlinable.Body,
                    collectedArgs,
                    request);
            }
        }

        return null;
    }

    /// <summary>
    /// True when every top-level binding an inline candidate's body reads can be resolved at the
    /// current site. Inlining splices the body into a scope the caller's free-variable analysis
    /// never saw, so a top-level value the body reads is neither on the scope chain nor recoverable
    /// by label the way a top-level function is. Leaving such a call un-inlined resolves it through
    /// the ordinary call path instead of failing to resolve the spliced reference.
    /// </summary>
    private bool InlinedBodyReferencesResolveHere(string inlineName, IReadOnlyList<string> parameters, Expr body)
    {
        return InlinedBodyReferencesResolveHere(
            inlineName,
            parameters,
            body,
            new HashSet<string>(StringComparer.Ordinal) { inlineName });
    }

    // An inlined body lowers in an isolated scope, so every name it references must resolve there:
    // lexically, by known label, as a constructor, or by being inlined in turn. That last case is
    // only as good as the referenced helper's own body — a stitched stdlib helper that calls a
    // module sibling through the stitcher's alias name (`trimEnd` calling `dropTrailingWhiteSpace`)
    // resolves nowhere outside its module, so accepting it here would inline the outer helper and
    // then fail on the inner call as a forward reference. Check the chain transitively instead.
    private bool InlinedBodyReferencesResolveHere(
        string inlineName,
        IReadOnlyList<string> parameters,
        Expr body,
        HashSet<string> visited)
    {
        if (!_inlinableBodyExternalReferences.TryGetValue(inlineName, out HashSet<string>? references))
        {
            references = FreeVars(body, [.. parameters]);
            _inlinableBodyExternalReferences[inlineName] = references;
        }

        foreach (string reference in references)
        {
            if (Lookup(reference) is not null
                || _topLevelFunctionRefs.ContainsKey(reference)
                || _constructorSymbols.ContainsKey(reference))
            {
                continue;
            }

            // A helper already visited on this walk was accepted (or is being accepted) on the same
            // scope; non-recursive lets cannot form a cycle, so revisiting it is a shared sibling, not
            // a loop.
            if (_inlinableFunctions.TryGetValue(reference, out var nested)
                && InlinesHelperCallHere(new Expr.Var(reference))
                && (!visited.Add(reference)
                    || InlinedBodyReferencesResolveHere(reference, nested.Params, nested.Body, visited)))
            {
                continue;
            }

            return false;
        }

        return true;
    }

    // In-place reuse: inside a reuse arm (a dead-cell token is live), a saturated call to a
    // non-recursive top-level helper is inlined, so the helper's constructor becomes local to
    // this arm and can reuse the token (e.g. loop(...)(mk(l)(v+n)(r)) where mk rebuilds a node).
    // Only when the callee name resolves to that top-level function (not shadowed by a local).
    // Inline a saturated helper call when a reuse token is live, OR unconditionally inside a
    // specialization (so every helper folds down to constructors and never leaves a call to a
    // top-level function the specialization didn't capture).
    // The callee may be a plain Var (module code, where the stitcher already rewrote member
    // references to flat names) or a qualified stdlib reference from user code
    // (Ashes.Collection.Map.makeNode → Ashes_Map_makeNode) — the latter matters inside a specialization
    // generated FOR a user function, whose body keeps its QualifiedVar nodes but lowers in an
    // isolated scope where only inline/by-label resolution works.
    // Whether a saturated call rooted here is inlined rather than called: a live reuse token or a
    // specialization inlines every helper, a tail self-call argument only one whose result is fresh.
    // The resolution check asks the same of each helper a body calls, since a nested call this
    // declines is lowered as an ordinary reference that the isolated body may not reach.
    private bool InlinesHelperCallHere(Expr rootExpr)
        => _reuseTokens.Count > 0
            || _inSpecialization
            || _loweringTcoBackEdgeArguments
                && ResolveSpecializableCalleeName(rootExpr) is not null
                && GetOwnershipSummaryForCallRoot(rootExpr) is { ResultFresh: true };

    private (int, TypeRef)? LowerCallTryReuseInlineForm(
        Expr rootExpr,
        List<Expr> collectedArgs,
        LoweredValueRequest request)
    {
        if (InlinesHelperCallHere(rootExpr)
            && ResolveSpecializableCalleeName(rootExpr) is { } inlineName
            && (rootExpr is not Expr.Var vRoot || !_shadowedInlinables.ContainsKey(vRoot.Name))
            && !_inliningInProgress.Contains(inlineName)
            && _inlinableFunctions.TryGetValue(inlineName, out var inlinable)
            && inlinable.Params.Count == collectedArgs.Count
            && InlinedBodyReferencesResolveHere(inlineName, inlinable.Params, inlinable.Body))
        {
            return InlineCall(
                inlineName,
                inlinable.Params,
                inlinable.Body,
                collectedArgs,
                request);
        }

        return null;
    }

    private (int, TypeRef) LowerCallTcoSelfCall(TcoContext tco, Expr rootExpression, List<Expr> collectedArgs)
    {
        // Evaluate all new arg values first (into temps), BEFORE storing any
        var savedTail = tco.InTailPosition;
        tco.InTailPosition = false;

        // Release state belongs only to this path (children moved into a successor constructor during
        // argument evaluation, arguments marked moved, owners released before the jump): siblings
        // lowered afterwards share the OwnershipInfo objects, so it is restored after the jump.
        List<(OwnershipInfo Info, ResourceReleaseKind ReleaseKind)> releaseSnapshot =
            SnapshotOwnershipReleaseKinds();
        (int[] newArgTemps, TypeRef[] newArgTypes) =
            LowerCallTcoEvalBackEdgeArgs(tco, rootExpression, collectedArgs);
        LowerCallTcoPromoteResolvedRuntimeParams(tco, newArgTypes);
        LowerCallTcoTransferPatternBindings(tco, collectedArgs, newArgTemps);
        int[] oldRuntimeParamTemps = LowerCallTcoLoadOldRuntimeParams(tco);

        // Store new values into TCO param slots
        for (int i = 0; i < tco.ParamSlots.Count; i++)
        {
            Emit(new IrInst.StoreLocal(tco.ParamSlots[i], newArgTemps[i]));
        }

        List<OwnershipInfo> iterationOwnedDrops = LowerCallTcoPrepareOwnedDrops(tco, collectedArgs);

        // Arena reset: restore heap state to loop-iteration watermark before
        // jumping back.
        //
        // All args are copy types (Int, Float, Bool) → plain reset.
        // No heap pointers escape, so reclaiming the iteration's allocations is safe.
        //
        // Some args are heap types but all heap-type args can be copied out
        // (TStr, or TList with copy-type element).  After the reset we copy each such
        // argument out to the fresh watermark position, then overwrite its param slot
        // with the copy pointer.  The previous iteration's cells lie BELOW the saved
        // watermark and are therefore never reclaimed.
        LowerCallTcoScheduleReset(
            tco,
            collectedArgs,
            newArgTemps,
            newArgTypes,
            oldRuntimeParamTemps,
            iterationOwnedDrops);

        // Free any dynamic stack allocations made in the loop body this iteration (restore the stack
        // pointer to the loop-body-entry watermark). The next-iteration arguments live in param slots
        // (function-entry allocas, above this watermark) and the arena, so they survive. Without this,
        // per-iteration stack scratch accumulates and overflows the stack at scale.
        if (tco.StackPtrSlot >= 0)
        {
            Emit(new IrInst.RestoreStackPointer(tco.StackPtrSlot));
        }

        // Jump back to loop start
        Emit(new IrInst.Jump(tco.BodyLabel));

        RestoreOwnershipReleaseKinds(releaseSnapshot);

        tco.InTailPosition = savedTail;

        return LowerCallTcoBackEdgeDummy(tco);
    }

    private void LowerCallTcoScheduleReset(
        TcoContext tco,
        List<Expr> collectedArgs,
        int[] newArgTemps,
        TypeRef[] newArgTypes,
        int[] oldRuntimeParamTemps,
        IReadOnlyList<OwnershipInfo> iterationOwnedDrops)
    {
        if (tco.ArenaCursorSlot >= 0)
        {
            var facts = LowerCallTcoGatherResetFacts(tco, collectedArgs, newArgTypes);
            LowerCallTcoEmitReset(
                tco,
                collectedArgs,
                newArgTemps,
                newArgTypes,
                oldRuntimeParamTemps,
                iterationOwnedDrops,
                facts);
            return;
        }

        foreach (OwnershipInfo owned in iterationOwnedDrops)
        {
            EmitOwnedValueDrop(owned);
        }
    }

    /// <summary>
    /// Transfers a binding that canonical ownership proved is the unchanged successor for its root
    /// parameter. The successor receives one reference before the old parameter graph is released;
    /// no source-name alias state survives beyond this call site.
    /// </summary>
    private void LowerCallTcoTransferPatternBindings(
        TcoContext tco,
        IReadOnlyList<Expr> collectedArgs,
        int[] newArgTemps)
    {
        HashSet<int> transferredRoots = [];
        for (int argumentIndex = 0; argumentIndex < collectedArgs.Count; argumentIndex++)
        {
            Expr argument = collectedArgs[argumentIndex];
            if (argument is not Expr.Var variable
                || Lookup(variable.Name) is not Binding.Local local
                || !tco.TryGetPatternBindingOwnership(
                    local.Slot,
                    out PatternBindingOwnershipFact? ownership)
                || ownership?.Ownership != PatternBindingOwnershipKind.TransferredToSameParameter
                || ownership.RootParameterOrdinal < 0
                || ownership.RootParameterOrdinal >= tco.ParamSlots.Count)
            {
                continue;
            }

            int rootSlot = tco.ParamSlots[ownership.RootParameterOrdinal];
            if (!tco.IsRuntimeManagedSlot(rootSlot))
            {
                continue;
            }

            // Argument evaluation returns a borrow of the pattern child. Retain that exact
            // successor only after resolved back-edge types have established that its root
            // parameter is runtime-managed. The old root may then be released without leaving the
            // next iteration's parameter pointing into a reclaimed graph.
            newArgTemps[argumentIndex] = EmitRuntimeManagedNullableDup(newArgTemps[argumentIndex]);

            transferredRoots.Add(rootSlot);
        }

        foreach (int rootSlot in transferredRoots)
        {
            bool rootMovesToNextIteration = collectedArgs.Any(argument =>
                argument is Expr.Var variable
                && Lookup(variable.Name) is Binding.Local local
                && local.Slot == rootSlot);
            if (rootMovesToNextIteration)
            {
                continue;
            }

            ReleaseTransferredPatternBindingRoot(tco, rootSlot);

            if (tco.TryGetRuntimeManagedActiveSlot(rootSlot, out int activeSlot))
            {
                int inactiveTemp = NewTemp();
                Emit(new IrInst.LoadConstInt(inactiveTemp, 0));
                Emit(new IrInst.StoreLocal(activeSlot, inactiveTemp));
                NoteSuccessorResetActiveFlagClear(inactiveTemp);
            }
        }
    }

    // A root released at the self call itself frees the parts its other children hold, which another
    // successor, a call's result not yet normalized, may still name: an argument consed into it or
    // stored in its arena cells. The release waits for the back edge, after the successors.
    private static bool DeferTransferredRootDrops =>
        Environment.GetEnvironmentVariable("GRC_NO_DEFERREDROOTDROP") is null;

    private readonly List<(int Slot, int Temp)> _transferredRootDrops = [];

    private void ReleaseTransferredPatternBindingRoot(TcoContext tco, int rootSlot)
    {
        int rootTemp = NewTemp();
        Emit(new IrInst.LoadLocal(rootTemp, rootSlot));
        if (DeferTransferredRootDrops && tco.ArenaCursorSlot >= 0)
        {
            _transferredRootDrops.Add((rootSlot, rootTemp));
            return;
        }

        EmitTransferredPatternBindingRootDrop(tco, rootSlot, rootTemp);
    }

    private void EmitDeferredTransferredRootDrops(PendingTcoReset info)
    {
        foreach ((int slot, int temp) in info.TransferredRootDrops)
        {
            EmitTransferredPatternBindingRootDrop(info.Tco, slot, temp);
        }
    }

    private void EmitTransferredPatternBindingRootDrop(
        TcoContext tco,
        int rootSlot,
        int rootTemp)
    {
        TypeRef rootType = tco.GetRuntimeManagedType(rootSlot);
        switch (rootType)
        {
            case TypeRef.TList list:
                EmitRuntimeManagedListDrop(rootTemp, list.Element);
                return;
            case TypeRef.TTuple tuple:
                EmitRuntimeManagedTupleDrop(rootTemp, tuple);
                return;
            case TypeRef.TNamedType named:
                EmitRuntimeManagedAdtDrop(rootTemp, named);
                return;
            case TypeRef.TFun:
                if (tco.RuntimeManagedClosureActiveSlots.TryGetValue(rootSlot, out int closureActiveSlot))
                {
                    EmitRuntimeManagedClosureDropIfActive(rootTemp, closureActiveSlot);
                }
                return;
            default:
                Emit(new IrInst.RcDrop(
                    rootTemp,
                    GetOwnedTypeName(rootType) ?? "Value",
                    RuntimeManaged: true));
                return;
        }
    }

    private (int[] Temps, TypeRef[] Types) LowerCallTcoEvalBackEdgeArgs(
        TcoContext tco,
        Expr rootExpression,
        List<Expr> collectedArgs)
    {
        bool savedBackEdgeArguments = _loweringTcoBackEdgeArguments;
        int savedBackEdgeArgumentSlot = _loweringTcoBackEdgeArgumentSlot;
        TcoContext? savedGeneralRcBackEdgeLoop = _generalRcBackEdgeLoop;
        _loweringTcoBackEdgeArguments = true;
        _generalRcBackEdgeLoop = tco;
        try
        {
            return LowerCallTcoEvalArgs(tco, rootExpression, collectedArgs);
        }
        finally
        {
            _loweringTcoBackEdgeArguments = savedBackEdgeArguments;
            _loweringTcoBackEdgeArgumentSlot = savedBackEdgeArgumentSlot;
            _generalRcBackEdgeLoop = savedGeneralRcBackEdgeLoop;
        }
    }

    private (int Temp, TypeRef Type) LowerCallTcoBackEdgeDummy(TcoContext tco)
    {
        // The back-edge cannot reach its expression join. Mark its synthetic value ownership-neutral
        // so reachable arms alone decide whether the function transfers an RC result. Its type is the
        // function's result type, as a self call's is: a join whose other arm is lowered against the
        // back edge's type then carries that arm's type into the function's result, where a fresh
        // variable would drop it (a `Result` whose error arm meets a self call was typed with an
        // unconstrained error).
        int dummy = NewTemp();
        Emit(new IrInst.LoadConstInt(dummy, 0));
        MarkRuntimeManagedTemp(dummy);
        RecordOwnershipNeutralTemp(dummy);
        return (dummy, Environment.GetEnvironmentVariable("GRC_NO_SELFCALLTYPE") is null && tco.ResultType is { } resultType ? resultType : NewTypeVar());
    }

    private int[] LowerCallTcoLoadOldRuntimeParams(TcoContext tco)
    {
        var oldRuntimeParamTemps = new int[tco.ParamSlots.Count];
        for (int i = 0; i < tco.ParamSlots.Count; i++)
        {
            oldRuntimeParamTemps[i] = NewTemp();
            Emit(new IrInst.LoadLocal(oldRuntimeParamTemps[i], tco.ParamSlots[i]));
        }

        return oldRuntimeParamTemps;
    }

    private void LowerCallTcoPromoteResolvedRuntimeParams(TcoContext tco, TypeRef[] argTypes)
    {
        var parameterTypes = new TypeRef?[tco.ParamSlots.Count];
        int count = Math.Min(argTypes.Length, parameterTypes.Length);
        for (int ordinal = 0; ordinal < count; ordinal++)
        {
            parameterTypes[ordinal] = Prune(argTypes[ordinal]);
        }

        EvaluateTcoParamPlacements(
            tco,
            parameterTypes,
            TcoPlacementResolutionPoint.ResolvedBackEdge,
            includeFreshClosures: false,
            applyReuseRestrictions: true);
        foreach (int slot in tco.RuntimeManagedSlotsInOrder)
        {
            if (tco.GetRuntimeManagedType(slot) is not TypeRef.TFun
                && !tco.RuntimeManagedParamActiveSlots.ContainsKey(slot))
            {
                tco.RuntimeManagedParamActiveSlots[slot] = NewLocal();
            }
        }
    }

    private List<OwnershipInfo> LowerCallTcoPrepareOwnedDrops(TcoContext tco, List<Expr> collectedArgs)
    {
        LowerCallTcoMarkMovedArgs(collectedArgs);
        return CollectTcoBackEdgeOwnedDrops(tco);
    }

    private List<(OwnershipInfo Info, ResourceReleaseKind ReleaseKind)> SnapshotOwnershipReleaseKinds()
    {
        var snapshot = new List<(OwnershipInfo Info, ResourceReleaseKind ReleaseKind)>();
        foreach (Dictionary<string, OwnershipInfo> scope in _ownershipScopes)
        {
            foreach (OwnershipInfo info in scope.Values)
            {
                snapshot.Add((info, info.ReleaseKind));
            }
        }

        return snapshot;
    }

    private static void RestoreOwnershipReleaseKinds(
        List<(OwnershipInfo Info, ResourceReleaseKind ReleaseKind)> snapshot)
    {
        foreach ((OwnershipInfo info, ResourceReleaseKind releaseKind) in snapshot)
        {
            info.ReleaseKind = releaseKind;
        }
    }

    // An `if` asked for a reference-counted closure chooses between closures that may each take the
    // same owner over (`if c then (given (x) -> x + s) else (given (x) -> s + x)`). Only one branch
    // runs, so the else branch takes the owner over as the then branch did, instead of retaining a
    // reference the owner's moved release never balances.
    private List<(OwnershipInfo Info, ResourceReleaseKind ReleaseKind)>? SnapshotForClosureBranches(LoweredValueRequest request)
        => request.EmitsRuntime(LoweredValueRuntimeRepresentation.Closure)
            && EscapingClosureOwnsCapturesEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_IFBRANCHCLOSUREMOVE") is null
                ? SnapshotOwnershipReleaseKinds()
                : null;

    // The owners the then branch's closure took over, their release kinds undone so the else branch
    // can take them over too; the snapshot the else branch's own moves are found against; and the
    // index of the then branch's jump to the join.
    private sealed record ClosureBranchMoves(
        List<(OwnershipInfo Info, ResourceReleaseKind ReleaseKind)> Snapshot,
        List<OwnershipInfo> MovedByThen,
        int ThenJumpIndex);

    private static ClosureBranchMoves? UndoClosureMovesForElse(
        List<(OwnershipInfo Info, ResourceReleaseKind ReleaseKind)>? snapshot,
        int thenJumpIndex)
    {
        if (snapshot is null)
        {
            return null;
        }

        List<OwnershipInfo> moved = [];
        foreach ((OwnershipInfo info, ResourceReleaseKind releaseKind) in snapshot)
        {
            if (releaseKind != ResourceReleaseKind.Moved
                && info.ReleaseKind == ResourceReleaseKind.Moved
                && info.CapturedByClosure
                && info.RuntimeManaged)
            {
                info.ReleaseKind = releaseKind;
                moved.Add(info);
            }
        }

        return new ClosureBranchMoves(snapshot, moved, thenJumpIndex);
    }

    // An owner one branch's closure took over is released on the other branch, so it stays moved
    // after the join on both: the else branch releases what only the then branch's closure took over
    // at its end, and the then branch's jump to the join goes through a block releasing what only the
    // else branch's closure took over.
    private void SettleClosureBranchMoves(ClosureBranchMoves? moves, string endLabel)
    {
        if (moves is null)
        {
            return;
        }

        List<OwnershipInfo> movedByElseOnly = [];
        foreach ((OwnershipInfo info, ResourceReleaseKind releaseKind) in moves.Snapshot)
        {
            if (releaseKind != ResourceReleaseKind.Moved
                && info.ReleaseKind == ResourceReleaseKind.Moved
                && info.CapturedByClosure
                && info.RuntimeManaged
                && !moves.MovedByThen.Contains(info))
            {
                movedByElseOnly.Add(info);
            }
        }

        foreach (OwnershipInfo info in moves.MovedByThen)
        {
            if (info.ReleaseKind != ResourceReleaseKind.Moved)
            {
                EmitBranchOwnerRelease(info);
                info.ReleaseKind = ResourceReleaseKind.Moved;
            }
        }

        if (movedByElseOnly.Count == 0 || _inst[moves.ThenJumpIndex] is not IrInst.Jump thenJump)
        {
            return;
        }

        string releaseLabel = NewLabel("if_then_closure_move_release");
        _inst[moves.ThenJumpIndex] = thenJump with { Target = releaseLabel };
        Emit(new IrInst.Jump(endLabel));
        Emit(new IrInst.Label(releaseLabel));
        movedByElseOnly.ForEach(EmitBranchOwnerRelease);
        Emit(new IrInst.Jump(endLabel));
    }

    // Releases an owner on the one branch that did not move it, at a place precise placement keeps.
    private void EmitBranchOwnerRelease(OwnershipInfo info)
    {
        int sourceTemp = NewTemp();
        Emit(new IrInst.LoadLocal(sourceTemp, info.Slot));
        TypeRef type = info.Type is null ? new TypeRef.TStr() : Prune(info.Type);
        if (type is TypeRef.TList list)
        {
            EmitRuntimeManagedListDrop(sourceTemp, list.Element);
        }
        else if (type is TypeRef.TTuple tuple)
        {
            EmitRuntimeManagedTupleDrop(sourceTemp, tuple);
        }
        else if (type is TypeRef.TNamedType named)
        {
            EmitRuntimeManagedAdtDrop(sourceTemp, named);
        }
        else
        {
            Emit(new IrInst.RcDrop(sourceTemp, TcoRuntimeManagedTypeName(type), OwnerSlot: -1, RuntimeManaged: true));
        }
    }

    // An owned value passed by name as a self-call argument moves to the next iteration —
    // it must not be dropped at this back-edge (a resource would be closed, a closure with a
    // dropper would close its captured resource). Mark it consumed so
    // EmitDeferredTcoBackEdgeOwnedDrops (and the dead-code arm Drops after the jump) skip it.
    //
    // A plain runtime-managed value (no resource, no dropper) is the exception. Its argument
    // evaluation already retained one extra reference for the successor parameter
    // (DuplicateRuntimeManagedOwnedValueForTransfer), exactly as a pattern-bound owner is
    // retained and then released at the back-edge. Leaving it marked as moved would keep the
    // owner's own reference alive forever: every iteration leaves the value one count too high,
    // the next iteration's parameter drop sees it as shared and stops at a decrement, and the
    // whole graph is never reclaimed. Releasing the owner at the back-edge (after the successor
    // is established) balances the retain.
    private void LowerCallTcoMarkMovedArgs(List<Expr> collectedArgs)
    {
        foreach (var arg in collectedArgs)
        {
            if (arg is Expr.Var argVar
                && LookupOwnedValue(argVar.Name) is
                { IsDropped: false, PerceusPatternOwner: false } movedOwned
                && !IsPlainRuntimeManagedData(movedOwned))
            {
                movedOwned.ReleaseKind = ResourceReleaseKind.Moved;
            }
        }
    }

    private bool IsPlainRuntimeManagedData(OwnershipInfo info) =>
        info.RuntimeManaged
        && !info.IsResource
        && !info.IsResourceBearing
        && !IsFunctionOwnership(info);

    private (int[] Temps, TypeRef[] Types) LowerCallTcoEvalArgs(
        TcoContext tco,
        Expr rootExpression,
        List<Expr> collectedArgs)
    {
        var newArgTemps = new int[collectedArgs.Count];
        var newArgTypes = new TypeRef[collectedArgs.Count];
        // Each argument is checked against the chain lambda parameter it becomes: the type recorded
        // at that lambda's entry (carrying its annotation) is the type of the very slot the argument
        // is stored into. The self binding's arrow cannot serve past its first parameter here — its
        // return is still an open variable until the lambda chain finalizes — so the arrow is bound
        // to those same parameter types as it is walked, and an open return is bound to a fresh
        // open-row arrow, so a mismatch is reported once, at the argument.
        string calleeName = TryGetCalleeDisplayName(rootExpression) ?? tco.SelfName;
        var selfBinding = Lookup(tco.SelfName);
        var curType = selfBinding is not null ? Prune(selfBinding.Type) : null;
        for (int i = 0; i < collectedArgs.Count; i++)
        {
            TypeRef? parameterType = tco.ParamTypes.TryGetValue(i, out TypeRef? recordedType)
                ? recordedType
                : null;
            if (curType is TypeRef.TVar)
            {
                var arrow = new TypeRef.TFun(NewTypeVar(), NewTypeVar()) { Row = NewTypeVar() };
                Unify(curType, arrow);
                curType = arrow;
            }

            if (curType is TypeRef.TFun expectedFunction)
            {
                if (parameterType is not null)
                {
                    Unify(expectedFunction.Arg, parameterType);
                }

                parameterType ??= expectedFunction.Arg;
            }

            _loweringTcoBackEdgeArgumentSlot = _loweringTcoBackEdgeArguments && i < tco.ParamSlots.Count
                ? tco.ParamSlots[i]
                : -1;
            var (argTemp, argType) = LowerCallTcoEvalArg(
                tco,
                collectedArgs[i],
                i,
                parameterType);
            newArgTemps[i] = argTemp;
            newArgTypes[i] = argType;
            if (parameterType is not null)
            {
                using (PushDiagnosticContext($"in argument #{i + 1} of call to '{calleeName}'"))
                {
                    Unify(parameterType, argType);
                }
            }

            curType = curType is TypeRef.TFun funType ? Prune(funType.Ret) : null;
        }

        return (newArgTemps, newArgTypes);
    }

    // A loop that may run while a handler's one-shot post is pending gets no reference-counted
    // placement for its list parameter, so its successor cells stay in the arena too: a counted cell
    // consed onto that parameter would make the parameter a counted list nothing releases, returned
    // under an arena result and copied by the caller.
    private bool BuildsRuntimeCellsOutsideHandlerContext
        => AllowsOrdinaryRcPlacement
            || Environment.GetEnvironmentVariable("GRC_NO_HANDLERCONTEXTARENACELL") is not null;

    private (int Temp, TypeRef Type) LowerCallTcoEvalArg(
        TcoContext tco,
        Expr argument,
        int index,
        TypeRef? expectedType)
    {
        (string Name, int Slot, int ResvStart, int ResvEnd)? savedAffineCtx = _affineAppendCtx;
        bool affineConsList = index < tco.ParamNames.Count
            && index < tco.ParamSlots.Count
            && tco.ParamFacts[tco.ParamSlots[index]].AffineConsList
            && (IsConsChainOverParameter(tco, argument, index) || IsFreshListConstructionExpressionCore(argument))
            && IsReleasableAffineConsElement(tco, index)
            && BuildsRuntimeCellsOutsideHandlerContext;
        bool freshClosure = index < tco.ParamNames.Count
            && index < tco.ParamSlots.Count
            && tco.ParamFacts[tco.ParamSlots[index]].FreshClosureRebuild
            && IsRuntimeRcCopyClosureProducer(argument)
            && ClosureCapturesOnlyRuntimeManagedOrCopyValues(argument);
        bool freshAdt = LowerCallTcoTryGetAdtArguments(argument, out List<Expr>? constructorArguments);
        LowerCallTcoArmAffineStringArg(tco, argument, index);
        try
        {
            LoweredValueRequest request = affineConsList
                ? LoweredValueRequest
                    .OwnedRuntime(LoweredValueRuntimeRepresentation.List)
                    .WithRuntimeListContext(
                        tailBinding: null,
                        tailShared: false,
                        tcoTailSlot: tco.ParamSlots[index])
                : LoweredValueRequest.None;
            // The argument becomes the next iteration's parameter, so it escapes every binding scope
            // of this iteration exactly like a function result escapes its callee: a runtime-managed
            // owned binding stored inside it (a `let` call result placed in a constructor field) must
            // be retained, because the binding's own release still fires at the back edge.
            bool copiedSuccessor = BackEdgeCopiesListSuccessor(tco, index) || BackEdgeCopiesLiteralSuccessor(tco, index, argument);
            request = request with { TransfersRuntimeManagedChildren = !copiedSuccessor };
            NoteBackEdgeCopiedCells(tco, index, argument, copiedSuccessor);
            request = request
                .AddRuntime(
                    freshClosure,
                    LoweredValueRuntimeRepresentation.Closure)
                .AddRuntime(
                    freshAdt,
                    LoweredValueRuntimeRepresentation.TcoAdt)
                .WithRuntimeAdtContext(
                    freshAdt
                        ? LowerCallTcoAdtChildBindings(constructorArguments!)
                        : null);
            if (expectedType is not null)
            {
                request = request.WithCallerReportedExpectedType(expectedType);
            }
            (int Temp, TypeRef Type) lowered = LowerTcoArgumentCollectingTransferChildren(tco, index, argument, request);
            lowered.Temp = DuplicatePerceusPatternOwnerForAggregate(argument, lowered.Temp);
            int borrowedTemp = lowered.Temp;
            lowered.Temp = DuplicateRuntimeManagedOwnedValueForTransfer(argument, lowered.Temp, lowered.Type);
            RecordTransferRetainedSuccessor(borrowedTemp, lowered.Temp);
            return lowered;
        }
        finally
        {
            _affineAppendCtx = savedAffineCtx;
            ClearBackEdgeCopiedCells();
        }
    }

    // An accumulator argument consing onto its parameter builds reference-counted cells only for an
    // element a caller can release as part of a reference-counted list: a list of mixed-size scalar
    // constructors (`TyInt | TyVar(Int)`) is not one, so its callers reclaim the result with the
    // arena and the cells stay there.
    private bool IsReleasableAffineConsElement(TcoContext tco, int index)
        => Environment.GetEnvironmentVariable("GRC_NO_RELEASABLEAFFINECONS") is not null
            || !tco.ParamTypes.TryGetValue(index, out TypeRef? parameterType)
            || Prune(parameterType) is not TypeRef.TList list
            || CanRuntimeManageTcoListElement(list.Element)
            || IsGeneralRcTcoListElement(list.Element);

    private void ClearBackEdgeCopiedCells()
    {
        _backEdgeCopiedCell = null;
        _backEdgeCopiedArmCells.Clear();
        _backEdgeCopiedHeadTuples.Clear();
        _backEdgeLateCopiedHeadTuples.Clear();
        _backEdgeLateCopiedCells.Clear();
        _backEdgeRecordFieldCells.Clear();
        _backEdgeArgumentPosition = null;
    }

    // The cells of a successor the back edge copies, which borrow their parts: the argument's own
    // cons or tuple, or the cons cells at the arms of a choice argument.
    private void NoteBackEdgeCopiedCells(TcoContext tco, int index, Expr argument, bool copiedSuccessor)
    {
        _backEdgeCopiedCell = CopiedCellBorrowsEnabled
            && (copiedSuccessor && IsCopiedCellShape(argument) || argument is Expr.TupleLit && BackEdgeCopiesTupleSuccessor(tco, index))
            ? argument
            : null;
        if (CopiedCellBorrowsEnabled && copiedSuccessor && Environment.GetEnvironmentVariable("GRC_NO_COPIEDARMCELLS") is null)
        {
            CollectChoiceArmCells(argument, _backEdgeCopiedArmCells);
        }

        CollectCopiedInnerListCells(tco, index);
        if (Environment.GetEnvironmentVariable("GRC_NO_COPIEDHEADTUPLE") is null)
        {
            CollectCopiedHeadTuple(_backEdgeCopiedCell, _backEdgeCopiedHeadTuples);
            foreach (Expr cell in _backEdgeCopiedArmCells)
            {
                CollectCopiedHeadTuple(cell, _backEdgeCopiedHeadTuples);
            }
        }

        NoteLateCopiedHeadTuples(tco, index, argument, copiedSuccessor);
    }

    // The inner cells of a copied successor of a list of lists of copy-type values
    // (`walk((x - 1 :: xs) :: rest)`): the back edge copies an arena inner list with the outer cell
    // and shares its reference-counted suffix with a reference of its own, so an arena inner cell
    // borrows its tail like the outer cell borrows its parts.
    private void CollectCopiedInnerListCells(TcoContext tco, int index)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_COPIEDINNERCELL") is not null
            || !tco.ParamTypes.TryGetValue(index, out TypeRef? type)
            || Prune(type) is not TypeRef.TList { Element: var element }
            || Prune(element) is not TypeRef.TList { Element: var innerElement }
            || !CanArenaReset(Prune(innerElement)))
        {
            return;
        }

        List<Expr> outerCells = [.. _backEdgeCopiedArmCells];
        if (_backEdgeCopiedCell is not null)
        {
            outerCells.Add(_backEdgeCopiedCell);
        }

        foreach (Expr cell in outerCells)
        {
            if (cell is Expr.Cons { Head: Expr.Cons inner } && GrownConsChainTail(inner) is Expr.Var)
            {
                for (Expr link = inner; link is Expr.Cons innerCell; link = innerCell.Tail)
                {
                    _backEdgeCopiedArmCells.Add(innerCell);
                }
            }
        }
    }

    // A successor not yet known to be copied (its parameter's type resolves with this argument)
    // may still be copied once the loop's placement is final; its head tuples are noted so the
    // duplicates they take can be released after that copy.
    private void NoteLateCopiedHeadTuples(TcoContext tco, int index, Expr argument, bool copiedSuccessor)
    {
        if (copiedSuccessor
            || !CopiedCellBorrowsEnabled
            || Environment.GetEnvironmentVariable("GRC_NO_LATECOPIEDHEADTUPLE") is not null
            || index >= tco.ParamSlots.Count)
        {
            return;
        }

        _backEdgeArgumentPosition = (tco, index);
        CollectCopiedHeadTuple(argument, _backEdgeLateCopiedHeadTuples);
        var armCells = new HashSet<Expr>(ReferenceEqualityComparer.Instance);
        CollectChoiceArmCells(argument, armCells);
        if (Environment.GetEnvironmentVariable("GRC_NO_LATECOPIEDCELLHEAD") is null)
        {
            if (argument is Expr.Cons)
            {
                _backEdgeLateCopiedCells.Add(argument);
            }

            _backEdgeLateCopiedCells.UnionWith(armCells);
            AddLateCopiedInnerListCells(tco, index);
        }

        foreach (Expr cell in armCells)
        {
            CollectCopiedHeadTuple(cell, _backEdgeLateCopiedHeadTuples);
        }

        CollectRecordFieldCells(argument);
    }

    // The cons cells written as field values of a record successor (`state with labels = name ::
    // state.labels`): a record parameter on the reference-counted heap normalizes the arena record
    // at the back edge by copying it, its lists copied with references of their own (string heads
    // copied outright), so the duplicates the cells took are released after that copy.
    private void CollectRecordFieldCells(Expr argument)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_RECORDFIELDCELL") is not null)
        {
            return;
        }

        IReadOnlyList<(string Name, Expr Value)> fields = argument switch
        {
            Expr.RecordUpdate update => update.Updates,
            Expr.RecordLit literal when Environment.GetEnvironmentVariable("GRC_NO_LITERALFIELDCELL") is null => literal.Fields,
            _ => [],
        };
        foreach ((string _, Expr value) in fields)
        {
            if (value is Expr.Cons)
            {
                _backEdgeRecordFieldCells.Add(value);
            }
        }
    }

    private static void CollectCopiedHeadTuple(Expr? cell, HashSet<Expr> tuples)
    {
        if (cell is Expr.Cons { Head: Expr.TupleLit head })
        {
            tuples.Add(head);
            CollectNestedCopiedTuples(head, tuples);
        }
    }

    // A tuple written inside a copied head tuple (`((label, index), value) :: known`) is copied
    // with it, so it borrows its parts like the head tuple does.
    private static void CollectNestedCopiedTuples(Expr.TupleLit tuple, HashSet<Expr> tuples)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_NESTEDHEADTUPLE") is not null)
        {
            return;
        }

        foreach (Expr element in tuple.Elements)
        {
            if (element is Expr.TupleLit nested && tuples.Add(nested))
            {
                CollectNestedCopiedTuples(nested, tuples);
            }
        }
    }

    // A late-copied head tuple left in the arena keeps the duplicates its pattern owners took.
    private void RecordLateCopiedHeadTupleDuplicates(Expr.TupleLit tuple, List<(int Temp, TypeRef Type)> duplicates, bool runtimeManaged)
    {
        if (runtimeManaged
            || duplicates.Count == 0
            || _backEdgeArgumentPosition is not (TcoContext loop, int index)
            || !_backEdgeLateCopiedHeadTuples.Contains(tuple))
        {
            return;
        }

        foreach ((int temp, TypeRef type) in duplicates)
        {
            _lateCopiedHeadTupleDuplicates.Add(new LateCopiedHeadTupleDuplicate(loop, index, temp, type));
        }
    }

    private LateCopiedHeadTupleDuplicate[] TakeLateCopiedHeadTupleDuplicates(TcoContext tco)
    {
        LateCopiedHeadTupleDuplicate[] taken = [.. _lateCopiedHeadTupleDuplicates
            .Where(duplicate => ReferenceEquals(duplicate.Loop, tco) && !duplicate.Taken)];
        foreach (LateCopiedHeadTupleDuplicate duplicate in taken)
        {
            duplicate.Taken = true;
        }

        return taken;
    }

    // A cell of a successor the back edge may still copy keeps its head's and its tail's duplicates
    // only until that copy: once the parameter is placed on the reference-counted heap the copy takes a
    // reference of its own to the head and to a reference-counted tail it shares, and the duplicate is
    // released after it like a head tuple's. A reference-counted cell owns the duplicate and keeps it.
    private void RecordLateCopiedCellDuplicates(Expr.Cons cons, int cellTemp, (int Temp, TypeRef Type) head, (int Temp, TypeRef Type) tail)
    {
        RecordLateCopiedCellHeadDuplicate(cons, cellTemp, head.Temp, head.Type);
        if (Environment.GetEnvironmentVariable("GRC_NO_LATECOPIEDCELLTAIL") is null)
        {
            RecordLateCopiedCellHeadDuplicate(cons, cellTemp, tail.Temp, tail.Type);
        }
    }

    // The constructor argument being lowered, for the cells built as a field of the value.
    private Expr? _constructorFieldArgument;

    // The pattern-owner duplicate an arena cons cell took of its head, where the cell is a field of a
    // constructor built at a loop function's result (`Spine(root = root, arguments = argument ::
    // arguments)` over a part of the loop parameter): the return normalizes the result into a
    // reference-counted copy that retains the head itself, and the arena cell releases nothing, so
    // the duplicate goes to an owned slot released behind the result. A reference-counted cell owns
    // its duplicate, and a back edge's successor cell has its duplicates released after the back
    // edge's copy.
    private void KeepLoopResultFieldCellHeadDuplicateOwned(Expr.Cons cons, int cellTemp, int duplicateTemp, TypeRef headType)
    {
        if (duplicateTemp < 0
            || !GeneralRcEnabled
            || Environment.GetEnvironmentVariable("GRC_NO_LOOPRESULTFIELDCELLHEADDUP") is not null
            || _tcoCtx?.InTailPosition != true
            || _backEdgeArgumentPosition is not null
            || _tcoArgumentDestination is not null
            || _constructorFieldArgument is null
            || !ReferenceEquals(StripOrSelf(_constructorFieldArgument), cons)
            || IsRuntimeManagedResultTemp(cellTemp)
            || _inst.FindLast(instruction => instruction is IrInst.Alloc allocation && allocation.Target == cellTemp) is not IrInst.Alloc { RuntimeManaged: false }
            || ContainsUnresolvedLayoutType(Prune(headType), []))
        {
            return;
        }

        int ownedSlot = NewLocal();
        Emit(new IrInst.StoreLocal(ownedSlot, duplicateTemp));
        RegisterGeneralRcOwnedSlot(ownedSlot, Prune(headType));
    }

    private void RecordLateCopiedCellHeadDuplicate(Expr.Cons cons, int cellTemp, int duplicateTemp, TypeRef headType)
    {
        if (duplicateTemp >= 0
            && !IsRuntimeManagedResultTemp(cellTemp)
            && _backEdgeArgumentPosition is (TcoContext loop, int index)
            && (_backEdgeLateCopiedCells.Contains(cons) || _backEdgeRecordFieldCells.Contains(cons)))
        {
            bool recordField = _backEdgeRecordFieldCells.Contains(cons);
            _lateCopiedHeadTupleDuplicates.Add(new LateCopiedHeadTupleDuplicate(loop, index, duplicateTemp, headType) { CellHead = !recordField, RecordFieldCell = recordField });
        }
    }

    // A duplicate is a marker until the loop's pattern owners are placed: it retains only where
    // its owner's root parameter ended up on the reference-counted heap.
    private void SettleLateCopiedHeadTupleDuplicates(TcoContext? tco)
    {
        if (tco is null || _lateCopiedHeadTupleDuplicates.Count == 0)
        {
            return;
        }

        var retaining = new HashSet<int>();
        foreach (IrInst instruction in _inst)
        {
            if (instruction is IrInst.RcDup { RuntimeManaged: true } dup)
            {
                retaining.Add(dup.Target);
            }
        }

        foreach (LateCopiedHeadTupleDuplicate duplicate in _lateCopiedHeadTupleDuplicates)
        {
            if (ReferenceEquals(duplicate.Loop, tco))
            {
                duplicate.Retains = retaining.Contains(duplicate.Temp);
            }
        }

        _lateCopiedHeadTupleDuplicates.RemoveAll(duplicate => ReferenceEquals(duplicate.Loop, tco));
    }

    // After the back edge has copied its successors: a successor whose parameter ended up on the
    // reference-counted heap was copied with references of its own, so the duplicates its arena
    // head tuples took are released.
    private void EmitLateCopiedHeadTupleDuplicateDrops(PendingTcoReset info)
    {
        foreach (LateCopiedHeadTupleDuplicate duplicate in info.LateCopiedHeadTupleDuplicates)
        {
            if (duplicate.Retains
                && (BackEdgeCopiesListSuccessor(info.Tco, duplicate.Index)
                    || (duplicate.CellHead && BackEdgeNormalizesListParameter(info.Tco, duplicate.Index))
                    || (duplicate.RecordFieldCell
                        && BackEdgeNormalizesRecordParameter(info.Tco, duplicate.Index)
                        && !LiteralSuccessorReleasesItsCells(info, duplicate.Index))))
            {
                EmitRuntimeManagedResultDrop(duplicate.Temp, duplicate.Type);
            }
        }
    }

    // A record literal successor the back edge copies inline releases its children after the copy
    // (SuccessorOwnsItsChildren), its field cells' parts among them; only one copied by the type's
    // normalizer leaves them to the duplicates' release.
    private bool LiteralSuccessorReleasesItsCells(PendingTcoReset info, int index)
        => index < info.ArgExpressions.Length
            && info.ArgExpressions[index] is Expr.RecordLit literal
            && info.Tco.ParamTypes.TryGetValue(index, out TypeRef? type)
            && Prune(type) is TypeRef.TNamedType named
            && SuccessorOwnsItsChildren(named, literal);

    private sealed class LateCopiedHeadTupleDuplicate(TcoContext loop, int index, int temp, TypeRef type)
    {
        public TcoContext Loop { get; } = loop;

        public int Index { get; } = index;

        public int Temp { get; } = temp;

        public TypeRef Type { get; } = type;

        public bool Taken { get; set; }

        public bool Retains { get; set; }

        // A cons cell's head or tail rather than a head tuple's element: the cell is copied whenever its
        // parameter is a list on the reference-counted heap.
        public bool CellHead { get; init; }

        // A part of a cons cell written as a record successor's field value: the cell is copied whenever
        // its parameter is a record on the reference-counted heap.
        public bool RecordFieldCell { get; init; }
    }

    // The cons cells a choice argument builds at its arms (`go(match acc with | [] -> [first]
    // | _ -> first :: acc)`), through `if`, `match` and `let` bodies. A successor the back edge
    // copies borrows their parts as it borrows those of a cons written as the argument itself.
    private static void CollectChoiceArmCells(Expr expression, HashSet<Expr> cells)
    {
        switch (expression)
        {
            case Expr.If conditional:
                CollectChoiceArmCell(conditional.Then, cells);
                CollectChoiceArmCell(conditional.Else, cells);
                break;
            case Expr.Match match:
                foreach (MatchCase matchCase in match.Cases)
                {
                    CollectChoiceArmCell(matchCase.Body, cells);
                }

                break;
            case Expr.Let let:
                CollectChoiceArmCell(let.Body, cells);
                break;
        }
    }

    // A successor's own cells: a cons, or a list literal with elements (`[first]`), whose cells the
    // back edge copies like a cons cell.
    private static bool IsCopiedCellShape(Expr expression)
        => expression is Expr.Cons
            || (expression is Expr.ListLit { Elements.Count: > 0 }
                && Environment.GetEnvironmentVariable("GRC_NO_COPIEDLITERALCELL") is null);

    private static void CollectChoiceArmCell(Expr arm, HashSet<Expr> cells)
    {
        if (IsCopiedCellShape(arm))
        {
            cells.Add(arm);
            return;
        }

        CollectChoiceArmCells(arm, cells);
    }

    private bool IsBackEdgeCopiedCell(Expr cons)
        => ReferenceEquals(cons, _backEdgeCopiedCell) || _backEdgeCopiedArmCells.Contains(cons);

    // The parameter slot a tail self-call argument being lowered becomes, for the arena cells it
    // builds (see RetainRuntimeManagedTcoConstructorArguments).
    private (TcoContext Loop, int Slot)? _tcoArgumentDestination;

    private (int Temp, TypeRef Type) LowerTcoArgumentForSlot(TcoContext tco, int index, Expr argument, LoweredValueRequest request)
    {
        (TcoContext Loop, int Slot)? savedDestination = _tcoArgumentDestination;
        HashSet<Expr> savedCallLiterals = _tcoArgumentCallLiterals;
        _tcoArgumentDestination = index < tco.ParamSlots.Count ? (tco, tco.ParamSlots[index]) : null;
        _tcoArgumentCallLiterals = TcoArgumentCallLiterals(argument);
        Expr? outerSuccessorJoin = _arenaSuccessorJoin;
        _arenaSuccessorJoin = index < tco.ParamSlots.Count && !tco.IsRuntimeManagedSlot(tco.ParamSlots[index]) ? SuccessorJoinOf(argument) : null;
        try
        {
            (int Temp, TypeRef Type) lowered = LowerExpr(argument, request).AsPair();
            NoteExitParameterSuccessor(tco, index, argument, lowered.Temp);
            return lowered;
        }
        finally
        {
            _tcoArgumentDestination = savedDestination;
            _tcoArgumentCallLiterals = savedCallLiterals;
            _arenaSuccessorJoin = outerSuccessorJoin;
        }
    }

    // The list literals of a tail self-call argument that are a function call's argument (`keep([f(x)])`,
    // `[f(x)] |> wrap(acc)`) rather than cells of the parameter's new value: the call's result holds
    // references of its own to whatever of the literal it keeps, as a call's outside a loop does, so
    // the literal's fresh head goes to an owned slot like one there. A literal the argument builds
    // into the parameter's value itself (directly, or as a constructor's field) is the parameter's.
    private HashSet<Expr> _tcoArgumentCallLiterals = new(ReferenceEqualityComparer.Instance);

    private HashSet<Expr> TcoArgumentCallLiterals(Expr argument)
    {
        HashSet<Expr> literals = new(ReferenceEqualityComparer.Instance);
        if (Environment.GetEnvironmentVariable("GRC_NO_TCOCALLARGUMENTLITERAL") is null)
        {
            CollectTcoArgumentCallLiterals(argument, insideCall: false, literals);
        }

        return literals;
    }

    private void CollectTcoArgumentCallLiterals(Expr expression, bool insideCall, HashSet<Expr> literals)
    {
        switch (expression)
        {
            case Expr.Lambda:
                return;
            case Expr.Call call:
                List<Expr> arguments = [];
                Expr root = CollectCallArgs(call, arguments);
                bool constructor = root switch
                {
                    Expr.Var rootVar => _constructorSymbols.ContainsKey(rootVar.Name) || char.IsUpper(rootVar.Name[0]),
                    Expr.QualifiedVar qualified => char.IsUpper(qualified.Name[0]),
                    _ => false,
                };
                CollectTcoArgumentCallLiterals(root, insideCall, literals);
                foreach (Expr callArgument in arguments)
                {
                    CollectTcoArgumentCallLiterals(callArgument, insideCall || !constructor, literals);
                }

                return;
            case Expr.ListLit when insideCall:
                literals.Add(expression);
                break;
        }

        foreach (Expr child in EnumerateChildren(expression))
        {
            CollectTcoArgumentCallLiterals(child, insideCall, literals);
        }
    }

    // A tail-call argument that conses one cell, or a chain of cells, onto the loop parameter in its
    // own position: every cell it builds is fresh and the last one takes the parameter over as its tail.
    private bool IsConsChainOverParameter(TcoContext tco, Expr argument, int index)
        => index < tco.ParamSlots.Count
            && GrownConsChainTail(argument) is Expr.Var tail
            && Lookup(tail.Name) is Binding.Local tailLocal
            && tailLocal.Slot == tco.ParamSlots[index];

    // A list accumulator already placed on the reference-counted heap whose successors differ in
    // shape: its back edge copies the successor with references of its own before the iteration's
    // owners are released, so an arena cell built for it borrows its children, and a retain stored
    // in that cell would never be released.
    // A reference-counted loop parameter of a tuple type with an owned element: the back edge copies
    // an arena successor tuple (EmitRuntimeManagedTcoTupleDeepCopy), each owned part retained by the
    // copy, and releases the predecessor with its parts.
    private bool BackEdgeCopiesTupleSuccessor(TcoContext tco, int index)
        => index < tco.ParamSlots.Count
            && tco.IsRuntimeManagedSlot(tco.ParamSlots[index])
            && tco.ParamTypes.TryGetValue(index, out TypeRef? type)
            && Prune(type) is TypeRef.TTuple tuple
            && !tuple.Elements.All(element => CanArenaReset(Prune(element)));

    // A list parameter on the reference-counted heap normalizes an arena successor at the back edge
    // by copying it, every head retained by the copy.
    private bool BackEdgeNormalizesListParameter(TcoContext tco, int index)
        => index < tco.ParamSlots.Count
            && tco.IsRuntimeManagedSlot(tco.ParamSlots[index])
            && tco.ParamTypes.TryGetValue(index, out TypeRef? type)
            && Prune(type) is TypeRef.TList;

    // A record parameter on the reference-counted heap normalizes an arena successor at the back edge
    // by copying it, every child retained or copied by the copy.
    private bool BackEdgeNormalizesRecordParameter(TcoContext tco, int index)
        => index < tco.ParamSlots.Count
            && tco.IsRuntimeManagedSlot(tco.ParamSlots[index])
            && tco.ParamTypes.TryGetValue(index, out TypeRef? type)
            && Prune(type) is TypeRef.TNamedType;

    private bool BackEdgeCopiesListSuccessor(TcoContext tco, int index)
        => Environment.GetEnvironmentVariable("GRC_NO_BORROWEDSUCCESSOR") is null
            && index < tco.ParamSlots.Count
            && tco.IsRuntimeManagedSlot(tco.ParamSlots[index])
            && tco.ParamTypes.TryGetValue(index, out TypeRef? type)
            && Prune(type) is TypeRef.TList list
            && !tco.ParamFacts[tco.ParamSlots[index]].AffineConsList
            && IsGeneralRcAccumulatorList(tco, tco.ParamFacts[tco.ParamSlots[index]], list);

    // A list literal of heap elements written as the successor of a list parameter on the
    // reference-counted heap (`go([(other, [k])])`): the back edge copies its arena cells, and the
    // copy takes a reference of its own to each element, so the cells are copied cells too.
    private bool BackEdgeCopiesLiteralSuccessor(TcoContext tco, int index, Expr argument)
        => Environment.GetEnvironmentVariable("GRC_NO_COPIEDLITERALSUCCESSOR") is null
            && argument is Expr.ListLit { Elements.Count: > 0 }
            && index < tco.ParamSlots.Count
            && BackEdgeNormalizesListParameter(tco, index)
            && !tco.ParamFacts[tco.ParamSlots[index]].AffineConsList
            && tco.ParamTypes.TryGetValue(index, out TypeRef? type)
            && Prune(type) is TypeRef.TList { Element: var element }
            && !CanArenaReset(Prune(element));

    private Dictionary<string, bool> LowerCallTcoAdtChildBindings(IReadOnlyList<Expr> arguments)
    {
        return arguments
            .OfType<Expr.Var>()
            .Where(variable => LookupOwnedValue(variable.Name) is { IsDropped: false } info
                && (info.RuntimeManaged || info.PerceusPatternOwner))
            .GroupBy(variable => variable.Name, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => group.Count() > 1,
                StringComparer.Ordinal);
    }

    private bool LowerCallTcoTryGetAdtArguments(Expr argument, out List<Expr>? constructorArguments)
    {
        constructorArguments = null;
        return AllowsAsyncIndependentRcPlacement
            && AllowsOrdinaryRcPlacement
            && TryDescribeConstructorExpression(argument, out _, out constructorArguments, out _);
    }

    private void LowerCallTcoArmAffineStringArg(TcoContext tco, Expr argument, int index)
    {
        if (index >= tco.ParamNames.Count
            || tco.FixedCursorSlot < 0
            || index >= tco.ParamSlots.Count
            || !tco.ParamFacts[tco.ParamSlots[index]].AffineSelfAppendOnly
            || argument is not Expr.Add)
        {
            return;
        }

        Expr chainLeaf = argument;
        while (chainLeaf is Expr.Add chainAdd)
        {
            chainLeaf = chainAdd.Left;
        }

        if (chainLeaf is Expr.Var affineVar
            && string.Equals(affineVar.Name, tco.ParamNames[index], StringComparison.Ordinal)
            && tco.AffineResvSlots.TryGetValue(tco.ParamSlots[index], out var resvSlots))
        {
            _affineAppendCtx = (tco.ParamNames[index], tco.ParamSlots[index], resvSlots.Start, resvSlots.End);
        }
    }

    // A let only *shadows* an inlinable helper if it rebinds the name to a different value. The
    // top-level definition itself (same lambda we registered) must stay inlinable in its own body.
    private bool PushSequentialLetInlinableShadow(Expr.Let let)
    {
        bool isOwnDefinition = (let.Value is Expr.Lambda defLam
                && _inlinableFunctions.TryGetValue(let.Name, out var reg)
                && ReferenceEquals(reg.Body, GetInnermostBody(defLam)))
            // Stitched stdlib helpers have an alias-wrapped value (a `let`-chain, not a bare lambda),
            // so match the defining let by the value object identity recorded at registration.
            || (_inlinableDefiningValues.TryGetValue(let.Name, out var defValue) && ReferenceEquals(defValue, let.Value));
        return !isOwnDefinition && PushInlinableShadow(let.Name);
    }

    // Lowers a sequential let's bound value, installing the affine-append arming context around it when
    // this let was recognized as a single-use affine accumulator so LowerAdd emits the in-place
    // ConcatStrTip; restores the prior context afterward.
    private (int Temp, TypeRef Type) LowerSequentialLetValueWithAffineArming(
        Expr.Let let,
        LoweredValueRequest request,
        (string Name, int Slot, int ResvStart, int ResvEnd)? affineArm,
        out IReadOnlyList<TraitConstraint> writtenRequirements)
    {
        (string Name, int Slot, int ResvStart, int ResvEnd)? savedAffineCtx = _affineAppendCtx;
        if (affineArm is { } armCtx)
        {
            _affineAppendCtx = armCtx;
        }

        (int Temp, TypeRef Type) value = LowerTraitValidationAwareLetValue(
            let,
            request,
            out writtenRequirements);
        _affineAppendCtx = savedAffineCtx;
        return value;
    }

    // A `let acc2 = acc + rhs in ...` accumulator append is lowered at the let value, before the tail
    // call whose argument is the already-computed `acc2`, so `_affineAppendCtx` is armed here rather
    // than at the tail-call argument. Only a let the move analysis vetted is armed: it proved `acc`
    // AffineSelfAppendOnly through this single-use alias (ComputeAffineSelfAppendOrdinals's
    // AppendAliases handling), which guarantees `acc2` is used exactly once, as the self-call's own
    // argument — the property the in-place reservation relies on. An unvetted `let path = acc + rhs`
    // (a multi-use binding, or one on an exit-only path) keeps the copying path, since the append
    // would otherwise consume an accumulator the loop exit still releases.
    // Returns the arming context to install around the value, or null to leave the copying path.
    private (string Name, int Slot, int ResvStart, int ResvEnd)? TryArmAffineAppendForLetValue(Expr.Let let)
    {
        if (_tcoCtx is not { } tco
            || tco.FixedCursorSlot < 0
            || let.Value is not Expr.Add
            || !IsVettedAffineAppendAliasLet(tco.OwnershipFunction, let))
        {
            return null;
        }

        Expr chainLeaf = let.Value;
        while (chainLeaf is Expr.Add chainAdd)
        {
            chainLeaf = chainAdd.Left;
        }

        if (chainLeaf is not Expr.Var affineVar || Lookup(affineVar.Name) is not Binding.Local leafLocal)
        {
            return null;
        }

        for (int index = 0; index < tco.ParamNames.Count && index < tco.ParamSlots.Count; index++)
        {
            int paramSlot = tco.ParamSlots[index];
            if (paramSlot == leafLocal.Slot
                && string.Equals(affineVar.Name, tco.ParamNames[index], StringComparison.Ordinal)
                && tco.ParamFacts.TryGetValue(paramSlot, out TcoParamStaticFacts? facts)
                && facts.AffineSelfAppendOnly
                && tco.AffineResvSlots.TryGetValue(paramSlot, out var resvSlots))
            {
                return (tco.ParamNames[index], paramSlot, resvSlots.Start, resvSlots.End);
            }
        }

        return null;
    }

    // Gather the AST/scope-dependent facts about each argument NOW (they need the
    // current scope and the raw arg expressions); the TYPE-dependent copy-out decision
    // may have to wait until inference finishes (see LowerCallTcoEmitReset).
    private (bool[] PassThrough, bool[] SingleFreshCons, bool[] FreshListRebuild, bool[] StableAccArg) LowerCallTcoGatherResetFacts(TcoContext tco, List<Expr> collectedArgs, TypeRef[] newArgTypes)
    {
        var passThrough = new bool[newArgTypes.Length];
        var singleFreshCons = new bool[newArgTypes.Length];
        var freshListRebuild = new bool[newArgTypes.Length];
        var stableAccArg = new bool[newArgTypes.Length];
        for (int i = 0; i < newArgTypes.Length; i++)
        {
            // A loop-invariant pass-through arg (the param's own unchanged Var at every tail
            // self-call) still holds the value passed INTO the loop — allocated before entry,
            // hence below even the FIXED loop-entry watermark. It needs no copy-out at all and
            // never endangers (or is endangered by) a reset. This is what lets a loop threading
            // a closure (fasta's randomFasta table), an invariant list, or any other heap value
            // alongside a growing accumulator keep the fixed mark instead of stranding every
            // iteration's accumulator copy below an advancing one. A shadowed earlier occurrence
            // of a duplicate parameter has no live binding in this body, so its synthetic
            // parallel-assignment slot is also reset-safe: no expression can observe it afterwards.
            bool visibleBinding = i < tco.ParamSlots.Count
                && tco.ParamFacts[tco.ParamSlots[i]].HasVisibleBinding;
            passThrough[i] = i < tco.ParamNames.Count
                && i < tco.ParamSlots.Count
                && (!visibleBinding
                    || tco.ParamFacts[tco.ParamSlots[i]].LoopInvariant
                        && collectedArgs[i] is Expr.Var passVar
                        && Lookup(passVar.Name) is Binding.Local passLocal
                        && passLocal.Slot == tco.ParamSlots[i]);

            // The single-cell list copy-outs preserve only the TOP cons cell, assuming the
            // tail already lives below the watermark — which holds only for literally
            // `head :: <loop accumulator param>` (through one level of let-binding).
            var argExpr = TryGetLetBoundValue(collectedArgs[i]) ?? collectedArgs[i];

            singleFreshCons[i] = argExpr is Expr.Cons cons
                && cons.Tail is Expr.Var tailVar
                && Lookup(tailVar.Name) is Binding.Local tailLocal
                && tco.ParamSlots.Contains(tailLocal.Slot);

            // A back-edge DeepAdt clone of a LIST costs O(length) per iteration, so it is
            // licensed only when the list was freshly REBUILT this iteration (see
            // IsArenaSelfContainedListRebuildExpr); a threaded/consumed shape falls back to no reset.
            freshListRebuild[i] = IsArenaSelfContainedListRebuildExpr(argExpr);

            // A fully-reusing specialized accumulator is rewritten in place below the
            // watermark, so it survives a plain reset.
            stableAccArg[i] = i < tco.ParamNames.Count
                && _resetSafeAccumulators.Contains(tco.ParamNames[i])
                && IsStableAccumulatorExpr(
                    collectedArgs[i],
                    name => Lookup(name) is Binding.Local sl && sl.Slot == tco.ParamSlots[i]);
        }

        return (passThrough, singleFreshCons, freshListRebuild, stableAccArg);
    }

    /// <summary>
    /// The value a let-bound name was bound to, or null when the name is not one. A tail call spells
    /// a value built earlier in the iteration by its name, so the structural facts below have to read
    /// the binding, not the spelling. The slot is held by either binding kind — a generalized let
    /// binds a scheme — which is the same pairing <c>IsRecursiveProducerResult</c> resolves.
    /// </summary>
    private Expr? TryGetLetBoundValue(Expr expression)
    {
        if (expression is not Expr.Var variable)
        {
            return null;
        }

        int slot = Lookup(variable.Name) switch
        {
            Binding.Local local => local.Slot,
            Binding.Scheme scheme => scheme.Slot,
            _ => -1,
        };
        return slot >= 0 && _letBindingValues.TryGetValue(slot, out Expr? bound) ? bound : null;
    }

    private void LowerCallTcoEmitReset(
        TcoContext tco,
        List<Expr> collectedArgs,
        int[] newArgTemps,
        TypeRef[] newArgTypes,
        int[] oldRuntimeParamTemps,
        IReadOnlyList<OwnershipInfo> iterationOwnedDrops,
        (bool[] PassThrough, bool[] SingleFreshCons, bool[] FreshListRebuild, bool[] StableAccArg) facts)
    {
        RecordAbstractAccumulatorBackEdge(newArgTypes, facts.PassThrough);
        var resetInfo = new PendingTcoReset(
            tco,
            newArgTemps,
            newArgTypes,
            collectedArgs.ToArray(),
            newArgTemps.Select(IsRuntimeManagedResultTemp).ToArray(),
            collectedArgs.Select(argument => argument is Expr.Var variable
                && Lookup(variable.Name) is Binding.Local local
                && tco.ParamSlots.Contains(local.Slot)).ToArray(),
            facts.PassThrough,
            facts.SingleFreshCons,
            facts.FreshListRebuild,
            tco.ParamSlots.Select(slot => tco.ParamFacts[slot].ConsumedListTail).ToArray(),
            facts.StableAccArg,
            oldRuntimeParamTemps,
            tco.ParamSlots.Select(slot => tco.ParamPlacements[slot].Current).ToArray(),
            tco.ParamSlots.Select(slot => tco.RuntimeManagedParamActiveSlots.GetValueOrDefault(slot, -1)).ToArray(),
            tco.ParamSlots.Select(slot => tco.RuntimeManagedClosureActiveSlots.GetValueOrDefault(slot, -1)).ToArray(),
            iterationOwnedDrops,
            tco.ParamSlots.ToArray(),
            tco.FixedCursorSlot,
            tco.FixedEndSlot,
            tco.ArenaCursorSlot,
            tco.ArenaEndSlot,
            tco.CoroutineLoopReset,
            tco.CompactionSizeSlot,
            Enumerable.Range(0, collectedArgs.Count).Select(k =>
                k < tco.ParamSlots.Count && tco.AffineResvSlots.TryGetValue(tco.ParamSlots[k], out var rp) ? rp.Start : -1).ToArray(),
            Enumerable.Range(0, collectedArgs.Count).Select(k =>
                k < tco.ParamSlots.Count && tco.AffineResvSlots.TryGetValue(tco.ParamSlots[k], out var rq) ? rq.End : -1).ToArray())
        {
            TransferRetainedArgs = newArgTemps.Select(IsTransferRetainedSuccessor).ToArray(),
            TransferDuplicatedChildren = newArgTemps.Select(TransferDuplicatedChildrenOf).ToArray(),
            ConsChainOverParameter = collectedArgs
                .Select((argument, index) => ConsChainsGrowAccumulators
                    && index < tco.ParamSlots.Count
                    && tco.ParamFacts[tco.ParamSlots[index]].AffineConsList
                    && IsConsChainOverParameter(tco, argument, index))
                .ToArray(),
            TransferredRootDrops = [.. _transferredRootDrops],
            LateCopiedHeadTupleDuplicates = TakeLateCopiedHeadTupleDuplicates(tco),
        };

        // Every reset is resolved after the complete lambda body has been lowered. A later sibling
        // branch can promote additional parameters to runtime RC; emitting an earlier branch here
        // would freeze an incomplete ownership set and let arena pointers escape across its reset.
        _transferredRootDrops.Clear();
        int pendingId = _nextTcoResetId++;
        _pendingTcoResets[pendingId] = resetInfo;
        RecordGeneralRcBackEdgeSlots(pendingId, tco, collectedArgs, newArgTemps);
        Emit(new IrInst.TcoResetPending(
            pendingId,
            PendingTcoResetUsedTemps(resetInfo),
            PendingTcoResetReadLocalSlots(resetInfo)));
    }

    private static int[] PendingTcoResetUsedTemps(PendingTcoReset info)
        => [.. info.ArgTemps, .. info.OldRuntimeParamTemps, .. info.TransferredRootDrops.Select(drop => drop.Temp),
            .. info.LateCopiedHeadTupleDuplicates.Select(duplicate => duplicate.Temp)];

    private static int[] PendingTcoResetReadLocalSlots(PendingTcoReset info)
    {
        var slots = new HashSet<int>();
        AddPendingTcoResetSlots(slots, info.ParamSlots);
        AddPendingTcoResetSlots(slots, info.RuntimeManagedParamActiveSlots);
        AddPendingTcoResetSlots(slots, info.RuntimeManagedClosureActiveSlots);
        AddPendingTcoResetSlots(slots, info.IterationOwnedDrops.Select(owned => owned.Slot));
        AddPendingTcoResetSlots(slots, info.IterationOwnedDrops.Select(owned => owned.ExcludedDropFieldsTransferFlagSlot));
        AddPendingTcoResetSlots(slots, info.ArgResvStartSlots);
        AddPendingTcoResetSlots(slots, info.ArgResvEndSlots);
        AddPendingTcoResetSlots(slots,
            [info.FixedCursorSlot, info.FixedEndSlot, info.ArenaCursorSlot, info.ArenaEndSlot, info.CompactionSizeSlot]);
        return [.. slots];
    }

    private static void AddPendingTcoResetSlots(HashSet<int> destination, IEnumerable<int> slots)
    {
        foreach (int slot in slots)
        {
            if (slot >= 0)
            {
                destination.Add(slot);
            }
        }
    }

    // Async-loop helper call site: the helper's closure returns a transparent coroutine task, so
    // a saturated call awaits it implicitly and yields the helper body's own type — source-level
    // transparency for `let recursive` loops with awaits. (Self tail calls were already taken by
    // the TCO branch above and restart the coroutine in place.)
    // A helper passed as a value exposes its source-level curried function. Its last
    // application obtains the raw result through the same saturated call as a direct use.
    private (int, TypeRef) LowerCoroutineHelperReference(Expr.Var helper, int arity, LoweredValueRequest request)
    {
        Expr expression = helper;
        for (int index = 0; index < arity; index++)
        {
            expression = new Expr.Call(expression, new Expr.Var($"$coroutineArg{index}"));
        }
        for (int index = arity - 1; index >= 0; index--)
        {
            expression = new Expr.Lambda($"$coroutineArg{index}", expression);
        }
        AstSpans.Set(expression, GetSpan(helper));
        return LowerLambda((Expr.Lambda)expression, request: request);
    }

    private (int, TypeRef)? TryLowerCoroutineHelperCall(Expr.Call call, Expr root, List<Expr> arguments, LoweredValueRequest request)
    {
        if (root is not Expr.Var helper || Lookup(helper.Name) is not { CoroutineHelperArity: > 0 } binding)
        {
            return null;
        }
        if (arguments.Count != binding.CoroutineHelperArity)
        {
            return LowerCallGeneral(call, helper, arguments, request);
        }
        (int taskTemp, TypeRef taskType) = LowerCallGeneral(
            call, helper, arguments, LoweredValueRequest.None, physicalHelper: helper);
        _usesAsync = true;
        int resultTemp = NewTemp();
        Emit(_inCoroutineBody
            ? new IrInst.AwaitTask(resultTemp, taskTemp)
            : new IrInst.RunTask(resultTemp, taskTemp));
        TypeRef successType = Prune(taskType) is TypeRef.TNamedType { TypeArgs.Count: 2 } task
            ? task.TypeArgs[1]
            : NewTypeVar();
        return (resultTemp, successType);
    }

    private (int, TypeRef) LowerCallIntrinsic(
        Expr rootExpr,
        Binding.Intrinsic intrinsic,
        List<Expr> collectedArgs,
        LoweredValueRequest request)
    {
        int expectedArity = GetIntrinsicArity(intrinsic.Kind);
        if (collectedArgs.Count != expectedArity)
        {
            return ReportArityMismatch(rootExpr, expectedArity, collectedArgs.Count);
        }

        if (AmbientCapabilityForIntrinsic(intrinsic.Kind) is { } ambientCapability)
        {
            RequireBuiltinCapability(ambientCapability, GetSpan(rootExpr));
        }

        // The dispatch is split into ordered groups; each group falls through (null) to the next.
        return LowerCallIntrinsicIoText(intrinsic.Kind, collectedArgs, request)
            ?? LowerCallIntrinsicNetBytes(intrinsic.Kind, collectedArgs, request)
            ?? LowerCallIntrinsicMathProcess(intrinsic.Kind, collectedArgs)
            ?? throw new NotSupportedException($"Unknown intrinsic: {intrinsic.Kind}");
    }

    private static string? AmbientCapabilityForIntrinsic(IntrinsicKind kind) => kind switch
    {
        IntrinsicKind.Print or IntrinsicKind.Panic or IntrinsicKind.Write or IntrinsicKind.WriteBytes
            or IntrinsicKind.WriteLine or IntrinsicKind.WriteError or IntrinsicKind.WriteErrorLine
            or IntrinsicKind.WriteBuffered or IntrinsicKind.WriteBufferedLine
            or IntrinsicKind.FlushStdout or IntrinsicKind.ReadLine or IntrinsicKind.ReadExact
            or IntrinsicKind.ConsoleEnableRaw or IntrinsicKind.ConsoleRestore or IntrinsicKind.ConsolePoll
            => ConsoleIoCapabilityName,
        IntrinsicKind.FileReadText or IntrinsicKind.FileReadAllBytes or IntrinsicKind.FileMmap
            or IntrinsicKind.FileExists or IntrinsicKind.FileOpen => FileReadCapabilityName,
        IntrinsicKind.FileWriteText or IntrinsicKind.FileWriteBytes or IntrinsicKind.FileReplace or IntrinsicKind.FileMakeExecutable
            or IntrinsicKind.DirectoryCreateAll or IntrinsicKind.DirectoryRemoveTree => FileWriteCapabilityName,
        IntrinsicKind.DirectoryEntries => FileReadCapabilityName,
        IntrinsicKind.EnvironmentCurrentDirectory or IntrinsicKind.EnvironmentExecutableDirectory
            or IntrinsicKind.EnvironmentTemporaryDirectory or IntrinsicKind.EnvironmentCacheDirectory
            or IntrinsicKind.EnvironmentGet => EnvironmentReadCapabilityName,
        IntrinsicKind.SpawnProcess => ProcessSpawnCapabilityName,
        IntrinsicKind.Exit => ProcessExitCapabilityName,
        IntrinsicKind.ConsoleMonotonicMillis => TimeReadCapabilityName,
        IntrinsicKind.FfiCopyBytes => UnsafeFfiCapabilityName,
        _ => null,
    };

    private (int, TypeRef)? LowerCallIntrinsicIoText(
        IntrinsicKind kind,
        List<Expr> collectedArgs,
        LoweredValueRequest request) => kind switch
        {
            IntrinsicKind.Print => LowerPrint(collectedArgs[0]),
            IntrinsicKind.Write => LowerWrite(collectedArgs[0], appendNewline: false),
            IntrinsicKind.WriteBytes => LowerWriteBytes(collectedArgs[0]),
            IntrinsicKind.WriteLine => LowerWrite(collectedArgs[0], appendNewline: true),
            IntrinsicKind.WriteBuffered => LowerBufferedWrite(collectedArgs[0], appendNewline: false),
            IntrinsicKind.WriteBufferedLine => LowerBufferedWrite(collectedArgs[0], appendNewline: true),
            IntrinsicKind.FlushStdout => LowerFlushStdout(collectedArgs[0]),
            IntrinsicKind.ReadLine => LowerReadLine(collectedArgs[0]),
            IntrinsicKind.FileReadText => LowerFileReadText(collectedArgs[0]),
            IntrinsicKind.FileReadAllBytes => LowerFileReadAllBytes(collectedArgs[0]),
            IntrinsicKind.FileMmap => LowerFileMmap(collectedArgs[0]),
            IntrinsicKind.FileOpen => LowerFileOpen(collectedArgs[0]),
            IntrinsicKind.FileReadChunk => LowerFileReadChunk(collectedArgs[0], collectedArgs[1]),
            IntrinsicKind.FileReadLine => LowerFileReadLine(collectedArgs[0]),
            IntrinsicKind.FileClose => LowerFileClose(collectedArgs[0]),
            IntrinsicKind.InternalDeepCopy => LowerInternalDeepCopy(collectedArgs[0]),
            IntrinsicKind.ParallelBoth => LowerParallelBoth(collectedArgs[0], collectedArgs[1]),
            IntrinsicKind.ParallelWithWorkers => LowerParallelWithWorkers(collectedArgs[0], collectedArgs[1]),
            IntrinsicKind.FileWriteText => LowerFileWriteText(collectedArgs[0], collectedArgs[1]),
            IntrinsicKind.FileExists => LowerFileExists(collectedArgs[0]),
            IntrinsicKind.FileReplace => LowerFileReplace(collectedArgs[0], collectedArgs[1]),
            IntrinsicKind.FileMakeExecutable => LowerFileMakeExecutable(collectedArgs[0]),
            IntrinsicKind.EnvironmentCurrentDirectory => LowerEnvironmentDirectory(collectedArgs[0], EnvironmentDirectoryKind.Current),
            IntrinsicKind.EnvironmentExecutableDirectory => LowerEnvironmentDirectory(collectedArgs[0], EnvironmentDirectoryKind.Executable),
            IntrinsicKind.EnvironmentTemporaryDirectory => LowerEnvironmentDirectory(collectedArgs[0], EnvironmentDirectoryKind.Temporary),
            IntrinsicKind.EnvironmentCacheDirectory => LowerEnvironmentDirectory(collectedArgs[0], EnvironmentDirectoryKind.Cache),
            IntrinsicKind.EnvironmentGet => LowerEnvironmentGet(collectedArgs[0]),
            IntrinsicKind.TextUncons => LowerTextUncons(collectedArgs[0], request),
            IntrinsicKind.TextUnconsText => LowerTextUnconsText(collectedArgs[0], request),
            IntrinsicKind.RuneToText => LowerRuneToText(collectedArgs[0], request),
            IntrinsicKind.RuneToInt => LowerRuneToInt(collectedArgs[0]),
            IntrinsicKind.RuneFromInt => LowerRuneFromInt(collectedArgs[0], request),
            IntrinsicKind.RuneIsAsciiLetter or IntrinsicKind.RuneIsAsciiDigit or IntrinsicKind.RuneIsAsciiWhiteSpace
                => LowerRunePredicate(collectedArgs[0], kind),
            IntrinsicKind.RegexCompile => LowerRegexCompile(collectedArgs[0]),
            IntrinsicKind.RegexCompileError => LowerRegexCompileError(collectedArgs[0]),
            IntrinsicKind.RegexFind => LowerRegexFind(collectedArgs[0], collectedArgs[1], collectedArgs[2]),
            IntrinsicKind.RegexCaptures => LowerRegexCaptures(collectedArgs[0], collectedArgs[1], collectedArgs[2]),
            IntrinsicKind.RegexSubstitute => LowerRegexSubstitute(collectedArgs[0], collectedArgs[1], collectedArgs[2]),
            IntrinsicKind.TextParseInt => LowerTextParseInt(collectedArgs[0], request),
            IntrinsicKind.TextFromInt => LowerTextFromInt(collectedArgs[0], request),
            IntrinsicKind.TextFromFloat => LowerTextFromFloat(collectedArgs[0], request),
            IntrinsicKind.TextFormatFloat => LowerTextFormatFloat(collectedArgs[0], collectedArgs[1], request),
            IntrinsicKind.BigIntFromInt => LowerBigIntFromInt(collectedArgs[0], request),
            IntrinsicKind.BigIntToString => LowerBigIntToString(collectedArgs[0], request),
            IntrinsicKind.BigIntToInt => LowerBigIntToInt(collectedArgs[0], request),
            IntrinsicKind.BigIntFromString => LowerBigIntFromString(collectedArgs[0], request),
            IntrinsicKind.BigIntAdd => LowerBigIntBinary(collectedArgs[0], collectedArgs[1], "add", "Ashes.Number.BigInt.add()", false, request),
            IntrinsicKind.BigIntSub => LowerBigIntBinary(collectedArgs[0], collectedArgs[1], "sub", "Ashes.Number.BigInt.sub()", false, request),
            IntrinsicKind.BigIntMul => LowerBigIntBinary(collectedArgs[0], collectedArgs[1], "mul", "Ashes.Number.BigInt.mul()", false, request),
            IntrinsicKind.BigIntDiv => LowerBigIntBinary(collectedArgs[0], collectedArgs[1], "div", "Ashes.Number.BigInt.div()", false, request),
            IntrinsicKind.BigIntMod => LowerBigIntBinary(collectedArgs[0], collectedArgs[1], "mod", "Ashes.Number.BigInt.mod()", false, request),
            IntrinsicKind.BigIntCompare => LowerBigIntBinary(collectedArgs[0], collectedArgs[1], "cmp", "Ashes.Number.BigInt.compare()", true),
            IntrinsicKind.TextToHex => LowerTextToHex(collectedArgs[0], request),
            IntrinsicKind.TextAsciiUpper => LowerTextAsciiCase(collectedArgs[0], upper: true, request),
            IntrinsicKind.TextAsciiLower => LowerTextAsciiCase(collectedArgs[0], upper: false, request),
            _ => LowerIntrinsicIoFallback(collectedArgs[0], kind),
        };

    private (int, TypeRef)? LowerIntrinsicIoFallback(Expr argument, IntrinsicKind kind)
        => kind switch
        {
            IntrinsicKind.WriteError => LowerWriteError(argument, appendNewline: false),
            IntrinsicKind.WriteErrorLine => LowerWriteError(argument, appendNewline: true),
            IntrinsicKind.Exit => LowerExitProcess(argument),
            IntrinsicKind.DirectoryEntries or IntrinsicKind.DirectoryCreateAll or IntrinsicKind.DirectoryRemoveTree
                => LowerDirectoryOperation(argument, kind),
            _ => null,
        };

    private (int, TypeRef)? LowerCallIntrinsicNetBytes(
        IntrinsicKind kind,
        List<Expr> collectedArgs,
        LoweredValueRequest request) => kind switch
        {
            IntrinsicKind.HttpGet => LowerHttpGet(collectedArgs[0]),
            IntrinsicKind.HttpPost => LowerHttpPost(collectedArgs[0], collectedArgs[1]),
            IntrinsicKind.NetTcpConnect => LowerNetTcpConnect(collectedArgs[0], collectedArgs[1]),
            IntrinsicKind.NetTcpSend => LowerNetTcpSend(collectedArgs[0], collectedArgs[1]),
            IntrinsicKind.NetTcpReceive => LowerNetTcpReceive(collectedArgs[0], collectedArgs[1]),
            IntrinsicKind.NetTcpClose => LowerNetTcpClose(collectedArgs[0]),
            IntrinsicKind.NetTcpListen => LowerNetTcpListen(collectedArgs[0]),
            IntrinsicKind.NetForkWorkers => LowerNetForkWorkers(collectedArgs[0], collectedArgs[1]),
            IntrinsicKind.NetSetDrainTimeout => LowerNetSetDrainTimeout(collectedArgs[0]),
            IntrinsicKind.NetTcpAccept => LowerNetTcpAccept(collectedArgs[0]),
            IntrinsicKind.NetTlsConnect => LowerNetTlsConnect(collectedArgs[0], collectedArgs[1]),
            IntrinsicKind.NetTlsSend => LowerNetTlsSend(collectedArgs[0], collectedArgs[1]),
            IntrinsicKind.NetTlsReceive => LowerNetTlsReceive(collectedArgs[0], collectedArgs[1]),
            IntrinsicKind.NetTlsClose => LowerNetTlsClose(collectedArgs[0]),
            IntrinsicKind.NetTlsServerHandshake => LowerNetTlsServerHandshake(collectedArgs[0], collectedArgs[1], collectedArgs[2]),
            IntrinsicKind.Panic => LowerPanic(collectedArgs[0]),
            IntrinsicKind.AsyncRun => LowerAsyncRun(collectedArgs[0]),
            IntrinsicKind.AsyncTask => LowerAsyncTask(collectedArgs[0]),
            IntrinsicKind.AsyncFromResult => LowerAsyncFromResult(collectedArgs[0]),
            IntrinsicKind.AsyncSleep => LowerAsyncSleep(collectedArgs[0]),
            IntrinsicKind.AsyncSpawn => LowerAsyncSpawn(collectedArgs[0]),
            IntrinsicKind.AsyncAll => LowerAsyncAll(collectedArgs[0]),
            IntrinsicKind.AsyncRace => LowerAsyncRace(collectedArgs[0]),
            IntrinsicKind.AsyncScope => LowerAsyncScope(collectedArgs[0]),
            IntrinsicKind.AsyncFork => LowerAsyncFork(collectedArgs[0]),
            IntrinsicKind.AsyncJoin => LowerAsyncJoin(collectedArgs[0]),
            IntrinsicKind.BytesEmpty => LowerBytesEmpty(collectedArgs[0], request),
            IntrinsicKind.FfiCopyBytes => LowerFfiCopyBytes(collectedArgs[0], collectedArgs[1]),
            IntrinsicKind.BytesSingleton => LowerBytesSingleton(collectedArgs[0], request),
            IntrinsicKind.BytesLength => LowerBytesLength(collectedArgs[0]),
            IntrinsicKind.BytesGet => LowerBytesGet(collectedArgs[0], collectedArgs[1]),
            IntrinsicKind.BytesIndexOf => LowerBytesIndexOf(collectedArgs[0], collectedArgs[1], collectedArgs[2]),
            IntrinsicKind.BytesCompare => LowerBytesCompare(collectedArgs[0], collectedArgs[1]),
            IntrinsicKind.BytesScanHash => LowerBytesScanHash(collectedArgs[0], collectedArgs[1], collectedArgs[2]),
            IntrinsicKind.BytesSubText => LowerBytesSubText(collectedArgs[0], collectedArgs[1], collectedArgs[2], request),
            IntrinsicKind.BytesSubView => LowerBytesSubView(collectedArgs[0], collectedArgs[1], collectedArgs[2]),
            IntrinsicKind.BytesAppend => LowerBytesAppend(collectedArgs[0], collectedArgs[1], request),
            IntrinsicKind.BytesAppendByte => LowerBytesAppendByte(collectedArgs[0], collectedArgs[1], request),
            IntrinsicKind.BytesAllocate => LowerBytesAllocate(collectedArgs[0]),
            IntrinsicKind.BytesCopyRange => LowerBytesCopyRange(collectedArgs[0], collectedArgs[1], collectedArgs[2], collectedArgs[3], collectedArgs[4]),
            IntrinsicKind.BytesSet => LowerBytesSet(collectedArgs[0], collectedArgs[1], collectedArgs[2]),
            IntrinsicKind.BytesSetU16Le => LowerBytesSetU16Le(collectedArgs[0], collectedArgs[1], collectedArgs[2]),
            IntrinsicKind.BytesSetU32Le => LowerBytesSetU32Le(collectedArgs[0], collectedArgs[1], collectedArgs[2]),
            IntrinsicKind.BytesSetU64Le => LowerBytesSetU64Le(collectedArgs[0], collectedArgs[1], collectedArgs[2]),
            IntrinsicKind.BytesFromList => LowerBytesFromList(collectedArgs[0], request),
            IntrinsicKind.BytesFromText => LowerBytesFromText(collectedArgs[0]),
            IntrinsicKind.BytesHash => LowerBytesHash(collectedArgs[0]),
            IntrinsicKind.BytesU16Le => LowerBytesU16Le(collectedArgs[0], request),
            IntrinsicKind.BytesU32Le => LowerBytesU32Le(collectedArgs[0], request),
            IntrinsicKind.BytesU64Le => LowerBytesU64Le(collectedArgs[0], request),
            IntrinsicKind.BytesGetU16Le => LowerBytesGetU16Le(collectedArgs[0], collectedArgs[1]),
            IntrinsicKind.BytesGetU32Le => LowerBytesGetU32Le(collectedArgs[0], collectedArgs[1]),
            IntrinsicKind.BytesGetU64Le => LowerBytesGetU64Le(collectedArgs[0], collectedArgs[1]),
            _ => null,
        };

    private (int, TypeRef)? LowerCallIntrinsicMathProcess(IntrinsicKind kind, List<Expr> collectedArgs) => kind switch
    {
        IntrinsicKind.UIntToInt => LowerUIntToInt(collectedArgs[0]),
        IntrinsicKind.UIntFromInt => LowerUIntFromInt(collectedArgs[0]),
        IntrinsicKind.UIntFromInt64 => LowerUIntFromInt64(collectedArgs[0]),
        IntrinsicKind.MathToFloat => LowerMathToFloat(collectedArgs[0]),
        IntrinsicKind.MathSqrt => LowerMathFloatUnary(collectedArgs[0], "Ashes.Number.Math.sqrt", "llvm.sqrt.f64"),
        IntrinsicKind.MathFloor => LowerMathFloatUnary(collectedArgs[0], "Ashes.Number.Math.floor", "llvm.floor.f64"),
        IntrinsicKind.MathCeil => LowerMathFloatUnary(collectedArgs[0], "Ashes.Number.Math.ceil", "llvm.ceil.f64"),
        IntrinsicKind.MathRound => LowerMathFloatUnary(collectedArgs[0], "Ashes.Number.Math.round", "llvm.round.f64"),
        IntrinsicKind.MathTrunc => LowerMathFloatUnary(collectedArgs[0], "Ashes.Number.Math.trunc", "llvm.trunc.f64"),
        IntrinsicKind.MathFloorToInt => LowerMathFloatToInt(collectedArgs[0], "Ashes.Number.Math.floorToInt", "llvm.floor.f64"),
        IntrinsicKind.MathRoundToInt => LowerMathFloatToInt(collectedArgs[0], "Ashes.Number.Math.roundToInt", "llvm.round.f64"),
        IntrinsicKind.MathTruncToInt => LowerMathFloatToInt(collectedArgs[0], "Ashes.Number.Math.truncToInt", null),
        IntrinsicKind k when LibmIntrinsics.ContainsKey(k) => LowerLibm(k, collectedArgs),
        IntrinsicKind.FileWriteBytes => LowerFileWriteBytes(collectedArgs[0], collectedArgs[1]),
        IntrinsicKind.ReadExact => LowerReadExact(collectedArgs[0]),
        IntrinsicKind.ConsoleEnableRaw => LowerConsoleEnableRaw(collectedArgs[0]),
        IntrinsicKind.ConsoleRestore => LowerConsoleRestore(collectedArgs[0]),
        IntrinsicKind.ConsolePoll => LowerConsolePoll(collectedArgs[0]),
        IntrinsicKind.ConsoleMonotonicMillis => LowerConsoleMonotonicMillis(collectedArgs[0]),
        IntrinsicKind.TextByteLength => LowerTextByteLength(collectedArgs[0]),
        IntrinsicKind.SpawnProcess => LowerSpawnProcess(collectedArgs[0], collectedArgs[1]),
        IntrinsicKind.ProcessWriteStdin => LowerProcessWriteStdin(collectedArgs[0], collectedArgs[1]),
        IntrinsicKind.ProcessReadStdoutLine => LowerProcessReadStdoutLine(collectedArgs[0]),
        IntrinsicKind.ProcessReadStderrLine => LowerProcessReadStderrLine(collectedArgs[0]),
        IntrinsicKind.ProcessWaitForExit => LowerProcessWaitForExit(collectedArgs[0]),
        IntrinsicKind.ProcessKill => LowerProcessKill(collectedArgs[0]),
        _ => null,
    };

    private (int, TypeRef)? LowerCallQualifiedBuiltin(
        Expr rootExpr,
        Expr.QualifiedVar qv,
        List<Expr> collectedArgs,
        LoweredValueRequest request)
    {
        var resolvedModule = ResolveModuleAlias(qv.Module);
        if (!BuiltinRegistry.TryGetModule(resolvedModule, out var builtinModule)
            || !builtinModule.Members.TryGetValue(qv.Name, out var builtinMember))
        {
            return null;
        }

        if (!builtinMember.IsCallable)
        {
            ReportDiagnostic(GetSpan(qv), $"'{resolvedModule}.{qv.Name}' is not callable.");
            return ReturnNeverWithDummyTemp();
        }

        if (collectedArgs.Count != builtinMember.Arity)
        {
            return ReportArityMismatch(rootExpr, builtinMember.Arity, collectedArgs.Count);
        }

        TypeRef functionType = ResolveBuiltinModuleMember(builtinModule, qv.Name).Item2;
        RecordHoverType(
            GetSpan(qv),
            $"{resolvedModule}.{qv.Name}",
            functionType);

        if (AmbientCapabilityForBuiltin(builtinMember.Kind) is { } ambientCapability)
        {
            RequireBuiltinCapability(ambientCapability, GetSpan(rootExpr));
        }

        // The dispatch is split into ordered groups; each group falls through (null) to the next.
        return LowerCallBuiltinIoText(builtinMember.Kind, collectedArgs, request)
            ?? LowerCallBuiltinNetBytes(builtinMember.Kind, collectedArgs, request)
            ?? LowerCallBuiltinMathProcess(builtinMember.Kind, collectedArgs)
            ?? StdMemberNotFound(resolvedModule, qv.Name);
    }

    private static string? AmbientCapabilityForBuiltin(BuiltinRegistry.BuiltinValueKind kind) => kind switch
    {
        BuiltinRegistry.BuiltinValueKind.Print or BuiltinRegistry.BuiltinValueKind.Panic
            or BuiltinRegistry.BuiltinValueKind.Write or BuiltinRegistry.BuiltinValueKind.IoWriteBytes
            or BuiltinRegistry.BuiltinValueKind.WriteLine or BuiltinRegistry.BuiltinValueKind.WriteError
            or BuiltinRegistry.BuiltinValueKind.WriteErrorLine or BuiltinRegistry.BuiltinValueKind.WriteBuffered
            or BuiltinRegistry.BuiltinValueKind.WriteBufferedLine or BuiltinRegistry.BuiltinValueKind.FlushStdout
            or BuiltinRegistry.BuiltinValueKind.ReadLine
            or BuiltinRegistry.BuiltinValueKind.IoReadExact
            or BuiltinRegistry.BuiltinValueKind.ConsoleEnableRaw
            or BuiltinRegistry.BuiltinValueKind.ConsoleRestore
            or BuiltinRegistry.BuiltinValueKind.ConsolePoll => ConsoleIoCapabilityName,
        BuiltinRegistry.BuiltinValueKind.FileReadText
            or BuiltinRegistry.BuiltinValueKind.FileReadAllBytes
            or BuiltinRegistry.BuiltinValueKind.FileMmap
            or BuiltinRegistry.BuiltinValueKind.FileExists
            or BuiltinRegistry.BuiltinValueKind.FileOpen => FileReadCapabilityName,
        BuiltinRegistry.BuiltinValueKind.FileWriteText
            or BuiltinRegistry.BuiltinValueKind.FileWriteBytes
            or BuiltinRegistry.BuiltinValueKind.FileReplace
            or BuiltinRegistry.BuiltinValueKind.FileMakeExecutable
            or BuiltinRegistry.BuiltinValueKind.DirectoryCreateAll
            or BuiltinRegistry.BuiltinValueKind.DirectoryRemoveTree => FileWriteCapabilityName,
        BuiltinRegistry.BuiltinValueKind.DirectoryEntries => FileReadCapabilityName,
        BuiltinRegistry.BuiltinValueKind.EnvironmentCurrentDirectory
            or BuiltinRegistry.BuiltinValueKind.EnvironmentExecutableDirectory
            or BuiltinRegistry.BuiltinValueKind.EnvironmentTemporaryDirectory
            or BuiltinRegistry.BuiltinValueKind.EnvironmentCacheDirectory
            or BuiltinRegistry.BuiltinValueKind.EnvironmentGet => EnvironmentReadCapabilityName,
        BuiltinRegistry.BuiltinValueKind.SpawnProcess => ProcessSpawnCapabilityName,
        BuiltinRegistry.BuiltinValueKind.Exit => ProcessExitCapabilityName,
        BuiltinRegistry.BuiltinValueKind.ConsoleMonotonicMillis => TimeReadCapabilityName,
        BuiltinRegistry.BuiltinValueKind.FfiCopyBytes => UnsafeFfiCapabilityName,
        _ => null,
    };

    private (int, TypeRef)? LowerCallBuiltinIoText(
        BuiltinRegistry.BuiltinValueKind kind,
        List<Expr> collectedArgs,
        LoweredValueRequest request) => kind switch
        {
            BuiltinRegistry.BuiltinValueKind.Print => LowerPrint(collectedArgs[0]),
            BuiltinRegistry.BuiltinValueKind.Panic => LowerPanic(collectedArgs[0]),
            BuiltinRegistry.BuiltinValueKind.Write => LowerWrite(collectedArgs[0], appendNewline: false),
            BuiltinRegistry.BuiltinValueKind.IoWriteBytes => LowerWriteBytes(collectedArgs[0]),
            BuiltinRegistry.BuiltinValueKind.WriteLine => LowerWrite(collectedArgs[0], appendNewline: true),
            BuiltinRegistry.BuiltinValueKind.WriteBuffered => LowerBufferedWrite(collectedArgs[0], appendNewline: false),
            BuiltinRegistry.BuiltinValueKind.WriteBufferedLine => LowerBufferedWrite(collectedArgs[0], appendNewline: true),
            BuiltinRegistry.BuiltinValueKind.FlushStdout => LowerFlushStdout(collectedArgs[0]),
            BuiltinRegistry.BuiltinValueKind.ReadLine => LowerReadLine(collectedArgs[0]),
            BuiltinRegistry.BuiltinValueKind.FileReadText => LowerFileReadText(collectedArgs[0]),
            BuiltinRegistry.BuiltinValueKind.FileReadAllBytes => LowerFileReadAllBytes(collectedArgs[0]),
            BuiltinRegistry.BuiltinValueKind.FileMmap => LowerFileMmap(collectedArgs[0]),
            BuiltinRegistry.BuiltinValueKind.FileOpen => LowerFileOpen(collectedArgs[0]),
            BuiltinRegistry.BuiltinValueKind.FileReadChunk => LowerFileReadChunk(collectedArgs[0], collectedArgs[1]),
            BuiltinRegistry.BuiltinValueKind.FileReadLine => LowerFileReadLine(collectedArgs[0]),
            BuiltinRegistry.BuiltinValueKind.FileClose => LowerFileClose(collectedArgs[0]),
            BuiltinRegistry.BuiltinValueKind.InternalDeepCopy => LowerInternalDeepCopy(collectedArgs[0]),
            BuiltinRegistry.BuiltinValueKind.ParallelBoth => LowerParallelBoth(collectedArgs[0], collectedArgs[1]),
            BuiltinRegistry.BuiltinValueKind.ParallelWithWorkers => LowerParallelWithWorkers(collectedArgs[0], collectedArgs[1]),
            BuiltinRegistry.BuiltinValueKind.FileWriteText => LowerFileWriteText(collectedArgs[0], collectedArgs[1]),
            BuiltinRegistry.BuiltinValueKind.FileExists => LowerFileExists(collectedArgs[0]),
            BuiltinRegistry.BuiltinValueKind.FileReplace => LowerFileReplace(collectedArgs[0], collectedArgs[1]),
            BuiltinRegistry.BuiltinValueKind.FileMakeExecutable => LowerFileMakeExecutable(collectedArgs[0]),
            BuiltinRegistry.BuiltinValueKind.EnvironmentGet => LowerEnvironmentGet(collectedArgs[0]),
            BuiltinRegistry.BuiltinValueKind.TextUncons => LowerTextUncons(collectedArgs[0], request),
            BuiltinRegistry.BuiltinValueKind.TextUnconsText => LowerTextUnconsText(collectedArgs[0], request),
            BuiltinRegistry.BuiltinValueKind.RuneToText => LowerRuneToText(collectedArgs[0], request),
            BuiltinRegistry.BuiltinValueKind.RuneToInt => LowerRuneToInt(collectedArgs[0]),
            BuiltinRegistry.BuiltinValueKind.RuneFromInt => LowerRuneFromInt(collectedArgs[0], request),
            BuiltinRegistry.BuiltinValueKind.RuneIsAsciiLetter => LowerRunePredicate(collectedArgs[0], IntrinsicKind.RuneIsAsciiLetter),
            BuiltinRegistry.BuiltinValueKind.RuneIsAsciiDigit => LowerRunePredicate(collectedArgs[0], IntrinsicKind.RuneIsAsciiDigit),
            BuiltinRegistry.BuiltinValueKind.RuneIsAsciiWhiteSpace => LowerRunePredicate(collectedArgs[0], IntrinsicKind.RuneIsAsciiWhiteSpace),
            BuiltinRegistry.BuiltinValueKind.RegexCompile => LowerRegexCompile(collectedArgs[0]),
            BuiltinRegistry.BuiltinValueKind.RegexCompileError => LowerRegexCompileError(collectedArgs[0]),
            BuiltinRegistry.BuiltinValueKind.RegexFind => LowerRegexFind(collectedArgs[0], collectedArgs[1], collectedArgs[2]),
            BuiltinRegistry.BuiltinValueKind.RegexCaptures => LowerRegexCaptures(collectedArgs[0], collectedArgs[1], collectedArgs[2]),
            BuiltinRegistry.BuiltinValueKind.RegexSubstitute => LowerRegexSubstitute(collectedArgs[0], collectedArgs[1], collectedArgs[2]),
            BuiltinRegistry.BuiltinValueKind.TextParseInt => LowerTextParseInt(collectedArgs[0], request),
            BuiltinRegistry.BuiltinValueKind.TextFromInt => LowerTextFromInt(collectedArgs[0], request),
            BuiltinRegistry.BuiltinValueKind.TextFromFloat => LowerTextFromFloat(collectedArgs[0], request),
            BuiltinRegistry.BuiltinValueKind.TextFormatFloat => LowerTextFormatFloat(collectedArgs[0], collectedArgs[1], request),
            BuiltinRegistry.BuiltinValueKind.BigIntFromInt => LowerBigIntFromInt(collectedArgs[0], request),
            BuiltinRegistry.BuiltinValueKind.BigIntToString => LowerBigIntToString(collectedArgs[0], request),
            BuiltinRegistry.BuiltinValueKind.BigIntToInt => LowerBigIntToInt(collectedArgs[0], request),
            BuiltinRegistry.BuiltinValueKind.BigIntFromString => LowerBigIntFromString(collectedArgs[0], request),
            BuiltinRegistry.BuiltinValueKind.BigIntAdd => LowerBigIntBinary(collectedArgs[0], collectedArgs[1], "add", "Ashes.Number.BigInt.add()", false, request),
            BuiltinRegistry.BuiltinValueKind.BigIntSub => LowerBigIntBinary(collectedArgs[0], collectedArgs[1], "sub", "Ashes.Number.BigInt.sub()", false, request),
            BuiltinRegistry.BuiltinValueKind.BigIntMul => LowerBigIntBinary(collectedArgs[0], collectedArgs[1], "mul", "Ashes.Number.BigInt.mul()", false, request),
            BuiltinRegistry.BuiltinValueKind.BigIntDiv => LowerBigIntBinary(collectedArgs[0], collectedArgs[1], "div", "Ashes.Number.BigInt.div()", false, request),
            BuiltinRegistry.BuiltinValueKind.BigIntMod => LowerBigIntBinary(collectedArgs[0], collectedArgs[1], "mod", "Ashes.Number.BigInt.mod()", false, request),
            BuiltinRegistry.BuiltinValueKind.BigIntCompare => LowerBigIntBinary(collectedArgs[0], collectedArgs[1], "cmp", "Ashes.Number.BigInt.compare()", true),
            BuiltinRegistry.BuiltinValueKind.TextToHex => LowerTextToHex(collectedArgs[0], request),
            BuiltinRegistry.BuiltinValueKind.TextAsciiUpper => LowerTextAsciiCase(collectedArgs[0], upper: true, request),
            BuiltinRegistry.BuiltinValueKind.TextAsciiLower => LowerTextAsciiCase(collectedArgs[0], upper: false, request),
            _ => LowerBuiltinIoFallback(collectedArgs[0], kind),
        };

    private (int, TypeRef)? LowerBuiltinIoFallback(Expr argument, BuiltinRegistry.BuiltinValueKind kind)
    {
        if (kind is BuiltinRegistry.BuiltinValueKind.WriteError or BuiltinRegistry.BuiltinValueKind.WriteErrorLine)
        {
            return LowerWriteError(argument, appendNewline: kind == BuiltinRegistry.BuiltinValueKind.WriteErrorLine);
        }

        if (kind == BuiltinRegistry.BuiltinValueKind.Exit)
        {
            return LowerExitProcess(argument);
        }

        if (kind is BuiltinRegistry.BuiltinValueKind.DirectoryEntries or BuiltinRegistry.BuiltinValueKind.DirectoryCreateAll
            or BuiltinRegistry.BuiltinValueKind.DirectoryRemoveTree)
        {
            return LowerDirectoryBuiltinOperation(argument, kind);
        }

        return kind is BuiltinRegistry.BuiltinValueKind.EnvironmentCurrentDirectory or BuiltinRegistry.BuiltinValueKind.EnvironmentExecutableDirectory
            or BuiltinRegistry.BuiltinValueKind.EnvironmentTemporaryDirectory or BuiltinRegistry.BuiltinValueKind.EnvironmentCacheDirectory
            ? LowerEnvironmentDirectoryBuiltin(argument, kind)
            : null;
    }

    private (int, TypeRef) LowerDirectoryBuiltinOperation(Expr path, BuiltinRegistry.BuiltinValueKind kind)
        => LowerDirectoryOperation(path, kind switch
        {
            BuiltinRegistry.BuiltinValueKind.DirectoryEntries => IntrinsicKind.DirectoryEntries,
            BuiltinRegistry.BuiltinValueKind.DirectoryCreateAll => IntrinsicKind.DirectoryCreateAll,
            _ => IntrinsicKind.DirectoryRemoveTree,
        });

    private (int, TypeRef) LowerEnvironmentDirectoryBuiltin(Expr capability, BuiltinRegistry.BuiltinValueKind kind)
        => LowerEnvironmentDirectory(capability, kind switch
        {
            BuiltinRegistry.BuiltinValueKind.EnvironmentCurrentDirectory => EnvironmentDirectoryKind.Current,
            BuiltinRegistry.BuiltinValueKind.EnvironmentExecutableDirectory => EnvironmentDirectoryKind.Executable,
            BuiltinRegistry.BuiltinValueKind.EnvironmentTemporaryDirectory => EnvironmentDirectoryKind.Temporary,
            _ => EnvironmentDirectoryKind.Cache,
        });

    private (int, TypeRef)? LowerCallBuiltinNetBytes(
        BuiltinRegistry.BuiltinValueKind kind,
        List<Expr> collectedArgs,
        LoweredValueRequest request) => kind switch
        {
            BuiltinRegistry.BuiltinValueKind.HttpGet => LowerHttpGet(collectedArgs[0]),
            BuiltinRegistry.BuiltinValueKind.HttpPost => LowerHttpPost(collectedArgs[0], collectedArgs[1]),
            BuiltinRegistry.BuiltinValueKind.NetTcpConnect => LowerNetTcpConnect(collectedArgs[0], collectedArgs[1]),
            BuiltinRegistry.BuiltinValueKind.NetTcpSend => LowerNetTcpSend(collectedArgs[0], collectedArgs[1]),
            BuiltinRegistry.BuiltinValueKind.NetTcpReceive => LowerNetTcpReceive(collectedArgs[0], collectedArgs[1]),
            BuiltinRegistry.BuiltinValueKind.NetTcpClose => LowerNetTcpClose(collectedArgs[0]),
            BuiltinRegistry.BuiltinValueKind.NetTcpListen => LowerNetTcpListen(collectedArgs[0]),
            BuiltinRegistry.BuiltinValueKind.NetTcpForkWorkers => LowerNetForkWorkers(collectedArgs[0], collectedArgs[1]),
            BuiltinRegistry.BuiltinValueKind.NetTcpSetDrainTimeout => LowerNetSetDrainTimeout(collectedArgs[0]),
            BuiltinRegistry.BuiltinValueKind.NetTcpAccept => LowerNetTcpAccept(collectedArgs[0]),
            BuiltinRegistry.BuiltinValueKind.NetTlsConnect => LowerNetTlsConnect(collectedArgs[0], collectedArgs[1]),
            BuiltinRegistry.BuiltinValueKind.NetTlsSend => LowerNetTlsSend(collectedArgs[0], collectedArgs[1]),
            BuiltinRegistry.BuiltinValueKind.NetTlsReceive => LowerNetTlsReceive(collectedArgs[0], collectedArgs[1]),
            BuiltinRegistry.BuiltinValueKind.NetTlsClose => LowerNetTlsClose(collectedArgs[0]),
            BuiltinRegistry.BuiltinValueKind.NetTlsServerHandshake => LowerNetTlsServerHandshake(collectedArgs[0], collectedArgs[1], collectedArgs[2]),
            BuiltinRegistry.BuiltinValueKind.AsyncRun => LowerAsyncRun(collectedArgs[0]),
            BuiltinRegistry.BuiltinValueKind.AsyncTask => LowerAsyncTask(collectedArgs[0]),
            BuiltinRegistry.BuiltinValueKind.AsyncFromResult => LowerAsyncFromResult(collectedArgs[0]),
            BuiltinRegistry.BuiltinValueKind.AsyncSleep => LowerAsyncSleep(collectedArgs[0]),
            BuiltinRegistry.BuiltinValueKind.AsyncSpawn => LowerAsyncSpawn(collectedArgs[0]),
            BuiltinRegistry.BuiltinValueKind.AsyncAll => LowerAsyncAll(collectedArgs[0]),
            BuiltinRegistry.BuiltinValueKind.AsyncRace => LowerAsyncRace(collectedArgs[0]),
            BuiltinRegistry.BuiltinValueKind.AsyncScope => LowerAsyncScope(collectedArgs[0]),
            BuiltinRegistry.BuiltinValueKind.AsyncFork => LowerAsyncFork(collectedArgs[0]),
            BuiltinRegistry.BuiltinValueKind.AsyncJoin => LowerAsyncJoin(collectedArgs[0]),
            BuiltinRegistry.BuiltinValueKind.BytesEmpty => LowerBytesEmpty(collectedArgs[0], request),
            BuiltinRegistry.BuiltinValueKind.FfiCopyBytes => LowerFfiCopyBytes(collectedArgs[0], collectedArgs[1]),
            BuiltinRegistry.BuiltinValueKind.BytesSingleton => LowerBytesSingleton(collectedArgs[0], request),
            BuiltinRegistry.BuiltinValueKind.BytesLength => LowerBytesLength(collectedArgs[0]),
            BuiltinRegistry.BuiltinValueKind.BytesGet => LowerBytesGet(collectedArgs[0], collectedArgs[1]),
            BuiltinRegistry.BuiltinValueKind.BytesIndexOf => LowerBytesIndexOf(collectedArgs[0], collectedArgs[1], collectedArgs[2]),
            BuiltinRegistry.BuiltinValueKind.BytesCompare => LowerBytesCompare(collectedArgs[0], collectedArgs[1]),
            BuiltinRegistry.BuiltinValueKind.BytesScanHash => LowerBytesScanHash(collectedArgs[0], collectedArgs[1], collectedArgs[2]),
            BuiltinRegistry.BuiltinValueKind.BytesSubText => LowerBytesSubText(collectedArgs[0], collectedArgs[1], collectedArgs[2], request),
            BuiltinRegistry.BuiltinValueKind.BytesSubView => LowerBytesSubView(collectedArgs[0], collectedArgs[1], collectedArgs[2]),
            BuiltinRegistry.BuiltinValueKind.BytesAppend => LowerBytesAppend(collectedArgs[0], collectedArgs[1], request),
            BuiltinRegistry.BuiltinValueKind.BytesAppendByte => LowerBytesAppendByte(collectedArgs[0], collectedArgs[1], request),
            BuiltinRegistry.BuiltinValueKind.BytesAllocate => LowerBytesAllocate(collectedArgs[0]),
            BuiltinRegistry.BuiltinValueKind.BytesCopyRange => LowerBytesCopyRange(collectedArgs[0], collectedArgs[1], collectedArgs[2], collectedArgs[3], collectedArgs[4]),
            BuiltinRegistry.BuiltinValueKind.BytesSet => LowerBytesSet(collectedArgs[0], collectedArgs[1], collectedArgs[2]),
            BuiltinRegistry.BuiltinValueKind.BytesSetU16Le => LowerBytesSetU16Le(collectedArgs[0], collectedArgs[1], collectedArgs[2]),
            BuiltinRegistry.BuiltinValueKind.BytesSetU32Le => LowerBytesSetU32Le(collectedArgs[0], collectedArgs[1], collectedArgs[2]),
            BuiltinRegistry.BuiltinValueKind.BytesSetU64Le => LowerBytesSetU64Le(collectedArgs[0], collectedArgs[1], collectedArgs[2]),
            BuiltinRegistry.BuiltinValueKind.BytesFromList => LowerBytesFromList(collectedArgs[0], request),
            BuiltinRegistry.BuiltinValueKind.BytesFromText => LowerBytesFromText(collectedArgs[0]),
            BuiltinRegistry.BuiltinValueKind.BytesHash => LowerBytesHash(collectedArgs[0]),
            BuiltinRegistry.BuiltinValueKind.BytesU16Le => LowerBytesU16Le(collectedArgs[0], request),
            BuiltinRegistry.BuiltinValueKind.BytesU32Le => LowerBytesU32Le(collectedArgs[0], request),
            BuiltinRegistry.BuiltinValueKind.BytesU64Le => LowerBytesU64Le(collectedArgs[0], request),
            BuiltinRegistry.BuiltinValueKind.BytesGetU16Le => LowerBytesGetU16Le(collectedArgs[0], collectedArgs[1]),
            BuiltinRegistry.BuiltinValueKind.BytesGetU32Le => LowerBytesGetU32Le(collectedArgs[0], collectedArgs[1]),
            BuiltinRegistry.BuiltinValueKind.BytesGetU64Le => LowerBytesGetU64Le(collectedArgs[0], collectedArgs[1]),
            _ => null,
        };

    private (int, TypeRef)? LowerCallBuiltinMathProcess(BuiltinRegistry.BuiltinValueKind kind, List<Expr> collectedArgs) => kind switch
    {
        BuiltinRegistry.BuiltinValueKind.UIntToInt => LowerUIntToInt(collectedArgs[0]),
        BuiltinRegistry.BuiltinValueKind.UIntFromInt => LowerUIntFromInt(collectedArgs[0]),
        BuiltinRegistry.BuiltinValueKind.UIntFromInt64 => LowerUIntFromInt64(collectedArgs[0]),
        BuiltinRegistry.BuiltinValueKind.MathToFloat => LowerMathToFloat(collectedArgs[0]),
        BuiltinRegistry.BuiltinValueKind.MathSqrt => LowerMathFloatUnary(collectedArgs[0], "Ashes.Number.Math.sqrt", "llvm.sqrt.f64"),
        BuiltinRegistry.BuiltinValueKind.MathFloor => LowerMathFloatUnary(collectedArgs[0], "Ashes.Number.Math.floor", "llvm.floor.f64"),
        BuiltinRegistry.BuiltinValueKind.MathCeil => LowerMathFloatUnary(collectedArgs[0], "Ashes.Number.Math.ceil", "llvm.ceil.f64"),
        BuiltinRegistry.BuiltinValueKind.MathRound => LowerMathFloatUnary(collectedArgs[0], "Ashes.Number.Math.round", "llvm.round.f64"),
        BuiltinRegistry.BuiltinValueKind.MathTrunc => LowerMathFloatUnary(collectedArgs[0], "Ashes.Number.Math.trunc", "llvm.trunc.f64"),
        BuiltinRegistry.BuiltinValueKind.MathFloorToInt => LowerMathFloatToInt(collectedArgs[0], "Ashes.Number.Math.floorToInt", "llvm.floor.f64"),
        BuiltinRegistry.BuiltinValueKind.MathRoundToInt => LowerMathFloatToInt(collectedArgs[0], "Ashes.Number.Math.roundToInt", "llvm.round.f64"),
        BuiltinRegistry.BuiltinValueKind.MathTruncToInt => LowerMathFloatToInt(collectedArgs[0], "Ashes.Number.Math.truncToInt", null),
        BuiltinRegistry.BuiltinValueKind k when LibmBuiltinKinds.TryGetValue(k, out var libmKind) => LowerLibm(libmKind, collectedArgs),
        BuiltinRegistry.BuiltinValueKind.FileWriteBytes => LowerFileWriteBytes(collectedArgs[0], collectedArgs[1]),
        BuiltinRegistry.BuiltinValueKind.IoReadExact => LowerReadExact(collectedArgs[0]),
        BuiltinRegistry.BuiltinValueKind.ConsoleEnableRaw => LowerConsoleEnableRaw(collectedArgs[0]),
        BuiltinRegistry.BuiltinValueKind.ConsoleRestore => LowerConsoleRestore(collectedArgs[0]),
        BuiltinRegistry.BuiltinValueKind.ConsolePoll => LowerConsolePoll(collectedArgs[0]),
        BuiltinRegistry.BuiltinValueKind.ConsoleMonotonicMillis => LowerConsoleMonotonicMillis(collectedArgs[0]),
        BuiltinRegistry.BuiltinValueKind.TextByteLength => LowerTextByteLength(collectedArgs[0]),
        BuiltinRegistry.BuiltinValueKind.SpawnProcess => LowerSpawnProcess(collectedArgs[0], collectedArgs[1]),
        BuiltinRegistry.BuiltinValueKind.ProcessWriteStdin => LowerProcessWriteStdin(collectedArgs[0], collectedArgs[1]),
        BuiltinRegistry.BuiltinValueKind.ProcessReadStdoutLine => LowerProcessReadStdoutLine(collectedArgs[0]),
        BuiltinRegistry.BuiltinValueKind.ProcessReadStderrLine => LowerProcessReadStderrLine(collectedArgs[0]),
        BuiltinRegistry.BuiltinValueKind.ProcessWaitForExit => LowerProcessWaitForExit(collectedArgs[0]),
        BuiltinRegistry.BuiltinValueKind.ProcessKill => LowerProcessKill(collectedArgs[0]),
        _ => null,
    };

    private (int, TypeRef) LowerCallGeneral(
        Expr.Call call,
        Expr rootExpr,
        List<Expr> collectedArgs,
        LoweredValueRequest request,
        Expr.Var? physicalHelper = null)
    {
        NoteDiscardedResultArgument(rootExpr, collectedArgs);
        // Keep call-chain intermediates in an independent reclaimable arena window.
        int callWmCursorSlot = NewLocal();
        int callWmEndSlot = NewLocal();
        Emit(new IrInst.SaveArenaState(callWmCursorSlot, callWmEndSlot));

        // For non-TCO calls, sub-expressions are NOT in tail position
        using TcoTailPositionScope tailPosition = new(_tcoCtx);
        (int currentTemp, TypeRef currentType) = physicalHelper is null ? LowerCallRoot(rootExpr, collectedArgs) : LowerVar(physicalHelper);
        currentType = Prune(currentType);
        if (currentType is TypeRef.TNever)
        {
            // Variable already diagnosed as unknown; suppress cascading type error.
            return ReturnNeverWithDummyTemp();
        }

        if (TryGetExactFunctionArity(currentType, out var expectedArgs)
            && expectedArgs > 0
            && expectedArgs < collectedArgs.Count)
        {
            return ReportArityMismatch(rootExpr, expectedArgs, collectedArgs.Count);
        }

        PreconstrainCallResultType(currentType, collectedArgs.Count, request.ExpectedType);

        List<ConsumedRuntimeArgument> consumedRuntimeArguments = [];
        int elementSpecializationScopeDepth = -1;
        List<int> stageClosures = [];
        CallArgumentRetainFrame? outerRetainFrame = EnterCallArgumentRetainFrame();
        (int, TypeRef)? result = null;
        try
        {
            if (LowerCallApplyArgs(call, ref rootExpr, collectedArgs, ref currentTemp, ref currentType,
                    consumedRuntimeArguments, out int runtimeManagedResultFlagTemp,
                    ref elementSpecializationScopeDepth, stageClosures) is { } earlyResult)
            {
                return earlyResult;
            }
            tailPosition.Restore();

            result = LowerCallFinish(
                rootExpr,
                collectedArgs,
                request,
                callWmCursorSlot,
                callWmEndSlot,
                currentTemp,
                currentType,
                consumedRuntimeArguments,
                runtimeManagedResultFlagTemp,
                _discardedResultCalls.Contains(call));
            FinishCallStageClosures(rootExpr, stageClosures, collectedArgs.Count, result.Value);
            return result.Value;
        }
        finally
        {
            LeaveCallArgumentRetainFrame(outerRetainFrame, result);
            LeaveElementSpecializationRoot(elementSpecializationScopeDepth);
        }
    }

    // A curried call applies each argument but the last to the closure the previous one returned.
    // A stage whose environment holds a reference-counted capture (a local `let recursive` reading
    // a list) is built on the reference-counted heap and owned by the call alone, so it is released
    // once the final result is settled. An arena stage goes with the call's window; the test is on
    // the address alone, so it needs no bookkeeping while the window is open. Only a callee whose
    // closure object took over reference-counted captures builds such stages, so the release is
    // emitted for those callees alone.
    private void ReleaseIntermediateStageClosures(Expr rootExpr, List<int> stageTemps, TypeRef resultType, bool dictionaryEntry = false)
    {
        if (stageTemps.Count == 0
            || !GeneralRcEnabled
            || Prune(resultType) is TypeRef.TFun
            || Environment.GetEnvironmentVariable("GRC_NO_STAGECLOSURERELEASE") is not null
            || !CalleeBuildsRuntimeManagedStages(rootExpr, stageTemps.Count, dictionaryEntry))
        {
            return;
        }

        // The first stage a dictionary entry returns is the closure the entry built over its own
        // environment, so its dropper releases the captures; the later stages copied them.
        string releaser = SynthesizeStageClosureReleaser(keepsDropper: false);
        for (int i = 0; i < stageTemps.Count; i++)
        {
            string stageReleaser = i == 0 && dictionaryEntry ? SynthesizeStageClosureReleaser(keepsDropper: true) : releaser;
            Emit(new IrInst.RcDrop(stageTemps[i], "Function", RuntimeManaged: true, StructuralDropperLabel: stageReleaser));
        }
    }

    // The test and the release live in one helper per program, so a call site adds a single
    // instruction: stage 1 has tens of thousands of curried calls, and the inline form grew stage 0
    // past its build cap. The captures belong to the first stage, whose release runs the dropper; a
    // later stage copied them without references, so only its own cells are freed.
    private string SynthesizeStageClosureReleaser(bool keepsDropper)
    {
        string? cached = keepsDropper ? _owningStageClosureReleaserLabel : _stageClosureReleaserLabel;
        if (cached is { } existing)
        {
            return existing;
        }

        string label = $"__rc_stage_release_{_nextLambdaId++}";
        if (keepsDropper)
        {
            _owningStageClosureReleaserLabel = label;
        }
        else
        {
            _stageClosureReleaserLabel = label;
        }

        SynthesizedBodyState saved = BeginSynthesizedBody();
        NewLocal(); // slot 0: env (implicit)
        int stageSlot = NewLocal(); // slot 1: the stage closure (implicit)
        int stageTemp = NewTemp();
        int countedTemp = NewTemp();
        string arenaLabel = NewLabel("rc_stage_closure_arena");
        Emit(new IrInst.LoadLocal(stageTemp, stageSlot));
        Emit(new IrInst.IsReferenceCounted(countedTemp, stageTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, arenaLabel));
        if (!keepsDropper)
        {
            int noDropperTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(noDropperTemp, 0));
            Emit(new IrInst.StoreMemOffset(stageTemp, 24, noDropperTemp));
        }

        Emit(new IrInst.RcDrop(stageTemp, "Function", RuntimeManaged: true));
        Emit(new IrInst.Label(arenaLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(resultTemp, 0));
        Emit(new IrInst.Return(resultTemp));
        AddFunction(
            new IrFunction(label, new List<IrInst>(_inst), _nextLocalSlot, _nextTempSlot, true),
            new IrFunctionOrigin(
                label,
                IrFunctionOriginKind.StructuralOwnerDropper,
                CompilerOwner: new CompilerFunctionOwner(CompilerFunctionOwnerKind.RuntimeLayout, keepsDropper ? "stage-closure-owning" : "stage-closure"),
                StableDiscriminator: keepsDropper ? "stage-closure-owning" : "stage-closure"));
        RestoreEnclosingBodyState(saved);
        return label;
    }

    private string? _stageClosureReleaserLabel;

    private string? _owningStageClosureReleaserLabel;

    // The callee and applied-argument count behind each `__applied_closure` let (see AppliedClosureLet).
    private readonly Dictionary<string, (Expr Root, int Applied)> _appliedClosureOrigins = new(StringComparer.Ordinal);

    // The label of the stage a call applies its first argument to: a known function's own label, or
    // for an applied-closure let, the known callee's label advanced by the stages already applied.
    private bool TryResolveStageEntryLabel(Expr rootExpr, out string label)
    {
        if (rootExpr is not Expr.Var variable
            || !_appliedClosureOrigins.TryGetValue(variable.Name, out (Expr Root, int Applied) origin))
        {
            return TryResolveKnownFunctionLabel(rootExpr, out label);
        }

        if (!TryResolveStageEntryLabel(origin.Root, out label))
        {
            return false;
        }

        for (int applied = 0; applied < origin.Applied; applied++)
        {
            if (!_functionReturnedClosureLabels.TryGetValue(label, out string? returned))
            {
                return false;
            }

            label = returned;
        }

        return true;
    }

    // Labels of the lambdas whose closure object holds reference-counted captures.
    private readonly HashSet<string> _runtimeManagedCaptureLambdaLabels = new(StringComparer.Ordinal);

    // A trait-constrained callee's entry takes its dictionary and returns the first real stage from
    // a match over the dictionary, so no returned closure is recorded for it: the entry's own body
    // building a closure whose object holds reference-counted captures, or copying the closure it
    // returns onto the reference-counted heap, answers instead.
    private bool DictionaryEntryBuildsRuntimeManagedStage(string entryLabel)
    {
        foreach (IrFunction function in _funcs)
        {
            if (string.Equals(function.Label, entryLabel, StringComparison.Ordinal))
            {
                return function.Instructions.Exists(instruction =>
                    (instruction is IrInst.MakeClosure { RuntimeManaged: true } closure
                        && _runtimeManagedCaptureLambdaLabels.Contains(closure.FuncLabel))
                    || (CopiedEntryStageReleaseEnabled
                        && instruction is IrInst.CopyOutClosure { RuntimeManaged: true, Purpose: IrInst.CopyOutPurpose.RcNormalization }));
            }
        }

        return false;
    }

    // An entry that forwards its dictionary to another constrained function copies the closure that
    // function returns out of its own window onto the reference-counted heap, so each call hands the
    // caller a fresh stage no one else holds.
    private static bool CopiedEntryStageReleaseEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_COPIEDENTRYSTAGE") is null;

    // Whether a known callee returns, within the first stageCount stages, a closure whose object holds
    // reference-counted captures: the chain of returned closure labels is followed from its entry.
    private bool CalleeBuildsRuntimeManagedStages(Expr rootExpr, int stageCount, bool dictionaryEntry = false)
    {
        if (!TryResolveStageEntryLabel(rootExpr, out string label))
        {
            return false;
        }

        for (int stage = 0; stage < stageCount; stage++)
        {
            if (!_functionReturnedClosureLabels.TryGetValue(label, out string? returned))
            {
                return stage == 0 && dictionaryEntry && DictionaryEntryBuildsRuntimeManagedStage(label);
            }

            if (_runtimeManagedCaptureLambdaLabels.Contains(returned))
            {
                return true;
            }

            label = returned;
        }

        return false;
    }

    // The tail of LowerCallGeneral once every argument is applied: unify the result type, normalize
    // the result out of the call's arena window, release the consumed runtime arguments, and record
    // the result's ownership.
    private (int, TypeRef) LowerCallFinish(
        Expr rootExpr,
        List<Expr> collectedArgs,
        LoweredValueRequest request,
        int callWmCursorSlot,
        int callWmEndSlot,
        int currentTemp,
        TypeRef currentType,
        List<ConsumedRuntimeArgument> consumedRuntimeArguments,
        int runtimeManagedResultFlagTemp,
        bool resultDiscarded = false)
    {
        UnifyExpectedType(currentType, request);
        RecordOrPinCallResultType(rootExpr, collectedArgs.Count, currentType);
        TypeRef callResultType = ResolveCallPhantomResultLayout(rootExpr, collectedArgs.Count, Prune(currentType));
        bool runtimeManagedResult = IsDirectRuntimeManagedFunctionCall(rootExpr, collectedArgs.Count, callResultType)
            || AppliedLambdaResultRuntimeManaged(rootExpr, collectedArgs.Count, callResultType);
        bool stableReuseResult = IsSpecializationSelfReuseCall(rootExpr);
        TrackStableReuseCallResult(currentTemp, stableReuseResult);
        CopyOutKind callResultCopyKind = GetCallCopyOutKind(callResultType, out _, out IrInst.ListHeadCopyKind callResultHeadCopy);
        runtimeManagedResult = ResolveUncopyableResultRuntimeManaged(rootExpr, collectedArgs.Count, callResultType, callResultCopyKind, runtimeManagedResult);
        bool generalRcResult = Environment.GetEnvironmentVariable("GRC_NO_CALL") is null && !stableReuseResult && IsGeneralRcValueType(callResultType);
        // Only a function known to normalize its result under the contract hands it over owned.
        bool calleeReturnsOwned = generalRcResult && CalleeReturnsGeneralRcOwned(rootExpr, collectedArgs.Count, Prune(currentType));
        runtimeManagedResult = runtimeManagedResult && !generalRcResult;
        bool normalizesRuntimeManagedResult = !runtimeManagedResult
            && runtimeManagedResultFlagTemp >= 0
            && callResultCopyKind is CopyOutKind.Shallow or CopyOutKind.List;
        bool resultCopyCopiesElements = ResultCopyCopiesElements(
            callResultType, callResultCopyKind, callResultHeadCopy, runtimeManagedResult, stableReuseResult);
        bool calleeCompiledResultVerifiedRuntimeManaged = CalleeCompiledResultVerifiedRuntimeManaged(rootExpr, collectedArgs.Count);
        (bool resultCopySeversArgumentReferences, int resultCopyFlagTemp) = ResolveHandedOverReleaseGuard(
            callResultType,
            callResultCopyKind,
            runtimeManagedResult,
            stableReuseResult,
            calleeCompiledResultVerifiedRuntimeManaged,
            runtimeManagedResultFlagTemp);
        TupleResultPartsRequest? closureResultRequest = generalRcResult ? null : TakeWholeClosureResultRequest(currentTemp, callResultType);
        (currentTemp, bool resultNormalized, bool resultDeepCopied) = generalRcResult
            ? (LowerGeneralRcCallResult(callWmCursorSlot, callWmEndSlot, currentTemp, callResultType, calleeReturnsOwned), true, true)
            : LowerCallRestoreArenaFor(rootExpr, collectedArgs.Count, callWmCursorSlot, callWmEndSlot, currentTemp, callResultType, runtimeManagedResult || stableReuseResult, runtimeManagedResultFlagTemp);
        currentTemp = KeepHandedOverClosureResult(currentTemp, callResultType, closureResultRequest);
        // An owned result of the general contract holds its own reference to every part it keeps.
        (resultCopySeversArgumentReferences, resultCopyFlagTemp) = DeepCopiedResultSevers(
            resultDeepCopied, generalRcResult ? -1 : runtimeManagedResultFlagTemp, resultCopySeversArgumentReferences, resultCopyFlagTemp);
        (resultCopySeversArgumentReferences, resultCopyFlagTemp, int normalizedOwnedResultTemp) =
            NormalizedOwnedResultSevers(currentTemp, resultCopySeversArgumentReferences, resultCopyFlagTemp);
        (currentTemp, runtimeManagedResult) = OwnResultBeforeArgumentRelease(currentTemp, callResultType, consumedRuntimeArguments, runtimeManagedResult, runtimeManagedResult || stableReuseResult || resultNormalized || resultDeepCopied || resultCopyCopiesElements || calleeCompiledResultVerifiedRuntimeManaged);
        // The consumed runtime arguments are released only once the result is normalized: an
        // arena-placed result (a generic callee's own cons cells, say) can still reference the
        // arguments' parts until the copy-out or deep copy above has copied them, so releasing the
        // arguments first frees memory the normalization then reads.
        LowerCallDropConsumedRuntimeArguments(
            callResultType,
            consumedRuntimeArguments,
            calleeCompiledResultVerifiedRuntimeManaged,
            resultNormalized,
            resultDeepCopied,
            GetOwnershipSummaryForCallRoot(rootExpr) is not { ResultPoisoned: false },
            ResultCopyBranchFlagTemp(resultCopyCopiesElements, callResultType, callResultCopyKind, runtimeManagedResult || stableReuseResult, runtimeManagedResultFlagTemp),
            resultCopyCopiesElements && runtimeManagedResultFlagTemp < 0,
            resultCopySeversArgumentReferences,
            resultCopyFlagTemp,
            normalizedOwnedResultTemp,
            resultDiscarded);
        RecordCallResultTempOwnership(currentTemp, callResultType, runtimeManagedResult,
            normalizesRuntimeManagedResult, GetKnownFunctionBytesProvenance(rootExpr, collectedArgs.Count));
        RecordScalarResultCallBorrowsArgument(currentTemp, callResultType);

        return (currentTemp, currentType);
    }

    // A call that returns a scalar and passes no argument-adoption flag cannot keep its argument:
    // the result holds no reference, and with no flag the callee never takes the caller's reference
    // over. Placement then gives the argument no duplicate of its own when its owner is still read
    // after the call (a guard reading a pattern binding the arm body hands on); unreleased by the
    // callee, each such duplicate was left behind.
    private void RecordScalarResultCallBorrowsArgument(int resultTemp, TypeRef resultType)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_SCALARRESULTCALLBORROWS") is not null
            || !CanArenaReset(Prune(resultType)))
        {
            return;
        }

        // A scalar result needs no normalization, so the call is among the last few instructions
        // (the arena window's restore follows it).
        for (int i = _inst.Count - 1; i >= 0 && i >= _inst.Count - 8; i--)
        {
            if (_inst[i] is IrInst.CallClosure call && call.Target == resultTemp)
            {
                if (call.RuntimeManagedArgumentFlagTemp < 0)
                {
                    _borrowedArgumentCalls.Add(call);
                }

                return;
            }
        }
    }

    private (int Temp, bool Normalized, bool DeepCopied) LowerCallRestoreArenaFor(
        Expr rootExpr,
        int argumentCount,
        int callWmCursorSlot,
        int callWmEndSlot,
        int currentTemp,
        TypeRef callResultType,
        bool runtimeManagedResult,
        int runtimeManagedResultFlagTemp)
    {
        // A result that is not copied out under the contract takes no parts over.
        TakeTupleResultPartsRequest(currentTemp, withdraw: true);
        int resultTemp = LowerCallRestoreArena(
            callWmCursorSlot,
            callWmEndSlot,
            currentTemp,
            callResultType,
            runtimeManagedResult,
            runtimeManagedResultFlagTemp,
            IsCalleeResultListElementQuantifiedInScheme(rootExpr, argumentCount),
            out bool resultNormalized,
            out bool resultDeepCopied);
        return (resultTemp, resultNormalized, resultDeepCopied);
    }

    // A consumed argument whose parts the callee's arena result may still name is otherwise
    // released spine-only, which strands every part the result did not keep. Making the result an
    // owned reference-counted value first (retained, or copied with its reference-counted parts
    // retained) lets the argument go with all its parts, and the result is released like any
    // other owned value.
    private (int Temp, bool RuntimeManaged) OwnResultBeforeArgumentRelease(
        int resultTemp,
        TypeRef resultType,
        List<ConsumedRuntimeArgument> consumedRuntimeArguments,
        bool runtimeManagedResult,
        bool resultAlreadySettled)
    {
        if (resultAlreadySettled
            || _inCoroutineBody
            || !CanOwnResultBeforeArgumentRelease(resultType)
            || !consumedRuntimeArguments.Exists(argument =>
                argument is { PreserveEscapedChildren: true, AdoptionFlagTemp: < 0 }
                && !CanArenaReset(Prune(argument.Type))))
        {
            return (resultTemp, runtimeManagedResult);
        }

        int ownedResultTemp = EmitRuntimeManagedTcoParamCopy(resultTemp, Prune(resultType));
        MarkRuntimeManagedTemp(ownedResultTemp);
        for (int index = 0; index < consumedRuntimeArguments.Count; index++)
        {
            if (consumedRuntimeArguments[index] is { PreserveEscapedChildren: true, AdoptionFlagTemp: < 0 } argument)
            {
                consumedRuntimeArguments[index] = argument with { PreserveEscapedChildren = false };
            }
        }

        return (ownedResultTemp, true);
    }

    // A tuple result is copied into an owned tuple when every element is a scalar or a value that
    // normalizes into an owned one: the copy retains each reference-counted element it keeps.
    private bool CanOwnResultBeforeArgumentRelease(TypeRef resultType)
        => Prune(resultType) is TypeRef.TTuple tuple
            ? Environment.GetEnvironmentVariable("GRC_NO_TUPLEOWNRESULT") is null
                && tuple.Elements.Any(element => !CanArenaReset(Prune(element)))
                && tuple.Elements.All(element => CanArenaReset(Prune(element)) || CanNormalizeIntoOwnedRuntimeValue(element))
            : CanNormalizeIntoOwnedRuntimeValue(resultType);

    /// <summary>
    /// Whether this call's result, once it reaches the caller, holds no reference to a consumed
    /// argument — so a reference handed over for the result to keep is stranded unless the callee
    /// adopted it — together with the runtime result-ownership flag that guards the release, or -1
    /// when the result's independence is already settled at compile time.
    /// </summary>
    private (bool Severs, int FlagTemp) ResolveHandedOverReleaseGuard(
        TypeRef callResultType,
        CopyOutKind callResultCopyKind,
        bool runtimeManagedResult,
        bool stableReuseResult,
        bool calleeCompiledResultVerifiedRuntimeManaged,
        int runtimeManagedResultFlagTemp)
    {
        // A scalar result holds no reference to any argument at all.
        if (CanArenaReset(callResultType))
        {
            return (true, -1);
        }

        // A callee whose compiled body is verified to return a reference-counted result owns every
        // part of that result: its construction paths copied or retained whatever they kept of the
        // arguments. Such a result strands the handed-over reference exactly as a copied one does,
        // and needs no runtime ownership flag to say so — without this, a producer the compiler
        // proved reference-counted (an element specialization, say) kept the caller's retain alive
        // forever, leaking one argument root per call.
        if (runtimeManagedResult)
        {
            return (!stableReuseResult && calleeCompiledResultVerifiedRuntimeManaged, -1);
        }

        // Otherwise the copy branch of a list or shallow copy-out (the whole spine with its heads,
        // or every byte of a value whose fields are all scalars, rebuilt here) is what severs the
        // references, and the result-ownership flag selects that branch at runtime.
        return (
            !stableReuseResult && callResultCopyKind is CopyOutKind.Shallow or CopyOutKind.List,
            runtimeManagedResultFlagTemp);
    }

    // The generic list deep copy rebuilds every element and its owned parts on the arena branch
    // of the result flag, so the copied result shares nothing with a handed-over argument either:
    // the reference handed to the callee is released where the copy ran.
    // A list copy-out with string or inner-list heads copies the heads too, so the copied result
    // shares nothing with the consumed arguments' parts either: unconditionally when the call
    // always copies out, or on the arena branch of a conditional copy-out.
    private bool ResultCopyCopiesElements(
        TypeRef callResultType,
        CopyOutKind callResultCopyKind,
        IrInst.ListHeadCopyKind callResultHeadCopy,
        bool runtimeManagedResult,
        bool stableReuseResult)
        => !runtimeManagedResult
            && !stableReuseResult
            && !CanArenaReset(callResultType)
            && callResultCopyKind == CopyOutKind.List
            && callResultHeadCopy != IrInst.ListHeadCopyKind.Inline;

    // The result-ownership flag whose arena branch copies the whole result, so a consumed
    // argument's parts are released with it there (-1 when there is no such branch). A list copy
    // that copies its heads is one; a shallow copy behind the flag (a string, or a cell of scalar
    // fields) is another, sharing nothing with any argument once copied. The flag's copy runs even
    // while a one-shot post is pending, unlike the unconditional copy-out, so a shallow result
    // without a flag keeps the child-preserving release.
    private int ResultCopyBranchFlagTemp(
        bool resultCopyCopiesElements,
        TypeRef callResultType,
        CopyOutKind callResultCopyKind,
        bool resultSkipsCopy,
        int runtimeManagedResultFlagTemp)
    {
        if (resultCopyCopiesElements)
        {
            return runtimeManagedResultFlagTemp;
        }

        bool shallowCopySevers = Environment.GetEnvironmentVariable("GRC_NO_SHALLOWCOPYPARTS") is null
            && !resultSkipsCopy
            && runtimeManagedResultFlagTemp >= 0
            && callResultCopyKind == CopyOutKind.Shallow
            && !CanArenaReset(callResultType);
        return shallowCopySevers ? runtimeManagedResultFlagTemp : -1;
    }

    // A result normalized into an owned value on both of its branches holds a handed-over argument
    // only as itself, so it severs every other reference, and the release is guarded by the result.
    private (bool Severs, int FlagTemp, int NormalizedOwnedResultTemp) NormalizedOwnedResultSevers(
        int currentTemp,
        bool severs,
        int flagTemp)
    {
        bool normalizedOwned = currentTemp == _normalizedOwnedCallResultTemp;
        _normalizedOwnedCallResultTemp = -1;
        return normalizedOwned ? (true, -1, currentTemp) : (severs, flagTemp, -1);
    }

    private static (bool Severs, int FlagTemp) DeepCopiedResultSevers(
        bool resultDeepCopied,
        int runtimeManagedResultFlagTemp,
        bool severs,
        int flagTemp)
        => resultDeepCopied && !severs ? (true, runtimeManagedResultFlagTemp) : (severs, flagTemp);

    private (int Temp, TypeRef Type) LowerCallRoot(Expr rootExpr, IReadOnlyList<Expr> arguments)
    {
        bool hasExplicitTraitEvidence = arguments.Count > 0
            && arguments[0] is Expr.Var evidence
            && evidence.Name.StartsWith("__trait_evidence_", StringComparison.Ordinal);
        if (hasExplicitTraitEvidence)
        {
            _suppressActiveTraitDictionaryReferenceDepth++;
        }
        try
        {
            return rootExpr is Expr.Lambda lambda
                ? LowerLambda(lambda, stackAllocateClosure: true)
                : LowerExpr(rootExpr).AsPair();
        }
        finally
        {
            if (hasExplicitTraitEvidence)
            {
                _suppressActiveTraitDictionaryReferenceDepth--;
            }
        }
    }

    /// <summary>
    /// A result with no legal arena copy-out strategy (<see cref="CopyOutKind.None"/>) that also isn't a
    /// plain copy type can ONLY ever safely escape a call's reclaimed arena window by being RC —
    /// <see cref="LowerCallRestoreArena"/>'s own <c>ck==None</c> fallback does not restore or reclaim the
    /// arena watermark AT ALL (written to be reached only for values already known RC, where no action
    /// is needed because the result lives outside this window). Trusting a definite "false" here when
    /// the actual compiled representation is RC would silently skip all arena reclamation for the call,
    /// leaking its entire intermediate allocation window every time it runs (caught empirically —
    /// Linux_backend_llvm_runtime_rc_unreturned_TCO_parameter_memory_should_plateau,
    /// Linux_backend_llvm_runtime_rc_owned_head_list_TCO_memory_should_plateau's consumed-tuple-head
    /// scenario — both are TCO loops directly returning a bare accumulator parameter, a shape
    /// FunctionResultProvenance's AST-only classifier cannot recognize as fresh, but whose ACTUAL
    /// compiled accumulator representation the TCO machinery promotes to RC for exactly this reason).
    ///
    /// But blindly forcing <c>true</c> here (tried first) is exactly as unsound in the other direction:
    /// it crashed Curried_add (an ordinary, non-TCO, genuinely arena-eligible closure reaching this same
    /// <c>ck==None</c> path, where forcing "true" wrongly reclaims the arena the closure itself still
    /// lives in) and Linux_backend_llvm_one_brc_memory_stays_bounded_as_rows_scale (exit code 245) even
    /// when narrowed to TList results only. There is no sound AST-shape-only rule for this question in
    /// either direction — it depends on the ACTUAL, lowering-time representation decision, which is
    /// exactly what <see cref="_bodyRuntimeManagedByLabel"/> records (see its own doc). So: when
    /// <see cref="TryResolveKnownFunctionResultOwnership"/> did not resolve (the common case for a bare
    /// accumulator passthrough, since FunctionResultProvenance never proves those fresh) AND this result
    /// type cannot be arena-copied out, fall back to the OLD backward-scan's own resolution strategy —
    /// walk the curried label chain <paramref name="argumentCount"/> hops via
    /// <see cref="_functionReturnedClosureLabels"/> (populated by <see cref="RecordReturnedClosureLabel"/>,
    /// unrelated to and unaffected by this phase) to the innermost curry level actually compiled for this
    /// call, and read that level's OWN accurate <see cref="_bodyRuntimeManagedByLabel"/> fact directly —
    /// exactly what the retired <c>_runtimeManagedFunctionResultLabels</c> mechanism did for this exact
    /// question, before Phase 3. If the hop chain itself does not resolve (e.g. the callee is not a
    /// statically known label at all), there is no accurate fact available either way, so this
    /// conservatively leaves <paramref name="runtimeManagedResult"/> as computed (matching this
    /// predicate's own always-conservative-on-failure convention).
    /// </summary>
    private bool ResolveUncopyableResultRuntimeManaged(
        Expr rootExpr,
        int argumentCount,
        TypeRef callResultType,
        CopyOutKind callResultCopyKind,
        bool runtimeManagedResult)
    {
        if (runtimeManagedResult
            || callResultCopyKind != CopyOutKind.None
            || CanArenaReset(callResultType)
            || argumentCount == 0
            || !TryResolveKnownFunctionLabel(rootExpr, out string resultLabel))
        {
            return runtimeManagedResult;
        }

        for (int i = 1; i < argumentCount; i++)
        {
            if (!_functionReturnedClosureLabels.TryGetValue(resultLabel, out string? nextLabel))
            {
                return runtimeManagedResult;
            }

            resultLabel = nextLabel;
        }

        return _bodyRuntimeManagedByLabel.GetValueOrDefault(resultLabel, runtimeManagedResult);
    }

    private bool IsSpecializationSelfReuseCall(Expr rootExpr)
        => _inSpecialization
            && _specializingReuseLabel is not null
            && rootExpr is Expr.Var variable
            && Lookup(variable.Name) is Binding.Self self
            && string.Equals(self.FuncLabel, _specializingReuseLabel, StringComparison.Ordinal);

    private void TrackStableReuseCallResult(int resultTemp, bool stableReuseResult)
    {
        if (stableReuseResult)
        {
            _reuseResultTemps.Add(resultTemp);
        }
    }

    private bool IsDirectRuntimeManagedFunctionCall(Expr rootExpr, int argumentCount, TypeRef callResultType)
    {
        if (TryResolveKnownFunctionResultOwnership(
                rootExpr,
                argumentCount,
                callResultType,
                out bool runtimeManaged)
            && runtimeManaged)
        {
            return true;
        }

        return IsConcretelyRuntimeManageableResultType(callResultType)
            && TryResolveKnownFunctionLabel(rootExpr, out string resultLabel)
            && TryGetCompiledFunctionResultRuntimeManaged(
                resultLabel,
                argumentCount,
                out bool compiledRuntimeManaged)
            && compiledRuntimeManaged;
    }

    private BuiltinRegistry.BytesOwnershipProvenance GetKnownFunctionBytesProvenance(
        Expr rootExpr,
        int argumentCount)
    {
        if (argumentCount == 0
            || !TryResolveKnownFunctionLabel(rootExpr, out string resultLabel)
            || GetOwnershipSummaryForLabel(resultLabel) is not { } summary
            || argumentCount != summary.Parameters.Count)
        {
            return BuiltinRegistry.BytesOwnershipProvenance.Unknown;
        }

        return summary.ResultProvenance.BytesProvenance;
    }

    /// <summary>
    /// Whether this caller may trust the callee's ownership summary about its result. The summary
    /// proves that a result shape is RC-eligible; it does not prove that this particular compiled body
    /// selected RC storage. That can differ even without async when the function's lowering request
    /// keeps a fresh aggregate in its arena. Trusting shape alone skips copy-out, reclaims the arena,
    /// and later releases a stale pointer as though it carried an RC header. The compiled body's own
    /// recorded representation is therefore the necessary final gate in every placement context.
    /// </summary>
    /// <summary>
    /// Resolves the callee whose result this caller may take ownership of. Beyond the placement
    /// context, the callee's ACTUAL compiled result must be runtime-managed: the ownership summary is
    /// an AST-level fact and can report an RC-eligible result for a function whose body compiled to a
    /// region value under its own placement context. Trusting the summary alone lets the caller skip
    /// the copy-out, then reclaim the region the result still points into and release it as if it
    /// carried a reference count.
    /// </summary>
    private bool TryResolveCalleeOwnershipSummary(
        Expr rootExpr,
        int argumentCount,
        out FunctionOwnershipSummary? summary,
        out string? resultLabel)
    {
        summary = null;
        resultLabel = null;
        if (!AllowsAsyncIndependentRcPlacement
            || !AllowsOrdinaryRcPlacement
            || argumentCount == 0
            || !TryResolveKnownFunctionLabel(rootExpr, out string? resolvedLabel))
        {
            return false;
        }

        resultLabel = resolvedLabel;
        summary = GetOwnershipSummaryForLabel(resultLabel);
        return summary is not null && argumentCount == summary.Parameters.Count;
    }

    private bool CalleeCanProvideRuntimeManagedResult(
        string resultLabel,
        int argumentCount,
        FunctionOwnershipSummary summary)
    {
        if (TryGetCompiledFunctionResultRuntimeManaged(
                resultLabel,
                argumentCount,
                out bool compiledRuntimeManaged))
        {
            return compiledRuntimeManaged;
        }
        // The callee's body hasn't been lowered yet (a self-recursive call still mid-compile, or a
        // mutual-recursion sibling referenced before its own turn). The static, pre-lowering
        // FunctionOwnershipSummary.ResultFresh/RcEligible pair is only meant to prove that SOME
        // reachable terminal arm of the whole-program SCC is independently RC-eligible; it does not
        // prove that THIS call's own compiled result — for a specific recursive edge, inside a specific
        // mutually-recursive group — actually ends up runtime-managed rather than arena-placed. A large,
        // deeply-interlocking group (formatterExpr/formatterBranchSuffix/formatterLet/formatterCases/
        // formatterArms in the self-hosted formatter) demonstrated the summary being trusted for a
        // forward reference whose actual compiled result was arena-placed, letting the caller skip
        // CopyOutArena, reclaim the arena the result still pointed into, and hand a use-after-free
        // pointer to the next ConcatStr. Per TryGetCompiledFunctionResultRuntimeManaged's contract
        // above, an unresolved compiled answer must always fall through to the dynamic ownership-bit
        // check at the call site instead of being treated as a verified positive.
        return false;
    }

    private bool TryGetCompiledFunctionResultRuntimeManaged(
        string resultLabel,
        int argumentCount,
        out bool runtimeManaged)
    {
        for (int index = 1; index < argumentCount; index++)
        {
            if (!_functionReturnedClosureLabels.TryGetValue(resultLabel, out string? nextLabel))
            {
                runtimeManaged = false;
                return false;
            }
            resultLabel = nextLabel;
        }
        return _bodyRuntimeManagedByLabel.TryGetValue(resultLabel, out runtimeManaged);
    }

    /// <summary>
    /// Resolves whether a saturated call rooted at <paramref name="rootExpr"/> (applied to exactly
    /// <paramref name="argumentCount"/> arguments, with concrete post-unification result type
    /// <paramref name="callResultType"/>) is statically KNOWN to produce an RC-eligible result, via the
    /// ownership analysis (<see cref="FunctionOwnershipSummary.ResultProvenance"/>).
    /// <paramref name="rootExpr"/> resolves to a label through
    /// <see cref="TryResolveKnownFunctionLabel(Expr, out string)"/>'s lexical slot/env/top-level alias
    /// chase. The label is mapped to its exact <see cref="FuncKey"/> where available, with the registered
    /// source name retained only as a compatibility fallback.
    ///
    /// CRITICAL SOUNDNESS NOTE — this method only ever returns <c>true</c> (resolved), never
    /// <c>true</c> with <paramref name="runtimeManaged"/> <c>false</c>. This is deliberate and is NOT
    /// equivalent to the old backward-scan mechanism this replaced, which returned <c>true</c> (with
    /// <c>runtimeManaged=false</c>) whenever a function's ACTUAL COMPILED result temp was proven, by
    /// inspecting the real emitted instructions, not to carry a RuntimeManaged-tagged allocation — a
    /// fact derived from the real generated code, equally trustworthy whether true or false.
    /// ResultProvenance, by contrast, is classified from AST shape ALONE, before lowering — it has no
    /// visibility into representation decisions made only at lowering time from information the AST
    /// doesn't carry (a TCO loop's own accumulator-representation analysis choosing to carry a
    /// parameter as RC; a returned closure's capture analysis choosing RC for its env). A function
    /// whose actual compiled result IS RC through one of those paths, but whose AST shape isn't one this
    /// classifier recognizes, gets ResultProvenance.RcEligible=false — a merely-unproven "false", not a
    /// verified one. Callers of this method feed a bare `false` here DIRECTLY into skipping the escaping
    /// arena copy-out path (LowerCallRestoreArena treats it as "prove this is arena, safe to deep-copy
    /// and abandon the original") — if the true, actual representation is RC, that unconditional copy-out
    /// silently duplicates the value and never releases the original RC allocation: a real, reproducible,
    /// linear-in-iterations memory leak, not merely a missed optimization (caught empirically by
    /// Linux_backend_llvm_runtime_rc_unreturned_TCO_parameter_memory_should_plateau — a `given n ->
    /// given returned -> given discarded -> ...` TCO loop returning `returned`, where the OLD mechanism
    /// resolved runtime-managed=true, by inspecting the actual compiled TCO accumulator representation).
    /// So: treat a `false` RcEligible answer as UNRESOLVED (fall through to the untouched, unrelated,
    /// still-correct dynamic ownership-bit check at the call site, which reads the ACTUAL representation
    /// from the real closure object at runtime) — never as a verified negative. Only a positive
    /// (RcEligible=true) answer, which this phase's own construction proves sound (a recognized
    /// constructor/tuple/list/builtin-producer shape, gated by
    /// <see cref="IsConcretelyRuntimeManageableResultType"/> against the call's concrete type), is ever
    /// trusted through this static fast path.
    ///
    /// A partial application (fewer arguments than the function declares), an unregistered function,
    /// a call resolving to an intermediate curried label with no registered ownership identity, a
    /// result type the drop machinery cannot walk, or (per the above) a negative RcEligible answer all
    /// conservatively return false (unresolved) — the same "fall back to the dynamic ownership check"
    /// behavior this predicate has always had on failure, so none of those shapes regress past what an
    /// unresolved call already did.
    /// </summary>
    private bool TryResolveKnownFunctionResultOwnership(
        Expr rootExpr,
        int argumentCount,
        TypeRef callResultType,
        out bool runtimeManaged)
    {
        runtimeManaged = false;
        // FunctionResultProvenance is computed once, at a whole-program AST pass that precedes
        // lowering entirely — it has no notion of _usesAsync/_inCoroutineBody or the current
        // ownership-placement context, the gates that can force values in this function to arena
        // regardless of any per-value classifier's answer. Every real
        // construction-site classifier
        // (IsDirectRcConstruction's own predecessors, IsRuntimeRcStringProducer, etc.) checks these gates
        // before ever emitting a RuntimeManaged:true instruction, which is exactly why the retired
        // backward-scan mechanism (IsRuntimeManagedResultTemp) never found one to report under these
        // gates — a fact this AST-only analysis cannot see for itself. Without this same guard here, a
        // program using async/dynamic-capability-dispatch could have RcEligible=true trusted even though
        // its ACTUAL compiled result is always arena, letting the caller's arena-reclaim-without-copy
        // path silently invalidate the result — caught empirically by readme_showcase.ash (an async
        // order-pricing pipeline), which printed empty strings instead of "Price: 12.50, Count: 6".
        if (!TryResolveCalleeOwnershipSummary(
                rootExpr,
                argumentCount,
                out FunctionOwnershipSummary? resolved,
                out string? resultLabel)
            || resolved is not { } summary
            || resultLabel is null)
        {
            return false;
        }

        bool provenanceEligible = summary.ResultProvenance.RcEligible;
        OwnershipDecisionFact evaluatedFacts = OwnershipDecisionFact.ResultProvenance;
        OwnershipDecisionFact positiveFacts = provenanceEligible
            ? OwnershipDecisionFact.ResultProvenance
            : OwnershipDecisionFact.None;
        bool runtimeManageableResultType = false;
        if (provenanceEligible)
        {
            evaluatedFacts |= OwnershipDecisionFact.RuntimeManageableResultType;
            runtimeManageableResultType = IsConcretelyRuntimeManageableResultType(callResultType);
            if (runtimeManageableResultType)
            {
                positiveFacts |= OwnershipDecisionFact.RuntimeManageableResultType;
            }
        }

        bool useRuntimeManagement = provenanceEligible
            && runtimeManageableResultType
            && CalleeCanProvideRuntimeManagedResult(resultLabel, argumentCount, summary);
        RecordOwnershipFactConsumption(
            summary,
            OwnershipDecisionKind.RuntimeManagedCallResult,
            parameter: null,
            evaluatedFacts,
            positiveFacts,
            useRuntimeManagement);
        if (!useRuntimeManagement)
        {
            return false;
        }

        runtimeManaged = true;
        return true;
    }

    private bool TryResolveKnownFunctionLabel(Expr expression, out string label)
    {
        if (expression is Expr.QualifiedVar qualified
            && TryGetExportedQualifiedBindingName(qualified, out string exportedBindingName))
        {
            return TryResolveKnownFunctionLabel(exportedBindingName, out label);
        }

        if (expression is not Expr.Var variable)
        {
            label = "";
            return false;
        }

        return TryResolveKnownFunctionLabel(variable.Name, out label);
    }

    private bool TryResolveKnownFunctionLabel(string variableName, out string label)
    {
        label = "";

        Binding? binding = Lookup(variableName);
        if (binding is Binding.Self self)
        {
            label = self.FuncLabel;
            return true;
        }

        int? slot = binding switch
        {
            Binding.Local local => local.Slot,
            Binding.Scheme scheme => scheme.Slot,
            _ => null,
        };
        if (slot is not null && _knownFunctionLabelsBySlot.TryGetValue(slot.Value, out string? slotLabel))
        {
            label = slotLabel;
            return true;
        }

        int? envIndex = binding switch
        {
            Binding.Env env => env.Index,
            Binding.EnvScheme envScheme => envScheme.Index,
            _ => null,
        };
        if (envIndex is not null && _knownFunctionLabelsByEnvIndex.TryGetValue(envIndex.Value, out string? envLabel))
        {
            label = envLabel;
            return true;
        }

        // Any lexical binding shadows the global name, even when it does not itself carry a known
        // function label. Falling through here would attach the outer function's ownership summary to
        // a local value or closure with the same source name.
        if (binding is not null)
        {
            return false;
        }

        if (_topLevelFunctionRefs.TryGetValue(variableName, out var topLevelFunction))
        {
            label = topLevelFunction.Label;
            return true;
        }

        return false;
    }

    // Applies the collected arguments one closure call at a time, unifying each parameter and
    // recording the applied arrow's capabilities. Returns a diagnostic result to propagate on an
    // early error, or null when the whole chain applied cleanly.
    private (int, TypeRef)? LowerCallApplyArgs(Expr.Call call, ref Expr rootExpr, List<Expr> collectedArgs,
        ref int currentTemp, ref TypeRef currentType,
        List<ConsumedRuntimeArgument> consumedRuntimeArguments,
        out int runtimeManagedResultFlagTemp,
        ref int elementSpecializationScopeDepth,
        List<int> stageClosures)
    {
        runtimeManagedResultFlagTemp = -1;
        PreconstrainKnownCallArgumentTypes(collectedArgs, currentType);
        RecordConstrainedCallTypes(rootExpr, collectedArgs.Count, currentType);
        ElementSpecializationCandidate? elementCandidate =
            _configuration.EnableElementSpecialization
                ? ResolveElementSpecializationCandidate(rootExpr, collectedArgs.Count)
                : null;
        AdoptionCallState adoptionCall = new();
        for (int i = 0; i < collectedArgs.Count; i++)
        {
            currentType = Prune(currentType);

            if (currentType is TypeRef.TNever)
            {
                return ReturnNeverWithDummyTemp();
            }

            if (currentType is TypeRef.TVar)
            {
                // Callee type is an unresolved type variable: constrain it to a function type
                // so that the occurs check can fire if the argument is the same variable. The
                // constructed arrow shares the caller's ambient row, so a higher-order parameter
                // applied here (`given f -> given x -> f(x)`) carries its capabilities to the caller.
                Unify(currentType, new TypeRef.TFun(NewTypeVar(), NewTypeVar()) { Row = AmbientRow });
                currentType = Prune(currentType);
            }

            if (currentType is not TypeRef.TFun funType)
            {
                return ReportNonFunctionCall(rootExpr, currentType, i + 1);
            }

            int firstArgumentDemand = _traitDemands.Count;
            (int argTemp, TypeRef argType) = LowerCallArgumentValue(rootExpr, collectedArgs, i, funType);
            NoteCallbackArgument(rootExpr, collectedArgs, i, argType, firstArgumentDemand);
            if (i == 0 && elementCandidate is not null)
            {
                elementSpecializationScopeDepth = TryRouteToElementSpecialization(
                    elementCandidate,
                    currentType,
                    ref rootExpr,
                    ref currentTemp);
            }
            int stageClosureTemp = currentTemp;
            AdoptionModeApplication? modeApplication = BeginAdoptionModeApplication(adoptionCall, rootExpr, collectedArgs, i, argType, consumedRuntimeArguments, ref argTemp);
            LowerCallApplyLoweredArgument(
                call, rootExpr, collectedArgs, i, funType, argTemp, argType,
                ref currentTemp, consumedRuntimeArguments, ref runtimeManagedResultFlagTemp);
            currentTemp = KeepHandedOverStageClosure(collectedArgs.Count, i, currentTemp, Prune(funType.Ret));
            EndAdoptionModeApplication(adoptionCall, modeApplication, collectedArgs, i, stageClosureTemp, currentTemp, consumedRuntimeArguments);
            currentType = Prune(funType.Ret);
            if (i < collectedArgs.Count - 1)
            {
                stageClosures.Add(currentTemp);
            }
        }

        return null;
    }

    // Whether a call's result of this type could keep a list cell its argument wrote: a scalar or a
    // string holds no reference to a list, so a cell passed to a call answering one is only
    // borrowed and stays the plain cell the loop builds.
    private bool MayHoldListCell(TypeRef type)
        => Prune(type) is not (TypeRef.TInt or TypeRef.TUInt or TypeRef.TFloat or TypeRef.TBigInt
            or TypeRef.TStr or TypeRef.TRune or TypeRef.TBytes or TypeRef.TBool or TypeRef.TNever);

    private (int Temp, TypeRef Type) LowerCallArgumentValue(
        Expr rootExpr,
        List<Expr> collectedArgs,
        int i,
        TypeRef.TFun funType)
    {
        LoweredValueRequest argumentRequest =
            LoweredValueRequest.None.WithCallerReportedExpectedType(funType.Arg);
        if (CalleeResultMayReachArgument(rootExpr, SummaryParameterIndex(collectedArgs, i)))
        {
            // The argument travels on inside the callee's result, so it escapes every binding scope
            // of this function exactly like a tail self-call argument escapes into the next
            // iteration: a runtime-managed owned binding stored inside the aggregate (a `let` call
            // result placed in a constructor field) must be retained, because the binding's own
            // scope-exit release still fires while the callee's result keeps the aggregate.
            argumentRequest = argumentRequest with { TransfersRuntimeManagedChildren = true };
        }

        bool previousRetainCollection = BeginCallArgumentRetains(argumentRequest.TransfersRuntimeManagedChildren);
        // A call's argument escapes into the callee's result, not into the loop's arena successor.
        TcoContext? outerKeptSuccessorLetLoop = _arenaKeptSuccessorLetLoop;
        _arenaKeptSuccessorLetLoop = null;
        Expr.Cons? outerArgumentCell = _callArgumentCell;
        _callArgumentCell = argumentRequest.TransfersRuntimeManagedChildren
            || (Environment.GetEnvironmentVariable("GRC_NO_ARGUMENTCELLANYCALL") is null && MayHoldListCell(funType.Ret))
            ? collectedArgs[i] as Expr.Cons
            : null;
        (int argTemp, TypeRef argType) =
            TryLowerTraitDictionaryFunctionValue(collectedArgs[i], funType.Arg)
            ?? LowerExpr(collectedArgs[i], argumentRequest).AsPair();
        _callArgumentCell = outerArgumentCell;
        _arenaKeptSuccessorLetLoop = outerKeptSuccessorLetLoop;
        EndCallArgumentRetains(previousRetainCollection);
        if (argumentRequest.TransfersRuntimeManagedChildren)
        {
            RetainBorrowedRuntimeOwnersOfAlias(collectedArgs[i], argTemp);
        }

        var calleeName = TryGetCalleeDisplayName(rootExpr);
        var callContext = calleeName is not null
            ? $"in argument #{i + 1} of call to '{calleeName}'"
            : $"in argument #{i + 1} of function call";
        using (PushDiagnosticContext(callContext))
        {
            Unify(funType.Arg, argType);
        }

        return (argTemp, argType);
    }

    private void LowerCallApplyLoweredArgument(
        Expr.Call call,
        Expr rootExpr,
        List<Expr> collectedArgs,
        int i,
        TypeRef.TFun funType,
        int argTemp,
        TypeRef argType,
        ref int currentTemp,
        List<ConsumedRuntimeArgument> consumedRuntimeArguments,
        ref int runtimeManagedResultFlagTemp)
    {
        // A callee whose own type scheme leaves this parameter position quantified is compiled
        // once, generically — its body has no static layout for the parameter, so it can never
        // normalize an arena-placed argument on entry the way a concretely-typed parameter's entry
        // normalization does (see IsRuntimeNormalizableParameterType). The caller still knows the
        // argument's real (unified) type here, so it copies the argument into the persistent
        // to-space/blob region itself before the call — immune to an ordinary RestoreArenaState
        // reset, unlike a plain RC allocation, which shares the arena's own reclaimable cursor and
        // would otherwise dangle once the caller's own enclosing scope reclaims it.
        (int preparedArgumentTemp, bool copiedToSpace) = PrepareGenericCallArgument(
            rootExpr, collectedArgs[i], i, funType, collectedArgs.Count - 1 - i,
            argTemp, argType, consumedRuntimeArguments);
        argTemp = preparedArgumentTemp;

        // The applied arrow's capabilities happen here: record them in the ambient row.
        using (PushDiagnosticSpan(GetSpan(call)))
        {
            SubsumeCalleeRow(funType.Row, GetSpan(call));
        }

        // A resolved (Shallow/List) result is adopted by its own returns bit regardless of
        // AllowsOrdinaryRcPlacement, the same way EmitPerform's PlanPerformResultOwnership
        // does for a handler arm's result: adopting a value the callee already
        // reports as freshly reference-counted needs no scope-based placement decision by
        // this function, so it stays safe even when this function may execute under a live
        // handler post (where ordinary, scope-tied placement is not). Excluding it here left
        // the callee's genuinely reference-counted result copied at ArenaCallBoundary instead
        // of adopted, leaking the original once nothing released it.
        TypeRef resultType = Prune(funType.Ret);
        bool needsResultOwnership = AllowsAsyncIndependentRcPlacement
            && i == collectedArgs.Count - 1
            && !TryResolveKnownFunctionResultOwnership(rootExpr, collectedArgs.Count, resultType, out _)
            && ResultOwnershipReadAtRunTime(rootExpr, collectedArgs.Count, resultType);
        if (copiedToSpace && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GRC_NO_TOSPACEARGUMENTREPRESENTATION")))
        {
            currentTemp = ApplyToSpaceArgument(
                rootExpr, currentTemp, argTemp, needsResultOwnership,
                RequestsArenaResult(funType.Ret)
                    || (i == collectedArgs.Count - 1 && RequestsArenaResultFromUnknownCallee(rootExpr, collectedArgs.Count, resultType, needsResultOwnership)),
                AppliedArgumentTupleResultParts(rootExpr, collectedArgs.Count, i, resultType),
                ref runtimeManagedResultFlagTemp);
            return;
        }

        currentTemp = LowerAppliedClosureCall(
            rootExpr, collectedArgs[i], SummaryParameterIndex(collectedArgs, i),
            needsResultOwnership,
            RequestsArenaResult(funType.Ret)
                || (i == collectedArgs.Count - 1 && RequestsArenaResultFromUnknownCallee(rootExpr, collectedArgs.Count, resultType, needsResultOwnership)),
            AppliedArgumentTupleResultParts(rootExpr, collectedArgs.Count, i, resultType),
            needsResultOwnership && IsNormalizableUncoveredRecord(resultType),
            currentTemp, argTemp, argType, consumedRuntimeArguments, ref runtimeManagedResultFlagTemp,
            needsResultOwnership && RequestsArenaStringUnlessOwned(rootExpr, collectedArgs.Count, resultType));
    }

    // Only a result the call settles by the closure's header at run time: one known at compile
    // time to come back on the reference-counted heap is taken owned and released, never copied.
    private bool RequestsArenaStringUnlessOwned(Expr rootExpr, int argumentCount, TypeRef resultType)
        => ArenaStringUnlessOwnedEnabled
            && resultType is TypeRef.TStr
            && !IsDirectRuntimeManagedFunctionCall(rootExpr, argumentCount, resultType)
            && !AppliedLambdaResultRuntimeManaged(rootExpr, argumentCount, resultType);

    // A closure whose header does not say its function returns the result owned may still return
    // a string on the reference-counted heap (a generic function returning a trait method's result
    // as it is); the caller copies such a result as an arena value, so it asks for the arena copy.
    private static bool ArenaStringUnlessOwnedEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ARENASTRINGUNLESSOWNED") is null;

    // The ownership word with the arena-result request (bit 1) set exactly when the closure's
    // result-ownership flag is clear: a function that returns its result owned is never asked.
    private int EmitArenaRequestUnlessOwnedWord(int runtimeManagedArgumentFlagTemp, int resultOwnedFlagTemp, bool requested)
    {
        if (!requested)
        {
            return runtimeManagedArgumentFlagTemp;
        }

        int oneTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(oneTemp, 1));
        int notOwnedTemp = NewTemp();
        Emit(new IrInst.XorInt(notOwnedTemp, resultOwnedFlagTemp, oneTemp));
        int notOwnedBitTemp = NewTemp();
        Emit(new IrInst.AndInt(notOwnedBitTemp, notOwnedTemp, oneTemp));
        int requestTemp = NewTemp();
        Emit(new IrInst.ShlInt(requestTemp, notOwnedBitTemp, oneTemp));
        if (runtimeManagedArgumentFlagTemp < 0)
        {
            return requestTemp;
        }

        int wordTemp = NewTemp();
        Emit(new IrInst.OrInt(wordTemp, runtimeManagedArgumentFlagTemp, requestTemp));
        return wordTemp;
    }

    // A string passed to a generic parameter of a call whose final result holds no closure goes as
    // an owned reference-counted reference instead of a copy in the persistent blob region, which
    // nothing reclaims. Only the final result can keep it: no curry stage's closure escapes the
    // call, and the final result is a value the caller settles the reference against.
    private bool OwnsGenericStringArgument(TypeRef argumentType, TypeRef.TFun funType, int remainingArguments)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_GENERICSTRARG") is not null
            || !GeneralRcEnabled
            || !CanTestRepresentation
            || argumentType is not TypeRef.TStr)
        {
            return false;
        }

        return FinalResultSettlesHandedOverArgument(funType, remainingArguments);
    }

    private static bool GenericAdtArgumentEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_GENERICADTARG") is null;

    // A value of the contract's types passed to a generic parameter goes the same way: an owned
    // reference-counted reference, or a reference-counted copy of an arena value, instead of a deep
    // copy into the persistent to-space region, which nothing reclaims.
    private bool OwnsGenericAdtArgument(TypeRef argumentType, TypeRef.TFun funType, int remainingArguments)
        => GenericAdtArgumentEnabled
            && GeneralRcEnabled
            && CanTestRepresentation
            && argumentType is TypeRef.TNamedType
            && IsGeneralRcValueType(argumentType)
            && FinalResultSettlesHandedOverArgument(funType, remainingArguments);

    private static bool GenericListArgumentEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_GENERICLISTARG") is null;

    // A list of strings, inline values or the contract's values passed to a generic parameter goes the
    // same way: copied onto the reference-counted heap (a list already there is retained) and handed
    // over, instead of a deep copy into the persistent to-space region, which a loop calling a generic
    // helper with a fresh list grew by one copy per call.
    private bool OwnsGenericListArgument(TypeRef argumentType, TypeRef.TFun funType, int remainingArguments)
        => GenericListArgumentEnabled
            && GeneralRcEnabled
            && CanTestRepresentation
            && argumentType is TypeRef.TList { Element: var element }
            && (Prune(element) is TypeRef.TStr || CanArenaReset(Prune(element)) || IsGeneralRcValueType(element))
            && FinalResultSettlesHandedOverListArgument(funType, remainingArguments);

    // A final result of the contract's types settles a handed-over list too: the caller normalizes it
    // onto the reference-counted heap, retaining or copying whatever it keeps of the argument.
    private bool FinalResultSettlesHandedOverListArgument(TypeRef.TFun funType, int remainingArguments)
    {
        if (FinalResultSettlesHandedOverArgument(funType, remainingArguments))
        {
            return true;
        }

        TypeRef resultType = Prune(funType.Ret);
        for (int remaining = remainingArguments; remaining > 0; remaining--)
        {
            if (resultType is not TypeRef.TFun stage)
            {
                return false;
            }

            resultType = Prune(stage.Ret);
        }

        return resultType is not TypeRef.TFun
            && !ContainsUnresolvedLayoutType(resultType, [])
            && IsGeneralRcValueType(resultType);
    }

    // Whether the call's final result is a value the caller copies out and settles a handed-over
    // argument's reference against: no closure, and a layout the copy-out knows.
    private bool FinalResultSettlesHandedOverArgument(TypeRef.TFun funType, int remainingArguments)
    {
        TypeRef resultType = Prune(funType.Ret);
        for (int remaining = remainingArguments; remaining > 0; remaining--)
        {
            if (resultType is not TypeRef.TFun stage)
            {
                return false;
            }

            resultType = Prune(stage.Ret);
        }

        return resultType is not TypeRef.TFun
            && !ContainsUnresolvedLayoutType(resultType, [])
            && IsToSpaceCopySafeType(resultType);
    }

    // The reference is handed over and never adopted: the caller releases it once the result was
    // copied out, and parks it in an owned slot while an arena result may still hold it.
    private int EmitHandedOverGenericStringArgument(
        int argumentTemp,
        TypeRef argumentType,
        List<ConsumedRuntimeArgument> consumedRuntimeArguments)
    {
        int ownedTemp = argumentType is TypeRef.TNamedType or TypeRef.TList
            ? EmitRuntimeManagedTcoDeepCopy(argumentTemp, argumentType)
            : EmitReferenceOrCopy(argumentTemp, () =>
        {
            int copiedTemp = NewTemp();
            Emit(new IrInst.CopyOutArena(
                copiedTemp,
                argumentTemp,
                TcoRuntimeManagedCopySize(argumentType),
                RuntimeManaged: true,
                IrInst.CopyOutPurpose.RcNormalization));
            return copiedTemp;
        });
        int notAdoptedTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(notAdoptedTemp, 0));
        consumedRuntimeArguments.Add(
            new ConsumedRuntimeArgument(
                ownedTemp,
                argumentType,
                PreserveEscapedChildren: true,
                AdoptionFlagTemp: notAdoptedTemp));
        return ownedTemp;
    }

    // The result types whose ownership a call reads from the callee's returns bit when the callee
    // cannot be resolved statically: the ones with a fixed copy-out, and a record with none that
    // the entry normalization's copy re-establishes, unless the callee's compiled body already
    // answers. A loop's non-tail call to itself keeps the loop's own protocol for its result.
    private bool ResultOwnershipReadAtRunTime(Expr rootExpr, int argumentCount, TypeRef resultType)
        => GetCallCopyOutKind(resultType, out _, out _) switch
        {
            CopyOutKind.Shallow or CopyOutKind.List => true,
            CopyOutKind.None => (IsNormalizableUncoveredRecord(resultType)
                    && CalleeReturnsGeneralRcOwned(rootExpr, argumentCount, resultType)
                    && !(_tcoCtx is { } tco && IsTcoSelfCallRoot(rootExpr, tco))
                    && !CompiledResultRuntimeManaged(rootExpr, argumentCount))
                || IsSpecializedListResultOwnedAtRunTime(rootExpr, argumentCount, resultType)
                || CapturedSelfListResultOwnedAtRunTime(rootExpr, argumentCount, resultType)
                || LoopSelfCallAdtResultOwnedAtRunTime(rootExpr, argumentCount, resultType)
                || UnknownCalleeDeepCopiedAdtResultOwnedAtRunTime(rootExpr, argumentCount, resultType),
            _ => false,
        };

    // A list result of an element specialization with no fixed copy-out whose elements the generic
    // list deep copy can rebuild (a list of an enum's nullary constructors): the specialization may
    // build it on the reference-counted heap, and the returns bit says whether it did.
    private bool IsSpecializedListResultOwnedAtRunTime(Expr rootExpr, int argumentCount, TypeRef resultType)
        => IsQuantifiedListResultSpecializationRoot(rootExpr)
            && Prune(resultType) is TypeRef.TList list
            && !CanArenaReset(Prune(list.Element))
            && CanEmitRuntimeManagedListElementDeepCopy(list.Element)
            && !CompiledResultRuntimeManaged(rootExpr, argumentCount);

    private bool CompiledResultRuntimeManaged(Expr rootExpr, int argumentCount)
        => TryResolveKnownFunctionLabel(rootExpr, out string label)
            && TryGetCompiledFunctionResultRuntimeManaged(label, argumentCount, out bool runtimeManaged)
            && runtimeManaged;

    // A record with no fixed copy-out that the entry normalization's copy re-establishes.
    private bool IsNormalizableUncoveredRecord(TypeRef resultType)
        => resultType is TypeRef.TNamedType { Symbol.Constructors.Count: 1 }
            && GetCallCopyOutKind(resultType, out _, out _) == CopyOutKind.None
            && CanNormalizeIntoOwnedRuntimeValue(resultType);

    // A call whose result has no static layout here (a generic body applying a closure parameter,
    // or a result type inference has not resolved yet) cannot own a reference-counted result: it
    // stores the value wherever an arena value goes and leaves the copy-out to whoever resolves
    // the type. The callee is asked for an arena result instead; see
    // LowerLambdaCoreNormalizeRequestedArenaResult for the callee side.
    private bool RequestsArenaResult(TypeRef resultType)
        => Prune(resultType) is not TypeRef.TFun
            && ContainsUnresolvedLayoutType(resultType, []);

    // A call through a closure no label resolves (a function parameter, say) whose result is a
    // variant outside the contract with no fixed copy-out keeps that result as an arena value: it
    // reads no returns bit and never releases it. A callee that normalized its result onto the
    // reference-counted heap (a join of a fresh `None` beside a field it read) would hand over a
    // reference nothing releases, so the call asks for an arena result, which such a callee
    // deep-copies into the arena before releasing its own.
    // A list result of a closure no label resolves follows the same rule: a list whose element the
    // call copy-out cannot express (a tuple, a record) is kept as an arena value just the same, and a
    // callee that built it on the reference-counted heap would hand over a list nothing releases. A
    // known callee whose body is still being lowered (a non-tail self call) keeps its list result as
    // before, so a recursive producer is not deep-copied once per level. A tuple result of such a
    // closure (a callback returning a string list and a count) is kept as an arena value too.
    private static bool UnknownCalleeTupleArenaEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_UNKNOWNCALLEETUPLEARENA") is null;

    private bool RequestsArenaResultFromUnknownCallee(Expr rootExpr, int argumentCount, TypeRef resultType, bool needsResultOwnership)
        => Environment.GetEnvironmentVariable("GRC_NO_UNKNOWNCALLEEARENA") is null
            && !needsResultOwnership
            && rootExpr is not Expr.Lambda
            && (Prune(resultType) is TypeRef.TNamedType
                || (Prune(resultType) is TypeRef.TList && !TryResolveKnownFunctionLabel(rootExpr, out _))
                || (UnknownCalleeTupleArenaEnabled && Prune(resultType) is TypeRef.TTuple && !TryResolveKnownFunctionLabel(rootExpr, out _)))
            && !CanArenaReset(Prune(resultType))
            && !ContainsUnresolvedLayoutType(resultType, [])
            && GetCallCopyOutKind(resultType, out _, out _) == CopyOutKind.None
            && !IsGeneralRcValueType(resultType)
            && CanNormalizeRuntimeManagedResultIntoArena(resultType)
            && (!TryResolveKnownFunctionLabel(rootExpr, out string label) || CalleeResultUnsettled(label, argumentCount))
        || RequestsArenaScalarTupleResultFromUnknownCallee(rootExpr, argumentCount, resultType, needsResultOwnership);

    // A tuple of scalars from a callee no compiled result answers for is kept as an arena value: the
    // call reads no returns bit and its owner drop releases nothing. A callee that built the tuple on
    // the reference-counted heap would hand over a cell nothing releases, so the call asks for an
    // arena result, which such a callee copies into the arena before releasing its own.
    private bool RequestsArenaScalarTupleResultFromUnknownCallee(Expr rootExpr, int argumentCount, TypeRef resultType, bool needsResultOwnership)
        => Environment.GetEnvironmentVariable("GRC_NO_UNKNOWNCALLEESCALARTUPLEARENA") is null
            && !needsResultOwnership
            && rootExpr is not Expr.Lambda
            && Prune(resultType) is TypeRef.TTuple tuple
            && tuple.Elements.All(element => CanArenaReset(Prune(element)) && !IsGeneralRcValueType(element))
            && !ContainsUnresolvedLayoutType(resultType, [])
            && GetCallCopyOutKind(resultType, out _, out _) == CopyOutKind.None
            && (!TryResolveKnownFunctionLabel(rootExpr, out string label) || CalleeResultUnsettled(label, argumentCount));

    // A callee whose label resolves but whose body has not been lowered yet (a function's non-tail call
    // to itself, or to one later in its group) has no compiled result fact to read, so the caller takes
    // its result as an arena value: without the request, a callee that turns out to normalize its
    // result onto the reference-counted heap hands over a reference nothing releases.
    private bool CalleeResultUnsettled(string label, int argumentCount)
        => Environment.GetEnvironmentVariable("GRC_NO_UNSETTLEDCALLEEARENA") is null
            && !TryGetCompiledFunctionResultRuntimeManaged(label, argumentCount, out _);

    // The hidden ownership word carrying the arena-result request (bit 1) beside the argument
    // ownership flag (bit 0), when the call passes one.
    private int EmitArenaResultRequestWord(int runtimeManagedArgumentFlagTemp)
    {
        int requestTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(requestTemp, 2));
        requestTemp = GateArenaResultRequest(requestTemp);
        if (runtimeManagedArgumentFlagTemp < 0)
        {
            return requestTemp;
        }

        int wordTemp = NewTemp();
        Emit(new IrInst.OrInt(wordTemp, runtimeManagedArgumentFlagTemp, requestTemp));
        return wordTemp;
    }

    /// <summary>
    /// The position in the callee's ownership summary that the applied argument at
    /// <paramref name="argumentIndex"/> actually binds. A callee with trait constraints is applied
    /// to its hidden dictionaries first (<c>__trait_evidence_0</c> and friends, always leading —
    /// the same shape <see cref="LowerCallRoot"/> already recognizes), and the summary's parameter
    /// list holds only the source parameters, so the two run offset by however many dictionaries
    /// this call supplies. Asking about argument <c>i</c> while reading <c>Parameters[i]</c> answers
    /// about the parameter one place to the left of the one being passed.
    /// </summary>
    /// <remarks>
    /// Returns a negative index for a dictionary argument itself, which every consumer already
    /// treats as "no fact" through its own bounds check. Callers that walk the callee's *scheme*
    /// rather than its summary — <see cref="IsCalleeParameterQuantifiedInScheme"/> — keep the
    /// applied index, because the scheme's arrows include the dictionary parameters.
    /// </remarks>
    private static int SummaryParameterIndex(IReadOnlyList<Expr> collectedArgs, int argumentIndex)
    {
        int dictionaries = 0;
        while (dictionaries < collectedArgs.Count
            && collectedArgs[dictionaries] is Expr.Var evidence
            && evidence.Name.StartsWith("__trait_evidence_", StringComparison.Ordinal))
        {
            dictionaries++;
        }

        return argumentIndex - dictionaries;
    }

    private bool IsCalleeParameterQuantifiedInScheme(Expr rootExpr, int argumentIndex)
    {
        Binding? binding = rootExpr switch
        {
            Expr.Var variable => Lookup(variable.Name),
            // A stdlib/module-qualified callee (e.g. `Ashes.Collection.HashMap.set`) resolves the
            // same way LowerQualifiedVar's exported-binding path does: through the sanitized,
            // module-prefixed export name, not a plain Lookup of the unqualified name.
            Expr.QualifiedVar qualified => LookupQualifiedValue(qualified),
            _ => null,
        };
        TypeScheme? scheme = binding switch
        {
            Binding.Scheme s => s.S,
            Binding.EnvScheme es => es.S,
            _ => null,
        };
        if (scheme is null)
        {
            return false;
        }

        HashSet<int> quantifiedIds = scheme.Quantified.Select(tv => tv.Id).ToHashSet();
        TypeRef cursor = scheme.Body;
        for (int index = 0; index < argumentIndex; index++)
        {
            if (cursor is not TypeRef.TFun fun)
            {
                return false;
            }

            cursor = fun.Ret;
        }

        return cursor is TypeRef.TFun currentFun
            && currentFun.Arg is TypeRef.TVar argVar
            && quantifiedIds.Contains(argVar.Id);
    }

    // Whether the callee's own type scheme leaves its RESULT list's element position quantified —
    // the return-side counterpart to IsCalleeParameterQuantifiedInScheme. A callee generic in this
    // position (Ashes.Collection.List.reverse's List(v) -> List(v), say) is compiled once with no
    // static layout for that element, so its own cons cells never carry a runtime-managed header no
    // matter what the caller instantiates v with — the caller must normalize an escaping List(T)
    // result itself (LowerUncoveredCallResultCopyOut). A callee whose declared result element is
    // already a CONCRETE type (a monomorphic list-builder returning List(SomeRecord), say) is not
    // this case: its own placement machinery can and does decide arena vs. runtime-managed per call,
    // so forcing a deep copy here would be pure overhead — and would defeat reuse specialization for
    // a result that a lexically-local consumer (never independently kept alive) was always safe to
    // read straight out of the arena.
    private bool IsCalleeResultListElementQuantifiedInScheme(Expr rootExpr, int argumentCount)
    {
        if (IsQuantifiedListResultSpecializationRoot(rootExpr))
        {
            return true;
        }

        Binding? binding = rootExpr switch
        {
            Expr.Var variable => Lookup(variable.Name),
            Expr.QualifiedVar qualified => LookupQualifiedValue(qualified),
            _ => null,
        };
        TypeScheme? scheme = binding switch
        {
            Binding.Scheme s => s.S,
            Binding.EnvScheme es => es.S,
            _ => null,
        };
        if (scheme is null)
        {
            return false;
        }

        HashSet<int> quantifiedIds = scheme.Quantified.Select(tv => tv.Id).ToHashSet();
        TypeRef cursor = scheme.Body;
        for (int index = 0; index < argumentCount; index++)
        {
            if (cursor is not TypeRef.TFun fun)
            {
                return false;
            }

            cursor = fun.Ret;
        }

        return cursor is TypeRef.TList list
            && list.Element is TypeRef.TVar elementVar
            && quantifiedIds.Contains(elementVar.Id);
    }

    // Whether the callee's own result may alias this specific parameter, per the whole-program
    // fixed-point analysis in Lowering.MoveAnalysis.cs (the same fact --explain ownership reports
    // under "Result: aliases:") — computed over fully-resolved types, unlike a fresh AST walk, and
    // using may-alias (not must-on-every-arm) semantics. Used by LowerAppliedClosureCall to force
    // retention for a callee this compiler cannot otherwise prove keeps the argument safe.
    // Gated on IsRuntimeManagedResultTemp(argumentTemp) — the *actual* tracked runtime representation
    // of this specific argument temp, not just its static type — because ResultReaches doesn't know
    // the callee may be a generic function compiled once, uniformly, for every instantiation (a user
    // `setTree`/`HashMap.set`): the parameter genuinely reaches such a function's result, but the
    // argument temp backing it can still be an arena pointer with no RC header at all, which forcing
    // an RcDup on would corrupt rather than protect.
    // Whether the callee's result may reach this argument at all, decided from the whole-program
    // ownership summary alone, before the argument is lowered: an aggregate literal passed here is
    // then lowered as one that escapes the caller's scopes.
    //
    // This asks the may-alias question deliberately, and narrowing it to `ResultReachesWhole` is a
    // miscompilation, not an optimization. A callee whose result reaches the argument only through
    // destructured components still holds those components afterwards, so the owned bindings the
    // aggregate stores must be retained into it however the result reaches them; the self-hosted
    // formatter's `formatTypeExpression` over a capability row (`a -> List(a) needs {ConsoleIO |
    // e}`) is one such shape, and it formats wrongly when the retain is skipped. The over-retain
    // this costs where the caller's own binding outlives the call is a leak, tracked as the
    // arena-state plateau workload's ~250 bytes an iteration, and a leak is the safe side of this
    // trade — see the plateau entry for why the fix belongs on the release side instead.
    private bool CalleeResultMayReachArgument(Expr rootExpr, int argumentIndex)
        => GetOwnershipSummaryForCallRoot(rootExpr) is { } summary
            && argumentIndex >= 0
            && argumentIndex < summary.Parameters.Count
            && summary.ResultReaches(summary.Parameters[argumentIndex]);

    private bool CalleeResultMayReachParameter(Expr rootExpr, int argumentIndex, int argumentTemp)
        => IsRuntimeManagedResultTemp(argumentTemp)
            && GetOwnershipSummaryForCallRoot(rootExpr) is { } summary
            && argumentIndex >= 0
            && argumentIndex < summary.Parameters.Count
            && summary.ResultReaches(summary.Parameters[argumentIndex]);

    // Whether the callee's result may alias this parameter AS ITSELF (embedded whole in a
    // constructor field or a captured environment, or returned), per the same analysis as
    // CalleeResultMayReachParameter but excluding reach through destructured components: a
    // `reverse` that rebuilds a list from its head cells reaches the parameter, never keeps it.
    private bool CalleeResultMayKeepParameterWhole(Expr rootExpr, int argumentIndex, int argumentTemp)
        => IsRuntimeManagedResultTemp(argumentTemp)
            && GetOwnershipSummaryForCallRoot(rootExpr) is { } summary
            && argumentIndex >= 0
            && argumentIndex < summary.Parameters.Count
            && summary.ResultReachesWhole(summary.Parameters[argumentIndex]);

    // The proof CalleeResultMayKeepParameterWhole is the possibility of: this callee's result never
    // holds the argument itself, though it may hold parts of it. Where that one reads a may-alias set
    // and so believes nothing a poisoned callee says, this one holds under poison too — which is
    // where it earns its keep. An unknown callee applied to a parameter's destructured parts (the
    // `f(head)` of every map) leaves the result unconfined while proving the list itself cannot be in
    // it, so the caller may release the list it handed over instead of abandoning it to the callee.
    private bool CalleeResultCannotKeepParameterWhole(Expr rootExpr, int argumentIndex)
        => GetOwnershipSummaryForCallRoot(rootExpr) is { } summary
            && argumentIndex >= 0
            && argumentIndex < summary.Parameters.Count
            && summary.ResultCannotKeepParameterWhole(summary.Parameters[argumentIndex]);

    // A non-variable argument temp that is a borrowed read of an owned binding (a byte view of
    // it, a borrowed forward) is that binding's reference, not a fresh result: the binding's own
    // release covers it, so it is neither transferred to the callee nor released after the call.
    private bool IsFreshRuntimeArgument(Expr argument, int argumentTemp)
        => argument is not Expr.Var
            && IsRuntimeManagedResultTemp(argumentTemp)
            && !IsBorrowedOwnershipTemp(argumentTemp);

    // A fresh argument the callee may return as its result, handed to a callee not known to adopt
    // it: with the result owned on every path, the caller keeps the reference and releases it
    // after the call unless the result is that argument, instead of giving it up for good.
    private bool KeptWholeUnderOwnedResult(
        Expr rootExpr,
        int argumentIndex,
        int argumentTemp,
        bool borrowsOnly,
        bool freshRuntimeArgument,
        bool resultNormalizedOwned)
        => resultNormalizedOwned
            && !borrowsOnly
            && freshRuntimeArgument
            && !IsKnownRuntimeNormalizedFunctionArgument(rootExpr, argumentIndex)
            && CalleeResultMayKeepParameterWhole(rootExpr, argumentIndex, argumentTemp);

    // A fresh argument is released by the caller after the call unless it is transferred. An
    // entry-normalized callee adopts it through the ownership flag; for any other callee whose
    // result keeps the argument itself (a curry stage that stores it into the value it returns),
    // releasing it in the caller would free a cell the callee's result still references, so
    // ownership moves to the callee outright. A callee that only keeps destructured parts of the
    // argument (the pattern-transferred heads a `reverse` re-conses) does not take the whole
    // value, and the caller's release of the now-unreferenced spine stays.
    private bool TransfersFreshRuntimeArgument(
        Expr rootExpr,
        int argumentIndex,
        int argumentTemp,
        bool borrowsOnly,
        bool freshRuntimeArgument)
        => !borrowsOnly
            && freshRuntimeArgument
            && !CalleeJoinRetainsParameter(rootExpr)
            && (IsKnownRuntimeNormalizedFunctionArgument(rootExpr, argumentIndex)
                || CalleeResultMayKeepParameterWhole(rootExpr, argumentIndex, argumentTemp));

    // Where a trivial-field-accessor call's argument stands on the RC-vs-arena question at the
    // point its call is lowered (see ClassifyAccessorArgumentRc): not provably RC (the OLD
    // CopyOutArena-based behavior applies, unchanged); provably RC right now (a fresh temp or a
    // settled named binding); or a self-recursive loop's own parameter whose placement is not yet
    // settled this early in lowering, resolved later by FinalizeAccessorResultRetains.
    private enum AccessorArgumentRcStatus
    {
        NotRc,
        DefinitelyRc,
        PendingTcoSlot,
    }

    private int LowerAppliedClosureCall(
        Expr rootExpr,
        Expr argument,
        int argumentIndex,
        bool needsResultOwnership,
        bool requestsArenaResult,
        int[]? tupleResultParts,
        bool resultNormalizedOwned,
        int closureTemp,
        int argumentTemp,
        TypeRef argumentType,
        List<ConsumedRuntimeArgument> consumedRuntimeArguments,
        ref int runtimeManagedResultFlagTemp,
        bool requestsArenaStringUnlessOwned = false)
    {
        CheckClosureCapturesLiveAtApplication(rootExpr, closureTemp);
        NoteTakenOverArgument(rootExpr, argument, argumentIndex, argumentType);

        // Opaque calls consume resources unless borrow analysis proves a read-only parameter.
        int originalArgumentTemp = argumentTemp;
        // A value of the general contract is always passed borrowed (see Lowering.GeneralRc).
        bool borrowsOnly = CalleeParamBorrowsOnly(rootExpr, argumentIndex) || (Environment.GetEnvironmentVariable("GRC_NO_BORROW") is null && IsGeneralRcValueType(argumentType));
        bool freshRuntimeArgument = IsFreshRuntimeArgument(argument, originalArgumentTemp);
        bool calleeResultMayReachThisParameter = CalleeResultMayReachOrKeepPatternBinding(
            rootExpr, argumentIndex, originalArgumentTemp, argument, argumentType);
        bool keptWholeUnderOwnedResult = KeptWholeUnderOwnedResult(
            rootExpr, argumentIndex, originalArgumentTemp, borrowsOnly, freshRuntimeArgument, resultNormalizedOwned);
        bool transfersFreshRuntimeArgument = !keptWholeUnderOwnedResult && TransfersFreshRuntimeArgument(
            rootExpr, argumentIndex, originalArgumentTemp, borrowsOnly, freshRuntimeArgument);
        argumentTemp = RetainBorrowedLoopArgumentForCalleeResult(
            rootExpr, argumentIndex, argument, argumentTemp, argumentType, borrowsOnly, freshRuntimeArgument, consumedRuntimeArguments);
        int runtimeManagedArgumentFlagTemp = PrepareRuntimeManagedCallArgument(
            argument,
            argumentType,
            closureTemp,
            borrowsOnly,
            transfersFreshRuntimeArgument || keptWholeUnderOwnedResult || HandsFreshArgumentOverUnderAdoption(rootExpr, argumentIndex, freshRuntimeArgument, transfersFreshRuntimeArgument),
            // A freshly-produced, one-off argument (not a named variable) has no second owner in the
            // caller to protect, so it never needs the forced retain below — ResultReach is a
            // conservative (may-alias) analysis that can say "may reach" for a parameter whose
            // pattern-destructured pieces merely flow into a self-call (e.g. reverse's accumulator
            // spine) without the parameter itself ever escaping; restrict the override to named
            // variables, where a second, still-alive reference is the actual concern.
            calleeResultMayReachThisParameter && !freshRuntimeArgument,
            out bool retainedForCalleeResult,
            out int retainedAdoptionFlagTemp,
            ref argumentTemp);
        if (!borrowsOnly)
        {
            MarkResourceArgMoved(argument);
            RegisterConsumedRuntimeArgument(
                rootExpr, argumentIndex, originalArgumentTemp, argumentTemp, argumentType,
                freshRuntimeArgument, transfersFreshRuntimeArgument, calleeResultMayReachThisParameter,
                retainedForCalleeResult, retainedAdoptionFlagTemp, runtimeManagedArgumentFlagTemp, consumedRuntimeArguments,
                keptWholeUnderOwnedResult);
        }

        (AccessorArgumentRcStatus rcStatus, int pendingSlot) =
            IsTrivialAccessorCall(rootExpr, argumentIndex, needsResultOwnership)
                ? ClassifyAccessorArgumentRc(argument, originalArgumentTemp)
                : (AccessorArgumentRcStatus.NotRc, -1);

        if (needsResultOwnership)
        {
            runtimeManagedResultFlagTemp = ResolveCallResultOwnershipFlag(closureTemp, rcStatus, pendingSlot);
            bool asksUnlessOwned = requestsArenaStringUnlessOwned && !requestsArenaResult && tupleResultParts is null && rcStatus == AccessorArgumentRcStatus.NotRc;
            runtimeManagedArgumentFlagTemp = EmitArenaRequestUnlessOwnedWord(runtimeManagedArgumentFlagTemp, runtimeManagedResultFlagTemp, asksUnlessOwned);
        }

        int target = NewTemp();
        EmitClosureCall(target, closureTemp, argumentTemp, borrowsOnly, runtimeManagedArgumentFlagTemp, requestsArenaResult, tupleResultParts);
        return rcStatus == AccessorArgumentRcStatus.NotRc
            ? target
            : RetainAccessorCallResult(target, rcStatus, pendingSlot);
    }

    // Records what the caller must settle about this argument after the call. A fresh argument the
    // callee borrows is released once the result is normalized. A reference that now travels with
    // the callee's result — the retained named argument, or a fresh argument transferred to a
    // callee not proven to adopt it — is recorded with the callee's adoption flag; whether the
    // result actually kept it is settled after the call, once the result's own normalization has
    // run (see LowerCallDropConsumedRuntimeArguments).
    private void RegisterConsumedRuntimeArgument(
        Expr rootExpr,
        int argumentIndex,
        int originalArgumentTemp,
        int argumentTemp,
        TypeRef argumentType,
        bool freshRuntimeArgument,
        bool transfersFreshRuntimeArgument,
        bool calleeResultMayReachThisParameter,
        bool retainedForCalleeResult,
        int retainedAdoptionFlagTemp,
        int runtimeManagedArgumentFlagTemp,
        List<ConsumedRuntimeArgument> consumedRuntimeArguments,
        bool keptWholeUnderOwnedResult = false)
    {
        if (freshRuntimeArgument && !transfersFreshRuntimeArgument)
        {
            // A poisoned callee's result reach is unknown, so it may keep this argument — and a fresh
            // argument gets neither the transfer (which needs a proven whole reach) nor the forced
            // retain (disabled for a value with no second owner in the caller). Releasing it outright
            // would free what such a callee stored. Hand it over under the callee's own adoption flag
            // instead: an adopting callee owns it, and a non-adopting one only releases it where the
            // result was copied out and so kept nothing of it. A callee whose reach account is
            // complete despite the poison is exempt: its result provably holds no more than this
            // argument's components, which is the ordinary consumed-argument release below.
            if (runtimeManagedArgumentFlagTemp >= 0
                && (keptWholeUnderOwnedResult
                    || HandsFreshArgumentOverUnderAdoption(rootExpr, argumentIndex, freshRuntimeArgument, transfersFreshRuntimeArgument)))
            {
                consumedRuntimeArguments.Add(
                    new ConsumedRuntimeArgument(
                        originalArgumentTemp,
                        Prune(argumentType),
                        PreserveEscapedChildren: true,
                        AdoptionFlagTemp: runtimeManagedArgumentFlagTemp));
                return;
            }

            consumedRuntimeArguments.Add(
                new ConsumedRuntimeArgument(originalArgumentTemp, Prune(argumentType), calleeResultMayReachThisParameter));
            return;
        }

        if (retainedForCalleeResult
            || (transfersFreshRuntimeArgument
                && runtimeManagedArgumentFlagTemp >= 0
                && !IsKnownRuntimeNormalizedFunctionArgument(rootExpr, argumentIndex)))
        {
            consumedRuntimeArguments.Add(
                new ConsumedRuntimeArgument(
                    argumentTemp,
                    Prune(argumentType),
                    PreserveEscapedChildren: true,
                    AdoptionFlagTemp: retainedForCalleeResult ? retainedAdoptionFlagTemp : runtimeManagedArgumentFlagTemp));
        }
    }

    // A fresh argument handed to a callee of unknown result reach travels under the callee's adoption
    // flag (see RegisterConsumedRuntimeArgument): the caller's own reference is the one an adopting
    // callee takes, so it is not retained a second time.
    private bool HandsFreshArgumentOverUnderAdoption(Expr rootExpr, int argumentIndex, bool freshRuntimeArgument, bool transfersFreshRuntimeArgument)
        => freshRuntimeArgument
            && !transfersFreshRuntimeArgument
            && GetOwnershipSummaryForCallRoot(rootExpr) is not { ResultPoisoned: false }
            && !CalleeResultCannotKeepParameterWhole(rootExpr, argumentIndex);

    // This callee's own ReturnsRuntimeManaged bit (read below from its closure value in
    // ResolveCallResultOwnershipFlag) is baked once per callee, false for a plain field accessor
    // whose own body never allocates RC — so it can never reflect a specific call site's own
    // argument. Restricted to argumentIndex==0 (a curried accessor's later stages would need the
    // chain-walk TryResolveKnownFunctionLabel callers elsewhere use; not attempted here) so
    // rootExpr's own top-level label is guaranteed to name the exact lambda being invoked, not an
    // earlier stage in its curry chain.
    private bool IsTrivialAccessorCall(Expr rootExpr, int argumentIndex, bool needsResultOwnership)
        => needsResultOwnership
            && argumentIndex == 0
            && TryResolveKnownFunctionLabel(rootExpr, out string accessorLabel)
            && _isTrivialParameterFieldAccessorByLabel.Contains(accessorLabel);

    // A fresh producer's temp carries its own RuntimeRc fact directly (IsRuntimeManagedResultTemp):
    // DefinitelyRc. A plain read of a named binding — an env capture, a top-level let — does not:
    // the automatic per-instruction dispatcher that populates _tempOwnershipFacts has no case for
    // LoadLocal/LoadEnv (see IsTrivialParameterFieldAccessorBody's own doc on borrowed reads), so
    // such a read's temp is untracked even when the binding it reads is genuinely RC; fall back to
    // the binding's own OwnershipInfo — the same per-name fact the let-ownership rules read
    // (TrackOwnedValue/LookupOwnedValue) — for DefinitelyRc there too. A self-recursive loop's own
    // parameter is excluded from both: its arena-vs-runtime-RC placement is settled only after this
    // call's surrounding tail self-call constrains it (the same timing TryGetRuntimeManagedCallArgument
    // documents), so it is PendingTcoSlot, resolved later by FinalizeAccessorResultRetains, unless
    // the placement has already resolved true by this point in lowering.
    private (AccessorArgumentRcStatus, int) ClassifyAccessorArgumentRc(Expr argument, int argumentTemp)
    {
        if (IsRuntimeManagedResultTemp(argumentTemp))
        {
            return (AccessorArgumentRcStatus.DefinitelyRc, -1);
        }

        if (argument is not Expr.Var variable)
        {
            return (AccessorArgumentRcStatus.NotRc, -1);
        }

        if (LookupOwnedValue(variable.Name) is { RuntimeManaged: true, IsDropped: false })
        {
            return (AccessorArgumentRcStatus.DefinitelyRc, -1);
        }

        if (_tcoCtx is { } tco && Lookup(variable.Name) is Binding.Local local && tco.ParamSlots.Contains(local.Slot))
        {
            return tco.IsRuntimeManagedSlot(local.Slot)
                ? (AccessorArgumentRcStatus.DefinitelyRc, -1)
                : (AccessorArgumentRcStatus.PendingTcoSlot, local.Slot);
        }

        return (AccessorArgumentRcStatus.NotRc, -1);
    }

    // Tells the call-result copy-out machinery (LowerCallConditionalCopyOutResult) the result is
    // already correctly owned for DefinitelyRc/PendingTcoSlot: its "copy" branch becomes dead code
    // (or, for a pending slot that resolves to arena, is reinstated by ResolvePendingRuntimeArgumentFlags
    // zeroing this flag), and only its arena-watermark restore/reclaim actually runs, since
    // RetainAccessorCallResult already retained the value — regardless of what this callee's own
    // compiled shape (its ReturnsRuntimeManaged bit, read from closureTemp's packed environment word
    // below) would otherwise have reported.
    private int ResolveCallResultOwnershipFlag(int closureTemp, AccessorArgumentRcStatus rcStatus, int pendingSlot)
    {
        if (rcStatus == AccessorArgumentRcStatus.NotRc)
        {
            return EmitClosureReturnsRuntimeManagedFlag(closureTemp);
        }

        int forcedFlagTemp = EmitForcedRetainFlag();
        if (rcStatus == AccessorArgumentRcStatus.PendingTcoSlot)
        {
            _pendingRuntimeArgumentFlags[forcedFlagTemp] = pendingSlot;
        }

        return forcedFlagTemp;
    }

    // The argument is (or, for PendingTcoSlot, may turn out to be) a provably RC aggregate, and this
    // callee's entire body is nothing but a borrowed read of one of its fields — per the memory
    // model, an RC parent's non-inline field is itself an independently owned RC value with its own
    // header, so retaining that exact reference (not copying its bytes) is sound. DefinitelyRc
    // retains immediately; PendingTcoSlot emits an identity-copy marker FinalizeAccessorResultRetains
    // upgrades once this loop's own parameter placement is known (an erased copy, matching the OLD
    // CopyOutArena-based behavior's outcome, if the parameter turns out to be arena after all).
    private int RetainAccessorCallResult(int target, AccessorArgumentRcStatus rcStatus, int pendingSlot)
    {
        int retainedTarget = NewTemp();
        if (rcStatus == AccessorArgumentRcStatus.DefinitelyRc)
        {
            Emit(new IrInst.RcDup(retainedTarget, target, RuntimeManaged: true));
            MarkRuntimeManagedTemp(retainedTarget);
            return retainedTarget;
        }

        Emit(new IrInst.RcDup(retainedTarget, target));
        _pendingAccessorResultRetains.Add(new PendingAccessorResultRetain(_tcoCtx!, retainedTarget, pendingSlot));
        return retainedTarget;
    }

    // A copy-type argument has no reference count to take. It can still name a runtime-managed
    // owner — a scalar field bound out of a reference-counted list element is a pattern owner
    // rooted at that list — and a callee that returns its parameter makes the reach analysis
    // report that the result keeps it, which together would retain an integer as a pointer.
    private bool IsCopyTypeCallArgument(TypeRef argumentType) => CanArenaReset(Prune(argumentType));

    private int PrepareRuntimeManagedCallArgument(
        Expr argument,
        TypeRef argumentType,
        int closureTemp,
        bool borrowsOnly,
        bool transfersFreshRuntimeArgument,
        bool calleeResultMayReachThisParameter,
        out bool retainedForCalleeResult,
        out int retainedAdoptionFlagTemp,
        ref int argumentTemp)
    {
        retainedForCalleeResult = false;
        retainedAdoptionFlagTemp = -1;
        if (borrowsOnly
            || !TryGetRuntimeManagedCallArgument(argument, argumentTemp, out int pendingParameterSlot))
        {
            return -1;
        }

        int flagTemp = EmitClosureAcceptsRuntimeManagedArgumentFlag(closureTemp);
        retainedAdoptionFlagTemp = flagTemp;
        bool pendingRetainedForCalleeResult = false;
        if (pendingParameterSlot >= 0)
        {
            // An argument the callee's result may keep must be retained unconditionally once
            // finalization admits its root parameter to runtime RC — the callee's own normalized
            // bit says nothing for a callee an ignoring arm disqualified from normalization — so
            // the retain guard defaults to 1 and finalization zeroes it only for an unadmitted
            // root, mirroring the constructor-field retain's polarity. The reference is handed
            // over like a retained owned argument: a callee that does not adopt it leaves it
            // with its result, and the caller releases it where the result was copied out.
            if (calleeResultMayReachThisParameter)
            {
                int acceptsFlagTemp = flagTemp;
                flagTemp = EmitForcedRetainFlag();
                if (IsBorrowedRetainableParameterType(Prune(argumentType)))
                {
                    retainedAdoptionFlagTemp = EmitPendingRetainAdoptionFlag(acceptsFlagTemp, flagTemp);
                    pendingRetainedForCalleeResult = true;
                }
            }

            _pendingRuntimeArgumentFlags[flagTemp] = pendingParameterSlot;
        }
        if (!transfersFreshRuntimeArgument && !IsCopyTypeCallArgument(argumentType))
        {
            // The callee's own AcceptsRuntimeManagedArgument bit (flagTemp) is a trustworthy signal
            // only for a callee the compiler has statically proven entry-normalized — its own entry
            // code reads the flag and adopts or copies accordingly, so the caller may conditionally
            // skip retaining. For every other callee that bit says nothing about this call. Rather
            // than always trusting it (the bug: it happens to read as false for most curry-stage
            // closures, since entry-normalization requires every match arm to route the parameter to
            // the result, and an Error/None arm that simply ignores it is enough to disqualify a
            // function whose Ok/Some arm embeds it just fine), force an unconditional retain whenever
            // the whole-program alias analysis (calleeResultMayReachThisParameter, computed with
            // fully-resolved types — see LowerAppliedClosureCall) already proves the callee's result
            // may keep this argument alive past the call. This is skipped for a still-pending TCO
            // parameter (pendingParameterSlot >= 0): its runtime-managed classification isn't settled
            // yet, and forcing a retain here would dup a value that finalization may yet decide
            // carries no RC header at all. A callee that does not adopt the forced retain (its bit
            // reads false at runtime) leaves the extra reference with its result; the caller
            // releases it after the call wherever the result's normalization copied the result
            // outright and so kept nothing of the argument.
            retainedForCalleeResult = calleeResultMayReachThisParameter && pendingParameterSlot < 0;
            argumentTemp = retainedForCalleeResult
                ? EmitRuntimeManagedArgumentRetain(argumentTemp, argumentType)
                : EmitConditionallyRetainedRuntimeArgument(argumentTemp, argumentType, flagTemp);
            retainedForCalleeResult = retainedForCalleeResult || pendingRetainedForCalleeResult;
        }
        return flagTemp;
    }

    private int EmitForcedRetainFlag()
    {
        int forcedFlagTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(forcedFlagTemp, 1));
        return forcedFlagTemp;
    }

    // The adoption flag of a reference retained under a pending parameter's forced flag: the
    // callee adopted it when its accepts bit reads true, and there is nothing to release when
    // finalization zeroed the forced flag because the parameter stayed in the arena.
    private int EmitPendingRetainAdoptionFlag(int acceptsFlagTemp, int forcedFlagTemp)
    {
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int notRetainedTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(notRetainedTemp, forcedFlagTemp, zeroTemp));
        int adoptionFlagTemp = NewTemp();
        Emit(new IrInst.OrInt(adoptionFlagTemp, acceptsFlagTemp, notRetainedTemp));
        return adoptionFlagTemp;
    }

    // Reads the closure's result-ownership bit (bit 63 of its packed environment word): 1 when the
    // closure's compiled body returns a reference-counted value, 0 when it returns an arena value.
    private int EmitClosureReturnsRuntimeManagedFlag(int closureTemp)
    {
        int packedEnvironmentSizeTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(packedEnvironmentSizeTemp, closureTemp, 16));
        int ownershipShiftTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(ownershipShiftTemp, 63));
        int flagTemp = NewTemp();
        Emit(new IrInst.ShrInt(flagTemp, packedEnvironmentSizeTemp, ownershipShiftTemp));
        return flagTemp;
    }

    // Reads the closure's argument-adoption bit (bit 62 of its packed environment word): 1 when the
    // closure's entry adopts a reference-counted argument handed to it with bit 0 of the ownership
    // word set, 0 when it copies every argument.
    private int EmitClosureAcceptsRuntimeManagedArgumentFlag(int closureTemp)
    {
        int packedEnvironmentSizeTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(packedEnvironmentSizeTemp, closureTemp, 16));
        int ownershipShiftTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(ownershipShiftTemp, 62));
        int shiftedFlagTemp = NewTemp();
        Emit(new IrInst.ShrInt(shiftedFlagTemp, packedEnvironmentSizeTemp, ownershipShiftTemp));
        int ownershipMaskTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(ownershipMaskTemp, 1));
        int flagTemp = NewTemp();
        Emit(new IrInst.AndInt(flagTemp, shiftedFlagTemp, ownershipMaskTemp));
        return flagTemp;
    }

    private int EmitRuntimeManagedArgumentRetain(int argumentTemp, TypeRef argumentType)
    {
        if (Prune(argumentType) is TypeRef.TList)
        {
            return EmitRuntimeManagedNullableDup(argumentTemp);
        }

        int retainedTemp = NewTemp();
        Emit(new IrInst.RcDup(retainedTemp, argumentTemp, RuntimeManaged: true));
        MarkRuntimeManagedTemp(retainedTemp);
        return retainedTemp;
    }

    private int EmitConditionallyRetainedRuntimeArgument(
        int argumentTemp,
        TypeRef argumentType,
        int ownershipFlagTemp)
    {
        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, argumentTemp));
        string doneLabel = NewLabel("rc_call_argument_not_retained");
        Emit(new IrInst.JumpIfFalse(ownershipFlagTemp, doneLabel));
        int retainedTemp = EmitRuntimeManagedArgumentRetain(argumentTemp, argumentType);
        Emit(new IrInst.StoreLocal(resultSlot, retainedTemp));
        Emit(new IrInst.Label(doneLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        MarkRuntimeManagedTemp(resultTemp);
        return resultTemp;
    }

    // A pattern binding extracted from a TCO parameter that is (or may yet finalize as)
    // runtime-managed is an RC value — the parameter's entry normalization copies heads as RC
    // cells — even when its own load was never marked a runtime-managed result temp, so the
    // forced call-argument retain is safe for it; a still-pending root defers through the
    // pending-flag finalization.
    private bool CalleeResultMayReachOrKeepPatternBinding(
        Expr rootExpr,
        int argumentIndex,
        int originalArgumentTemp,
        Expr argument,
        TypeRef argumentType)
        => CalleeResultMayReachParameter(rootExpr, argumentIndex, originalArgumentTemp)
            || (TryGetRuntimeManagedPatternBindingArgument(argument, out _)
                    || IsTcoParameterArgument(argument) && IsBorrowedRetainableParameterType(Prune(argumentType)))
                && GetOwnershipSummaryForCallRoot(rootExpr) is { } patternSummary
                && argumentIndex >= 0
                && argumentIndex < patternSummary.Parameters.Count
                && patternSummary.ResultReaches(patternSummary.Parameters[argumentIndex]);

    // A loop parameter, or a pattern binding of one, handed to a callee that only borrows it
    // while its result keeps parts of it: the loop's exit and back edge release the parameter,
    // and the result may live on in the loop's accumulator, so the reference the result keeps
    // is retained here and handed over like a consumed argument the callee never adopts: the
    // caller releases it after the call where the result was copied out and so kept nothing of
    // it. An admission still pending guards both the retain and the release with the
    // parameter's flag, zeroed by finalization when the loop keeps the parameter in the arena.
    private int RetainBorrowedLoopArgumentForCalleeResult(
        Expr rootExpr,
        int argumentIndex,
        Expr argument,
        int argumentTemp,
        TypeRef argumentType,
        bool borrowsOnly,
        bool freshRuntimeArgument,
        List<ConsumedRuntimeArgument> consumedRuntimeArguments)
    {
        if (!borrowsOnly
            || freshRuntimeArgument
            || !IsBorrowedRetainableParameterType(Prune(argumentType))
            || !(IsTcoParameterArgument(argument) || TryGetRuntimeManagedPatternBindingArgument(argument, out _))
            || GetOwnershipSummaryForCallRoot(rootExpr) is not { } summary
            || argumentIndex < 0
            || argumentIndex >= summary.Parameters.Count
            || !summary.ResultReaches(summary.Parameters[argumentIndex])
            || !TryGetRuntimeManagedCallArgument(argument, argumentTemp, out int pendingParameterSlot))
        {
            return argumentTemp;
        }

        int retainedTemp;
        int adoptionFlagTemp;
        if (pendingParameterSlot < 0)
        {
            retainedTemp = EmitRuntimeManagedArgumentRetain(argumentTemp, argumentType);
            adoptionFlagTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(adoptionFlagTemp, 0));
        }
        else
        {
            int flagTemp = EmitForcedRetainFlag();
            _pendingRuntimeArgumentFlags[flagTemp] = pendingParameterSlot;
            retainedTemp = EmitConditionallyRetainedRuntimeArgument(argumentTemp, argumentType, flagTemp);
            int zeroTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(zeroTemp, 0));
            adoptionFlagTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(adoptionFlagTemp, flagTemp, zeroTemp));
        }

        consumedRuntimeArguments.Add(
            new ConsumedRuntimeArgument(
                retainedTemp,
                Prune(argumentType),
                PreserveEscapedChildren: true,
                AdoptionFlagTemp: adoptionFlagTemp));
        return retainedTemp;
    }

    // A read of the loop's own parameter, the shape TryGetRuntimeManagedCallArgument resolves
    // last: once the loop admits the parameter to runtime RC, the loop's exit and back edge
    // release it.
    // The parameter types whose retained reference the caller can release outright once the
    // callee's result was copied out: a string, or a type the parameter passthrough normalizes
    // (a record reaching itself through its own fields would inline an unbounded drop).
    private bool IsBorrowedRetainableParameterType(TypeRef parameterType)
        => parameterType is TypeRef.TStr || IsPassthroughNormalizableParameterType(parameterType);

    private bool IsTcoParameterArgument(Expr argument)
        => argument is Expr.Var localVariable
            && _tcoCtx is { } tco
            && Lookup(localVariable.Name) is Binding.Local parameter
            && tco.ParamFacts.TryGetValue(parameter.Slot, out TcoParamStaticFacts? ownership)
            && ownership.HasVisibleBinding;

    // The pattern-binding shape of TryGetRuntimeManagedCallArgument: a depth-1 pattern binding
    // classified a plain call borrow is not a tracked owned value, but the callee's result may
    // still keep it (the classification's safety net — some callee in the chain entry-normalizes
    // and copies the value — does not hold for a callee an ignoring arm disqualified from
    // normalization). Route the binding through the same flag machinery as a protected pattern
    // owner so the caller-side forced retain can fire; a root parameter whose runtime
    // classification is still pending defers exactly like a protected binding's.
    private bool TryGetRuntimeManagedPatternBindingArgument(Expr argument, out int pendingParameterSlot)
    {
        pendingParameterSlot = -1;
        if (argument is Expr.Var variable
            && _tcoCtx is { } tco
            && Lookup(variable.Name) is Binding.Local local
            && tco.TryGetPatternBindingOwnership(local.Slot, out PatternBindingOwnershipFact? ownership)
            && ownership is { RootParameterOrdinal: >= 0 }
            && ownership.RootParameterOrdinal < tco.ParamSlots.Count)
        {
            int rootSlot = tco.ParamSlots[ownership.RootParameterOrdinal];
            if (!tco.IsRuntimeManagedSlot(rootSlot))
            {
                pendingParameterSlot = rootSlot;
            }

            return true;
        }

        return false;
    }

    private bool TryGetRuntimeManagedCallArgument(
        Expr argument,
        int argumentTemp,
        out int pendingParameterSlot)
    {
        pendingParameterSlot = -1;
        if (IsRuntimeManagedResultTemp(argumentTemp)
            || argument is Expr.Var variable
                && LookupOwnedValue(variable.Name) is { RuntimeManaged: true, IsDropped: false })
        {
            return true;
        }

        if (argument is Expr.Var patternVariable
            && LookupOwnedValue(patternVariable.Name) is
            { PerceusPatternOwner: true, IsDropped: false, PerceusRootParameterSlot: >= 0 } patternOwner
            && _tcoCtx is { } patternTco)
        {
            if (patternTco.IsRuntimeManagedSlot(patternOwner.PerceusRootParameterSlot))
            {
                return true;
            }

            pendingParameterSlot = patternOwner.PerceusRootParameterSlot;
            return true;
        }

        if (TryGetRuntimeManagedPatternBindingArgument(argument, out int patternPendingSlot))
        {
            pendingParameterSlot = patternPendingSlot;
            return true;
        }

        if (argument is not Expr.Var localVariable || _tcoCtx is not { } tco)
        {
            return false;
        }

        if (Lookup(localVariable.Name) is not Binding.Local parameter
            || !tco.ParamFacts.TryGetValue(parameter.Slot, out TcoParamStaticFacts? ownership)
            || !ownership.HasVisibleBinding)
        {
            return false;
        }

        if (tco.IsRuntimeManagedSlot(parameter.Slot))
        {
            return true;
        }

        // Eligibility can resolve only after this call's surrounding tail self-call constrains the
        // parameter types. Emit the ownership flag now and replace it with zero during finalization
        // if the completed TCO frame does not admit this parameter to runtime RC.
        pendingParameterSlot = parameter.Slot;
        return true;
    }

    /// <summary>
    /// Whether the saturated call rooted at <paramref name="rootExpr"/> is VERIFIED, from its
    /// callee's actual compiled body, to produce a runtime-managed result. A runtime-managed
    /// result's construction paths copy or retain every consumed-argument part they keep, so the
    /// caller may deep-release its consumed argument; only an arena-placed (or unresolved) result
    /// can carry raw, unretained references into the caller and needs the child-preserving
    /// release. Follows <see cref="TryGetCompiledFunctionResultRuntimeManaged"/>'s contract: an
    /// unresolved answer is never treated as a verified positive.
    /// </summary>
    private bool CalleeCompiledResultVerifiedRuntimeManaged(Expr rootExpr, int argumentCount)
        => (TryResolveKnownFunctionLabel(rootExpr, out string label)
                && TryGetCompiledFunctionResultRuntimeManaged(label, argumentCount, out bool runtimeManaged)
                && runtimeManaged)
            || AppliedLambdaCompiledResultRuntimeManaged(rootExpr, argumentCount);

    // A lambda applied where it is written (`value |> (given (x) -> ...)`) is compiled under its
    // own label just before the call, so its body verifies its result the way a named callee's
    // does. Without it, a list piped into such a lambda was released spine-only and every head
    // the lambda's result did not keep leaked.
    private bool AppliedLambdaCompiledResultRuntimeManaged(Expr rootExpr, int argumentCount)
        => Environment.GetEnvironmentVariable("GRC_NO_APPLIEDLAMBDAVERIFIED") is null
            && rootExpr is Expr.Lambda lambda
            && _appliedLambdaLabels.TryGetValue(lambda, out string? label)
            && TryGetCompiledFunctionResultRuntimeManaged(label, argumentCount, out bool runtimeManaged)
            && runtimeManaged;

    // Whether a consumed argument that is a generic callee's deep-copied list result (see
    // LowerCallDeepCopyOutListResult) must stay with the callee rather than be released here. Before
    // that deep copy such a result was arena-placed and never released, so a callee that borrowed
    // its records into its own arena result (a lowering state record that persists past the call,
    // say) could rely on them staying alive; now the caller owns them, so releasing them after a
    // call whose result was neither normalized here nor produced runtime-managed by the callee, and
    // whose ownership summary is poisoned (its result reach is unknown, so it may keep the list
    // whole or any of its parts), would free memory that result still points at. Such a list is left
    // to the callee's region exactly as its arena predecessor was.
    private bool ConsumedDeepCopiedListStaysWithCallee(
        int temp,
        bool calleeCompiledResultVerifiedRuntimeManaged,
        bool resultNormalized,
        bool calleeResultPoisoned)
        => calleeResultPoisoned
            && !resultNormalized
            && !calleeCompiledResultVerifiedRuntimeManaged
            && GenericDeepCopiedListTemps.Contains(temp);

    // A runtime-managed reference the caller hands to a call and settles after it. A plain
    // consumed argument (AdoptionFlagTemp < 0) is a fresh value released once the result is
    // normalized. A reference handed over for the callee's result to keep — a transferred fresh
    // argument, or the retain of a named argument the callee's result may alias — carries the
    // callee's argument-adoption flag: an adopting callee consumes the reference itself, and
    // otherwise it is released only where the result's normalization copied the result outright.
    private readonly record struct ConsumedRuntimeArgument(
        int Temp,
        TypeRef Type,
        bool PreserveEscapedChildren,
        int AdoptionFlagTemp = -1);

    // `elementCopyingFlagTemp` is the call's result-ownership flag when the result's conditional
    // list copy-out copies the heads on its arena branch (-1 otherwise): on that branch the
    // consumed argument's parts are released with it, since the copied result shares nothing;
    // only the owned branch, whose reference-counted result may still hold those parts, keeps
    // the child-preserving release. `resultCopiedWithElements` says the same of an unconditional
    // list copy-out, after which the parts are released outright. `resultCopySeversArgumentReferences`
    // says the result holds no argument reference at all once copied — on the copy branch of the
    // conditional copy-out `resultCopyFlagTemp` selects (-1 for an unconditional copy or a scalar
    // result) — which is where a reference handed over for the result to keep is released.
    private void LowerCallDropConsumedRuntimeArguments(
        TypeRef resultType,
        IReadOnlyList<ConsumedRuntimeArgument> consumedRuntimeArguments,
        bool calleeCompiledResultVerifiedRuntimeManaged,
        bool resultNormalized,
        bool resultDeepCopied,
        bool calleeResultPoisoned,
        int elementCopyingFlagTemp = -1,
        bool resultCopiedWithElements = false,
        bool resultCopySeversArgumentReferences = false,
        int resultCopyFlagTemp = -1,
        int normalizedOwnedResultTemp = -1,
        bool resultDiscarded = false)
    {
        if (Prune(resultType) is TypeRef.TFun)
        {
            ParkArgumentsHandedToCurryStage(consumedRuntimeArguments);
            return;
        }

        HashSet<int> dropped = [];
        foreach (ConsumedRuntimeArgument argument in consumedRuntimeArguments)
        {
            int temp = argument.Temp;
            TypeRef valueType = Prune(argument.Type);
            if (CanArenaReset(valueType) || !dropped.Add(temp))
            {
                continue;
            }

            if (argument.AdoptionFlagTemp >= 0)
            {
                if (resultDiscarded && DiscardedResultReleaseRuleEnabled && ContainsUnresolvedLayoutType(Prune(resultType), []) && valueType is not TypeRef.TFun)
                {
                    EmitHandedOverArgumentRelease(temp, valueType, argument.AdoptionFlagTemp, -1);
                    continue;
                }

                if (resultCopySeversArgumentReferences)
                {
                    EmitHandedOverArgumentRelease(
                        temp, valueType, argument.AdoptionFlagTemp,
                        HandedOverArgumentResultFlag(resultType, valueType, resultCopyFlagTemp),
                        normalizedOwnedResultTemp);
                }
                else
                {
                    LowerCallDropHandedOverArgumentResultCannotHold(
                        temp, valueType, argument.AdoptionFlagTemp, resultType,
                        calleeCompiledResultVerifiedRuntimeManaged, resultDeepCopied, resultCopiedWithElements);
                    HandOverArgumentKeptByArenaResultToOwnedSlot(temp, valueType, argument.AdoptionFlagTemp, resultType, calleeCompiledResultVerifiedRuntimeManaged);
                }

                continue;
            }

            if (!ConsumedDeepCopiedListStaysWithCallee(
                    temp,
                    calleeCompiledResultVerifiedRuntimeManaged,
                    resultNormalized,
                    calleeResultPoisoned))
            {
                LowerCallDropConsumedRuntimeArgument(
                    temp,
                    valueType,
                    argument.PreserveEscapedChildren,
                    calleeCompiledResultVerifiedRuntimeManaged,
                    resultDeepCopied,
                    elementCopyingFlagTemp,
                    resultCopiedWithElements,
                    resultType);
            }
        }
    }

    // A curry stage's result is a closure whose environment keeps the argument (`devirt(known)` handed
    // to a map): a stage that does not adopt a reference stores the pointer in an arena environment,
    // so the reference handed over for the final result waits in an owned slot, released once the
    // function's result or the loop's successors hold references of their own, as one kept by an
    // arena result does. Released by nobody, every such call left the whole argument behind. A fresh
    // argument the caller keeps (no adoption flag: an adopting stage was handed a retain of its own)
    // waits in an owned slot the same way, unconditionally, since a saturated call would have
    // released it after the call and a partial one leaves it to the stage's closure.
    private void ParkArgumentsHandedToCurryStage(IReadOnlyList<ConsumedRuntimeArgument> consumedRuntimeArguments)
    {
        if (!GeneralRcEnabled || Environment.GetEnvironmentVariable("GRC_NO_CURRYSTAGESLOT") is not null)
        {
            return;
        }

        bool parkFresh = Environment.GetEnvironmentVariable("GRC_NO_CURRYSTAGEFRESHSLOT") is null;
        HashSet<int> parked = [];
        foreach (ConsumedRuntimeArgument argument in consumedRuntimeArguments)
        {
            TypeRef valueType = Prune(argument.Type);
            if ((argument.AdoptionFlagTemp < 0 && !parkFresh)
                || CanArenaReset(valueType)
                || valueType is TypeRef.TFun
                || ContainsUnresolvedLayoutType(valueType, [])
                || !parked.Add(argument.Temp))
            {
                continue;
            }

            int ownedSlot = NewLocal();
            Emit(new IrInst.StoreLocal(ownedSlot, argument.Temp));
            if (argument.AdoptionFlagTemp >= 0)
            {
                string keptLabel = NewLabel("rc_curry_stage_kept");
                Emit(new IrInst.JumpIfFalse(argument.AdoptionFlagTemp, keptLabel));
                int zeroTemp = NewTemp();
                Emit(new IrInst.LoadConstInt(zeroTemp, 0));
                Emit(new IrInst.StoreLocal(ownedSlot, zeroTemp));
                Emit(new IrInst.Label(keptLabel));
            }

            RegisterGeneralRcOwnedSlot(ownedSlot, valueType);
        }
    }

    // A reference handed over for the callee's result to keep, where the result is an arena value
    // that may hold the argument and that the caller does not copy at the call: the arena result
    // never releases what it holds, so the reference goes to an owned slot instead, released once
    // the function's result or the loop's successors hold references of their own (a successor
    // copied at the back edge, a result normalized at the return). A callee that adopted the
    // reference consumed it, so the slot is left empty. A result of unresolved layout (a closure
    // parameter applied in a generic body) may hold the argument as anything, so the slot is
    // released only where the function's own result is out of that call's reach: a body that
    // forwards the call's result keeps the reference to the end.
    private void HandOverArgumentKeptByArenaResultToOwnedSlot(int temp, TypeRef valueType, int adoptionFlagTemp, TypeRef resultType, bool resultVerifiedRuntimeManaged)
    {
        if (!GeneralRcEnabled
            || Environment.GetEnvironmentVariable("GRC_NO_HANDEDSLOT") is not null
            || resultVerifiedRuntimeManaged
            || valueType is TypeRef.TFun
            || ContainsUnresolvedLayoutType(valueType, [])
            || (ContainsUnresolvedLayoutType(Prune(resultType), []) && !UnresolvedResultHandedSlotRuleEnabled)
            || !CallResultMayContainArgumentType(resultType, valueType, new HashSet<string>(StringComparer.Ordinal)))
        {
            return;
        }

        KeepHandedOverArgumentInOwnedSlot(temp, valueType, adoptionFlagTemp);
    }

    // The owned slot a handed-over reference waits in until the function's result or the loop's
    // successors hold references of their own; a callee that adopted the reference consumed it, so
    // the slot is left empty.
    private void KeepHandedOverArgumentInOwnedSlot(int temp, TypeRef valueType, int adoptionFlagTemp, bool handedOverParts = false)
    {
        int ownedSlot = NewLocal();
        Emit(new IrInst.StoreLocal(ownedSlot, temp));
        string keptLabel = NewLabel("rc_handed_over_kept");
        Emit(new IrInst.JumpIfFalse(adoptionFlagTemp, keptLabel));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreLocal(ownedSlot, zeroTemp));
        Emit(new IrInst.Label(keptLabel));
        GeneralRcOwnedSlot owned = RegisterGeneralRcOwnedSlot(ownedSlot, valueType);
        if (handedOverParts)
        {
            _generalRcOwnedSlots[_generalRcOwnedSlots.IndexOf(owned)] = owned with { HandedOverParts = true };
        }
    }

    // A reference handed over for the callee's result to keep, where the result's type has no place
    // for the argument itself but may hold its parts and the result is an arena value the caller does
    // not copy at the call: the arena result holds the parts as raw references, so the argument goes
    // to an owned slot and is released with its parts once the function's result or the loop's
    // successors hold references of their own, where releasing only its spine at the call would leave
    // one reference on every part the result did not keep.
    private static bool HandedOverPartsSlotRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_HANDEDPARTSSLOT") is null;

    // A call whose result an applied lambda discards (`body(x) |> (given (_) -> ...)`): nothing reads
    // the result, so a reference handed over for it to keep is released right after the call when
    // the callee did not adopt it, whatever the result's layout. Owned slots, which wait for the
    // function's result, exist only under the general contract; this release holds without it.
    private readonly HashSet<Expr> _discardedResultCalls = new(ReferenceEqualityComparer.Instance);

    private void NoteDiscardedResultArgument(Expr rootExpr, List<Expr> collectedArgs)
    {
        if (DiscardedResultReleaseRuleEnabled
            && collectedArgs.Count == 1
            && rootExpr is Expr.Lambda { ParamName: "_" }
            && StripOrSelf(collectedArgs[0]) is Expr.Call discarded)
        {
            _discardedResultCalls.Add(discarded);
        }
    }

    private static bool DiscardedResultReleaseRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_DISCARDEDRESULTRELEASE") is null;

    private static bool UnresolvedResultHandedSlotRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_UNRESOLVEDHANDEDSLOT") is null;

    // A reference handed over for the callee's result to keep is not in a result whose type has no
    // place for a value of the argument's type: a callee that did not adopt it left it with the
    // caller, which releases it here. The result may still hold the argument's parts, so the
    // release is the ordinary consumed argument's, child-preserving when a part could be in it.
    private void LowerCallDropHandedOverArgumentResultCannotHold(
        int temp,
        TypeRef valueType,
        int adoptionFlagTemp,
        TypeRef resultType,
        bool calleeCompiledResultVerifiedRuntimeManaged,
        bool resultDeepCopied,
        bool resultCopiedWithElements)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_HANDEDTYPE") is not null
            || valueType is TypeRef.TFun
            || ContainsUnresolvedLayoutType(valueType, [])
            || ContainsUnresolvedLayoutType(Prune(resultType), [])
            || CallResultMayContainArgumentType(resultType, valueType, new HashSet<string>(StringComparer.Ordinal)))
        {
            return;
        }

        bool resultMayHoldParts = HeapPartTypes(valueType).Exists(part =>
            CallResultMayContainArgumentType(resultType, part, new HashSet<string>(StringComparer.Ordinal)));
        if (resultMayHoldParts
            && GeneralRcEnabled
            && HandedOverPartsSlotRuleEnabled
            && !calleeCompiledResultVerifiedRuntimeManaged
            && !resultDeepCopied
            && !resultCopiedWithElements)
        {
            KeepHandedOverArgumentInOwnedSlot(temp, valueType, adoptionFlagTemp, handedOverParts: true);
            return;
        }

        string adoptedLabel = NewLabel("rc_handed_over_adopted");
        string releaseLabel = NewLabel("rc_handed_over_release");
        Emit(new IrInst.JumpIfFalse(adoptionFlagTemp, releaseLabel));
        Emit(new IrInst.Jump(adoptedLabel));
        Emit(new IrInst.Label(releaseLabel));
        LowerCallDropConsumedRuntimeArgument(
            temp,
            valueType,
            preserveEscapedChildren: resultMayHoldParts,
            calleeCompiledResultVerifiedRuntimeManaged,
            resultDeepCopied,
            elementCopyingFlagTemp: -1,
            resultCopiedWithElements,
            resultType);
        Emit(new IrInst.Label(adoptedLabel));
    }

    private void LowerCallDropConsumedRuntimeArgument(
        int temp,
        TypeRef valueType,
        bool preserveEscapedChildren,
        bool calleeCompiledResultVerifiedRuntimeManaged,
        bool resultDeepCopied,
        int elementCopyingFlagTemp,
        bool resultCopiedWithElements,
        TypeRef? resultType)
    {
        if (valueType is TypeRef.TFun)
        {
            Emit(new IrInst.CleanupResource(temp, "Function"));
            Emit(new IrInst.RcDrop(temp, "Function", RuntimeManaged: true));
        }
        else if (preserveEscapedChildren && !calleeCompiledResultVerifiedRuntimeManaged && !resultDeepCopied && !resultCopiedWithElements && !IsCopyTypeResultHoldingNoPart(resultType))
        {
            // The callee's result is arena-placed (or unresolved): it may carry raw,
            // unretained references to this argument's parts, so give up only the references
            // the caller still owns. A verified runtime-managed result copied or retained
            // whatever it kept, and a deep-copied result copied every element and its parts
            // out of the window, so the plain deep release below is both safe and required —
            // skipping head drops there leaks one reference per kept part (caught by the
            // consumed-tuple-head RSS plateau test and the generic append churn fixture).
            if (elementCopyingFlagTemp >= 0)
            {
                EmitConsumedArgumentDropByResultBranch(temp, valueType, elementCopyingFlagTemp, resultType);
            }
            else
            {
                EmitRuntimeManagedChildPreservingDrop(temp, valueType, resultType);
            }
        }
        else
        {
            EmitRuntimeManagedChildDrop(temp, valueType);
        }
    }

    // A result of a copy type (an integer, a boolean) holds no reference to any part of an argument,
    // so a consumed argument is released whole. Released child-preserving, a multi-constructor
    // argument (a tree) gave up only its root cell and left every child behind.
    private bool IsCopyTypeResultHoldingNoPart(TypeRef? resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_SCALARRESULTWHOLEARGDROP") is null
            && resultType is not null
            && CanArenaReset(Prune(resultType));

    // Releases a reference handed to the callee for its result to keep, now that the caller has
    // copied the result outright and the copy holds none of it. An adopting callee (the adoption
    // flag reads true) consumed the reference itself, and on the owned branch of a conditional
    // copy-out (the result flag reads true) a result that may capture the argument keeps the
    // reference where it is.
    // `resultTemp`, when given, is a result owned on every path that can hold the argument only as
    // itself: a callee that did not adopt the reference and did not return it left it with the caller.
    private void EmitHandedOverArgumentRelease(int temp, TypeRef valueType, int adoptionFlagTemp, int resultCopyFlagTemp, int resultTemp = -1)
    {
        string notAdoptedLabel = NewLabel("rc_handed_over_not_adopted");
        string doneLabel = NewLabel("rc_handed_over_done");
        Emit(new IrInst.JumpIfFalse(adoptionFlagTemp, notAdoptedLabel));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(notAdoptedLabel));
        if (resultTemp >= 0)
        {
            string releaseLabel = NewLabel("rc_handed_over_not_result");
            int isResultTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(isResultTemp, resultTemp, temp));
            Emit(new IrInst.JumpIfFalse(isResultTemp, releaseLabel));
            Emit(new IrInst.Jump(doneLabel));
            Emit(new IrInst.Label(releaseLabel));
        }
        if (resultCopyFlagTemp >= 0)
        {
            string copiedLabel = NewLabel("rc_handed_over_copied");
            Emit(new IrInst.JumpIfFalse(resultCopyFlagTemp, copiedLabel));
            Emit(new IrInst.Jump(doneLabel));
            Emit(new IrInst.Label(copiedLabel));
        }

        EmitRuntimeManagedChildDrop(temp, valueType);
        Emit(new IrInst.Label(doneLabel));
    }

    // The result-ownership flag that decides whether a handed-over reference stays with the callee's
    // reference-counted result, or -1 when the result cannot hold it without a reference of its
    // own. A reference-counted cell owns every part it points at, so only a result that may capture
    // the argument in a closure (or hold it as a value of a still-unresolved type) keeps the
    // reference; any other one is self-owning, and keeping the reference with it would leak it
    // whenever the result is not the argument itself.
    private int HandedOverArgumentResultFlag(TypeRef resultType, TypeRef argumentType, int resultCopyFlagTemp)
        => CallResultMayContainArgumentType(resultType, Prune(argumentType), new HashSet<string>(StringComparer.Ordinal))
            && CallResultMayContainArgumentType(resultType, new TypeRef.TNever(), new HashSet<string>(StringComparer.Ordinal))
            ? resultCopyFlagTemp
            : -1;

    // Whether a value of `argumentType` could be reachable inside a result of `resultType`. An
    // unresolved variable or a rigid type parameter stands for a type that could be anything, and a
    // function value can have captured anything, so both answer yes.
    private bool CallResultMayContainArgumentType(TypeRef resultType, TypeRef argumentType, HashSet<string> expandedTypeNames)
        => TypeMayContainArgumentType(resultType, argumentType, expandedTypeNames, instantiated: true);

    // A named type's fields are read at its instantiation (`instantiated`), so a field of its own
    // type parameter is the argument in its place; the loop placement's sibling question reads them
    // as declared, where such a field may hold a value of any type.
    private bool TypeMayContainArgumentType(TypeRef resultType, TypeRef argumentType, HashSet<string> expandedTypeNames, bool instantiated)
    {
        TypeRef pruned = Prune(resultType);
        if (pruned is TypeRef.TVar or TypeRef.TTypeParam or TypeRef.TFun
            || TypesStructurallyEqual(pruned, argumentType))
        {
            return true;
        }

        foreach (TypeRef component in StructuralComponentTypes(pruned))
        {
            if (TypeMayContainArgumentType(component, argumentType, expandedTypeNames, instantiated))
            {
                return true;
            }
        }

        // A named type's fields are not visible in its type arguments, so expand its constructors —
        // once per type name on this walk, which is what stops a recursive type unfolding forever.
        // Its type arguments are walked above every time regardless, so the same generic type at two
        // different instantiations still has both of them compared.
        if (pruned is not TypeRef.TNamedType named || !expandedTypeNames.Add(named.Symbol.Name))
        {
            return false;
        }

        return named.Symbol.Constructors.Any(constructor =>
            Enumerable.Range(0, constructor.Arity).Any(index =>
                TypeMayContainArgumentType(
                    InstantiatedFieldType(constructor, index, named, instantiated),
                    argumentType,
                    expandedTypeNames,
                    instantiated)));
    }

    private TypeRef InstantiatedFieldType(ConstructorSymbol constructor, int index, TypeRef.TNamedType named, bool instantiated)
        => instantiated
            && Environment.GetEnvironmentVariable("GRC_NO_FIELDINSTANCE") is null
            && named.TypeArgs.Count == named.Symbol.TypeParameters.Count
                ? InstantiateConstructorParameterType(constructor, index, named)
                : constructor.ParameterTypes[index];

    // The types structurally reachable from a type without expanding a named type's declaration.
    private static IEnumerable<TypeRef> StructuralComponentTypes(TypeRef type)
    {
        switch (type)
        {
            case TypeRef.TList list:
                yield return list.Element;
                break;
            case TypeRef.TPtr pointer:
                yield return pointer.Pointee;
                break;
            case TypeRef.TTuple tuple:
                foreach (TypeRef element in tuple.Elements)
                {
                    yield return element;
                }

                break;
            case TypeRef.TNamedType named:
                foreach (TypeRef typeArgument in named.TypeArgs)
                {
                    yield return typeArgument;
                }

                break;
            default:
                break;
        }
    }

    // The consumed argument's release chosen by the call's result branch: the owned branch (the
    // callee returned a reference-counted result that may hold the argument's parts) keeps the
    // child-preserving release, the copied branch (the arena result was copied out with its
    // heads) releases the argument with its parts.
    private void EmitConsumedArgumentDropByResultBranch(
        int temp,
        TypeRef valueType,
        int resultFlagTemp,
        TypeRef? resultType)
    {
        string copiedLabel = NewLabel("rc_consumed_copied");
        string doneLabel = NewLabel("rc_consumed_done");
        Emit(new IrInst.JumpIfFalse(resultFlagTemp, copiedLabel));
        EmitRuntimeManagedChildPreservingDrop(temp, valueType, resultType);
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(copiedLabel));
        EmitRuntimeManagedChildDrop(temp, valueType);
        Emit(new IrInst.Label(doneLabel));
    }

    private static bool EmittedBorrowedCallsEnabled => Environment.GetEnvironmentVariable("GRC_NO_EMITTEDBORROWCALL") is null;

    private bool IsKnownRuntimeNormalizedFunctionArgument(Expr rootExpr, int argumentIndex)
    {
        if (!TryResolveKnownFunctionLabel(rootExpr, out string label))
        {
            return false;
        }

        for (int i = 0; i < argumentIndex; i++)
        {
            if (!_functionReturnedClosureLabels.TryGetValue(label, out string? nextLabel))
            {
                return false;
            }

            label = nextLabel;
        }

        return _runtimeNormalizedFunctionArgumentLabels.Contains(label);
    }

    private void EmitClosureCall(
        int target,
        int closureTemp,
        int argumentTemp,
        bool borrowsArgument,
        int runtimeManagedArgumentFlagTemp = -1,
        bool requestsArenaResult = false,
        int[]? tupleResultParts = null)
    {
        if (requestsArenaResult)
        {
            runtimeManagedArgumentFlagTemp = EmitArenaResultRequestWord(runtimeManagedArgumentFlagTemp);
        }

        TupleResultPartsRequest? tupleResultPartsRequest = null;
        if (tupleResultParts is not null)
        {
            runtimeManagedArgumentFlagTemp = EmitTupleResultPartsRequestWord(runtimeManagedArgumentFlagTemp, tupleResultParts, out tupleResultPartsRequest);
        }

        var callInstruction = new IrInst.CallClosure(
            target,
            closureTemp,
            argumentTemp,
            runtimeManagedArgumentFlagTemp);
        Emit(callInstruction);
        if (borrowsArgument)
        {
            // Emit may re-create the instruction with its source location; placement looks the
            // call up by reference, so the one in the instruction list is the one recorded.
            _borrowedArgumentCalls.Add(_inst[^1] is IrInst.CallClosure emitted && EmittedBorrowedCallsEnabled ? emitted : callInstruction);
        }

        // Emit may re-create the instruction with its source location, so the emitted one is kept.
        if (requestsArenaResult && _inst[^1] is IrInst.CallClosure emittedCall)
        {
            _arenaResultRequestingCalls.Add(emittedCall);
        }

        if (tupleResultPartsRequest is not null && _inst[^1] is IrInst.CallClosure requestingCall)
        {
            _tupleResultPartsRequests[requestingCall] = tupleResultPartsRequest;
        }
    }

    // Restore arena after the call chain completes.
    // - Copy-type result (Int, Float, Bool): all allocations from the call
    //   chain are unreachable → reclaim via RestoreArenaState + ReclaimArenaChunks.
    // - Self-contained heap result (String, List with safe element, Closure,
    //   ADT with copy-type fields): restore pointer → copy-out → reclaim chunks
    //   (source stays readable until ReclaimArenaChunks frees the old OS chunks).
    // GetCallCopyOutKind found no fixed ListHeadCopyKind for this result: either it genuinely never
    // needs a copy (a closure result, an opaque/resource ADT), or its type still holds an unresolved
    // inference variable, or it is a list whose element only the recursive deep-copy machinery can
    // express (see CanEmitRuntimeManagedListElementDeepCopy). Route each case to its own handling
    // instead of silently leaving the result unnormalized.
    private int LowerUncoveredCallResultCopyOut(
        int callWmCursorSlot,
        int callWmEndSlot,
        int callPreRestoreEndSlot,
        int currentTemp,
        TypeRef callResultType,
        int runtimeManagedResultFlagTemp,
        bool calleeResultElementIsGeneric,
        out bool resultNormalized,
        out bool resultDeepCopied)
    {
        resultNormalized = false;
        resultDeepCopied = false;
        if (runtimeManagedResultFlagTemp >= 0
            && Prune(callResultType) is TypeRef.TNamedType
            && (CanNormalizeIntoOwnedRuntimeValue(callResultType) || IsDeepCopiedOnlyCallResultAdt(callResultType)))
        {
            resultNormalized = true;
            return LowerCallConditionalNormalizeResult(
                callWmCursorSlot,
                callWmEndSlot,
                callPreRestoreEndSlot,
                currentTemp,
                callResultType,
                runtimeManagedResultFlagTemp);
        }

        if ((calleeResultElementIsGeneric || runtimeManagedResultFlagTemp >= 0)
            && Prune(callResultType) is TypeRef.TList deepCopyResultList
            && !CanArenaReset(Prune(deepCopyResultList.Element))
            && CanEmitRuntimeManagedListElementDeepCopy(deepCopyResultList.Element))
        {
            resultNormalized = true;
            resultDeepCopied = true;
            int deepCopiedTemp = LowerCallDeepCopyOutListResult(
                callWmCursorSlot,
                callWmEndSlot,
                callPreRestoreEndSlot,
                currentTemp,
                deepCopyResultList.Element,
                runtimeManagedResultFlagTemp);
            GenericDeepCopiedListTemps.Add(deepCopiedTemp);
            return deepCopiedTemp;
        }

        return ContainsUnresolvedLayoutType(callResultType, [])
            ? DeferCallResultCopyOut(
                callWmCursorSlot,
                callWmEndSlot,
                callPreRestoreEndSlot,
                currentTemp,
                callResultType,
                runtimeManagedResultFlagTemp,
                calleeResultElementIsGeneric)
            : currentTemp;
    }

    // A value of a type with one constructor and no fields carries nothing but its tag, so its
    // reference-counted form is the program's one shared immortal cell for that tag: copying it
    // out of a call's window gave every call a fresh cell no caller released.
    private bool IsSoleNullaryConstructorType(TypeRef type)
        => Environment.GetEnvironmentVariable("GRC_NO_NULLARYRESULTCELL") is null
            && Prune(type) is TypeRef.TNamedType { Symbol.Constructors: [{ Arity: 0 }] } named
            && !IsTaglessAdt(named)
            && !BuiltinRegistry.IsResourceTypeName(named.Symbol.Name);

    private static bool NullaryNormalizationCellRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_NULLARYNORMALIZATIONCELL") is null;

    // A normalization copy of a sole nullary constructor value (an arena Unit joined out of a match
    // arm, a loop argument, an aggregate field) is the shared immortal cell for its tag, like the
    // call and scope copy-outs: a fresh copy is a cell that no owner of the joined value releases.
    private bool IsImmortalNullaryNormalizationType(TypeRef type)
        => NullaryNormalizationCellRuleEnabled && IsSoleNullaryConstructorType(type);

    private bool TryEmitImmortalNullaryNormalization(int destTemp, TypeRef type)
    {
        if (!IsImmortalNullaryNormalizationType(type))
        {
            return false;
        }

        Emit(new IrInst.AllocAdt(destTemp, Tag: 0, FieldCount: 0, RuntimeManaged: true));
        return true;
    }

    private void EmitAdtRcNormalizationCopy(int destTemp, int sourceTemp, int sizeBytes, TypeRef.TNamedType named)
    {
        if (!TryEmitImmortalNullaryNormalization(destTemp, named))
        {
            Emit(new IrInst.CopyOutArena(
                destTemp,
                sourceTemp,
                sizeBytes,
                RuntimeManaged: true,
                IrInst.CopyOutPurpose.RcNormalization));
        }
    }

    // `resultNormalized` reports whether the result was copied out of the call's window here (a
    // copy-out or deep copy, unconditionally or on the arena branch of a runtime-managed flag),
    // so nothing reachable from it can still borrow the call's consumed arguments; a result handed
    // back untouched (runtime-managed or copy-typed, or with no copy-out strategy) or deferred to a
    // placeholder may still hold such borrows. `resultDeepCopied` narrows that to the generic list
    // deep copy, which copies every element and its owned parts: after it the result shares
    // nothing with the consumed arguments, whose parts may then be released along with them.
    private int LowerCallRestoreArena(
        int callWmCursorSlot,
        int callWmEndSlot,
        int currentTemp,
        TypeRef callResultType,
        bool runtimeManagedResult,
        int runtimeManagedResultFlagTemp,
        bool calleeResultElementIsGeneric,
        out bool resultNormalized,
        out bool resultDeepCopied)
    {
        resultNormalized = false;
        resultDeepCopied = false;
        int callPreRestoreEndSlot = NewLocal();
        if (runtimeManagedResult || CanArenaReset(callResultType))
        {
            // A pending one-shot post (and everything it captures) lives in this window's
            // allocations; skip the reclaim while any is outstanding.
            var callResetSkipLabel = BeginLivePostsGuard();
            Emit(new IrInst.RestoreArenaState(callWmCursorSlot, callWmEndSlot, callPreRestoreEndSlot));
            Emit(new IrInst.ReclaimArenaChunks(callWmEndSlot, callPreRestoreEndSlot));
            EndLivePostsGuard(callResetSkipLabel);
            return currentTemp;
        }

        var callCopyOutKind = GetCallCopyOutKind(
            callResultType,
            out int callCopySize,
            out IrInst.ListHeadCopyKind listHeadCopy);
        if (callCopyOutKind == CopyOutKind.None)
        {
            return LowerUncoveredCallResultCopyOut(
                callWmCursorSlot,
                callWmEndSlot,
                callPreRestoreEndSlot,
                currentTemp,
                callResultType,
                runtimeManagedResultFlagTemp,
                calleeResultElementIsGeneric,
                out resultNormalized,
                out resultDeepCopied);
        }

        resultNormalized = true;
        if (runtimeManagedResultFlagTemp >= 0)
        {
            return LowerCallConditionalCopyOutResult(
                callWmCursorSlot,
                callWmEndSlot,
                callPreRestoreEndSlot,
                currentTemp,
                runtimeManagedResultFlagTemp,
                callCopyOutKind,
                listHeadCopy,
                callCopySize,
                callResultType);
        }

        return LowerCallCopyOutResult(
            callWmCursorSlot,
            callWmEndSlot,
            callPreRestoreEndSlot,
            currentTemp,
            callCopyOutKind,
            listHeadCopy,
            callCopySize,
            callResultType);
    }

    private int LowerCallConditionalCopyOutResult(
        int callWmCursorSlot,
        int callWmEndSlot,
        int callPreRestoreEndSlot,
        int currentTemp,
        int runtimeManagedResultFlagTemp,
        CopyOutKind callCopyOutKind,
        IrInst.ListHeadCopyKind listHeadCopy,
        int callCopySize,
        TypeRef? resultType = null)
    {
        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, currentTemp));
        EmitPostGuardedArenaRestore(callWmCursorSlot, callWmEndSlot, callPreRestoreEndSlot);

        string copyLabel = NewLabel("call_copy_arena_result");
        string reclaimLabel = NewLabel("call_reclaim_owned_result");
        Emit(new IrInst.JumpIfFalse(runtimeManagedResultFlagTemp, copyLabel));
        Emit(new IrInst.Jump(reclaimLabel));
        Emit(new IrInst.Label(copyLabel));
        int copiedTemp = EmitRuntimeManagedResultCopyOut(currentTemp, callCopyOutKind, listHeadCopy, callCopySize, resultType);
        Emit(new IrInst.StoreLocal(resultSlot, copiedTemp));
        Emit(new IrInst.Label(reclaimLabel));
        EmitPostGuardedArenaReclaim(callWmEndSlot, callPreRestoreEndSlot);

        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        return resultTemp;
    }

    // A record result with no fixed copy-out (a record holding a list of records) from a callee that
    // hands its result over owned but whose placement is settled only at run time: a callee still
    // being lowered, or one reached through a closure. An arena result is copied into an owned
    // reference-counted graph, a reference-counted one is taken over as it is, so the result is
    // owned on both paths and no consumer retains a reference the callee already gave up.
    private int LowerCallConditionalNormalizeResult(
        int callWmCursorSlot,
        int callWmEndSlot,
        int callPreRestoreEndSlot,
        int currentTemp,
        TypeRef callResultType,
        int runtimeManagedResultFlagTemp)
    {
        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, currentTemp));

        string copyLabel = NewLabel("call_normalize_arena_result");
        string ownedLabel = NewLabel("call_owned_result");
        Emit(new IrInst.JumpIfFalse(runtimeManagedResultFlagTemp, copyLabel));
        Emit(new IrInst.Jump(ownedLabel));
        Emit(new IrInst.Label(copyLabel));
        int copiedTemp = EmitRuntimeManagedTcoParamCopyByCopy(currentTemp, Prune(callResultType));
        Emit(new IrInst.StoreLocal(resultSlot, copiedTemp));
        Emit(new IrInst.Label(ownedLabel));
        // The copy walks the result's children, and a child's own normalization allocates: the arena
        // is rewound only once every path is past that, or the rewound cursor would hand the copy
        // the bytes it is still reading from.
        EmitPostGuardedArenaRestore(callWmCursorSlot, callWmEndSlot, callPreRestoreEndSlot);
        EmitPostGuardedArenaReclaim(callWmEndSlot, callPreRestoreEndSlot);

        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        MarkRuntimeManagedTemp(resultTemp);
        _normalizedOwnedCallResultTemp = resultTemp;
        return resultTemp;
    }

    // The temp the last conditional normalization produced (temps are numbered per function, so
    // only the current one is kept): a result owned on both of its branches, which holds a
    // handed-over argument only as itself.
    private int _normalizedOwnedCallResultTemp = -1;

    // Normalizes an arena-placed call result into an independently owned reference-counted graph,
    // copying list heads according to the resolved head kind.
    private int EmitRuntimeManagedResultCopyOut(
        int sourceTemp,
        CopyOutKind copyOutKind,
        IrInst.ListHeadCopyKind listHeadCopy,
        int copySize,
        TypeRef? resultType = null)
    {
        int copiedTemp = NewTemp();
        if (copyOutKind == CopyOutKind.Shallow && resultType is { } nullaryType && IsSoleNullaryConstructorType(nullaryType))
        {
            Emit(new IrInst.AllocAdt(copiedTemp, Tag: 0, FieldCount: 0, RuntimeManaged: true));
        }
        else if (copyOutKind == CopyOutKind.List)
        {
            Emit(new IrInst.CopyOutList(
                copiedTemp,
                sourceTemp,
                listHeadCopy,
                RuntimeManaged: true,
                IrInst.CopyOutPurpose.RcNormalization));
        }
        else
        {
            Emit(new IrInst.CopyOutArena(
                copiedTemp,
                sourceTemp,
                copySize,
                RuntimeManaged: true,
                IrInst.CopyOutPurpose.RcNormalization));
        }

        return copiedTemp;
    }

    // A call result list whose element GetCallCopyOutKind cannot express through the fixed
    // ListHeadCopyKind set (a tuple, a named record/ADT, Bytes/BigInt, or a list nested over one of
    // those — see CanEmitRuntimeManagedListElementDeepCopy) still needs the same normalize-or-skip
    // decision as an ordinary call result: with a dynamic ownership flag, normalize only on the
    // arena-sourced branch; without one (no flag was ever produced for this call), the result may be
    // arena-built and must be normalized unconditionally. Both branches route through
    // EmitRuntimeManagedTcoListDeepCopy — the same recursive per-element deep copy the TCO
    // parameter-entry path already uses for this exact element shape — so a generic function's
    // returned list is retained exactly like a monomorphic one's.
    private int LowerCallDeepCopyOutListResult(
        int callWmCursorSlot,
        int callWmEndSlot,
        int callPreRestoreEndSlot,
        int currentTemp,
        TypeRef elementType,
        int runtimeManagedResultFlagTemp)
    {
        if (runtimeManagedResultFlagTemp < 0)
        {
            EmitPostGuardedArenaRestore(callWmCursorSlot, callWmEndSlot, callPreRestoreEndSlot);
            int unconditionallyCopiedTemp = EmitRuntimeManagedCallResultListDeepCopy(currentTemp, elementType);
            EmitPostGuardedArenaReclaim(callWmEndSlot, callPreRestoreEndSlot);
            return unconditionallyCopiedTemp;
        }

        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, currentTemp));
        EmitPostGuardedArenaRestore(callWmCursorSlot, callWmEndSlot, callPreRestoreEndSlot);

        string copyLabel = NewLabel("call_deep_copy_arena_result");
        string reclaimLabel = NewLabel("call_reclaim_owned_result");
        Emit(new IrInst.JumpIfFalse(runtimeManagedResultFlagTemp, copyLabel));
        Emit(new IrInst.Jump(reclaimLabel));
        Emit(new IrInst.Label(copyLabel));
        int copiedTemp = EmitRuntimeManagedTcoListDeepCopy(currentTemp, elementType);
        Emit(new IrInst.StoreLocal(resultSlot, copiedTemp));
        Emit(new IrInst.Label(reclaimLabel));
        EmitPostGuardedArenaReclaim(callWmEndSlot, callPreRestoreEndSlot);

        // Owned on both paths: the reference-counted result taken over as it is, the arena one
        // rebuilt with references of its own.
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        MarkRuntimeManagedTemp(resultTemp);
        return resultTemp;
    }

    private int LowerCallCopyOutResult(
        int callWmCursorSlot,
        int callWmEndSlot,
        int callPreRestoreEndSlot,
        int currentTemp,
        CopyOutKind callCopyOutKind,
        IrInst.ListHeadCopyKind listHeadCopy,
        int callCopySize,
        TypeRef? resultType = null,
        bool arenaOnly = false)
    {
        // With capabilities in the program the copy-out is conditional on no post being
        // pending, so the result is routed through a local slot that the skipped path
        // leaves holding the original pointer.
        int callGuardResultSlot = -1;
        string? callCopySkipLabel = null;
        if (CapabilityGlobalCount > 0)
        {
            callGuardResultSlot = NewLocal();
            Emit(new IrInst.StoreLocal(callGuardResultSlot, currentTemp));
            callCopySkipLabel = BeginLivePostsGuard();
        }

        Emit(new IrInst.RestoreArenaState(callWmCursorSlot, callWmEndSlot, callPreRestoreEndSlot));
        int copyDest = NewTemp();
        bool normalizeToRuntimeOwnership = !arenaOnly && AllowsAsyncIndependentRcPlacement
            && AllowsOrdinaryRcPlacement
            && callCopyOutKind is CopyOutKind.Shallow or CopyOutKind.List;
        switch (callCopyOutKind)
        {
            case CopyOutKind.Shallow when normalizeToRuntimeOwnership && resultType is { } nullaryType && IsSoleNullaryConstructorType(nullaryType):
                Emit(new IrInst.AllocAdt(copyDest, Tag: 0, FieldCount: 0, RuntimeManaged: true));
                break;
            case CopyOutKind.Shallow:
                Emit(new IrInst.CopyOutArena(
                    copyDest,
                    currentTemp,
                    callCopySize,
                    RuntimeManaged: normalizeToRuntimeOwnership,
                    normalizeToRuntimeOwnership
                        ? IrInst.CopyOutPurpose.RcNormalization
                        : IrInst.CopyOutPurpose.ArenaCallBoundary));
                break;
            case CopyOutKind.List:
                Emit(new IrInst.CopyOutList(
                    copyDest,
                    currentTemp,
                    listHeadCopy,
                    RuntimeManaged: normalizeToRuntimeOwnership,
                    normalizeToRuntimeOwnership
                        ? IrInst.CopyOutPurpose.RcNormalization
                        : IrInst.CopyOutPurpose.ArenaCallBoundary));
                break;
        }
        if (normalizeToRuntimeOwnership)
        {
            MarkRuntimeManagedTemp(copyDest);
        }
        Emit(new IrInst.ReclaimArenaChunks(callWmEndSlot, callPreRestoreEndSlot));
        if (callGuardResultSlot >= 0)
        {
            Emit(new IrInst.StoreLocal(callGuardResultSlot, copyDest));
            EndLivePostsGuard(callCopySkipLabel);
            int guardedResultTemp = NewTemp();
            Emit(new IrInst.LoadLocal(guardedResultTemp, callGuardResultSlot));
            return guardedResultTemp;
        }

        return copyDest;
    }

    // Routes a call result whose copy-out kind is still undecidable through a local slot and leaves a
    // placeholder where the copy-out block belongs. The result is read back out of the slot, so the
    // block resolved later can replace the slot's value with the normalized copy without touching any
    // instruction emitted after it.
    private int DeferCallResultCopyOut(
        int callWmCursorSlot,
        int callWmEndSlot,
        int callPreRestoreEndSlot,
        int currentTemp,
        TypeRef callResultType,
        int runtimeManagedResultFlagTemp,
        bool calleeResultElementIsGeneric = false)
    {
        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, currentTemp));
        int pendingId = _nextCallResultCopyOutId++;
        _pendingCallResultCopyOuts[pendingId] = new PendingCallResultCopyOut(
            callWmCursorSlot,
            callWmEndSlot,
            callPreRestoreEndSlot,
            resultSlot,
            currentTemp,
            runtimeManagedResultFlagTemp,
            callResultType,
            CalleeResultElementIsGeneric: calleeResultElementIsGeneric);
        int[] usedTemps = runtimeManagedResultFlagTemp >= 0
            ? [currentTemp, runtimeManagedResultFlagTemp]
            : [currentTemp];
        Emit(new IrInst.CallResultCopyOutPending(
            pendingId,
            usedTemps,
            [callWmCursorSlot, callWmEndSlot, resultSlot]));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        if (calleeResultElementIsGeneric && Prune(callResultType) is TypeRef.TList)
        {
            GenericDeepCopiedListTemps.Add(resultTemp);
        }

        return resultTemp;
    }

    // Splices one instruction stream in place: TCO reset and call-result copy-out placeholders become
    // their resolved blocks, everything else is re-emitted through `emit`. A copy-out that resolves to
    // nothing also removes the slot round trip its placeholder came with, renaming the reloaded temp
    // back to the call result itself, so later passes (lifetime placement keeping a borrowed argument
    // alive while the result that shares it is used, say) see the call exactly as they would have
    // without the deferral.
    // The calls lowering recorded as borrowing their argument or asking for an arena result are found
    // by reference; a call the splice rebuilds with renamed temps keeps its place in both sets
    // (`GRC_NO_SPLICEKEEPSCALLSETS`). Losing it made placement duplicate a borrowed argument.
    private void CarryCallSetMembership(IrInst raw, IrInst rebuilt)
    {
        if (ReferenceEquals(raw, rebuilt)
            || raw is not IrInst.CallClosure original
            || rebuilt is not IrInst.CallClosure renamed
            || Environment.GetEnvironmentVariable("GRC_NO_SPLICEKEEPSCALLSETS") is not null)
        {
            return;
        }

        if (_borrowedArgumentCalls.Remove(original))
        {
            _borrowedArgumentCalls.Add(renamed);
        }

        if (_arenaResultRequestingCalls.Remove(original))
        {
            _arenaResultRequestingCalls.Add(renamed);
        }

        if (_curryStageCallLabels.Remove(original, out string? stageLabel))
        {
            _curryStageCallLabels[renamed] = stageLabel;
        }
    }

    private void SpliceDeferredPlaceholders(IReadOnlyList<IrInst> original, Action<IrInst> emit)
    {
        var renames = new Dictionary<int, int>();
        int pendingReloadSlot = -1;
        int pendingReloadSource = -1;
        foreach (IrInst raw in original)
        {
            IrInst inst = renames.Count > 0 ? IrOptimizer.RemapSourceTemps(raw, renames) : raw;
            CarryCallSetMembership(raw, inst);
            if (pendingReloadSlot >= 0)
            {
                bool isReload = inst is IrInst.LoadLocal reload && reload.Slot == pendingReloadSlot;
                int reloadSlot = pendingReloadSlot;
                pendingReloadSlot = -1;
                if (isReload)
                {
                    renames[((IrInst.LoadLocal)inst).Target] = pendingReloadSource;
                    CarryTakenOverAnchors(raw, renames);
                    continue;
                }

                throw new InvalidOperationException(
                    $"Deferred call-result copy-out expected the reload of slot {reloadSlot} right after its placeholder.");
            }

            if (inst is IrInst.TcoResetPending p && _pendingTcoResets.TryGetValue(p.Id, out var info))
            {
                _generalRcBackEdgeId = p.Id;
                EmitTcoBackEdgeArenaBlock(info);
            }
            else if (inst is IrInst.CallResultCopyOutPending c
                && _pendingCallResultCopyOuts.TryGetValue(c.Id, out var copyOut))
            {
                if (!EmitDeferredCallResultCopyOut(copyOut)
                    && _inst.Count > 0
                    && _inst[^1] is IrInst.StoreLocal store
                    && store.Slot == copyOut.ResultSlot)
                {
                    _inst.RemoveAt(_inst.Count - 1);
                    pendingReloadSlot = copyOut.ResultSlot;
                    pendingReloadSource = store.Source;
                }
            }
            else
            {
                emit(inst);
            }

            CarryTakenOverAnchors(raw, renames);
        }
    }

    // A deferred copy-out is resolved after its consumers were lowered for a value of unknown type,
    // which take it as an arena value and do not release it: the copy stays in the enclosing arena.
    private static bool DeferredCopyOutStaysInArena
        => Environment.GetEnvironmentVariable("GRC_NO_DEFERREDARENACOPYOUT") is null;

    // Replaces a deferred copy-out placeholder now that inference has finished: the same copy-out
    // block the call would have received had its type been known, storing the copy back into the
    // slot the result travels through. Returns false, emitting nothing, when the resolved type needs
    // no copy-out.
    private bool EmitDeferredCallResultCopyOut(PendingCallResultCopyOut info)
    {
        TypeRef resultType = Prune(info.ResultType);
        if (info.IsDeepCopy)
        {
            return EmitResolvedDeferredDeepCopy(info, resultType);
        }

        CopyOutKind kind = GetCallCopyOutKind(
            resultType,
            out int copySize,
            out IrInst.ListHeadCopyKind listHeadCopy);
        if (kind == CopyOutKind.None)
        {
            if (info.CalleeResultElementIsGeneric
                && resultType is TypeRef.TList deferredDeepCopyList
                && !CanArenaReset(Prune(deferredDeepCopyList.Element))
                && CanEmitRuntimeManagedListElementDeepCopy(deferredDeepCopyList.Element))
            {
                int deepCopySourceTemp = NewTemp();
                Emit(new IrInst.LoadLocal(deepCopySourceTemp, info.ResultSlot));
                int deepCopiedTemp = LowerCallDeepCopyOutListResult(
                    info.CallWmCursorSlot,
                    info.CallWmEndSlot,
                    info.CallPreRestoreEndSlot,
                    deepCopySourceTemp,
                    deferredDeepCopyList.Element,
                    info.RuntimeManagedResultFlagTemp);
                Emit(new IrInst.StoreLocal(info.ResultSlot, deepCopiedTemp));
                return true;
            }

            return false;
        }

        int currentTemp = NewTemp();
        Emit(new IrInst.LoadLocal(currentTemp, info.ResultSlot));
        int copiedTemp = info.RuntimeManagedResultFlagTemp >= 0
            ? LowerCallConditionalCopyOutResult(
                info.CallWmCursorSlot,
                info.CallWmEndSlot,
                info.CallPreRestoreEndSlot,
                currentTemp,
                info.RuntimeManagedResultFlagTemp,
                kind,
                listHeadCopy,
                copySize,
                resultType)
            : LowerCallCopyOutResult(
                info.CallWmCursorSlot,
                info.CallWmEndSlot,
                info.CallPreRestoreEndSlot,
                currentTemp,
                kind,
                listHeadCopy,
                copySize,
                resultType,
                arenaOnly: DeferredCopyOutStaysInArena);
        Emit(new IrInst.StoreLocal(info.ResultSlot, copiedTemp));
        return true;
    }

    // Replaces a deferred Ashes.Internal.deepCopy placeholder now that inference has finished with
    // the same expansion the call would have received had its type been known. Returns false,
    // emitting nothing, when the resolved type deep-copies to itself.
    private bool EmitResolvedDeferredDeepCopy(PendingCallResultCopyOut info, TypeRef resultType)
    {
        if (!DeepCopyChangesValue(resultType))
        {
            return false;
        }

        int currentTemp = NewTemp();
        Emit(new IrInst.LoadLocal(currentTemp, info.ResultSlot));
        int copiedTemp = EmitDeepCopy(currentTemp, resultType);
        Emit(new IrInst.StoreLocal(info.ResultSlot, copiedTemp));
        return true;
    }

    // Mirrors EmitDeepCopy's shape selection: true for the types whose deep copy produces a new
    // value; false for scalars, resource ADTs, and a type still unresolved after inference (a
    // genuinely polymorphic value has a uniform representation with no copyable static shape —
    // identity, exactly what EmitDeepCopy's default arm gives such a value).
    private static bool DeepCopyChangesValue(TypeRef resolvedType)
        => resolvedType is TypeRef.TStr or TypeRef.TBytes or TypeRef.TTuple or TypeRef.TList or TypeRef.TFun
            || resolvedType is TypeRef.TNamedType named && !BuiltinRegistry.IsResourceTypeName(named.Symbol.Name);

    // Ashes.Internal.deepCopy over a type still holding an inference variable cannot pick its copy
    // shape yet — EmitDeepCopy's default arm would silently degrade the copy to identity, leaving
    // the "fresh" value aliasing the original. Route the value through a slot and leave a
    // placeholder, resolved into the real EmitDeepCopy expansion once inference has finished.
    private int DeferDeepCopy(int currentTemp, TypeRef valueType)
    {
        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, currentTemp));
        int pendingId = _nextCallResultCopyOutId++;
        _pendingCallResultCopyOuts[pendingId] = new PendingCallResultCopyOut(
            -1, -1, -1, resultSlot, currentTemp, -1, valueType, IsDeepCopy: true);
        Emit(new IrInst.CallResultCopyOutPending(pendingId, [currentTemp], [resultSlot]));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        return resultTemp;
    }

    private (int, TypeRef) LowerExternalCall(
        Expr rootExpr,
        IrExternalFunction externalFunction,
        TypeRef sourceFunctionType,
        List<Expr> args)
    {
        args = NormalizeNullaryExternalArguments(externalFunction, args);
        int expectedArgumentCount = ExternalInputParameterCount(externalFunction);

        if (args.Count != expectedArgumentCount)
        {
            return ReportArityMismatch(rootExpr, expectedArgumentCount, args.Count);
        }

        RequireExternalRuntimeCapabilities(externalFunction, GetSpan(rootExpr));

        (List<int> loweredArgTemps, List<(int SlotTemp, FfiType ElementType)> outputSlots, TypeRef sourceCursor) =
            LowerExternalArguments(externalFunction, sourceFunctionType, args);

        int nativeResult = NewTemp();
        Emit(new IrInst.CallExternal(nativeResult, externalFunction.SymbolName, externalFunction.LibraryName, loweredArgTemps, externalFunction.ParameterTypes, externalFunction.ReturnType));
        int target = MaterializeExternalOutResult(
            nativeResult,
            externalFunction.ReturnType,
            outputSlots);

        TypeRef resultType = Prune(sourceCursor);
        RecordCallResultTempOwnership(
            target,
            resultType,
            runtimeManagedResult: false,
            normalizedRuntimeManagedResult: false,
            BuiltinRegistry.BytesOwnershipProvenance.Unknown);
        return (target, resultType);
    }

    private (List<int> Args, List<(int SlotTemp, FfiType ElementType)> Outputs, TypeRef SourceCursor)
        LowerExternalArguments(IrExternalFunction function, TypeRef sourceType, IReadOnlyList<Expr> args)
    {
        var loweredArgs = new List<int>(function.ParameterTypes.Count);
        var outputs = new List<(int SlotTemp, FfiType ElementType)>();
        TypeRef sourceCursor = sourceType;
        int argumentIndex = 0;
        for (int parameterIndex = 0; parameterIndex < function.ParameterTypes.Count; parameterIndex++)
        {
            FfiType parameterType = function.ParameterTypes[parameterIndex];
            if (parameterType is FfiType.Out output)
            {
                int slotTemp = NewTemp();
                Emit(new IrInst.AllocFfiOut(slotTemp, output.Element));
                loweredArgs.Add(slotTemp);
                outputs.Add((slotTemp, output.Element));
                continue;
            }

            Expr argument = args[argumentIndex];
            FfiParameterOwnership ownership = GetExternalParameterOwnership(function, parameterIndex);
            bool explicitDestructor = function.DestructorForResource is not null
                && ownership == FfiParameterOwnership.Consume;
            CheckExternalResourceArgument(argument, ownership, explicitDestructor);

            var (argTemp, argType) = LowerExpr(argument);
            TypeRef.TFun sourceFunction = (TypeRef.TFun)Prune(sourceCursor);
            sourceCursor = sourceFunction.Ret;
            using (PushDiagnosticContext($"in argument #{argumentIndex + 1} of external call to '{function.Name}'"))
            {
                Unify(sourceFunction.Arg, argType);
            }

            if (parameterType is FfiType.Str)
            {
                int cStringTemp = NewTemp();
                Emit(new IrInst.ToCString(cStringTemp, argTemp));
                loweredArgs.Add(cStringTemp);
            }
            else
            {
                loweredArgs.Add(argTemp);
            }

            ApplyExternalResourceTransfer(argument, ownership, explicitDestructor);
            argumentIndex++;
        }

        return (loweredArgs, outputs, sourceCursor);
    }

    private static List<Expr> NormalizeNullaryExternalArguments(
        IrExternalFunction function,
        List<Expr> arguments) => ExternalInputParameterCount(function) == 0
            && arguments.Count == 1
            && arguments[0] is Expr.Var { Name: "Unit" }
                ? []
                : arguments;

    private static int ExternalInputParameterCount(IrExternalFunction function) =>
        function.ParameterTypes.Count(type => type is not FfiType.Out);

    private int MaterializeExternalOutResult(
        int nativeResult,
        FfiType returnType,
        IReadOnlyList<(int SlotTemp, FfiType ElementType)> outputSlots)
    {
        var components = new List<(int Temp, TypeRef Type)>();
        if (returnType is FfiType.NativeString nativeString)
        {
            components.Add(MaterializeNativeString(nativeResult, nativeString));
        }
        else if (returnType is not FfiType.Void)
        {
            components.Add((nativeResult, FromFfiType(returnType)));
        }
        foreach ((int slotTemp, FfiType elementType) in outputSlots)
        {
            components.Add(MaterializeNullableExternalOut(slotTemp, elementType));
        }

        if (components.Count == 0)
        {
            return LowerUnitValue().Item1;
        }
        if (components.Count == 1)
        {
            return components[0].Temp;
        }

        int tupleTemp = NewTemp();
        Emit(new IrInst.Alloc(tupleTemp, components.Count * 8, RuntimeManaged: false));
        for (int i = 0; i < components.Count; i++)
        {
            Emit(new IrInst.StoreMemOffset(tupleTemp, i * 8, components[i].Temp));
        }
        return tupleTemp;
    }

    private (int Temp, TypeRef Type) MaterializeNullableExternalOut(int slotTemp, FfiType elementType)
    {
        int valueTemp = NewTemp();
        Emit(new IrInst.LoadFfiOut(valueTemp, slotTemp, elementType));
        if (elementType is FfiType.NativeString nativeString)
        {
            return MaterializeNativeString(valueTemp, nativeString with { Nullable = true });
        }
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int isNullTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(isNullTemp, valueTemp, zeroTemp));

        int resultSlot = NewLocal();
        string someLabel = NewLabel("ffi_out_some");
        string endLabel = NewLabel("ffi_out_end");
        Emit(new IrInst.JumpIfFalse(isNullTemp, someLabel));
        ConstructorSymbol none = _constructorSymbols["None"];
        int noneTemp = NewTemp();
        Emit(new IrInst.AllocAdt(noneTemp, GetConstructorTag(none), 0));
        Emit(new IrInst.StoreLocal(resultSlot, noneTemp));
        Emit(new IrInst.Jump(endLabel));

        Emit(new IrInst.Label(someLabel));
        ConstructorSymbol some = _constructorSymbols["Some"];
        int someTemp = NewTemp();
        Emit(new IrInst.AllocAdt(someTemp, GetConstructorTag(some), 1));
        Emit(new IrInst.SetAdtField(someTemp, 0, valueTemp));
        Emit(new IrInst.StoreLocal(resultSlot, someTemp));

        Emit(new IrInst.Label(endLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        return (resultTemp, CreateMaybeType(FromFfiType(elementType)));
    }

    private (int Temp, TypeRef Type) MaterializeNativeString(
        int pointerTemp,
        FfiType.NativeString nativeString)
    {
        int target = NewTemp();
        Emit(new IrInst.CopyFfiString(target, pointerTemp, nativeString));
        TypeRef successType = nativeString.Nullable
            ? CreateMaybeType(new TypeRef.TStr())
            : new TypeRef.TStr();
        return (target, CreateStringResultType(successType));
    }

    private void RequireExternalRuntimeCapabilities(IrExternalFunction function, TextSpan span)
    {
        foreach (string capability in function.RuntimeCapabilities)
        {
            RequireBuiltinCapability(capability, span);
        }
    }

    private static FfiParameterOwnership GetExternalParameterOwnership(
        IrExternalFunction function,
        int index) => index < function.ParameterOwnerships.Count
            ? function.ParameterOwnerships[index]
            : FfiParameterOwnership.Unspecified;

    private void CheckExternalResourceArgument(
        Expr argument,
        FfiParameterOwnership ownership,
        bool explicitDestructor)
    {
        if (explicitDestructor)
        {
            CheckExplicitExternalResourceClose(argument);
        }
        else if (ownership is FfiParameterOwnership.Borrow or FfiParameterOwnership.Consume)
        {
            CheckUseAfterDrop(argument);
        }
    }

    private void ApplyExternalResourceTransfer(
        Expr argument,
        FfiParameterOwnership ownership,
        bool explicitDestructor)
    {
        if (ownership != FfiParameterOwnership.Consume)
        {
            return;
        }
        if (explicitDestructor && argument is Expr.Var closed)
        {
            TryMarkDropped(closed.Name);
        }
        else
        {
            MarkResourceArgMoved(argument);
        }
    }

    private void CheckExplicitExternalResourceClose(Expr argument)
    {
        if (argument is not Expr.Var variable
            || LookupOwnedValue(variable.Name) is not { IsDropped: true } info)
        {
            return;
        }

        if (info.ReleaseKind == ResourceReleaseKind.Moved)
        {
            ReportDiagnostic(
                GetSpan(argument),
                $"Resource '{variable.Name}' has been moved and can no longer be closed here. Ownership was transferred when it was passed to a function or stored in a data structure.",
                DiagnosticCodes.UseAfterMove);
        }
        else
        {
            ReportDiagnostic(
                GetSpan(argument),
                $"Resource '{variable.Name}' has already been closed. Closing a resource twice is not allowed.",
                DiagnosticCodes.DoubleDrop);
        }
    }

    /// <summary>
    /// Synthesizes wrapper <see cref="IrFunction"/>s so that an external function can be used as
    /// a first-class closure value. For an external with N parameters, N curried wrapper functions
    /// are generated: the outermost accumulates one argument per call and the innermost ultimately
    /// issues the <see cref="IrInst.CallExternal"/> instruction with all collected arguments.
    ///
    /// For a 0-parameter external a meaningful compile error is emitted because a nullary function
    /// cannot be represented as a closure that takes an argument.
    /// </summary>
    private (int, TypeRef) EmitExternalFunctionThunk(IrExternalFunction externalFunc, TypeRef closureType, TextSpan referenceSpan)
    {
        int n = externalFunc.ParameterTypes.Count;
        if (n == 0)
        {
            int errTemp = NewTemp();
            ReportDiagnostic(referenceSpan, $"External function '{externalFunc.Name}' has no parameters and cannot be used as a first-class function value.");
            Emit(new IrInst.LoadConstInt(errTemp, 0));
            return (errTemp, closureType);
        }

        _usesClosures = true;

        // Assign a stable id to this thunk family so labels never collide.
        int lambdaId = _nextLambdaId++;
        var layerLabels = new string[n];
        for (int i = 0; i < n; i++)
        {
            layerLabels[i] = $"external_{externalFunc.Name}_thunk_{i}_{lambdaId}";
        }

        // Save outer compilation state so we can build sub-functions in isolation.
        var savedInst = new List<IrInst>(_inst);
        var savedTemp = _nextTempSlot;
        var savedLocal = _nextLocalSlot;
        var savedScopes = _scopes.ToArray();
        var savedLocalNames = new Dictionary<int, string>(_localNames);
        var savedLocalTypes = new Dictionary<int, TypeRef>(_localTypes);
        Dictionary<int, LoweredTempOwnershipFact> savedTempOwnershipFacts =
            SnapshotTempOwnershipFacts();

        EmitExternalFunctionThunkLayers(externalFunc, layerLabels, referenceSpan);

        // Restore outer compilation state.
        _inst.Clear();
        _inst.AddRange(savedInst);
        RestoreTempOwnershipFacts(savedTempOwnershipFacts);
        _nextTempSlot = savedTemp;
        _nextLocalSlot = savedLocal;
        _localNames.Clear();
        _localTypes.Clear();
        foreach (var kv in savedLocalNames) _localNames[kv.Key] = kv.Value;
        foreach (var kv in savedLocalTypes) _localTypes[kv.Key] = kv.Value;
        _scopes.Clear();
        foreach (var s in savedScopes.Reverse())
        {
            _scopes.Push(s);
        }

        // Produce a closure pointing at the outermost thunk layer, with a null env.
        int nullEnvTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(nullEnvTemp, 0));
        int resultTemp = NewTemp();
        Emit(new IrInst.MakeClosure(resultTemp, layerLabels[0], nullEnvTemp, 0));
        return (resultTemp, closureType);
    }

    // Build from innermost layer (n-1) outward to layer 0 so each layer can reference the
    // label of the next-inner layer.
    private void EmitExternalFunctionThunkLayers(
        IrExternalFunction externalFunc,
        string[] layerLabels,
        TextSpan referenceSpan)
    {
        int n = externalFunc.ParameterTypes.Count;
        for (int layer = n - 1; layer >= 0; layer--)
        {
            _inst.Clear();
            _tempOwnershipFacts.Clear();
            _nextTempSlot = 0;
            _nextLocalSlot = 0;
            _localNames.Clear();
            _localTypes.Clear();
            _scopes.Clear();
            _scopes.Push(ImmutableSortedDictionary.Create<string, Binding>(StringComparer.Ordinal));

            int envSlot = NewLocal(); // slot 0 — must stay 0 (backend convention)
            int argSlot = NewLocal(); // slot 1
            Debug.Assert(envSlot == 0, "envSlot must be 0");

            if (layer == n - 1)
            {
                EmitExternalFunctionThunkInnermostLayer(externalFunc, layer, argSlot);
            }
            else
            {
                EmitExternalFunctionThunkOuterLayer(layerLabels, layer, argSlot);
            }

            var func = new IrFunction(
                Label: layerLabels[layer],
                Instructions: new List<IrInst>(_inst),
                LocalCount: _nextLocalSlot,
                TempCount: _nextTempSlot,
                HasEnvAndArgParams: true,
                LocalNames: new Dictionary<int, string>(_localNames),
                LocalTypes: SnapshotLocalTypes()
            );
            IrFunctionOrigin? parent = _activeFunctionOrigin;
            string? parentGeneratedLabel = layer == 0
                ? parent?.GeneratedLabel
                : layerLabels[layer - 1];
            AddFunction(
                func,
                new IrFunctionOrigin(
                    layerLabels[layer],
                    IrFunctionOriginKind.ExternalThunk,
                    parent?.Source,
                    parentGeneratedLabel,
                    new CompilerFunctionOwner(
                        CompilerFunctionOwnerKind.External,
                        externalFunc.Name),
                    $"layer:{layer}",
                    ResolveSourceLocation(referenceSpan)));
        }
    }

    // Innermost: load all previously captured args from env then call the external.
    private void EmitExternalFunctionThunkInnermostLayer(IrExternalFunction externalFunc, int layer, int argSlot)
    {
        var callArgTemps = new List<int>(externalFunc.ParameterTypes.Count);

        for (int j = 0; j < layer; j++)
        {
            int envArgTemp = NewTemp();
            Emit(new IrInst.LoadEnv(envArgTemp, j));
            if (externalFunc.ParameterTypes[j] is FfiType.Str)
            {
                int cStrTemp = NewTemp();
                Emit(new IrInst.ToCString(cStrTemp, envArgTemp));
                callArgTemps.Add(cStrTemp);
            }
            else
            {
                callArgTemps.Add(envArgTemp);
            }
        }

        int finalArgTemp = NewTemp();
        Emit(new IrInst.LoadLocal(finalArgTemp, argSlot));
        if (externalFunc.ParameterTypes[layer] is FfiType.Str)
        {
            int cStrFinalTemp = NewTemp();
            Emit(new IrInst.ToCString(cStrFinalTemp, finalArgTemp));
            callArgTemps.Add(cStrFinalTemp);
        }
        else
        {
            callArgTemps.Add(finalArgTemp);
        }

        int callResultTemp = NewTemp();
        Emit(new IrInst.CallExternal(callResultTemp, externalFunc.SymbolName, externalFunc.LibraryName, callArgTemps, externalFunc.ParameterTypes, externalFunc.ReturnType));

        int retTemp;
        if (externalFunc.ReturnType is FfiType.Void)
        {
            retTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(retTemp, 0)); // Unit is represented as 0
        }
        else
        {
            retTemp = callResultTemp;
        }

        Emit(new IrInst.Return(retTemp));
    }

    // Outer layer: pack current arg together with args captured from the outer env,
    // then return a closure pointing at the next inner layer.
    private void EmitExternalFunctionThunkOuterLayer(string[] layerLabels, int layer, int argSlot)
    {
        int capturedCount = layer; // env slots used by previous layers
        int newEnvSize = (capturedCount + 1) * 8;

        int newEnvTemp = NewTemp();
        Emit(new IrInst.Alloc(newEnvTemp, newEnvSize));

        for (int j = 0; j < capturedCount; j++)
        {
            int loadedCapture = NewTemp();
            Emit(new IrInst.LoadEnv(loadedCapture, j));
            Emit(new IrInst.StoreMemOffset(newEnvTemp, j * 8, loadedCapture));
        }

        int newArgTemp = NewTemp();
        Emit(new IrInst.LoadLocal(newArgTemp, argSlot));
        Emit(new IrInst.StoreMemOffset(newEnvTemp, capturedCount * 8, newArgTemp));

        int closureTemp = NewTemp();
        Emit(new IrInst.MakeClosure(closureTemp, layerLabels[layer + 1], newEnvTemp, newEnvSize));
        Emit(new IrInst.Return(closureTemp));
    }

    private static TypeRef FromFfiType(FfiType ffiType)
    {
        return ffiType switch
        {
            FfiType.Int => new TypeRef.TInt(),
            FfiType.UInt unsigned => new TypeRef.TUInt(unsigned.Bits),
            FfiType.Float => new TypeRef.TFloat(),
            FfiType.Float32 => new TypeRef.TFloat(),
            FfiType.Bool => new TypeRef.TBool(),
            FfiType.Str => new TypeRef.TStr(),
            FfiType.Opaque opaque => new TypeRef.TOpaque(opaque.Name),
            FfiType.Ptr ptr => new TypeRef.TPtr(FromFfiType(ptr.Pointee)),
            FfiType.Buffer buffer => new TypeRef.TList(FromFfiType(buffer.Element)),
            _ => throw new InvalidOperationException($"Unknown FFI type '{ffiType.GetType().Name}'.")
        };
    }







    private (int, TypeRef) LowerListLit(
        Expr.ListLit list,
        LoweredValueRequest request)
    {
        using var diagnosticSpan = PushDiagnosticSpan(list);
        var savedTailPos = _tcoCtx?.InTailPosition ?? false;
        if (_tcoCtx is not null) _tcoCtx.InTailPosition = false;

        TypeRef elemType = request.ExpectedType is not null
            && Prune(request.ExpectedType) is TypeRef.TList expectedList
                ? expectedList.Element
                : NewTypeVar();
        var (tailTemp, tailType) = LowerEmptyList();
        Unify(tailType, new TypeRef.TList(elemType));
        LoweredValueRequest elementRequest = savedTailPos && _tcoCtx is not null
            ? request with { TransfersRuntimeManagedChildren = true }
            : request;

        // The literal's own tail is the empty list, then the cell before it: only a cell that was
        // left in the arena needs its representation tested by the cell that takes it as a tail.
        bool tailIsReferenceCounted = true;
        bool tailIsFreshCell = false;
        for (int i = list.Elements.Count - 1; i >= 0; i--)
        {
            LoweredValue head = LowerRuntimeManagedListElement(
                list.Elements[i],
                elementRequest,
                elemType);
            if (IsBackEdgeCopiedCell(list))
            {
                KeepCopiedCellFreshHeadOwned(list.Elements[i], head);
            }
            using (PushDiagnosticCode(DiagnosticCodes.ListElementTypeMismatch))
            {
                Unify(head.Type, elemType);
            }
            int headTemp = tailIsFreshCell
                ? CopyArenaHeadOverReferenceCountedTail(head.Temp, elemType, request)
                : CopyCoroutineArenaCellFreshHead(head, request);
            (tailTemp, tailType) = LowerConsCell(
                headTemp,
                tailTemp,
                elemType,
                tailType,
                ResolveSourceLocation(AstSpans.GetOrDefault(list)),
                request,
                ownTail: !tailIsReferenceCounted);
            tailIsReferenceCounted = IsFreshReferenceCountedCell(tailTemp);
            tailIsFreshCell = tailIsReferenceCounted;
            if (!tailIsReferenceCounted && headTemp == head.Temp && (_tcoArgumentDestination is null || _tcoArgumentCallLiterals.Contains(list)))
            {
                KeepArenaListLiteralFreshHeadOwned(head);
            }
        }

        if (_tcoCtx is not null) _tcoCtx.InTailPosition = savedTailPos;

        return (tailTemp, Prune(tailType));
    }

    // A literal's arena cell holding a value produced right there (a constructor placed on the
    // reference-counted heap because it owns a fresh string) is that value's only holder, and an
    // arena cell releases nothing: a callee that walks the list copies it with references of its
    // own, so the cell's reference goes to an owned slot, released once the function's result holds
    // references of its own. A literal that escapes (a call's argument the callee's result may reach)
    // keeps it the same way, as an escaping arena cons cell does.
    private void KeepArenaListLiteralFreshHeadOwned(LoweredValue head)
    {
        if (!GeneralRcEnabled
            || Environment.GetEnvironmentVariable("GRC_NO_ARENALISTFRESHHEAD") is not null
            || !IsNewlyProducedRcTemp(head.Temp)
            || ContainsUnresolvedLayoutType(Prune(head.Type), [])
            || !(IsGeneralRcValueType(head.Type) || IsCopiedOutFreshHeadType(Prune(head.Type)) || IsLiteralFreshStringHead(head.Type)))
        {
            return;
        }

        int ownedSlot = NewLocal();
        Emit(new IrInst.StoreLocal(ownedSlot, head.Temp));
        RegisterGeneralRcOwnedSlot(ownedSlot, Prune(head.Type));
    }

    private static bool CoroutineArenaCellFreshHeadCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_COROUTINEARENAHEADCOPY") is null;

    // A coroutine's body keeps its values in the region, and a literal's arena cell there releases
    // nothing, so a value produced on the reference-counted heap for its head (a call's result the
    // body normalized) would have no owner: it is copied into the region and released.
    private int CopyCoroutineArenaCellFreshHead(LoweredValue head, LoweredValueRequest request)
    {
        TypeRef headType = Prune(head.Type);
        if (!CoroutineArenaCellFreshHeadCopyEnabled
            || !_inCoroutineBody
            || GeneralRcEnabled
            || request.EmitsRuntime(LoweredValueRuntimeRepresentation.List)
            || !IsNewlyProducedRcTemp(head.Temp)
            || CanArenaReset(headType)
            || ContainsUnresolvedLayoutType(headType, [])
            || !TypeCarriesTextBytes(headType, [])
            || !CanNormalizeRuntimeManagedResultIntoArena(headType))
        {
            return head.Temp;
        }

        return EmitArenaCopyOfReferenceCounted(head.Temp, headType, releasesSource: true);
    }

    // A fresh string a literal's arena cell holds is retained wherever a callee keeps it (a tuple or
    // cell storing it takes a reference of its own), so the cell's reference is released like any other
    // fresh head.
    private bool IsLiteralFreshStringHead(TypeRef type)
        => Environment.GetEnvironmentVariable("GRC_NO_LITERALFRESHSTRHEAD") is null
            && Prune(type) is TypeRef.TStr;

    // A literal's cell over a reference-counted cell is reference-counted too. An arena cell would
    // be the only holder of the cell after it, and the arena is reclaimed without releasing what
    // its cells point at, so a head the arena would keep (a static string, a constructor over
    // one) is copied onto the reference-counted heap, which lets its cell follow.
    private int CopyArenaHeadOverReferenceCountedTail(int headTemp, TypeRef elementType, LoweredValueRequest request)
    {
        TypeRef headType = Prune(elementType);
        if (Environment.GetEnvironmentVariable("GRC_NO_LITERALRCTAILHEAD") is not null
            || !request.EmitsRuntime(LoweredValueRuntimeRepresentation.List)
            || IsRuntimeManageableListElement(headType, headTemp)
            || headType is not (TypeRef.TTuple or TypeRef.TStr or TypeRef.TBytes or TypeRef.TBigInt
                or TypeRef.TList or TypeRef.TNamedType))
        {
            return headTemp;
        }

        int copiedTemp = EmitRuntimeManagedTcoParamCopyByCopy(headTemp, headType);
        MarkRuntimeManagedTemp(copiedTemp, type: headType);
        return copiedTemp;
    }

    // The tuple representation an arena list's request carries was asked for by the tuple
    // enclosing the list, not by the list. Inherited by a tuple element, it would place a
    // reference-counted tuple in an arena cons cell, which is reclaimed without releasing it.
    private static LoweredValueRequest WithoutEnclosingTupleRepresentation(
        LoweredValueRequest listRequest,
        bool runtimeManagedList)
        => runtimeManagedList
            ? listRequest
            : listRequest with
            {
                RuntimeRepresentation = listRequest.RuntimeRepresentation & ~LoweredValueRuntimeRepresentation.Tuple,
            };

    private LoweredValue LowerRuntimeManagedListElement(
        Expr element,
        LoweredValueRequest listRequest,
        TypeRef? expectedElementType = null)
    {
        bool runtimeManagedList = listRequest.EmitsRuntime(
            LoweredValueRuntimeRepresentation.List);
        listRequest = WithoutEnclosingTupleRepresentation(listRequest, runtimeManagedList);
        LoweredValueRequest elementRequest = listRequest
            .WithoutExpectedType()
            .AddRuntime(
                runtimeManagedList
                    && IsRuntimeRcStringProducer(element)
                    && IsRuntimeRcClosureCaptureSafeStringProducer(element),
                LoweredValueRuntimeRepresentation.String)
            .AddRuntime(
                runtimeManagedList
                    && IsRuntimeRcBytesProducer(element)
                    && IsRuntimeRcClosureCaptureSafeBytesProducer(element),
                LoweredValueRuntimeRepresentation.Bytes)
            .AddRuntime(
                runtimeManagedList
                    && IsRuntimeRcBigIntProducer(element)
                    && IsRuntimeRcClosureCaptureSafeBigIntProducer(element),
                LoweredValueRuntimeRepresentation.BigInt)
            .AddRuntime(
                runtimeManagedList && element is Expr.TupleLit,
                LoweredValueRuntimeRepresentation.Tuple)
            .AddRuntime(
                runtimeManagedList && IsFreshRuntimeManageableAdtExpression(element),
                LoweredValueRuntimeRepresentation.Adt)
            .AddRuntime(
                runtimeManagedList
                    && element is Expr.RecordLit
                    && IsFreshRuntimeManageableRecordTree(element),
                LoweredValueRuntimeRepresentation.Record);
        if (expectedElementType is not null)
        {
            elementRequest = elementRequest.WithCallerReportedExpectedType(expectedElementType);
        }
        LoweredValue lowered = LowerArenaAggregateElement(
            element,
            elementRequest,
            runtimeManagedList || listRequest.TransfersRuntimeManagedChildren);
        if (runtimeManagedList)
        {
            lowered = NormalizeRuntimeManagedBytesValue(lowered);
        }
        lowered = NormalizeRuntimeManagedListElement(lowered, listRequest);
        if (runtimeManagedList)
        {
            lowered = NormalizePatternOwnerElement(element, lowered);
        }
        // An arena list that escapes (a function result) carries its runtime-managed heads out of
        // the scopes that own them just like a runtime-RC list owns them, so both retain here.
        if (runtimeManagedList || listRequest.TransfersRuntimeManagedChildren)
        {
            lowered = RetainListLiteralElement(element, lowered, runtimeManagedList);
        }
        return lowered;
    }

    // A string, or a list of scalars or strings, bound out of a record or list pattern is a
    // borrowed read of a value the pattern's root owns, so on its own it never counts as a
    // runtime-managed element, and the cell built around it stays in the arena: a non-tail
    // producer then copies its whole partial result out of every level's arena window, quadratic
    // in the finished list. An owned reference-counted copy of the head (linear in its size) lets
    // the cell be reference-counted, so the result is handed back level to level instead.
    private LoweredValue NormalizePatternOwnerElement(Expr element, LoweredValue lowered)
    {
        if (element is not Expr.Var variable
            || LookupOwnedValue(variable.Name) is not { PerceusPatternOwner: true, IsDropped: false }
            || lowered.Ownership.Representation == LoweredTempRepresentation.RuntimeRc)
        {
            return lowered;
        }

        TypeRef elementType = Prune(lowered.Type);
        IrInst.ListHeadCopyKind? listHeadCopy = elementType switch
        {
            TypeRef.TList list when CanArenaReset(Prune(list.Element)) => IrInst.ListHeadCopyKind.Inline,
            TypeRef.TList list when Prune(list.Element) is TypeRef.TStr => IrInst.ListHeadCopyKind.String,
            _ => null,
        };
        if (elementType is not TypeRef.TStr && listHeadCopy is null)
        {
            return lowered;
        }

        int normalizedTemp = NewTemp();
        Emit(listHeadCopy is { } headCopy
            ? new IrInst.CopyOutList(
                normalizedTemp,
                lowered.Temp,
                headCopy,
                RuntimeManaged: true,
                IrInst.CopyOutPurpose.RcNormalization)
            : new IrInst.CopyOutArena(
                normalizedTemp,
                lowered.Temp,
                StaticSizeBytes: -1,
                RuntimeManaged: true,
                IrInst.CopyOutPurpose.RcNormalization));
        MarkRuntimeManagedTemp(normalizedTemp, type: elementType);
        _patternOwnerNormalizedTemps.Add(normalizedTemp);
        return CreateLoweredValue(normalizedTemp, lowered.Type);
    }

    // A reference-counted bytes value (a call's owned result, an owned binding) holds its own bytes,
    // whatever its callee's summary says its result may view: the callee materialized any view into
    // the block before releasing what it viewed. Copying it again left the original with no owner.
    private static bool OwnedRuntimeBytesKeptRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_OWNEDRUNTIMEBYTESKEPT") is null;

    private LoweredValue NormalizeRuntimeManagedBytesValue(LoweredValue lowered)
    {
        if (Prune(lowered.Type) is not TypeRef.TBytes
            || lowered.Ownership.BytesProvenance is
                BuiltinRegistry.BytesOwnershipProvenance.Unknown
                or BuiltinRegistry.BytesOwnershipProvenance.ProgramLifetimeView
            || lowered.Ownership.Representation == LoweredTempRepresentation.RuntimeRc
                && (lowered.Ownership.BytesProvenance
                    == BuiltinRegistry.BytesOwnershipProvenance.FreshOwnedBuffer
                    || OwnedRuntimeBytesKeptRuleEnabled))
        {
            return lowered;
        }

        int normalizedTemp = NewTemp();
        Emit(new IrInst.CopyOutArena(
            normalizedTemp,
            lowered.Temp,
            StaticSizeBytes: -1,
            RuntimeManaged: true,
            IrInst.CopyOutPurpose.RcNormalization));
        MarkRuntimeManagedTemp(normalizedTemp, type: new TypeRef.TBytes());
        return CreateLoweredValue(normalizedTemp, lowered.Type);
    }

    private LoweredValue NormalizeRuntimeManagedListElement(
        LoweredValue lowered,
        LoweredValueRequest request)
    {
        if (!request.EmitsRuntime(LoweredValueRuntimeRepresentation.List)
            || request.RuntimeTcoListTailSlot is null
            || lowered.Ownership.Representation
                == LoweredTempRepresentation.RuntimeRc)
        {
            return lowered;
        }

        TypeRef elementType = Prune(lowered.Type);
        if (ContainsBytesLayout(elementType, new HashSet<TypeSymbol>())
            && lowered.Ownership.BytesProvenance is
                BuiltinRegistry.BytesOwnershipProvenance.Unknown
                or BuiltinRegistry.BytesOwnershipProvenance.ProgramLifetimeView)
        {
            return lowered;
        }

        int normalizedTemp = NewTemp();
        if (elementType is TypeRef.TStr)
        {
            Emit(new IrInst.CopyOutArena(
                normalizedTemp,
                lowered.Temp,
                -1,
                RuntimeManaged: true,
                IrInst.CopyOutPurpose.RcNormalization));
        }
        else if (elementType is TypeRef.TList inner
            && TryGetRuntimeManagedListHeadCopy(inner.Element, out IrInst.ListHeadCopyKind headCopy))
        {
            Emit(new IrInst.CopyOutList(
                normalizedTemp,
                lowered.Temp,
                headCopy,
                RuntimeManaged: true,
                IrInst.CopyOutPurpose.RcNormalization));
        }
        else if (CanRuntimeManageTcoListElement(elementType))
        {
            normalizedTemp = EmitRuntimeManagedTcoDeepCopy(lowered.Temp, elementType);
            if (elementType is TypeRef.TTuple && normalizedTemp != lowered.Temp)
            {
                ReleaseNormalizedHeadTupleDuplicates(lowered.Temp);
            }
        }
        else
        {
            return lowered;
        }

        MarkRuntimeManagedTemp(normalizedTemp);
        return CreateLoweredValue(normalizedTemp, lowered.Type);
    }

    // The elements are lowered without the tuple's expected type, each meeting its own part of it as
    // soon as it is lowered; the whole tuple meets it afterwards, which reports any mismatch.
    private (int, TypeRef) LowerTupleLit(
        Expr.TupleLit tuple,
        LoweredValueRequest request)
    {
        (int temp, TypeRef type) = LowerTupleLitElements(tuple, request.WithoutExpectedType(), request);
        UnifyExpectedType(type, request);
        return (temp, type);
    }

    private (int, TypeRef) LowerTupleLitElements(
        Expr.TupleLit tuple,
        LoweredValueRequest request,
        LoweredValueRequest expectedRequest)
    {
        var savedTailPos = _tcoCtx?.InTailPosition ?? false;
        if (_tcoCtx is not null) _tcoCtx.InTailPosition = false;

        // The tuple carries its children out of the scopes that own them when it is a function
        // result (the transfer flag, or the tail position of a TCO loop body, whose result request
        // does not carry the flag) or when it will own them as a runtime-RC value. The decision is
        // made before the elements are lowered so a nested aggregate (a cons inside the tuple)
        // retains its own runtime-managed children the same way.
        bool transfersChildren = request.TransfersRuntimeManagedChildren
            || (savedTailPos && _tcoCtx is not null)
            || request.EmitsRuntime(LoweredValueRuntimeRepresentation.Tuple);
        LoweredValueRequest elementRequest = transfersChildren
            ? request with { TransfersRuntimeManagedChildren = true }
            : request;

        // A successor tuple the back edge copies borrows its parts, as a copied successor cell does
        // (LowerConsTail): the copy takes references of its own before the iteration's owners are
        // released, so a pattern owner's duplicate stored in an arena tuple would never be released.
        bool copiedSuccessor = ReferenceEquals(tuple, _backEdgeCopiedCell) || _backEdgeCopiedHeadTuples.Contains(tuple);
        var duplicates = new List<(int Temp, TypeRef Type)>();
        List<LoweredValue> elements = LowerTupleLitElementValues(tuple, request, elementRequest, expectedRequest, copiedSuccessor, duplicates);

        int tupleTemp = NewTemp();
        CopyFreshElementsIntoArenaTuple(elements, request);
        int[] elementTemps = [.. elements.Select(element => element.Temp)];
        bool runtimeManaged = PlaceRuntimeManagedTuple(elements, request, out bool[] normalized);
        ReleaseFieldsOfCopiedConstructorElements(tuple, elementTemps, elements, normalized);
        RecordLateCopiedHeadTupleDuplicates(tuple, duplicates, runtimeManaged);
        RecordCallArgumentTupleOwnerDuplicates(tuple, duplicates, runtimeManaged, copiedSuccessor);
        if (copiedSuccessor && runtimeManaged)
        {
            DuplicatePatternOwnerElements(tuple, elements);
        }
        bool[] demoted = DemoteElementsBesideAbstractSibling(elements, runtimeManaged);
        MaterializeEscapingArenaTupleElements(
            tuple,
            elements,
            request,
            runtimeManaged);
        if (!runtimeManaged)
        {
            CopyFreshElementsIntoArenaTuple(elements, LoweredValueRequest.None);
        }

        RetainRuntimeManagedTupleChildren(tuple, elements, elementRequest, runtimeManaged, demoted, normalized);
        Emit(new IrInst.Alloc(tupleTemp, tuple.Elements.Count * 8, runtimeManaged));
        for (int i = 0; i < elements.Count; i++)
        {
            Emit(new IrInst.StoreMemOffset(tupleTemp, i * 8, elements[i].Temp));
        }
        RecordAggregateBytesProvenance(tupleTemp, elements);
        RecordArenaTupleOwnerDuplicates(tupleTemp, duplicates, runtimeManaged);

        if (_tcoCtx is not null) _tcoCtx.InTailPosition = savedTailPos;

        return (
            tupleTemp,
            new TypeRef.TTuple(elements.Select(element => element.Type).ToList()));
    }

    // Each element lowered and met with its part of the expected type; a pattern owner stored in the
    // tuple takes its duplicate, unless the tuple is a successor the back edge copies.
    private List<LoweredValue> LowerTupleLitElementValues(
        Expr.TupleLit tuple,
        LoweredValueRequest request,
        LoweredValueRequest elementRequest,
        LoweredValueRequest expectedRequest,
        bool copiedSuccessor,
        List<(int Temp, TypeRef Type)> duplicates)
    {
        var elements = new List<LoweredValue>(tuple.Elements.Count);
        for (int i = 0; i < tuple.Elements.Count; i++)
        {
            Expr element = tuple.Elements[i];
            LoweredValue loweredElement = LowerTupleElement(element, elementRequest);
            UnifyTupleElementWithExpected(loweredElement.Type, expectedRequest, tuple.Elements.Count, i);
            if (request.EmitsRuntime(LoweredValueRuntimeRepresentation.Tuple))
            {
                loweredElement = NormalizeRuntimeManagedBytesValue(loweredElement);
            }
            LoweredValue materialized = MaterializeEscapingStringTupleElement(
                element,
                loweredElement,
                request);
            int ownedTemp = copiedSuccessor
                ? materialized.Temp
                : DuplicatePerceusPatternOwnerForAggregate(element, materialized.Temp);
            if (ownedTemp != materialized.Temp)
            {
                duplicates.Add((ownedTemp, materialized.Type));
            }
            elements.Add(CreateLoweredValue(ownedTemp, materialized.Type));
            MarkResourceArgMoved(tuple.Elements[i]);
        }

        return elements;
    }

    // A reference-counted tuple owns its parts whatever copies it, so each pattern owner it stores
    // takes the duplicate a copied arena successor goes without.
    private void DuplicatePatternOwnerElements(Expr.TupleLit tuple, List<LoweredValue> elements)
    {
        for (int i = 0; i < elements.Count; i++)
        {
            int ownedTemp = DuplicatePerceusPatternOwnerForAggregate(tuple.Elements[i], elements[i].Temp);
            elements[i] = CreateLoweredValue(ownedTemp, elements[i].Type);
        }
    }

    // A runtime-RC tuple owns its children (its drop releases them), and an escaping arena tuple
    // outlives the scopes that own them: a child read from a runtime-managed owned binding or loop
    // parameter must be retained here, or the owner's own release (a let's scope exit, the loop's
    // exit drop) frees a value the tuple still holds — exactly what the constructor and list paths
    // already do for their children.
    private void RetainRuntimeManagedTupleChildren(
        Expr.TupleLit tuple,
        List<LoweredValue> elements,
        LoweredValueRequest request,
        bool runtimeManaged,
        bool[] demoted,
        bool[] normalized)
    {
        if (!runtimeManaged && !request.TransfersRuntimeManagedChildren)
        {
            return;
        }

        for (int i = 0; i < elements.Count; i++)
        {
            if (demoted[i] || normalized[i])
            {
                continue;
            }

            int retainedTemp = RetainRuntimeManagedAggregateChild(
                tuple.Elements[i],
                elements[i].Temp,
                elements[i].Type);
            if (!runtimeManaged
                && !RecordCallArgumentArenaRetain(elements[i].Temp, retainedTemp, elements[i].Type))
            {
                HandArenaAggregateRetainToOwnedSlot(elements[i].Temp, retainedTemp, elements[i].Type);
                DeferArenaCopyOfUnresolvedParameter(tuple.Elements[i], elements[i].Temp, retainedTemp, elements[i].Type);
            }

            elements[i] = CreateLoweredValue(retainedTemp, elements[i].Type);
        }
    }

    private void MaterializeEscapingArenaTupleElements(
        Expr.TupleLit tuple,
        List<LoweredValue> elements,
        LoweredValueRequest request,
        bool runtimeManaged)
    {
        // A requested RC tuple can still fall back to an arena shell when one nested generic ADT is
        // not runtime-manageable. Copy only finite String-bearing elements that borrow a live RC
        // owner before lexical cleanup releases it. Recursive graphs, lists, and Bytes views remain
        // on their existing placement paths; cloning those here would turn hot tuple returns into
        // unbounded per-call copies. A string bound out of a borrowed parameter has no release of
        // its own (its marker is an arena identity), so the tuple carries the string itself: the
        // parameter outlives the call, and the call boundary copies the escaping result out as a
        // whole. Cloning it would copy a state string threaded through such a tuple on every call.
        if (runtimeManaged
            || !request.EmitsRuntime(LoweredValueRuntimeRepresentation.Tuple))
        {
            return;
        }

        for (int i = 0; i < elements.Count; i++)
        {
            if (EscapingTupleElementNeedsOwnedCopy(tuple.Elements[i], elements[i].Type))
            {
                _normalizedParameterClonedIntoArenaTuple |= IsNormalizedAlwaysReturnedParameterRead(tuple.Elements[i]);
                int copiedTemp = EmitDeepCopy(elements[i].Temp, elements[i].Type);
                elements[i] = CreateLoweredValue(copiedTemp, elements[i].Type);
            }
        }
    }

    // A bare string variable placed into a tuple that ESCAPES the function (the tuple is the
    // runtime-managed result — the explicit request includes Tuple) points at a value in the
    // callee's arena (a loop accumulator, a match-bound suffix). The next call reuses that arena and
    // overwrites it, so the returned tuple reads back a later value. A directly-returned string is
    // copied out at the call boundary; a string nested in a tuple field is not. Copy it out here so
    // the escaping tuple owns an independent RC string. Gated on the escape flag, so non-escaping
    // internal tuples (e.g. inside a fully-reusing specialization, where CopyOut is forbidden) are
    // untouched. Producers (`a + b`, `fromInt`) already allocate fresh and are left alone.
    private LoweredValue MaterializeEscapingStringTupleElement(
        Expr element,
        LoweredValue lowered,
        LoweredValueRequest request)
    {
        // A bare string variable placed into an escaping tuple only dangles when it lives in an arena
        // that is reused in place — the accumulator / match-bound suffix (`acc`, `tail`) of a TCO loop,
        // whose arena is reset on every back-edge and overwritten by the next call. Outside a TCO loop
        // the value either has no reuse hazard at all (a top-level `let text = fromInt(42) in (text, 2)`,
        // which the test suite pins to stay arena-managed) or is already deep-copied at the callee's
        // return boundary, so materializing would wrongly promote an otherwise arena tuple to an owning
        // RC graph. Gate on being inside a TCO loop, and never copy a value that already owns a
        // runtime-managed RC value (the ownership system keeps it alive independently of the arena).
        //
        // The element type may still be an unresolved type variable here (inference is interleaved
        // with lowering, so a string accumulator's var is only unified with Str by a later `+`, and is
        // indistinguishable from an Int accumulator's). For an unresolved var we emit the copy-out
        // PROVISIONALLY with DeferredElementType and let ResolveDeferredTupleMaterializations undo it
        // (rewrite to a plain Borrow) once the type resolves to a scalar. Concrete non-string heap
        // accumulators (List/Adt/BigInt) resolve to their own type node and take their own copy paths.
        var pruned = Prune(lowered.Type);
        if (!request.EmitsRuntime(LoweredValueRuntimeRepresentation.Tuple)
            || _tcoCtx is null
            || element is not Expr.Var varElement
            || pruned is not (TypeRef.TStr or TypeRef.TVar)
            || LookupOwnedValue(varElement.Name) is { RuntimeManaged: true })
        {
            return lowered;
        }

        int materialized = NewTemp();
        Emit(new IrInst.CopyOutArena(
            materialized, lowered.Temp, StaticSizeBytes: -1, RuntimeManaged: true,
            IrInst.CopyOutPurpose.RcNormalization,
            DeferredElementType: pruned is TypeRef.TVar ? lowered.Type : null));
        MarkRuntimeManagedTemp(materialized);
        _hasDeferredTupleMaterializations |= pruned is TypeRef.TVar;
        return CreateLoweredValue(materialized, lowered.Type);
    }

    // An element meets its own part of the tuple's expected type as soon as it is lowered, so a
    // constructor whose type arguments only the expected type fixes (a None beside a sibling arm's
    // Some) has a resolved layout when the tuple is placed. A mismatch is left to the unification of
    // the whole tuple to report.
    private void UnifyTupleElementWithExpected(
        TypeRef elementType,
        LoweredValueRequest tupleRequest,
        int elementCount,
        int index)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_TUPLEELEMENTTYPE") is null
            && tupleRequest.ExpectedType is { } expected
            && Prune(expected) is TypeRef.TTuple expectedTuple
            && expectedTuple.Elements.Count == elementCount)
        {
            using (SuppressUnificationDiagnostics())
            {
                Unify(elementType, expectedTuple.Elements[index]);
            }
        }
    }

    private LoweredValue LowerTupleElement(
        Expr element,
        LoweredValueRequest tupleRequest)
    {
        bool runtimeManagedTuple = tupleRequest.EmitsRuntime(
            LoweredValueRuntimeRepresentation.Tuple);
        LoweredValueRequest elementRequest = tupleRequest
            .AddRuntime(
                runtimeManagedTuple
                    && IsRuntimeRcStringProducer(element)
                    && IsRuntimeRcClosureCaptureSafeStringProducer(element),
                LoweredValueRuntimeRepresentation.String)
            .AddRuntime(
                runtimeManagedTuple
                    && IsRuntimeRcBytesProducer(element)
                    && IsRuntimeRcClosureCaptureSafeBytesProducer(element),
                LoweredValueRuntimeRepresentation.Bytes)
            .AddRuntime(
                runtimeManagedTuple
                    && IsRuntimeRcBigIntProducer(element)
                    && IsRuntimeRcClosureCaptureSafeBigIntProducer(element),
                LoweredValueRuntimeRepresentation.BigInt)
            .AddRuntime(
                runtimeManagedTuple && IsFreshListConstructionExpression(element),
                LoweredValueRuntimeRepresentation.List)
            .AddRuntime(
                runtimeManagedTuple && element is Expr.TupleLit,
                LoweredValueRuntimeRepresentation.Tuple)
            .AddRuntime(
                runtimeManagedTuple && IsConstructorExpression(element),
                LoweredValueRuntimeRepresentation.Adt)
            .AddRuntime(
                runtimeManagedTuple && element is Expr.RecordLit,
                LoweredValueRuntimeRepresentation.Record)
            .AddRuntime(
                runtimeManagedTuple && ClosureOwnsEscapingCaptures(element),
                LoweredValueRuntimeRepresentation.Closure);
        LoweredValue lowered = LowerArenaAggregateElement(
            element,
            elementRequest,
            !runtimeManagedTuple && tupleRequest.TransfersRuntimeManagedChildren);
        if (OwnsKeptPiece(2) && IsNormalizedAlwaysReturnedParameterRead(element))
        {
            MarkRuntimeManagedTemp(lowered.Temp, type: lowered.Type);
            lowered = CreateLoweredValue(lowered.Temp, lowered.Type);
        }

        // A reference-counted tuple stores such an element as it is, without a retain of its own.
        if (IsNormalizedAlwaysReturnedParameterRead(element) && IsRuntimeManageableTupleElement(lowered))
        {
            _normalizedParameterMovedIntoAggregate = true;
        }

        return lowered;
    }

    // A read of the parameter the entry normalization owns, of any type: the aggregate storing it
    // takes the owned value over.
    private bool IsNormalizedAlwaysReturnedParameterRead(Expr expression)
        => _normalizedAlwaysReturnedParameter is (string name, int slot, TypeRef _)
            && expression is Expr.Var variable
            && string.Equals(variable.Name, name, StringComparison.Ordinal)
            && Lookup(variable.Name) is Binding.Local { Slot: int readSlot }
            && readSlot == slot;

    private bool IsRuntimeManageableTupleElement(LoweredValue value)
    {
        TypeRef pruned = Prune(value.Type);
        return CanArenaReset(pruned)
            || value.Ownership.Representation
                == LoweredTempRepresentation.RuntimeRc
                && (pruned is TypeRef.TTuple or TypeRef.TStr or TypeRef.TBytes or TypeRef.TBigInt
                    || pruned is TypeRef.TList
                    || pruned is TypeRef.TNamedType
                    || pruned is TypeRef.TFun && EscapingClosureOwnsCapturesEnabled);
    }

    private bool EscapingTupleElementNeedsOwnedCopy(
        Expr expression,
        TypeRef type)
    {
        return IsFiniteStringAggregateType(type, new HashSet<TypeSymbol>())
            && (expression is Expr.Var variable && Prune(type) is TypeRef.TStr
                    && StringBindingOwnerReleasesValue(variable.Name)
                || ExpressionContainsStringBinding(expression));
    }

    // Whether the owner of a string binding releases the value when its scope ends, so a tuple that
    // carries the binding out of that scope needs a copy of its own. A binding tracked as an arena
    // identity marker (a part of a borrowed parameter, or a let over an arena producer) releases
    // nothing; a runtime-managed owner, a stable pattern owner whose representation settles later,
    // and a binding this function does not track at all are all taken as releasing.
    private bool StringBindingOwnerReleasesValue(string name)
        => LookupOwnedValue(name) is not { RuntimeManaged: false, PerceusPatternOwner: false };

    private bool ExpressionContainsStringBinding(Expr expression)
    {
        if (expression is Expr.Var variable)
        {
            return Lookup(variable.Name) is { } binding
                && Prune(binding.Type) is TypeRef.TStr
                && StringBindingOwnerReleasesValue(variable.Name);
        }

        if (expression is Expr.TupleLit tuple)
        {
            return tuple.Elements.Any(ExpressionContainsStringBinding);
        }

        return TryDescribeConstructorExpression(
                expression,
                out _,
                out List<Expr>? arguments,
                out _)
            && arguments is not null
            && arguments.Any(ExpressionContainsStringBinding);
    }

    private bool IsFiniteStringAggregateType(
        TypeRef type,
        HashSet<TypeSymbol> path)
    {
        TypeRef valueType = Prune(type);
        if (CanArenaReset(valueType) || valueType is TypeRef.TStr)
        {
            return true;
        }

        if (valueType is TypeRef.TTuple tuple)
        {
            return tuple.Elements.All(element =>
                IsFiniteStringAggregateType(element, path));
        }

        if (valueType is not TypeRef.TNamedType named
            || named.Symbol.Constructors.Count == 0
            || BuiltinRegistry.IsResourceTypeName(named.Symbol.Name)
            || IsResourceBearing(named)
            || !path.Add(named.Symbol))
        {
            return false;
        }

        bool supported = named.Symbol.Constructors.All(constructor =>
            Enumerable.Range(0, constructor.Arity).All(index =>
                IsFiniteStringAggregateType(
                    InstantiateConstructorParameterType(constructor, index, named),
                    path)));
        path.Remove(named.Symbol);
        return supported;
    }

    /// <summary>
    /// A cons whose tail is the result of calling a member of the enclosing recursive group is the
    /// spine of a non-tail recursive producer, one cell per level. Placing those cells in the arena
    /// makes every level's call site copy the whole result out of its own arena window before
    /// reclaiming it, which is quadratic in the finished list's length; a reference-counted cell is
    /// handed straight back instead, because the call site's copy-out is already conditional on the
    /// callee's own result-ownership bit and the callee now reports one. The value is
    /// reference-counted on both sides of that branch either way — the copy path produces an owned
    /// list, and the no-copy path is taken only when the callee already returned one — so the cell
    /// never mixes an arena tail into a reference-counted spine.
    /// </summary>
    private bool IsRecursiveProducerTail(Expr tail)
        => IsRecursiveProducerResult(tail);

    private (int, TypeRef) LowerCons(
        Expr.Cons cons,
        LoweredValueRequest request)
    {
        using var diagnosticSpan = PushDiagnosticSpan(cons);
        var savedTailPos = _tcoCtx?.InTailPosition ?? false;
        if (_tcoCtx is not null) _tcoCtx.InTailPosition = false;
        bool tmcCandidate = IsTmcCandidateCons(cons, savedTailPos);
        request = request.AddRuntime(
            IsRecursiveProducerTail(cons.Tail) || tmcCandidate,
            LoweredValueRuntimeRepresentation.List);
        int parameterSlot = -1;
        bool escapesThroughCall = ReferenceEquals(cons, _callArgumentCell) && Environment.GetEnvironmentVariable("GRC_NO_ARGUMENTCELL") is null;
        bool exitCell = !tmcCandidate && IsLoopExitCellOverParameter(cons, savedTailPos || escapesThroughCall, out parameterSlot);
        if (exitCell)
        {
            request = request.WithRuntimeListContext(tailBinding: null, tailShared: false, tcoTailSlot: parameterSlot);
        }

        TypeRef? expectedElementType = request.ExpectedType is not null
            && Prune(request.ExpectedType) is TypeRef.TList expectedList
                ? expectedList.Element
                : null;
        bool transfersChildren = request.TransfersRuntimeManagedChildren
            || (savedTailPos && _tcoCtx is not null);
        LoweredValueRequest cellRequest = transfersChildren
            ? request with { TransfersRuntimeManagedChildren = true }
            : request;
        LoweredValue head = LowerRuntimeManagedListElement(
            cons.Head,
            cellRequest,
            expectedElementType);
        TypeRef listType = new TypeRef.TList(head.Type);
        head = OwnContractHeadForTmcCell(tmcCandidate && cons.Head is Expr.Call, request, head);
        head = OwnBorrowedHeadForProducerCell(tmcCandidate || IsRecursiveProducerTail(cons.Tail), request, head);
        if (tmcCandidate && CanBuildRuntimeManagedCell(request, head))
        {
            return LowerConsTmc(cons, head, listType, savedTailPos, request);
        }
        if (tmcCandidate)
        {
            RecordTmcDecline(head);
        }

        Expr.Cons? outerExitCell = _loopExitCell;
        _loopExitCell = exitCell ? cons : null;
        try
        {
            (int, TypeRef) cell = LowerConsTail(cons, head, listType, transfersChildren, savedTailPos, request);
            return exitCell && escapesThroughCall ? KeepArgumentExitCellOwned(cell) : cell;
        }
        finally
        {
            _loopExitCell = outerExitCell;
        }
    }

    // The cell built for a call's argument as a loop's exit cell is reference-counted, and a list of the
    // contract's types is passed borrowed, so no consumed-argument release follows the call. The cell
    // goes to an owned slot instead, released once the call's result holds references of its own.
    private (int, TypeRef) KeepArgumentExitCellOwned((int Temp, TypeRef Type) cell)
    {
        if (!GeneralRcEnabled
            || Environment.GetEnvironmentVariable("GRC_NO_ARGUMENTCELLOWNED") is not null
            || !IsRuntimeManagedResultTemp(cell.Temp)
            || !IsGeneralRcValueType(cell.Type))
        {
            return cell;
        }

        int ownedSlot = NewLocal();
        Emit(new IrInst.StoreLocal(ownedSlot, cell.Temp));
        RegisterGeneralRcOwnedSlot(ownedSlot, Prune(cell.Type));
        int ownedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(ownedTemp, ownedSlot));
        return (ownedTemp, cell.Type);
    }

    // The cell a loop returns consed onto one of its list parameters (`| [] -> first :: acc`) is
    // reference-counted, like the cell a back edge conses onto an accumulator, when an arena cell
    // there would hold a reference nothing releases: to the accumulator its back edges grow on the
    // reference-counted heap, or to a head that is not a scalar. Neither the caller, which sees an
    // arena result, nor the join that copies it beside a reference-counted arm releases them. A
    // cell of scalars over a parameter handed on unchanged holds no reference and stays in the arena.
    private bool IsLoopExitCellOverParameter(Expr.Cons cons, bool inTailPosition, out int parameterSlot)
    {
        parameterSlot = -1;
        if (!inTailPosition
            || !CanTestRepresentation
            || Environment.GetEnvironmentVariable("GRC_NO_EXITCELL") is not null
            || _tcoCtx is not { } tco
            || cons.Tail is not Expr.Var tail
            || Lookup(tail.Name) is not Binding.Local local
            || !tco.ParamSlots.Contains(local.Slot)
            || !(tco.ParamFacts.TryGetValue(local.Slot, out TcoParamStaticFacts? facts) && facts.AffineConsList
                || !(Prune(local.T) is TypeRef.TList list && CanArenaReset(Prune(list.Element)))))
        {
            return false;
        }

        parameterSlot = local.Slot;
        return true;
    }

    // The head of a successor cell the back edge copies, when it is a value produced right there (a
    // call's owned result) rather than a read of an owner: the cell only borrows it and the copy takes
    // a reference of its own, so the value keeps an owner of its own, released once the successor
    // holds its references, as a `let` binding of it would be.
    private void KeepCopiedCellFreshHeadOwned(Expr headExpression, LoweredValue head)
    {
        if (!GeneralRcEnabled
            || Environment.GetEnvironmentVariable("GRC_NO_COPIEDCELLFRESHHEAD") is not null
            || headExpression is Expr.Var or Expr.QualifiedVar
            || !IsNewlyProducedRcTemp(head.Temp))
        {
            return;
        }

        int ownedSlot = NewLocal();
        Emit(new IrInst.StoreLocal(ownedSlot, head.Temp));
        RegisterGeneralRcOwnedSlot(ownedSlot, Prune(head.Type));
    }

    // A successor cell the back edge copies borrows its parts: the copy takes references of its own
    // before the iteration's owners are released, and a duplicate stored in the cell would never be
    // released. Any other cell takes its pattern owners' duplicates; the head's and the tail's are
    // returned (-1 when none was taken) for a cell the back edge may still copy.
    private (int Head, int Tail) DuplicateConsCellPatternOwners(Expr.Cons cons, ref LoweredValue head, ref int tailTemp)
    {
        if (IsBackEdgeCopiedCell(cons))
        {
            KeepCopiedCellFreshHeadOwned(cons.Head, head);
            return (-1, -1);
        }

        int headDuplicate = DuplicatePerceusPatternOwnerForAggregate(cons.Head, head.Temp);
        int lateHeadDuplicate = headDuplicate != head.Temp ? headDuplicate : -1;
        head = CreateLoweredValue(headDuplicate, head.Type);
        int tailDuplicate = DuplicatePerceusPatternOwnerForAggregate(cons.Tail, tailTemp);
        int lateTailDuplicate = tailDuplicate != tailTemp ? tailDuplicate : -1;
        tailTemp = tailDuplicate;
        return (lateHeadDuplicate, lateTailDuplicate);
    }

    private (int, TypeRef) LowerConsTail(
        Expr.Cons cons,
        LoweredValue head,
        TypeRef listType,
        bool transfersChildren,
        bool savedTailPos,
        LoweredValueRequest request)
    {
        // A cell of a chain consed onto a loop's list parameter (`first :: separator :: acc`) or of a
        // reference-counted literal chain takes a tail built the same way.
        bool tailKeepsRequest = ConsTailKeepsRequest(cons, request);
        LoweredValueRequest tailRequest = EscapingTailCellRequest(
            cons,
            tailKeepsRequest
                ? request.WithExpectedType(listType)
                : LoweredValueRequest.None.WithExpectedType(listType),
            transfersChildren);
        bool chainTail = cons.Tail is Expr.Cons && request.RuntimeTcoListTailSlot is not null && _loopChainTailCells.Add(cons.Tail);
        var (tailTemp, tailType) = LowerConsTailValue(cons, tailRequest, ref head, ref request);
        if (chainTail)
        {
            _loopChainTailCells.Remove(cons.Tail);
        }

        head = OwnChainHeadOverReferenceCountedTail(cons, head, tailTemp, request);
        (int lateHeadDuplicate, int lateTailDuplicate) = DuplicateConsCellPatternOwners(cons, ref head, ref tailTemp);

        if (request.EmitsRuntime(LoweredValueRuntimeRepresentation.List)
            && IsRuntimeManageableListElement(head.Type, head.Temp))
        {
            tailTemp = PrepareRuntimeRcConsTail(cons.Tail, tailTemp, tailType, request);
        }
        else if (transfersChildren)
        {
            // An arena cell that escapes carries a runtime-managed tail (an owned binding or a loop
            // parameter) out of the scope that owns it, exactly like an escaping arena tuple element.
            tailTemp = RetainEscapingArenaCellTail(cons.Tail, tailTemp, tailType);
            KeepEscapingArenaCellFreshHeadOwned(head);
        }
        MarkResourceArgMoved(cons.Head);
        MarkResourceArgMoved(cons.Tail);

        if (_tcoCtx is not null) _tcoCtx.InTailPosition = savedTailPos;

        // A reference-counted cell never points at an arena one: a chain cell whose tail cell stayed
        // in the arena (its head could not be reference-counted) stays there too.
        if (tailKeepsRequest && !IsRuntimeManagedResultTemp(tailTemp))
        {
            request = request with
            {
                RuntimeRepresentation = request.RuntimeRepresentation & ~LoweredValueRuntimeRepresentation.List,
            };
        }

        head = CopyFreshStringHeadIntoArenaCell(cons, head, request, lateHeadDuplicate >= 0);
        (int cellTemp, TypeRef cellType) = LowerConsCell(
            head.Temp,
            tailTemp,
            head.Type,
            tailType,
            ResolveSourceLocation(AstSpans.GetOrDefault(cons)),
            request);
        RecordLateCopiedCellDuplicates(cons, cellTemp, (lateHeadDuplicate, head.Type), (lateTailDuplicate, tailType));
        RecordCallArgumentCellOwnerDuplicates(cons, cellTemp, (lateHeadDuplicate, head.Type), (lateTailDuplicate, tailType));
        KeepResultCellDuplicatesOwned(cons, cellTemp, (lateHeadDuplicate, head.Type), (lateTailDuplicate, tailType));
        NoteListHeadCell(cons, head, tailTemp, cellTemp);
        return (cellTemp, cellType);
    }

    // A tail that is itself a cell (`first :: second :: more`) escapes with the cell it is the tail
    // of: an escaping cell's children are transferred out of their owners' scope, so the tail cell's
    // head takes a reference of its own too. Without it the tail cell only borrowed `second`, and the
    // scope releasing the matched list freed it while the result still held it. A cell the back edge
    // copies borrows its parts, and so does its tail cell.
    private LoweredValueRequest EscapingTailCellRequest(Expr.Cons cons, LoweredValueRequest tailRequest, bool transfersChildren)
        => transfersChildren && cons.Tail is Expr.Cons && !IsBackEdgeCopiedCell(cons) && !IsBackEdgeCopiedCell(cons.Tail)
            ? tailRequest with { TransfersRuntimeManagedChildren = true }
            : tailRequest;

    // Every cell of a chain consed onto a loop's list parameter is reference-counted, not only the
    // first. A reference-counted cell over the rest of a literal chain (`1 :: 2 :: []` as a
    // function's result) is followed by reference-counted cells too, as a list literal's are: an
    // arena cell there is reclaimed with the call window while the head cell still points at it.
    private bool ConsTailKeepsRequest(Expr.Cons cons, LoweredValueRequest request)
        => cons.Tail is Expr.Cons
            && (request.RuntimeTcoListTailSlot is not null
                || (Environment.GetEnvironmentVariable("GRC_NO_LITERALCHAINTAIL") is null
                    && request.EmitsRuntime(LoweredValueRuntimeRepresentation.List)
                    && IsFreshListConstructionExpression(cons.Tail)));

    // A cell of a chain consed onto a loop's list parameter over a reference-counted cell is
    // reference-counted too. An arena cell there would be the only holder of the cells after it: the
    // next iteration copies the arena cell's spine onto the heap as the parameter, and nothing
    // releases the reference-counted cells it copied, one whole spine per iteration. A head the arena
    // would keep (a pattern-bound or borrowed value) takes a reference of its own when it is
    // reference-counted and a copy when it is not, which lets its cell follow. The innermost cell, whose
    // tail is the parameter itself, is one too: kept in the arena, it would keep every cell before it
    // there, and the reference its named head took would go with the arena.
    private LoweredValue OwnChainHeadOverReferenceCountedTail(
        Expr.Cons cons,
        LoweredValue head,
        int tailTemp,
        LoweredValueRequest request)
    {
        TypeRef headType = Prune(head.Type);
        if (Environment.GetEnvironmentVariable("GRC_NO_CHAINRCTAILHEAD") is not null
            || !CanTestRepresentation
            || !(cons.Tail is Expr.Cons || IsInnermostLoopChainCell(cons))
            || request.RuntimeTcoListTailSlot is null
            || !request.EmitsRuntime(LoweredValueRuntimeRepresentation.List)
            || IsBackEdgeCopiedCell(cons)
            || !IsRuntimeManagedResultTemp(tailTemp)
            || IsRuntimeManageableListElement(headType, head.Temp)
            || headType is not (TypeRef.TTuple or TypeRef.TStr or TypeRef.TBytes or TypeRef.TBigInt
                or TypeRef.TList or TypeRef.TNamedType))
        {
            return head;
        }

        int headTemp = head.Temp;
        int ownedTemp = EmitReferenceOrCopy(headTemp, () => EmitRuntimeManagedTcoParamCopyByCopy(headTemp, headType));
        MarkRuntimeManagedTemp(ownedTemp, type: headType);
        _patternOwnerNormalizedTemps.Add(ownedTemp);
        return CreateLoweredValue(ownedTemp, head.Type);
    }

    // The retain an escaping arena cell takes of its tail is recorded for the call it is an argument
    // of; any other one (the cell is a function's result) goes to an owned slot, as an escaping arena
    // tuple's retained child does, since the arena cell never releases it.
    private int RetainEscapingArenaCellTail(Expr tail, int tailTemp, TypeRef tailType)
    {
        int retainedTemp = RetainRuntimeManagedAggregateChild(tail, tailTemp, tailType);
        if (!RecordCallArgumentArenaRetain(tailTemp, retainedTemp, tailType)
            && Environment.GetEnvironmentVariable("GRC_NO_ESCAPINGCELLTAILSLOT") is null
            && KeepEscapingArenaCellTailRetainOwned(tailTemp, retainedTemp, tailType)
            && Environment.GetEnvironmentVariable("GRC_NO_ESCAPINGCELLTAILSKIP") is null)
        {
            // The slot releases the retain, so a release of the cell's children (a back edge's copy
            // of a successor that holds the cell in a field, dropping the source it copied) skips
            // the tail.
            _ownedSlotConstructorArguments.Add(tail);
        }

        return retainedTemp;
    }

    // Any list type qualifies, not only the contract's: a list the function's result copies out (a
    // `List(Str)`) is copied before the owned slots are released, so the copy holds its own cells.
    // True when the retain went to an owned slot.
    private bool KeepEscapingArenaCellTailRetainOwned(int tailTemp, int retainedTemp, TypeRef tailType)
    {
        if (retainedTemp == tailTemp
            || !GeneralRcEnabled
            || _inst.Count == 0
            || _inst[^1] is not IrInst.RcDup { RuntimeManaged: true } retain
            || retain.Target != retainedTemp
            || Prune(tailType) is not TypeRef.TList
            || ContainsUnresolvedLayoutType(Prune(tailType), []))
        {
            return false;
        }

        int ownedSlot = NewLocal();
        Emit(new IrInst.StoreLocal(ownedSlot, retainedTemp));
        RegisterGeneralRcOwnedSlot(ownedSlot, Prune(tailType));
        return true;
    }

    // An arena cell that escapes (a call's argument the callee's result may reach) holding a value
    // produced right there (a fresh reference-counted tuple consed onto an accumulator passed to a
    // recursive call) is that value's only holder, and an arena cell releases nothing. The value
    // goes to an owned slot instead, released once the function's result holds references of its
    // own, as a retained child of an escaping arena tuple does.
    // A list, tuple or data type the function's result copies out rather than owns (`List(Str)`, a
    // `Some` over one) is copied before the owned slots are released, so such a head is kept the same
    // way.
    private static bool IsCopiedOutFreshHeadType(TypeRef type)
        => Environment.GetEnvironmentVariable("GRC_NO_ESCAPINGCELLCOPYHEAD") is null
            && (type is TypeRef.TList or TypeRef.TTuple
                || (type is TypeRef.TNamedType named && !BuiltinRegistry.IsResourceTypeName(named.Symbol.Name)));

    // A head that is a retain the call's argument frame already collected (an alias's owner
    // retained for the cell) is released after the call, so it does not also go to a slot.
    private void KeepEscapingArenaCellFreshHeadOwned(LoweredValue head)
    {
        if (!GeneralRcEnabled
            || Environment.GetEnvironmentVariable("GRC_NO_ESCAPINGCELLFRESHHEAD") is not null
            || !IsNewlyProducedRcTemp(head.Temp)
            || CollectsCallArgumentRetain(head.Temp)
            || CopiesFreshScalarListHeadIntoLoopCell(head)
            || ContainsUnresolvedLayoutType(Prune(head.Type), [])
            || !(IsGeneralRcValueType(head.Type) || IsCopiedOutFreshHeadType(Prune(head.Type))))
        {
            return;
        }

        int ownedSlot = NewLocal();
        Emit(new IrInst.StoreLocal(ownedSlot, head.Temp));
        RegisterGeneralRcOwnedSlot(ownedSlot, Prune(head.Type));
    }

    // An arena cell never releases its head, so a newly produced reference-counted string (a
    // perform's adopted result) stored there would outlive every reader: the caller's copy-out copies
    // the heads and nothing drops the original. The same holds for a reference the cell took on a
    // binding's string (a `let` owner read in head position). The cell stores an arena copy, and the
    // original or the reference is released right away. A duplicate kept for a late release stays.
    private LoweredValue CopyFreshStringHeadIntoArenaCell(Expr.Cons cons, LoweredValue head, LoweredValueRequest request, bool lateDuplicate)
    {
        if (TryCopyFreshScalarListHeadIntoArenaCell(cons, head, request, lateDuplicate) is { } copiedList)
        {
            return copiedList;
        }

        bool retained = DefinitionOf(head.Temp) is IrInst.RcDup { RuntimeManaged: true };
        if (Environment.GetEnvironmentVariable("GRC_NO_ARENACELLFRESHHEAD") is not null
            || Prune(head.Type) is not TypeRef.TStr
            || lateDuplicate
            || !(IsNewlyProducedRcTemp(head.Temp) || retained)
            || IsBackEdgeCopiedCell(cons)
            || (request.EmitsRuntime(LoweredValueRuntimeRepresentation.List)
                && IsRuntimeManageableListElement(head.Type, head.Temp)))
        {
            return head;
        }

        int copiedTemp = NewTemp();
        Emit(new IrInst.CopyOutArena(copiedTemp, head.Temp, -1, RuntimeManaged: false, IrInst.CopyOutPurpose.IndependentClone));
        if (IsNewlyProducedRcTemp(head.Temp))
        {
            ReleaseConsumedOwnedOperand(head.Temp);
        }
        else
        {
            Emit(new IrInst.RcDrop(head.Temp, "String", RuntimeManaged: true));
            ForgetCallArgumentArenaRetain(head.Temp);
        }

        return CreateLoweredValue(copiedTemp, head.Type);
    }

    // The same holds for a newly produced reference-counted list of scalars (a call's owned `List(Int)`
    // result pushed onto an arena worklist of lists): the arena cell stores an arena copy of its spine
    // and the original is released right away, where the cell would otherwise be its only holder and
    // never release it.
    // Only inside a loop: an owned slot there holds one iteration's value and loses the others to the
    // successors, while outside a loop the escaping cell's owned slot releases the head at the exit.
    private LoweredValue? TryCopyFreshScalarListHeadIntoArenaCell(Expr.Cons cons, LoweredValue head, LoweredValueRequest request, bool lateDuplicate)
    {
        if (!CopiesFreshScalarListHeadIntoLoopCell(head)
            || lateDuplicate
            || IsBackEdgeCopiedCell(cons)
            || (request.EmitsRuntime(LoweredValueRuntimeRepresentation.List)
                && IsRuntimeManageableListElement(head.Type, head.Temp)))
        {
            return null;
        }

        int copiedTemp = NewTemp();
        Emit(new IrInst.CopyOutList(copiedTemp, head.Temp, IrInst.ListHeadCopyKind.Inline, RuntimeManaged: false, IrInst.CopyOutPurpose.IndependentClone));
        string skipLabel = NewLabel("arena_cell_list_head_released");
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int presentTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(presentTemp, head.Temp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, skipLabel));
        int referenceCountedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(referenceCountedTemp, head.Temp));
        Emit(new IrInst.JumpIfFalse(referenceCountedTemp, skipLabel));
        EmitRuntimeManagedChildDrop(head.Temp, head.Type);
        Emit(new IrInst.Label(skipLabel));
        _tempOwnershipFacts[head.Temp] = _tempOwnershipFacts[head.Temp] with { Ownership = LoweredTempOwnershipKind.Transferred };
        return CreateLoweredValue(copiedTemp, head.Type);
    }

    private bool CopiesFreshScalarListHeadIntoLoopCell(LoweredValue head)
        => Environment.GetEnvironmentVariable("GRC_NO_ARENACELLFRESHLISTHEAD") is null
            && _tcoCtx is not null
            && Prune(head.Type) is TypeRef.TList list
            && CanArenaReset(Prune(list.Element))
            && IsNewlyProducedRcTemp(head.Temp);

    private bool IsInnermostLoopChainCell(Expr.Cons cons)
        => _loopChainTailCells.Contains(cons)
            && Environment.GetEnvironmentVariable("GRC_NO_CHAININNERHEAD") is null;

    // The tail of a reference-counted cell: a recursive producer's result is retained, and an
    // unplaced let-bound one takes a reference when it is reference-counted or a copy when it is not.
    private static bool PatternBoundTailsOwnedEnabled => Environment.GetEnvironmentVariable("GRC_NO_PATTERNTAILOWNED") is null;

    private static bool PatternTailDuplicateOwnsCellEnabled => Environment.GetEnvironmentVariable("GRC_NO_PATTERNTAILDUPOWNS") is null;

    private int PrepareRuntimeRcConsTail(Expr tail, int tailTemp, TypeRef tailType, LoweredValueRequest request)
    {
        // A back edge's cell takes the accumulator over from the iteration it replaces. The cell the
        // loop returns shares the parameter with the loop, which still releases it at its exit, or
        // with the caller that lent it, so it takes a reference of its own when the list is
        // reference-counted and a copy when it is not, whatever the parameter's placement.
        if (_loopExitCell is { } exitCell && ReferenceEquals(exitCell.Tail, tail) && Prune(tailType) is TypeRef.TList exitList)
        {
            int parameterTemp = tailTemp;
            return EmitReferenceOrCopy(parameterTemp, () => EmitRuntimeManagedTcoParamCopyByCopy(parameterTemp, exitList));
        }

        // A list bound out of a pattern is whatever the matched value's lists are, and the matched value
        // may be released before the cell (a loop's predecessor at its back edge): the cell takes a
        // reference of its own when the list is reference-counted and a copy when it is not.
        if (PatternBoundTailsOwnedEnabled
            && request.RuntimeListTailBinding is null
            && CanTestRepresentation
            && IsPerceusPatternOwnerRead(tail)
            && !(PatternTailDuplicateOwnsCellEnabled && PatternOwnerAggregateDuplicates.Contains(tailTemp))
            && !IsRuntimeManagedResultTemp(tailTemp)
            && Prune(tailType) is TypeRef.TList patternList)
        {
            int patternTemp = tailTemp;
            return EmitReferenceOrCopy(patternTemp, () => EmitRuntimeManagedTcoParamCopyByCopy(patternTemp, patternList));
        }

        tailTemp = PrepareRuntimeRcListTail(tail, tailTemp, request);
        if (request.RuntimeListTailBinding is not null || !IsRecursiveProducerTail(tail))
        {
            return tailTemp;
        }

        int preparedTemp = tailTemp;
        tailTemp = RetainRuntimeManagedAggregateChild(tail, tailTemp, tailType);
        if (tailTemp == preparedTemp && IsUnplacedLetBoundTail(tail, tailTemp) && Prune(tailType) is TypeRef.TList tailList)
        {
            tailTemp = EmitReferenceOrCopy(preparedTemp, () => EmitRuntimeManagedTcoParamCopyByCopy(preparedTemp, tailList));
        }

        return tailTemp;
    }

    /// <summary>
    /// Whether this cons is the tail-modulo-constructor shape: it is itself in tail position of a loop
    /// whose body was found to contain that shape, and its tail is the loop's own recursive call.
    /// </summary>
    private bool IsTmcCandidateCons(Expr.Cons cons, bool inTailPosition)
        => inTailPosition
            && _tcoCtx is { TmcShapePresent: true, TmcDestSlot: >= 0 }
            && IsTmcEligibleConsTail(cons.Tail, _tcoCtx);

    /// <summary>
    /// Whether the cell about to be built can be reference-counted, which is the only spine placement
    /// the transform accepts. An arena spine fails twice over. It sits above the loop's per-iteration
    /// watermark, so the back edge reclaims it under itself unless the loop stops reclaiming, and a
    /// loop that stops reclaiming strands every iteration's garbage for the whole traversal. And even
    /// with the watermark re-saved past each cell, the transformed cons publishes its head into a
    /// structure outliving the iteration while the back edge is free to release the parameter graph
    /// that head was borrowed from — a record field bound straight off the list being traversed, or a
    /// callback result that may simply be its own argument. A reference-counted cell retains its head
    /// and lives outside the arena, so neither applies. An element type that cannot carry one — a
    /// still-unresolved one in a generic producer, most importantly — declines to the ordinary
    /// recursive lowering, which is correct, just not stack-safe.
    /// </summary>
    // A head of the ownership contract's own types that a call produced (its owned result, kept in an
    // owned slot the function releases itself) takes a reference of its own for the spine's cell, so
    // the recursion builds its reference-counted spine instead of recursing per element.
    private LoweredValue OwnContractHeadForTmcCell(bool tmcCandidate, LoweredValueRequest request, LoweredValue head)
    {
        if (!tmcCandidate
            || !GeneralRcEnabled
            || !request.EmitsRuntime(LoweredValueRuntimeRepresentation.List)
            || IsRuntimeManagedResultTemp(head.Temp)
            || Prune(head.Type) is not TypeRef.TNamedType named
            || !IsGeneralRcValueType(named))
        {
            return head;
        }

        // A constructor built in this function may already hold protective RC
        // field retains. Its arena shell cannot release them, while this immediate
        // normalization acquires independent references for the new RC head.
        // Reuse the construction provenance proof: only single-use retains stored
        // in this arena constructor (or its arena children) can be discharged.
        List<(int Temp, TypeRef Type)> retains = [];
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GRC_NO_TMCCONSTRUCTORHEADRETAINS"))
            && IsArenaCell(head.Temp))
        {
            CollectRetainsHeldByCell(head.Temp, named, retains, []);
        }

        int ownedTemp = EmitRuntimeManagedTcoDeepCopy(head.Temp, Prune(head.Type));
        foreach ((int temp, TypeRef type) in retains)
        {
            EmitRuntimeManagedChildDrop(temp, type);
        }
        MarkRuntimeManagedTemp(ownedTemp);
        return CreateLoweredValue(ownedTemp, head.Type);
    }

    // The tail of a recursive producer's cell, a recursive call's result or a tail-modulo-cons link,
    // is reference-counted. A tuple or string head the cell cannot count (a borrowed read out of an
    // arena-placed parameter, a string literal) would put that cell in the arena, where nothing releases the
    // reference-counted tail stored in it. An owned reference-counted copy of the head lets the cell
    // be reference-counted too, so it owns both its children.
    private LoweredValue OwnBorrowedHeadForProducerCell(bool producerCell, LoweredValueRequest request, LoweredValue head)
    {
        TypeRef headType = Prune(head.Type);
        if (!producerCell
            || !GeneralRcEnabled
            || Environment.GetEnvironmentVariable("GRC_NO_PRODUCERHEADCOPY") is not null
            || !request.EmitsRuntime(LoweredValueRuntimeRepresentation.List)
            || !(headType is TypeRef.TTuple
                || (headType is TypeRef.TStr && Environment.GetEnvironmentVariable("GRC_NO_PRODUCERSTRINGHEAD") is null))
            || IsRuntimeManageableListElement(headType, head.Temp)
            || !CanEmitRuntimeManagedListElementDeepCopy(headType))
        {
            return head;
        }

        int ownedTemp = IsClosureCallResult(head.Temp)
            && Environment.GetEnvironmentVariable("GRC_NO_PRODUCERCALLHEAD") is null
                ? EmitClosureResultOrCopy(head.Temp, headType)
                : EmitRuntimeManagedTcoDeepCopy(head.Temp, headType);
        // The copy of an arena tuple literal takes its own references, so the duplicates its
        // pattern owners took for its elements are released behind it (`GRC_NO_PRODUCERHEADTUPLEDUP`).
        if (headType is TypeRef.TTuple
            && ownedTemp != head.Temp
            && Environment.GetEnvironmentVariable("GRC_NO_PRODUCERHEADTUPLEDUP") is null)
        {
            ReleaseNormalizedHeadTupleDuplicates(head.Temp);
        }

        MarkRuntimeManagedTemp(ownedTemp);
        return CreateLoweredValue(ownedTemp, head.Type);
    }

    // Whether a temp is the result of a closure application emitted just now.
    private bool IsClosureCallResult(int temp)
    {
        for (int i = _inst.Count - 1; i >= 0 && i >= _inst.Count - 64; i--)
        {
            if (_inst[i] is IrInst.CallClosure call && call.Target == temp)
            {
                return true;
            }
        }

        return false;
    }

    // A closure's reference-counted result of a type with a fixed copy-out is handed over owned, as a
    // direct call's is taken over behind its window: it moves into the producer's cell as it is, and
    // only an arena result is copied onto the reference-counted heap.
    private int EmitClosureResultOrCopy(int resultTemp, TypeRef type)
    {
        int resultSlot = NewLocal();
        string copyLabel = NewLabel("producer_head_copy");
        string doneLabel = NewLabel("producer_head_done");
        int referenceCountedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(referenceCountedTemp, resultTemp));
        Emit(new IrInst.JumpIfFalse(referenceCountedTemp, copyLabel));
        Emit(new IrInst.StoreLocal(resultSlot, resultTemp));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(copyLabel));
        Emit(new IrInst.StoreLocal(resultSlot, EmitRuntimeManagedTcoDeepCopy(resultTemp, type)));
        Emit(new IrInst.Label(doneLabel));
        int ownedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(ownedTemp, resultSlot));
        return ownedTemp;
    }

    private bool CanBuildRuntimeManagedCell(LoweredValueRequest request, LoweredValue head)
        => request.EmitsRuntime(LoweredValueRuntimeRepresentation.List)
            && IsRuntimeManageableListElement(head.Type, head.Temp);

    /// <summary>
    /// Whether a cons tail is a saturated call back into the loop this cons sits in — the recursion
    /// <see cref="LowerConsTmc"/> replaces with a back edge. Uses the same root resolution as an
    /// ordinary tail self-call, so a shadowed or differently-arity-applied name is not mistaken for it.
    /// </summary>
    private bool IsTmcEligibleConsTail(Expr tail, TcoContext tco)
    {
        if (tail is not Expr.Call)
        {
            return false;
        }

        var arguments = new List<Expr>();
        Expr root = CollectCallArgs(tail, arguments);
        return arguments.Count == tco.ParamCount && IsTcoSelfCallRoot(root, tco);
    }

    /// <summary>
    /// Tail-modulo-constructor: lowers `head :: self(args)` as one more cell on an iteratively built
    /// spine plus the loop's own back edge, instead of a call whose pending constructor keeps a native
    /// frame alive per element.
    ///
    /// The cell is allocated with a NIL tail rather than an uninitialized one, so the spine is a
    /// complete, well-formed (merely shorter) list at every instant: a structural dropper, a copy, or a
    /// suspension that observes it walks to the nil and stops, and no reader can reach a field that has
    /// not been written. Filling that field on the next iteration overwrites nil — which owns nothing —
    /// with the freshly allocated successor, so the store is a plain ownership transfer needing no
    /// release of the previous contents. The head keeps the ownership treatment the recursive lowering
    /// gives it; the value that finally lands in the last cell's tail is the function's own result,
    /// closed by <see cref="LowerLambdaCoreCloseTmcChain"/>.
    /// </summary>
    private (int, TypeRef) LowerConsTmc(
        Expr.Cons cons,
        LoweredValue head,
        TypeRef listType,
        bool savedTailPos,
        LoweredValueRequest request)
    {
        TcoContext tco = _tcoCtx!;
        // The tail expression is never lowered here, so the constraint its expected type used to carry
        // — this cons IS what the recursive call returns — is restored against the loop's result type.
        if (tco.ResultType is { } resultType)
        {
            Unify(resultType, listType);
        }

        int headTemp = DuplicatePerceusPatternOwnerForAggregate(cons.Head, head.Temp);
        MarkResourceArgMoved(cons.Head);
        // A head copied out of its pattern owner leaves the owner's own reference behind: the cell
        // owns the copy, and the owner still releases at its scope's exit. So does a head retained
        // out of an owned binding for the transfer into the cell (a let-bound call result): the
        // cell holds the reference the retain took, and the binding's own is released with the
        // iteration.
        if (!_patternOwnerNormalizedTemps.Contains(head.Temp)
            && !(IsOwnedRuntimeManagedTemp(head.Temp) && Environment.GetEnvironmentVariable("GRC_NO_TMCHEADRETAIN") is null))
        {
            MarkTmcSpineChildMoved(cons.Head);
        }

        // Building the cell with a nil tail goes through the ordinary cell lowering, so placement,
        // reuse tokens, and head ownership are decided exactly as they are for a cons that is not
        // transformed; only the tail differs, and nil is the one value that owns nothing.
        int nilTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(nilTemp, 0));
        (int cellTemp, _) = LowerConsCell(
            headTemp,
            nilTemp,
            head.Type,
            listType,
            ResolveSourceLocation(AstSpans.GetOrDefault(cons)),
            request);

        EmitTmcLinkCell(tco, cellTemp);
        Emit(new IrInst.StoreLocal(tco.TmcDestSlot, cellTemp));
        tco.TmcActivated = true;

        var arguments = new List<Expr>();
        Expr root = CollectCallArgs(cons.Tail, arguments);
        if (_tcoCtx is not null) _tcoCtx.InTailPosition = savedTailPos;
        (int backEdgeTemp, _) = LowerCallTcoSelfCall(tco, root, arguments);
        return (backEdgeTemp, listType);
    }

    /// <summary>
    /// A value moved into a spine cell belongs to that cell from here on, so the back edge this cons
    /// jumps through must not release it with the iteration's other owners — the cell, and through it
    /// the finished list, still holds it. The untransformed cons never needed this: its function
    /// returns instead of continuing into another iteration, so no back-edge release follows.
    /// </summary>
    private void MarkTmcSpineChildMoved(Expr expression)
    {
        if (expression is Expr.Var variable
            && LookupOwnedValue(variable.Name) is { IsDropped: false } info)
        {
            info.ReleaseKind = ResourceReleaseKind.Moved;
        }
    }

    /// <summary>
    /// Reserves the tail-modulo-constructor chain slots once before the loop label: nothing has been
    /// built yet, so both the pending-destination cell and the spine head start nil.
    /// </summary>
    private void EmitTmcChainSlots(TcoContext tco, int zeroTemp)
    {
        if (!tco.TmcShapePresent)
        {
            return;
        }

        tco.TmcDestSlot = NewLocal();
        tco.TmcResultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(tco.TmcDestSlot, zeroTemp));
        Emit(new IrInst.StoreLocal(tco.TmcResultSlot, zeroTemp));
    }

    private void EmitTmcLinkCell(TcoContext tco, int cellTemp)
    {
        int destTemp = NewTemp();
        Emit(new IrInst.LoadLocal(destTemp, tco.TmcDestSlot));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int hasDestTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(hasDestTemp, destTemp, zeroTemp));
        string firstLabel = NewLabel("tmc_first");
        string doneLabel = NewLabel("tmc_link_done");
        Emit(new IrInst.JumpIfFalse(hasDestTemp, firstLabel));
        Emit(new IrInst.StoreMemOffset(
            destTemp,
            HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex),
            cellTemp));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(firstLabel));
        Emit(new IrInst.StoreLocal(tco.TmcResultSlot, cellTemp));
        Emit(new IrInst.Label(doneLabel));
    }

    // A borrowed base-case list joined with the spine would report the whole result as arena, and a
    // caller copying it out would strand the spine, so it holds its own reference too and both
    // branches of the close-out leave an owned reference-counted list.
    private bool OwnsBorrowedTmcListBase(TcoContext tco, bool bodyRuntimeManaged)
        => !bodyRuntimeManaged
            && tco.ResultType is { } closedType
            && Prune(closedType) is TypeRef.TList closedList
            && CanEmitRuntimeManagedListElementDeepCopy(closedList.Element)
            && Environment.GetEnvironmentVariable("GRC_NO_TMCLISTBASE") is null;

    /// <summary>
    /// Closes a tail-modulo-constructor spine at the function's single return: the value the body
    /// produced is what the innermost recursive call would have returned, so it fills the last cell's
    /// nil tail and the spine head becomes the result. With no cell built (an input that took the base
    /// case immediately) the body value is returned unchanged.
    ///
    /// Called before any ownership finalization, because from that point on the function's result IS
    /// the spine and the body value is only the last cell's tail: the returned-root transfer, the exit
    /// drops, and the result-ownership bit the call site branches on all have to see the spine rather
    /// than the value the transformed loop happened to leave behind.
    /// </summary>
    private int LowerLambdaCoreCloseTmcChain(TcoContext tco, int bodyTemp)
    {
        bool bodyRuntimeManaged = IsRuntimeManagedResultTemp(bodyTemp);
        bool bodyNewlyProduced = IsNewlyProducedRcTemp(bodyTemp);
        WriteArmCellHeadSlotsCopiedByTmcClose(tco, bodyRuntimeManaged);
        int resultSlot = NewLocal();
        int destTemp = NewTemp();
        Emit(new IrInst.LoadLocal(destTemp, tco.TmcDestSlot));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int hasDestTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(hasDestTemp, destTemp, zeroTemp));
        string emptyLabel = NewLabel("tmc_close_empty");
        string doneLabel = NewLabel("tmc_close_done");
        Emit(new IrInst.JumpIfFalse(hasDestTemp, emptyLabel));
        // The spine's cells are reference-counted, and a reference-counted cell never points at arena
        // memory: a base-case value of any other representation is normalized before it becomes the
        // last cell's tail.
        int tailTemp = bodyRuntimeManaged || tco.ResultType is null
            ? bodyTemp
            : EmitRuntimeManagedTcoParamCopy(bodyTemp, Prune(tco.ResultType));
        Emit(new IrInst.StoreMemOffset(
            destTemp,
            HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex),
            tailTemp));
        int spineTemp = NewTemp();
        Emit(new IrInst.LoadLocal(spineTemp, tco.TmcResultSlot));
        Emit(new IrInst.StoreLocal(resultSlot, spineTemp));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(emptyLabel));
        // The contract takes a reference-counted result as owned, so a base-case value it did not
        // produce (a borrowed parameter) holds its own reference here, as the last cell's tail does.
        bool ownsBorrowedListBase = OwnsBorrowedTmcListBase(tco, bodyRuntimeManaged);
        int emptyResultTemp = bodyRuntimeManaged || tco.ResultType is null || !(IsGeneralRcValueType(Prune(tco.ResultType)) || ownsBorrowedListBase)
            ? bodyTemp
            : EmitRuntimeManagedTcoParamCopy(bodyTemp, Prune(tco.ResultType));
        Emit(new IrInst.StoreLocal(resultSlot, emptyResultTemp));
        Emit(new IrInst.Label(doneLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        if (ownsBorrowedListBase)
        {
            MarkRuntimeManagedTemp(resultTemp);
            return resultTemp;
        }
        // The closed result joins two branches — the spine, whose cells are reference-counted by the
        // transform's own eligibility gate and whose last tail is the body value, and the body value
        // alone — so it carries the body value's own representation. Leaving the slot read without a
        // fact reports an arena result, and a caller that copies an arena result out reclaims only the
        // arena, stranding the reference-counted spine it copied.
        if (tco.ResultType is { } resultType)
        {
            RecordControlFlowJoinTemp(resultTemp, Prune(resultType), bodyRuntimeManaged, bodyNewlyProduced);
            if (bodyRuntimeManaged)
            {
                tco.TmcExitTransfer = (resultTemp, bodyTemp);
            }
        }
        return resultTemp;
    }

    // A recursive producer's result read from the let it was bound to, with no owner here that the
    // cell could retain (a self call's result of the binding's own, still unresolved type asks for
    // an arena copy): the reference-counted cell takes a reference of its own when the list is in
    // the reference-counted region, and a copy onto it when the list is in the arena, which the
    // enclosing scope reclaims under the cell. The binding keeps its own reference either way.
    private bool IsUnplacedLetBoundTail(Expr tailExpression, int tailTemp)
        => Environment.GetEnvironmentVariable("GRC_NO_LETCALLTAIL") is null
            && CanTestRepresentation
            && tailExpression is Expr.Var
            && !IsRuntimeManagedResultTemp(tailTemp);

    private int PrepareRuntimeRcListTail(
        Expr tailExpression,
        int tailTemp,
        LoweredValueRequest request)
    {
        if (tailExpression is Expr.Var tcoTail
            && request.RuntimeTcoListTailSlot is { } tcoTailSlot
            && Lookup(tcoTail.Name) is Binding.Local tcoTailLocal
            && tcoTailLocal.Slot == tcoTailSlot)
        {
            return EmitReferenceCountedListTail(tailTemp, tcoTailLocal.T);
        }

        if (tailExpression is not Expr.Var tail
            || request.RuntimeListTailBinding is null
            || !string.Equals(
                tail.Name,
                request.RuntimeListTailBinding,
                StringComparison.Ordinal)
            || LookupOwnedValue(tail.Name) is not { IsDropped: false } info
            || (!info.RuntimeManaged && !info.PerceusPatternOwner))
        {
            return tailTemp;
        }

        if (info.PerceusPatternOwner)
        {
            return tailTemp;
        }

        if (request.RuntimeListTailShared)
        {
            int duplicatedTemp = NewTemp();
            Emit(new IrInst.RcDup(
                duplicatedTemp,
                tailTemp,
                RuntimeManaged: info.RuntimeManaged));
            info.RuntimeDeepUnique = false;
            return duplicatedTemp;
        }

        info.ReleaseKind = ResourceReleaseKind.Moved;
        return tailTemp;
    }


    private (int, TypeRef) LowerAwait(Expr.Await awaitExpr)
    {
        var (taskTemp, taskType) = LowerExpr(awaitExpr.Task);

        // Verify the operand is a Task(E, A), then run it to a Result(E, A).
        if (!_typeSymbols.TryGetValue("Task", out var taskSymbol)
            || !TryGetStandardResultParts(out var resultSymbol, out _, out _))
        {
            ReportDiagnostic(GetSpan(awaitExpr), "Internal error: Task or Result type not registered.");
            return ReturnNeverWithDummyTemp();
        }

        var errorType = NewTypeVar();
        var successType = NewTypeVar();
        var expectedType = new TypeRef.TNamedType(taskSymbol, [errorType, successType]);
        Unify(taskType, expectedType);

        int resultTemp = NewTemp();
        if (_inCoroutineBody)
        {
            // Inside a coroutine: a suspension point. StateMachineTransform splits the body here, the
            // driver runs the awaited sub-task, and resume reads its result — same value as a blocking
            // RunTask, but the enclosing task suspends instead of blocking the thread inline.
            Emit(new IrInst.AwaitTask(resultTemp, taskTemp));
        }
        else
        {
            Emit(new IrInst.RunTask(resultTemp, taskTemp));
        }

        var resultType = new TypeRef.TNamedType(resultSymbol, [Prune(errorType), Prune(successType)]);
        return (resultTemp, resultType);
    }

























































    private int NewTemp()
    {
        return _nextTempSlot++;
    }

    private int NewLocal()
    {
        return _nextLocalSlot++;
    }

    private void RecordLocalDebugInfo(int slot, string name, TypeRef type)
    {
        _localNames[slot] = name;
        _localTypes[slot] = type;
    }

    private Dictionary<int, TypeRef> SnapshotLocalTypes()
    {
        var snapshot = new Dictionary<int, TypeRef>(_localTypes.Count);
        foreach (var (slot, type) in _localTypes)
        {
            snapshot[slot] = Prune(type);
        }

        return snapshot;
    }

    private string NewLabel(string prefix)
    {
        return $"{prefix}_{_nextLabelId++}";
    }

    private string InternString(string value)
    {
        if (_stringIntern.TryGetValue(value, out var existing))
        {
            return existing;
        }

        var label = $"str_{_strings.Count}";
        _strings.Add(new IrStringLiteral(label, value));
        _stringIntern[value] = label;
        return label;
    }

    private HashSet<string> FreeVars(Expr e, HashSet<string> bound)
    {
        var res = new HashSet<string>(StringComparer.Ordinal);
        FreeVarsVisit(e, bound, res);
        return res;
    }

    // The node-kind dispatch is split into ordered groups; each group reports whether it handled
    // the node so the next group only sees the remaining kinds.
    private void FreeVarsVisit(Expr ex, HashSet<string> bnd, HashSet<string> res)
    {
        if (FreeVarsVisitAtomOrArith(ex, bnd, res))
        {
            return;
        }

        if (FreeVarsVisitBitwiseOrCompare(ex, bnd, res))
        {
            return;
        }

        if (FreeVarsVisitLogical(ex, bnd, res))
        {
            return;
        }

        if (FreeVarsVisitApplicationOrAggregate(ex, bnd, res))
        {
            return;
        }

        FreeVarsVisitBinderForms(ex, bnd, res);
    }

    private bool FreeVarsVisitAtomOrArith(Expr ex, HashSet<string> bnd, HashSet<string> res)
    {
        switch (ex)
        {
            case Expr.IntLit:
            case Expr.UIntLit:
            case Expr.BigIntLit:
            case Expr.FloatLit:
            case Expr.StrLit or Expr.RuneLit:
            case Expr.BoolLit:
                return true;
            case Expr.Var v:
                if (!bnd.Contains(v.Name))
                {
                    res.Add(v.Name);
                }
                FreeVarsAddTraitEvidence(v, bnd, res);

                return true;
            case Expr.QualifiedVar qv:
                FreeVarsVisitQualifiedVar(qv, bnd, res);
                return true;
            case Expr.Add a:
                FreeVarsVisit(a.Left, bnd, res);
                FreeVarsVisit(a.Right, bnd, res);
                return true;
            case Expr.Subtract sub:
                FreeVarsVisit(sub.Left, bnd, res);
                FreeVarsVisit(sub.Right, bnd, res);
                return true;
            case Expr.Multiply mul:
                FreeVarsVisit(mul.Left, bnd, res);
                FreeVarsVisit(mul.Right, bnd, res);
                return true;
            case Expr.Divide div:
                FreeVarsVisit(div.Left, bnd, res);
                FreeVarsVisit(div.Right, bnd, res);
                return true;
            case Expr.Modulo modExpr:
                FreeVarsVisit(modExpr.Left, bnd, res);
                FreeVarsVisit(modExpr.Right, bnd, res);
                return true;
            default:
                return false;
        }
    }

    private void FreeVarsVisitQualifiedVar(Expr.QualifiedVar qv, HashSet<string> bnd, HashSet<string> res)
    {
        var resolvedModule = ResolveModuleAlias(qv.Module);

        // An intrinsic member (Ashes.IO.print, Ashes.Text.uncons, ...) lowers directly
        // to a builtin and introduces no free variable. A SHIPPED-helper or user-module
        // member (Ashes.Text.indexOf, Ashes.Collection.Map.get, ...) lowers to a stitched
        // top-level binding `Module_name`; when such a reference appears inside a lambda
        // body it IS a free variable that the closure must capture, otherwise the
        // synthesized binding is out of scope inside the lambda and resolution fails with
        // a spurious "Unknown module".
        if (BuiltinRegistry.TryGetModule(resolvedModule, out var qvModule)
            && qvModule.Members.ContainsKey(qv.Name))
        {
            return;
        }

        string? synthesized = QualifiedValueBindingName(qv);
        if (synthesized is not null && !bnd.Contains(synthesized)
            && (_topLevelBindingNames.Contains(synthesized) || Lookup(synthesized) is not null))
        {
            res.Add(synthesized);
            return;
        }

        // `receiver.field` record access: when the "module" position is actually a value binding
        // in the enclosing scope (a parameter or let), the closure must capture the receiver like
        // any other free variable, or field access inside the lambda body finds no binding and
        // fails with a spurious "Unknown module".
        if (!bnd.Contains(qv.Module)
            && !_capabilitySymbols.ContainsKey(qv.Module)
            && !_moduleAliases.ContainsKey(qv.Module)
            && (Lookup(qv.Module) is Binding.Local or Binding.Scheme or Binding.Env or Binding.EnvScheme
                || _freeVarsValueNames?.Contains(qv.Module) == true))
        {
            res.Add(qv.Module);
        }
    }

    // Names a free-variable walk run before lowering treats as value bindings, so a field read
    // off one (`first.name`) counts as a use of it although no scope binds it yet.
    private IReadOnlyCollection<string>? _freeVarsValueNames;

    private bool FreeVarsVisitBitwiseOrCompare(Expr ex, HashSet<string> bnd, HashSet<string> res)
    {
        switch (ex)
        {
            case Expr.BitwiseAnd bitAnd:
                FreeVarsVisit(bitAnd.Left, bnd, res);
                FreeVarsVisit(bitAnd.Right, bnd, res);
                return true;
            case Expr.BitwiseOr bitOr:
                FreeVarsVisit(bitOr.Left, bnd, res);
                FreeVarsVisit(bitOr.Right, bnd, res);
                return true;
            case Expr.BitwiseXor bitXor:
                FreeVarsVisit(bitXor.Left, bnd, res);
                FreeVarsVisit(bitXor.Right, bnd, res);
                return true;
            case Expr.ShiftLeft shiftLeft:
                FreeVarsVisit(shiftLeft.Left, bnd, res);
                FreeVarsVisit(shiftLeft.Right, bnd, res);
                return true;
            case Expr.ShiftRight shiftRight:
                FreeVarsVisit(shiftRight.Left, bnd, res);
                FreeVarsVisit(shiftRight.Right, bnd, res);
                return true;
            case Expr.BitwiseNot bitwiseNot:
                FreeVarsVisit(bitwiseNot.Operand, bnd, res);
                return true;
            case Expr.LogicalNot logicalNot:
                FreeVarsVisit(logicalNot.Operand, bnd, res);
                return true;
            case Expr.GreaterThan gt:
                FreeVarsVisit(gt.Left, bnd, res);
                FreeVarsVisit(gt.Right, bnd, res);
                return true;
            case Expr.GreaterOrEqual ge:
                FreeVarsVisit(ge.Left, bnd, res);
                FreeVarsVisit(ge.Right, bnd, res);
                return true;
            case Expr.LessThan lt:
                FreeVarsVisit(lt.Left, bnd, res);
                FreeVarsVisit(lt.Right, bnd, res);
                return true;
            case Expr.LessOrEqual le:
                FreeVarsVisit(le.Left, bnd, res);
                FreeVarsVisit(le.Right, bnd, res);
                return true;
            case Expr.Equal eq:
                FreeVarsVisit(eq.Left, bnd, res);
                FreeVarsVisit(eq.Right, bnd, res);
                return true;
            case Expr.NotEqual ne:
                FreeVarsVisit(ne.Left, bnd, res);
                FreeVarsVisit(ne.Right, bnd, res);
                return true;
            default:
                return false;
        }
    }

    private bool FreeVarsVisitLogical(Expr ex, HashSet<string> bnd, HashSet<string> res)
    {
        switch (ex)
        {
            case Expr.LogicalAnd logicalAnd:
                FreeVarsVisit(logicalAnd.Left, bnd, res);
                FreeVarsVisit(logicalAnd.Right, bnd, res);
                return true;
            case Expr.LogicalOr logicalOr:
                FreeVarsVisit(logicalOr.Left, bnd, res);
                FreeVarsVisit(logicalOr.Right, bnd, res);
                return true;
            default:
                return false;
        }
    }

    private bool FreeVarsVisitApplicationOrAggregate(Expr ex, HashSet<string> bnd, HashSet<string> res)
    {
        switch (ex)
        {
            case Expr.ResultPipe pipe:
                FreeVarsVisit(pipe.Left, bnd, res);
                FreeVarsVisit(pipe.Right, bnd, res);
                return true;
            case Expr.ResultMapErrorPipe pipe:
                FreeVarsVisit(pipe.Left, bnd, res);
                FreeVarsVisit(pipe.Right, bnd, res);
                return true;
            case Expr.Call c:
                FreeVarsAddTraitEvidence(c.Func, bnd, res);
                FreeVarsVisit(c.Func, bnd, res);
                FreeVarsVisit(c.Arg, bnd, res);
                return true;
            case Expr.TupleLit tuple:
                foreach (var elem in tuple.Elements)
                {
                    FreeVarsVisit(elem, bnd, res);
                }
                return true;
            case Expr.ListLit list:
                foreach (var e in list.Elements)
                {
                    FreeVarsVisit(e, bnd, res);
                }

                return true;
            case Expr.Cons c:
                FreeVarsVisit(c.Head, bnd, res);
                FreeVarsVisit(c.Tail, bnd, res);
                return true;
            case Expr.Match m:
                FreeVarsVisitMatch(m, bnd, res);
                return true;
            case Expr.If iff:
                FreeVarsVisit(iff.Cond, bnd, res);
                FreeVarsVisit(iff.Then, bnd, res);
                FreeVarsVisit(iff.Else, bnd, res);
                return true;
            default:
                return false;
        }
    }

    private void FreeVarsAddTraitEvidence(Expr function, HashSet<string> bound, HashSet<string> result)
    {
        if (ResolveSpecializableCalleeName(function) is not { } functionName
            || !TryGetTraitDictionaryInfo(functionName, Lookup(functionName), out TraitDictionaryFunctionInfo? traitFunction))
        {
            return;
        }
        foreach (TraitDictionaryShape needed in traitFunction!.Dictionaries)
        {
            if (!_activeTraitDictionaryParameters.TryGetValue(
                    needed.Trait.QualifiedName,
                    out List<ActiveTraitDictionaryParameter>? activeParameters))
            {
                continue;
            }
            foreach (ActiveTraitDictionaryParameter active in activeParameters)
            {
                string parameterName = active.ParameterName;
                if (!bound.Contains(parameterName))
                {
                    result.Add(parameterName);
                }
            }
        }
    }

    // Adds each name to the bound set, recording the ones that were not already bound so the caller
    // can take them back out afterwards; the bound set is threaded through the visit in place.
    private static void FreeVarsBind(HashSet<string> bnd, IEnumerable<string> names, List<string> added)
    {
        foreach (string name in names)
        {
            if (bnd.Add(name))
            {
                added.Add(name);
            }
        }
    }

    private static void FreeVarsUnbind(HashSet<string> bnd, List<string> added)
    {
        foreach (string name in added)
        {
            bnd.Remove(name);
        }
    }

    private void FreeVarsVisitUnderName(Expr body, HashSet<string> bnd, HashSet<string> res, string name)
    {
        bool added = bnd.Add(name);
        try
        {
            FreeVarsVisit(body, bnd, res);
        }
        finally
        {
            if (added)
            {
                bnd.Remove(name);
            }
        }
    }

    private void FreeVarsVisitLetRecursive(Expr.LetRecursive l, HashSet<string> bnd, HashSet<string> res)
    {
        bool added = bnd.Add(l.Name);
        try
        {
            FreeVarsVisit(l.Value, bnd, res);
            FreeVarsVisit(l.Body, bnd, res);
        }
        finally
        {
            if (added)
            {
                bnd.Remove(l.Name);
            }
        }
    }

    private void FreeVarsVisitMatch(Expr.Match m, HashSet<string> bnd, HashSet<string> res)
    {
        FreeVarsVisit(m.Value, bnd, res);
        var added = new List<string>();
        foreach (var mc in m.Cases)
        {
            FreeVarsBind(bnd, PatternBindings(mc.Pattern), added);
            try
            {
                if (mc.Guard is not null)
                {
                    FreeVarsVisit(mc.Guard, bnd, res);
                }
                FreeVarsVisit(mc.Body, bnd, res);
            }
            finally
            {
                FreeVarsUnbind(bnd, added);
                added.Clear();
            }
        }
    }

    private void FreeVarsVisitBinderForms(Expr ex, HashSet<string> bnd, HashSet<string> res)
    {
        switch (ex)
        {
            case Expr.Let l:
                FreeVarsVisit(l.Value, bnd, res);
                FreeVarsVisitUnderName(l.Body, bnd, res, l.Name);
                return;
            case Expr.LetResult l:
                FreeVarsVisit(l.Value, bnd, res);
                FreeVarsVisitUnderName(l.Body, bnd, res, l.Name);
                return;
            case Expr.LetRecursive l:
                FreeVarsVisitLetRecursive(l, bnd, res);
                return;
            case RecursiveGroupExpr group:
                FreeVarsVisitRecursiveGroup(group, bnd, res);
                return;
            case Expr.Lambda lam:
                FreeVarsVisitUnderName(lam.Body, bnd, res, lam.ParamName);
                return;
            case Expr.Await awaitExpr:
                FreeVarsVisit(awaitExpr.Task, bnd, res);
                return;
            case Expr.RecordLit recordLit:
                foreach (var field in recordLit.Fields)
                {
                    FreeVarsVisit(field.Value, bnd, res);
                }

                return;
            case Expr.RecordUpdate recordUpdate:
                FreeVarsVisit(recordUpdate.Target, bnd, res);
                foreach (var update in recordUpdate.Updates)
                {
                    FreeVarsVisit(update.Value, bnd, res);
                }

                return;
            case Expr.Perform perform:
                FreeVarsVisit(perform.Operation, bnd, res);
                return;
            case CapabilityPostExpr capabilityPost:
                FreeVarsVisit(capabilityPost.Value, bnd, res);
                FreeVarsVisit(capabilityPost.PostLambda, bnd, res);
                return;
            case Expr.Handle handleExpr:
                FreeVarsVisitHandle(handleExpr, bnd, res);
                return;
            default:
                throw new NotSupportedException(ex.GetType().Name);
        }
    }

    private void FreeVarsVisitRecursiveGroup(RecursiveGroupExpr group, HashSet<string> bnd, HashSet<string> res)
    {
        var added = new List<string>();
        FreeVarsBind(bnd, group.Bindings.Select(binding => binding.Name), added);
        try
        {
            foreach ((_, Expr value) in group.Bindings)
            {
                FreeVarsVisit(value, bnd, res);
            }

            FreeVarsVisit(group.Body, bnd, res);
        }
        finally
        {
            FreeVarsUnbind(bnd, added);
        }
    }

    private void FreeVarsVisitHandle(Expr.Handle handleExpr, HashSet<string> bnd, HashSet<string> res)
    {
        FreeVarsVisit(handleExpr.Body, bnd, res);
        var added = new List<string>();
        foreach (var arm in handleExpr.Arms)
        {
            FreeVarsBind(bnd, ["resume"], added);
            foreach (var armParam in arm.Parameters)
            {
                FreeVarsBind(bnd, PatternBindings(armParam), added);
            }

            try
            {
                FreeVarsVisit(arm.Body, bnd, res);
            }
            finally
            {
                FreeVarsUnbind(bnd, added);
                added.Clear();
            }
        }
    }

    private static Expr SubstituteVars(
        Expr e,
        Dictionary<string, string> renames,
        Action<Expr, Expr>? recordRebuiltBinder = null)
    {
        if (renames.Count == 0)
        {
            return e;
        }

        Expr S(Expr x) => SubstituteVars(x, renames, recordRebuiltBinder);

        switch (e)
        {
            case Expr.IntLit or Expr.UIntLit or Expr.BigIntLit or Expr.FloatLit or Expr.StrLit or Expr.RuneLit or Expr.BoolLit or Expr.QualifiedVar:
                return e;
            case Expr.Var v:
                return renames.TryGetValue(v.Name, out var tgt) ? new Expr.Var(tgt) : e;
            case Expr.Add b: return new Expr.Add(S(b.Left), S(b.Right));
            case Expr.Subtract b: return new Expr.Subtract(S(b.Left), S(b.Right));
            case Expr.Multiply b: return new Expr.Multiply(S(b.Left), S(b.Right));
            case Expr.Divide b: return new Expr.Divide(S(b.Left), S(b.Right));
            case Expr.Modulo b: return new Expr.Modulo(S(b.Left), S(b.Right));
            case Expr.BitwiseAnd b: return new Expr.BitwiseAnd(S(b.Left), S(b.Right));
            case Expr.BitwiseOr b: return new Expr.BitwiseOr(S(b.Left), S(b.Right));
            case Expr.BitwiseXor b: return new Expr.BitwiseXor(S(b.Left), S(b.Right));
            case Expr.ShiftLeft b: return new Expr.ShiftLeft(S(b.Left), S(b.Right));
            case Expr.ShiftRight b: return new Expr.ShiftRight(S(b.Left), S(b.Right));
            case Expr.BitwiseNot b: return new Expr.BitwiseNot(S(b.Operand));
            case Expr.LogicalNot b: return new Expr.LogicalNot(S(b.Operand));
            case Expr.LogicalAnd b: return new Expr.LogicalAnd(S(b.Left), S(b.Right));
            case Expr.LogicalOr b: return new Expr.LogicalOr(S(b.Left), S(b.Right));
            case Expr.GreaterThan b: return new Expr.GreaterThan(S(b.Left), S(b.Right));
            case Expr.GreaterOrEqual b: return new Expr.GreaterOrEqual(S(b.Left), S(b.Right));
            case Expr.LessThan b: return new Expr.LessThan(S(b.Left), S(b.Right));
            case Expr.LessOrEqual b: return new Expr.LessOrEqual(S(b.Left), S(b.Right));
            case Expr.Equal b: return new Expr.Equal(S(b.Left), S(b.Right));
            case Expr.NotEqual b: return new Expr.NotEqual(S(b.Left), S(b.Right));
            case Expr.ResultPipe b: return new Expr.ResultPipe(S(b.Left), S(b.Right));
            case Expr.ResultMapErrorPipe b: return new Expr.ResultMapErrorPipe(S(b.Left), S(b.Right));
            case Expr.Call c:
                return new Expr.Call(S(c.Func), S(c.Arg))
                {
                    IsWhitespaceApplication = c.IsWhitespaceApplication,
                    ArgumentListLayout = c.ArgumentListLayout,
                };
            case Expr.TupleLit t: return new Expr.TupleLit(t.Elements.Select(S).ToList());
            case Expr.ListLit l: return new Expr.ListLit(l.Elements.Select(S).ToList()) { IsMultiline = l.IsMultiline };
            case Expr.Cons c: return new Expr.Cons(S(c.Head), S(c.Tail));
            case Expr.If i: return new Expr.If(S(i.Cond), S(i.Then), S(i.Else));
            case Expr.Await a: return new Expr.Await(S(a.Task));
            case Expr.Perform p: return new Expr.Perform(S(p.Operation));
            case Expr.Lambda or Expr.Let or Expr.LetResult or Expr.LetRecursive or Expr.Match:
                return SubstituteVarsBinders(e, renames, recordRebuiltBinder);
            default:
                throw new NotSupportedException($"SubstituteVars: unhandled {e.GetType().Name}");
        }
    }

    private static Expr SubstituteVarsBinders(
        Expr e,
        Dictionary<string, string> renames,
        Action<Expr, Expr>? recordRebuiltBinder)
    {
        Expr S(Expr x) => SubstituteVars(x, renames, recordRebuiltBinder);

        // A binder shadows a renamed name within its scope: drop it from the rename set for the subtree.
        T WithShadowed<T>(IEnumerable<string> bound, Func<Dictionary<string, string>, T> build)
        {
            var sub = renames.Where(kv => !bound.Contains(kv.Key, StringComparer.Ordinal)).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
            return build(sub);
        }

        Expr RecordBinder(Expr original, Expr rebuilt)
        {
            recordRebuiltBinder?.Invoke(original, rebuilt);
            return rebuilt;
        }

        switch (e)
        {
            case Expr.Lambda lam:
                return WithShadowed(
                    [lam.ParamName],
                    sub => new Expr.Lambda(
                        lam.ParamName,
                        SubstituteVars(lam.Body, sub, recordRebuiltBinder))
                    {
                        ParamAnnotation = lam.ParamAnnotation,
                    });
            case Expr.Let l:
                return RecordBinder(
                    l,
                    new Expr.Let(
                        l.Name,
                        S(l.Value),
                        WithShadowed(
                            [l.Name],
                            sub => SubstituteVars(l.Body, sub, recordRebuiltBinder))));
            case Expr.LetResult l:
                return RecordBinder(
                    l,
                    new Expr.LetResult(
                        l.Name,
                        S(l.Value),
                        WithShadowed(
                            [l.Name],
                            sub => SubstituteVars(l.Body, sub, recordRebuiltBinder))));
            case Expr.LetRecursive l:
                return WithShadowed(
                    [l.Name],
                    sub => RecordBinder(
                        l,
                        new Expr.LetRecursive(
                            l.Name,
                            SubstituteVars(l.Value, sub, recordRebuiltBinder),
                            SubstituteVars(l.Body, sub, recordRebuiltBinder))));
            case Expr.Match m:
                return SubstituteVarsMatch(m, renames, recordRebuiltBinder);
            default:
                throw new NotSupportedException($"SubstituteVars: unhandled {e.GetType().Name}");
        }
    }

    private static Expr SubstituteVarsMatch(
        Expr.Match match,
        Dictionary<string, string> renames,
        Action<Expr, Expr>? recordRebuiltBinder)
    {
        var cases = new List<MatchCase>(match.Cases.Count);
        foreach (MatchCase matchCase in match.Cases)
        {
            IEnumerable<string> bound = PatternBindings(matchCase.Pattern);
            var armRenames = renames
                .Where(kv => !bound.Contains(kv.Key, StringComparer.Ordinal))
                .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
            cases.Add(new MatchCase(
                matchCase.Pattern,
                SubstituteVars(matchCase.Body, armRenames, recordRebuiltBinder),
                matchCase.Guard is null
                    ? null
                    : SubstituteVars(matchCase.Guard, armRenames, recordRebuiltBinder)));
        }

        return new Expr.Match(
            SubstituteVars(match.Value, renames, recordRebuiltBinder),
            cases,
            match.Pos);
    }

    private bool TryLowerConstructorExpression(Expr expr, bool stackAllocate, out (int Temp, TypeRef Type) lowered)
    {
        if (expr is Expr.Var varCtor && _constructorSymbols.TryGetValue(varCtor.Name, out var nullaryCtor) && nullaryCtor.Arity == 0)
        {
            lowered = LowerNullaryConstructor(
                nullaryCtor,
                stackAllocate,
                ResolveSourceLocation(AstSpans.GetOrDefault(expr)));
            return true;
        }

        var args = new List<Expr>();
        var rootExpr = CollectCallArgs(expr, args);
        if (rootExpr is Expr.Var callCtor && _constructorSymbols.TryGetValue(callCtor.Name, out var ctor))
        {
            lowered = LowerConstructorApplication(
                ctor,
                args,
                stackAllocate,
                ResolveSourceLocation(AstSpans.GetOrDefault(expr)));
            return true;
        }

        lowered = default;
        return false;
    }

    private bool IsConstructorExpression(Expr expr)
    {
        if (expr is Expr.Var varCtor && _constructorSymbols.TryGetValue(varCtor.Name, out var nullaryCtor) && nullaryCtor.Arity == 0)
        {
            return true;
        }

        var args = new List<Expr>();
        var rootExpr = CollectCallArgs(expr, args);
        return rootExpr is Expr.Var callCtor && _constructorSymbols.TryGetValue(callCtor.Name, out _);
    }

    private static bool ShouldStackAllocateImmediateMatchScrutinee(Expr.Match match)
    {
        return match.Cases.Count == 1 && match.Cases[0].Pattern is Pattern.Constructor;
    }

    private static bool IsImmediateSingleArmAdtDestructuringMatch(string name, Expr body)
    {
        if (body is not Expr.Match(Expr.Var varExpr, var cases, _) || !string.Equals(varExpr.Name, name, StringComparison.Ordinal))
        {
            return false;
        }

        if (cases.Count != 1 || cases[0].Pattern is not Pattern.Constructor)
        {
            return false;
        }

        bool shadowedInArm = PatternBindings(cases[0].Pattern).Any(boundName => string.Equals(boundName, name, StringComparison.Ordinal));
        var guard = cases[0].Guard;
        return (guard is null || !ExprReferencesName(guard, name, shadowedInArm))
            && !ExprReferencesName(cases[0].Body, name, shadowedInArm);
    }

    /// <summary>
    /// In-place reuse: collects the subset of <paramref name="paramNames"/> that appear as the
    /// scrutinee of a <c>match … with Ctor(…)</c> in <paramref name="e"/> (walking the if/let/match
    /// spine — enough for the common fold shapes). These are the accumulators worth deep-copying once
    /// at loop entry so their nodes can be reused in place. Conservative: missing one only forgoes an
    /// optimization, never correctness.
    /// </summary>
    private static void CollectCtorMatchedScrutinees(Expr e, HashSet<string> paramNames, Dictionary<string, string> result)
    {
        switch (e)
        {
            case Expr.If i:
                CollectCtorMatchedScrutinees(i.Then, paramNames, result);
                CollectCtorMatchedScrutinees(i.Else, paramNames, result);
                break;
            case Expr.Let l:
                CollectCtorMatchedScrutinees(l.Body, paramNames, result);
                break;
            case Expr.LetRecursive lr:
                CollectCtorMatchedScrutinees(lr.Body, paramNames, result);
                break;
            case Expr.Match m:
                if (m.Value is Expr.Var v && paramNames.Contains(v.Name))
                {
                    foreach (var mc in m.Cases)
                    {
                        if (mc.Pattern is Pattern.Constructor ctorPattern)
                        {
                            result[v.Name] = ctorPattern.Name;
                            break;
                        }

                    }
                }

                foreach (var c in m.Cases)
                {
                    CollectCtorMatchedScrutinees(c.Body, paramNames, result);
                }

                break;
        }
    }
}
