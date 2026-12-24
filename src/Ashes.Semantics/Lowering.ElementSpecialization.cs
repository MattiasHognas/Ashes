using System.Collections.Immutable;
using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // Bounds how deeply one element specialization's body may generate further ones, so a pathological
    // chain of generic producers calling each other at ever-larger instantiations cannot recurse forever.
    private const int ElementSpecializationDepthLimit = 8;

    /// <summary>
    /// A top-level generic function whose own lowering declined at least one tail-modulo-constructor cons
    /// because the cell's element type was still a type variable. A call that fixes that type can route to
    /// a copy of the function lowered at the call's concrete types, where the same cons passes the
    /// reference-counted cell gate the generic body could not. A function one of whose loops threads an
    /// accumulator of quantified type (a fold) is one too: the generic body cannot release the
    /// predecessor accumulator at the back edge, which a copy at the accumulator's concrete type does.
    /// </summary>
    private sealed record ElementSpecializationCandidate(
        string Name,
        string GenericLabel,
        Expr Binder,
        Expr.Lambda Lambda,
        int ChainArity)
    {
        // A type copy: kept whenever it lowers cleanly, lowered with the generic closure's captures.
        public bool TypeCopy { get; init; }

        public IReadOnlyList<string>? Captures { get; init; }

        public ImmutableSortedDictionary<string, Binding>[]? DefinitionScopes { get; init; }

        public IReadOnlyDictionary<int, string>? DefinitionKnownLabels { get; init; }

        public TypeScheme? Scheme { get; init; }

        // A type copy made only for a partial application: the closure that application returns
        // captures a parameter of quantified type, which a saturated call never materializes.
        public bool PartialOnly { get; init; }

        // A type copy told from the others by the type its result is used at as well.
        public bool ResultTyped { get; init; }

        // A member of a recursive group: a call routes to the member's copy within a copy of the
        // whole group.
        public RecursiveGroupCopySource? Group { get; init; }

        public int GroupMember { get; init; }

        // Registered only for an accumulator its loop threads (no cons declined).
        public bool AccumulatorOnly { get; init; }
    }

    private readonly Dictionary<string, ElementSpecializationCandidate> _elementSpecializationCandidates =
        new(StringComparer.Ordinal);

    // Generated copies keyed by function name plus the structural identity of the pinned parameter types.
    private readonly Dictionary<string, string?> _elementSpecializations = new(StringComparer.Ordinal);

    // Stable numbering of named-type symbols for specialization cache keys: two distinct declarations may
    // share a display name, so the key cannot be the pretty-printed type.
    private readonly Dictionary<object, int> _elementSpecializationSymbolIds = new(ReferenceEqualityComparer.Instance);

    // Counts tail-modulo-constructor conses declined because their element type was unresolved; a
    // top-level function whose lowering moved it is an element specialization candidate.
    private int _abstractElementTmcDeclines;

    // The types of the loop parameters tail self-call back edges hand a successor other than the
    // parameter itself while the type is still unresolved: an accumulator the generic body threads
    // without a layout, so its predecessor is never released. A top-level function whose lowering
    // recorded one that is still unresolved, or that settled on a type with references to release,
    // is a fold specialization candidate; one that settled on a copy type (a counter inferred late)
    // needs no release, and a copy of it would only repeat the body.
    private readonly List<TypeRef> _abstractAccumulatorTypes = [];

    private int AbstractAccumulatorBackEdgeCount => _abstractAccumulatorTypes.Count;

    private static bool SettledAccumulatorRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_SETTLEDACCUMULATOR") is null;

    // Whether a back edge lowered since the given count threads an accumulator a copy at concrete
    // types could release.
    private bool RecordedReleasableAccumulatorSince(int before)
    {
        for (int index = before; index < _abstractAccumulatorTypes.Count; index++)
        {
            TypeRef type = Prune(_abstractAccumulatorTypes[index]);
            if (!SettledAccumulatorRuleEnabled || ValueTypeRemainsAbstract(type) || !CanArenaReset(type))
            {
                return true;
            }
        }

        return false;
    }

    private int _elementSpecializationDepth;

    private bool _suppressHoverRecording;

    // Evidence gathered while one specialization body is lowered: conses the cell gate still declined, and
    // reads of a still-being-lowered function's own closure — each a recursion the loop did not absorb.
    private int _elementSpecializationTmcDeclines;

    private int _elementSpecializationSelfReferences;

    // Labels of the functions whose bodies are being lowered inside an element specialization.
    private readonly HashSet<string> _elementSpecializationActiveLabels = new(StringComparer.Ordinal);

    // Filling a closure environment reads each capture, including a recursive function's own closure
    // handed down to its inner curried stage; that read is plumbing, not a call.
    private int _elementSpecializationCaptureFillDepth;

    private void EnterElementSpecializationFunction(string label)
    {
        if (_elementSpecializationDepth > 0)
        {
            _elementSpecializationActiveLabels.Add(label);
        }
    }

    /// <summary>
    /// A tail self-call becomes a back edge and a transformed cons jumps through the same edge, so
    /// neither reads the function's closure. Any other read of an active function's closure inside a
    /// specialization is a call or a first-class use that keeps the recursion — the recursion whose
    /// per-level result copy a concrete element type can make quadratic.
    /// </summary>
    private void RecordElementSpecializationRecursion(string name)
    {
        if (_elementSpecializationDepth > 0
            && _elementSpecializationCaptureFillDepth == 0
            && TryResolveKnownFunctionLabel(name, out string label)
            && _elementSpecializationActiveLabels.Contains(label))
        {
            _elementSpecializationSelfReferences++;
        }
    }

    private static bool FoldSpecializationEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_FOLDSPECIALIZATION") is null;

    // A back edge of the loop being lowered: each parameter whose successor is not the parameter
    // itself and whose type is still a bare type variable is an accumulator of quantified type.
    private void RecordAbstractAccumulatorBackEdge(TypeRef[] argumentTypes, bool[] passThrough)
    {
        if (!FoldSpecializationEnabled)
        {
            return;
        }

        for (int index = 0; index < argumentTypes.Length; index++)
        {
            if (index < passThrough.Length && !passThrough[index] && Prune(argumentTypes[index]) is TypeRef.TVar)
            {
                _abstractAccumulatorTypes.Add(argumentTypes[index]);
            }
        }
    }

    // Whether any arrow of the type names a capability its caller must provide: a fold of that kind
    // resolves its operations through the handler or provider in scope at the call, which a copy
    // lowered in an isolated scope cannot see.
    private bool ArrowNeedsCapability(TypeRef type) => Prune(type) switch
    {
        TypeRef.TFun function => (function.Row is { } row && Prune(row) is TypeRef.TRow { Capabilities.Count: > 0 })
            || ArrowNeedsCapability(function.Arg)
            || ArrowNeedsCapability(function.Ret),
        TypeRef.TList list => ArrowNeedsCapability(list.Element),
        TypeRef.TTuple tuple => tuple.Elements.Any(ArrowNeedsCapability),
        TypeRef.TNamedType named => named.TypeArgs.Any(ArrowNeedsCapability),
        _ => false,
    };

    private void RecordTmcDecline(LoweredValue head)
    {
        _elementSpecializationTmcDeclines++;
        if (ValueTypeRemainsAbstract(head.Type))
        {
            _abstractElementTmcDeclines++;
        }
    }

    /// <summary>
    /// Registers a just-lowered top-level function as an element specialization candidate. Only a
    /// function whose closure environment is empty qualifies: its specialization is lowered in an isolated
    /// scope, so anything it would have captured has nothing to resolve to there.
    /// </summary>
    private void RegisterElementSpecializationCandidate(
        string name,
        Expr binder,
        Expr value,
        TypeScheme scheme,
        int declinesBeforeValue,
        int accumulatorBackEdgesBefore)
    {
        if (binder is Expr.Let let)
        {
            RegisterConstrainedSpecializationCandidate(
                name,
                binder,
                value,
                scheme,
                _traitDictionaryFunctionsByBinding.ContainsKey(TraitBindingKey(let)),
                declinesBeforeValue);
        }

        if (!_configuration.EnableElementSpecialization
            || _lambdaDepth != 0
            || (_abstractElementTmcDeclines == declinesBeforeValue && !RecordedReleasableAccumulatorSince(accumulatorBackEdgesBefore))
            || (_abstractElementTmcDeclines == declinesBeforeValue && (_dictFunctions.ContainsKey(name) || ArrowNeedsCapability(scheme.Body)))
            || value is not Expr.Lambda lambda
            || scheme.Quantified.Count == 0
            || scheme.Constraints.Count > 0
            || _traitDictionaryFunctions.ContainsKey(name)
            || !_topLevelFunctionRefs.TryGetValue(name, out var reference)
            || !string.Equals(reference.Label, _lastLoweredLambdaLabel, StringComparison.Ordinal))
        {
            return;
        }

        _elementSpecializationCandidates[name] = new ElementSpecializationCandidate(
            name,
            reference.Label,
            binder,
            lambda,
            CountLambdaChain(lambda))
        {
            AccumulatorOnly = IsAccumulatorOnlyCandidate(declinesBeforeValue),
        };
    }

    private void RegisterRecursiveElementSpecializationCandidate(
        Expr.LetRecursive binder,
        bool usesTraitDictionary,
        int declinesBeforeValue,
        int accumulatorBackEdgesBefore,
        int unroutedTypeCopyCallsBefore,
        int abstractCallResultArgumentsBefore = int.MaxValue)
    {
        TypeScheme? scheme = _topLevelFunctionRefs.TryGetValue(binder.Name, out var recursiveReference)
            ? recursiveReference.Scheme
            : Lookup(binder.Name) switch
            {
                Binding.Scheme bound => bound.S,
                Binding.EnvScheme captured => captured.S,
                _ => null,
            };
        RegisterConstrainedSpecializationCandidate(
            binder.Name,
            binder,
            binder.Value,
            scheme,
            usesTraitDictionary,
            declinesBeforeValue);
        if (!usesTraitDictionary && _topLevelFunctionRefs.TryGetValue(binder.Name, out var reference))
        {
            RegisterElementSpecializationCandidate(
                binder.Name,
                binder,
                binder.Value,
                reference.Scheme,
                declinesBeforeValue,
                accumulatorBackEdgesBefore);
        }

        if (!usesTraitDictionary)
        {
            TryRegisterGenericTypeCopyCandidate(binder.Name, binder, binder.Value, scheme, unroutedTypeCopyCallsBefore, abstractCallResultArgumentsBefore: abstractCallResultArgumentsBefore);
        }
    }

    /// <summary>
    /// The candidate a call's root names, when the root resolves to exactly the registered top-level
    /// function — not a local binding that happens to share its name — and the call supplies at least the
    /// function's own curried parameters.
    /// </summary>
    private ElementSpecializationCandidate? ResolveElementSpecializationCandidate(
        Expr rootExpression,
        int argumentCount)
    {
        if (_elementSpecializationCandidates.Count == 0
            || _elementSpecializationDepth >= ElementSpecializationDepthLimit
            || ResolveSpecializableCalleeName(rootExpression) is not { } name
            || (!_elementSpecializationCandidates.TryGetValue(name, out ElementSpecializationCandidate? candidate)
                && !TryResolveImportedCandidate(rootExpression, out name, out candidate))
            || !AppliesEnoughArguments(candidate, argumentCount)
            || !TryResolveKnownFunctionLabel(name, out string label)
            || !string.Equals(label, candidate.GenericLabel, StringComparison.Ordinal))
        {
            return null;
        }

        return candidate;
    }

    // A selector import (`import M.f`) brings the function in under its short name; the candidate is
    // registered under its stitched one, and the call's root resolves to the same label.
    private bool TryResolveImportedCandidate(Expr rootExpression, out string name, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ElementSpecializationCandidate? candidate)
    {
        name = "";
        candidate = null;
        if (!TryResolveKnownFunctionLabel(rootExpression, out string label))
        {
            return false;
        }

        foreach (ElementSpecializationCandidate registered in _elementSpecializationCandidates.Values)
        {
            if (string.Equals(registered.GenericLabel, label, StringComparison.Ordinal))
            {
                name = registered.Name;
                candidate = registered;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// With the call's first argument lowered and unified, decides whether the callee's own curried
    /// parameters are all concrete, and if so replaces the generic callee with its element specialization:
    /// a closure over the specialized label, bound under a fresh name so every call-site fact that resolves
    /// the root — its code label, its ownership summary, whether its scheme leaves a position quantified —
    /// describes the copy actually called. Returns the scope depth to restore, or -1 when the call stays
    /// generic.
    /// </summary>
    private int TryRouteToElementSpecialization(
        ElementSpecializationCandidate candidate,
        TypeRef calleeType,
        ref Expr rootExpression,
        ref int calleeTemp)
    {
        List<TypeRef> parameterTypes = CopySettlingTypes(candidate, calleeType);
        if (!candidate.TypeCopy || ProvenTypesSettleEveryParameter(rootExpression, parameterTypes))
        {
            RecordOrPinSpecializationTypes(rootExpression, parameterTypes);
            RecordParameterTypesOfOpenResultCall(candidate, rootExpression, parameterTypes);
            PinOpenResultClosures(candidate, rootExpression, parameterTypes);
        }

        // A non-regular value lives in the arena: a specialization handing its parts counted
        // ownership would strand them there.
        if (ReachesNonRegularType(calleeType))
        {
            return -1;
        }

        if (parameterTypes.Count != CopySettlingTypeCount(candidate)
            || parameterTypes.Any(ValueTypeRemainsAbstract))
        {
            NoteUnroutedAbstractTypeCopyCall(candidate, parameterTypes);
            NoteOpenResultCallSettledLater(candidate, parameterTypes);
            return -1;
        }

        if (GetOrCreateElementSpecialization(candidate, parameterTypes) is not { } label)
        {
            return -1;
        }

        (int environmentTemp, int environmentSize) = TypeCopyEnvironment(candidate, calleeTemp);
        int closureTemp = NewTemp();
        Emit(new IrInst.MakeClosure(
            closureTemp,
            label,
            environmentTemp,
            environmentSize,
            ReturnsRuntimeManaged: _bodyRuntimeManagedByLabel.GetValueOrDefault(label),
            AcceptsRuntimeManagedArgument: _runtimeNormalizedFunctionArgumentLabels.Contains(label)));

        string rootName = $"__element_specialization_{_elementSpecializations.Count}_{closureTemp}";
        if (CalleeSaturatedResultIsQuantifiedList(rootExpression))
        {
            _quantifiedListResultSpecializationRoots.Add(rootName);
        }

        _routedRootOrigins[rootName] = rootExpression;
        if (candidate.TypeCopy)
        {
            _typeCopyRootOrigins[rootName] = rootExpression;
            NotePartialCopyRoutedRead(candidate);
        }

        int slot = NewLocal();
        Emit(new IrInst.StoreLocal(slot, closureTemp));
        _knownFunctionLabelsBySlot[slot] = label;
        int scopeDepth = _scopes.Count;
        _scopes.Push(_scopes.Peek().SetItem(rootName, new Binding.Local(slot, Prune(calleeType))));
        rootExpression = new Expr.Var(rootName);
        calleeTemp = closureTemp;
        return scopeDepth;
    }

    // The routed roots of callees whose list result's element is quantified in their scheme: the
    // specialization compiles that element concretely, and its cells may be reference-counted where
    // the generic body's were arena, so the caller reads the result's ownership at run time and
    // takes an owned list over or copies an arena one, as it does for a generic callee's.
    private readonly HashSet<string> _quantifiedListResultSpecializationRoots = new(StringComparer.Ordinal);

    private bool IsQuantifiedListResultSpecializationRoot(Expr rootExpr)
        => rootExpr is Expr.Var variable && _quantifiedListResultSpecializationRoots.Contains(variable.Name);

    // Whether the callee, applied to every parameter of its scheme (a curried chain of up to the
    // depth limit's arrows), results in a list whose element is quantified in that scheme.
    private bool CalleeSaturatedResultIsQuantifiedList(Expr rootExpr)
    {
        for (int argumentCount = 1; argumentCount <= ElementSpecializationDepthLimit; argumentCount++)
        {
            if (IsCalleeResultListElementQuantifiedInScheme(rootExpr, argumentCount))
            {
                return true;
            }
        }

        return false;
    }

    private void LeaveElementSpecializationRoot(int scopeDepth)
    {
        while (scopeDepth >= 0 && _scopes.Count > scopeDepth)
        {
            _scopes.Pop();
        }
    }

    private string? GetOrCreateElementSpecialization(
        ElementSpecializationCandidate candidate,
        IReadOnlyList<TypeRef> parameterTypes,
        bool constrained = false)
    {
        if (candidate.Group is { } group)
        {
            return GetOrCreateRecursiveGroupCopy(candidate, group, parameterTypes);
        }

        string cacheKey = candidate.Name + "|" + string.Join(",", parameterTypes.Select(ElementSpecializationTypeKey));
        if (_elementSpecializations.TryGetValue(cacheKey, out string? cached))
        {
            return cached;
        }
        if (Environment.GetEnvironmentVariable("ASHES_COUNT_COPIES") is not null) { Console.Error.WriteLine($"ASHES_COPY {(constrained ? "constrained" : "plain")} {candidate.Name} depth={_elementSpecializationDepth}"); }

        string label = _elementSpecializations.Count == 0
            ? $"{candidate.GenericLabel}__element"
            : $"{candidate.GenericLabel}__element${_elementSpecializations.Count}";
        _elementSpecializations[cacheKey] = label;
        _functionNameByLabel[label] = candidate.Name;
        if (constrained)
        {
            _constrainedSpecializationLabels.Add(label);
        }

        RegisterOwnershipFunctionLabel(label, candidate.Binder);

        if (!LowerElementSpecializationBody(candidate, FreshenTypeVariables(parameterTypes), label, cacheKey))
        {
            _elementSpecializations[cacheKey] = null;
            return null;
        }

        return label;
    }

    private sealed record ElementSpecializationSavedContext(
        ImmutableSortedDictionary<string, Binding>[] Scopes,
        int LambdaDepth,
        IReadOnlyList<TypeRef>? ConcreteTypes,
        int ParameterCursor,
        bool InSpecialization,
        bool InParallelSpecialization,
        string? LinearParameter,
        string? ReuseLabel,
        HashSet<string>? FreshInputNames,
        ReuseToken[] ReuseTokens,
        TcoContext? Tco,
        IReadOnlyList<TypeRef>? AnnotationTypes,
        int AnnotationCursor,
        Expr.Lambda? AnnotationTarget,
        bool BackEdgeArguments,
        bool SuppressHover,
        Expr? SourceExpression,
        int TmcDeclines,
        int SelfReferences,
        int InstructionCount,
        int NextTempSlot,
        Dictionary<int, LoweredTempOwnershipFact> TempOwnershipFacts,
        SpecializationOwnershipSnapshot? Ownership,
        (TcoContext Loop, int Slot)? TcoArgumentDestination,
        Expr.Cons? CallArgumentCell,
        Expr? ArenaSuccessorJoin,
        CallArgumentRetainFrame? CallArgumentRetainFrame);

    /// <summary>
    /// Lowers the candidate's own source again with its curried parameters pinned to the call's concrete
    /// types, in an isolated scope and a clean lowering context: no enclosing reuse tokens, linear reuse
    /// roots, annotation seeds, or tail-call loop leak in from the call site, and the incidental closure
    /// the lowering leaves behind is discarded because the call builds its own.
    /// </summary>
    private bool LowerElementSpecializationBody(
        ElementSpecializationCandidate candidate,
        IReadOnlyList<TypeRef> parameterTypes,
        string label,
        string cacheKey)
    {
        int diagnosticsBefore = _diag.StructuredErrors.Count;
        ElementSpecializationSavedContext saved = EnterElementSpecializationContext(candidate.ResultTyped ? [.. parameterTypes.Take(candidate.ChainArity)] : parameterTypes);
        string pinKey = PinScopeKey(candidate, parameterTypes, cacheKey);
        EnterTypeCopyScope(candidate, label, pinKey);
        try
        {
            IrFunctionOriginSeed originSeed = CreateSpecializationOriginSeed(
                IrFunctionOriginKind.ElementSpecialization,
                candidate.Lambda,
                candidate.Name,
                cacheKey);
            if (candidate.Binder is Expr.LetRecursive recursiveBinder)
            {
                TypeRef recursiveType = NewTypeVar();
                SeedTypeCopySelfType(candidate, recursiveType, parameterTypes);
                (_, TypeRef valueType) = LowerLetRecursiveLambdaValue(
                    recursiveBinder,
                    candidate.Lambda,
                    recursiveType,
                    RecursiveOpenResultCopyRequest(candidate, recursiveType),
                    forcedLabel: label,
                    originSeed: originSeed);
                Unify(recursiveType, valueType);
            }
            else
            {
                LowerLambdaCore(
                    candidate.Lambda,
                    selfName: null,
                    selfType: null,
                    stackAllocateClosure: false,
                    forcedLabel: label,
                    originSeed: originSeed,
                    request: OpenResultCopyRequest(candidate, parameterTypes));
            }

            // Evidence that the copy actually bought something: a cons the cell gate still declined, or a
            // recursion the loop did not absorb, means the generic call was the better shape after all.
            // A copy that reported anything (a function its isolated scope cannot resolve) is abandoned with its
            // reports: the generic call it would have replaced compiles.
            if (_diag.StructuredErrors.Count > diagnosticsBefore)
            {
                _diag.TruncateTo(diagnosticsBefore);
                return false;
            }

            return KeepsElementSpecializationBody(candidate, parameterTypes);
        }
        finally
        {
            _forcedCopyCaptures = null;
            LeaveTypeCopyPinScope(pinKey);
            _definitionScopeKnownLabels = null;
            LeaveElementSpecializationContext(saved);
        }
    }

    private sealed record SpecializationOwnershipSnapshot(
        Dictionary<string, OwnershipInfo>[] Scopes,
        Dictionary<string, List<OwnershipInfo>> OwnedValuesByName,
        Dictionary<string, string> Aliases);

    private static bool SpecializationOwnershipScopeEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_SPECIALIZATIONOWNERSHIPSCOPE") is null;

    // The specialization is lowered from its own source in the middle of the caller's body, so the
    // caller's owned values and ownership aliases are out of its scope just as the caller's bindings
    // are. A pattern binding of the specialization would otherwise resolve its owner through a caller
    // alias of the same name, and the copy would retain a value for an owner of the caller's frame
    // that its own body never releases.
    private SpecializationOwnershipSnapshot? EnterSpecializationOwnershipScope()
    {
        if (!SpecializationOwnershipScopeEnabled)
        {
            return null;
        }

        var snapshot = new SpecializationOwnershipSnapshot(
            _ownershipScopes.ToArray(),
            _ownedValuesByName.ToDictionary(entry => entry.Key, entry => new List<OwnershipInfo>(entry.Value), StringComparer.Ordinal),
            new Dictionary<string, string>(_ownershipAliases, StringComparer.Ordinal));
        _ownershipScopes.Clear();
        _ownedValuesByName.Clear();
        _ownershipAliases.Clear();
        return snapshot;
    }

    private void LeaveSpecializationOwnershipScope(SpecializationOwnershipSnapshot? snapshot)
    {
        if (snapshot is null)
        {
            return;
        }

        _ownershipScopes.Clear();
        for (int index = snapshot.Scopes.Length - 1; index >= 0; index--)
        {
            _ownershipScopes.Push(snapshot.Scopes[index]);
        }

        _ownedValuesByName.Clear();
        foreach ((string name, List<OwnershipInfo> values) in snapshot.OwnedValuesByName)
        {
            _ownedValuesByName[name] = values;
        }

        _ownershipAliases.Clear();
        foreach ((string name, string target) in snapshot.Aliases)
        {
            _ownershipAliases[name] = target;
        }
    }

    private static bool SpecializationRetainFrameScopeRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_SPECIALIZATIONRETAINFRAMESCOPE") is null;

    // A specialization lowered on demand from a call's argument (a constrained call that is a loop's
    // back-edge argument) is its own function: the caller's call-argument retain frame is not its
    // frame, and rules that leave a cell's duplicates to that frame would leave them to nothing.
    private ElementSpecializationSavedContext EnterElementSpecializationContext(IReadOnlyList<TypeRef> parameterTypes)
    {
        var saved = new ElementSpecializationSavedContext(
            _scopes.ToArray(),
            _lambdaDepth,
            _specializationConcreteParamTypes,
            _specializationParamCursor,
            _inSpecialization,
            _inParallelSpecialization,
            _specializingLinearParam,
            _specializingReuseLabel,
            _specFreshInputNames,
            _reuseTokens.ToArray(),
            _tcoCtx,
            _annotationParamTypes,
            _annotationParamCursor,
            _annotationTargetLambda,
            _loweringTcoBackEdgeArguments,
            _suppressHoverRecording,
            _currentSourceExpr,
            _elementSpecializationTmcDeclines,
            _elementSpecializationSelfReferences,
            _inst.Count,
            _nextTempSlot,
            SnapshotTempOwnershipFacts(),
            EnterSpecializationOwnershipScope(),
            _tcoArgumentDestination,
            _callArgumentCell,
            _arenaSuccessorJoin,
            _callArgumentRetainFrame);

        _scopes.Clear();
        _scopes.Push(ImmutableSortedDictionary.Create<string, Binding>(StringComparer.Ordinal));
        _lambdaDepth = saved.LambdaDepth == 0 ? 1 : saved.LambdaDepth;
        _specializationConcreteParamTypes = parameterTypes;
        _specializationParamCursor = 0;
        _inSpecialization = false;
        _inParallelSpecialization = false;
        _specializingLinearParam = null;
        _specializingReuseLabel = null;
        _specFreshInputNames = null;
        _reuseTokens.Clear();
        _tcoCtx = null;
        _annotationParamTypes = null;
        _annotationParamCursor = 0;
        _annotationTargetLambda = null;
        _tcoArgumentDestination = null;
        _callArgumentCell = null;
        _arenaSuccessorJoin = null;
        _callArgumentRetainFrame = SpecializationRetainFrameScopeRuleEnabled ? null : _callArgumentRetainFrame;
        _loweringTcoBackEdgeArguments = false;
        _suppressHoverRecording = true;
        _currentSourceExpr = null;
        _elementSpecializationTmcDeclines = 0;
        _elementSpecializationSelfReferences = 0;
        _elementSpecializationDepth++;
        PushTraitConstraintScope();
        return saved;
    }

    private void LeaveElementSpecializationContext(ElementSpecializationSavedContext saved)
    {
        if (_inst.Count > saved.InstructionCount)
        {
            _inst.RemoveRange(saved.InstructionCount, _inst.Count - saved.InstructionCount);
            // The discarded instructions were the only users of the temps reserved since, so the
            // caller's numbering carries no trace of the specialization.
            _nextTempSlot = saved.NextTempSlot;
        }
        RestoreTempOwnershipFacts(saved.TempOwnershipFacts);
        LeaveSpecializationOwnershipScope(saved.Ownership);
        PopTraitConstraintScope();
        _elementSpecializationDepth--;
        _scopes.Clear();
        for (int index = saved.Scopes.Length - 1; index >= 0; index--)
        {
            _scopes.Push(saved.Scopes[index]);
        }
        _lambdaDepth = saved.LambdaDepth;
        _specializationConcreteParamTypes = saved.ConcreteTypes;
        _specializationParamCursor = saved.ParameterCursor;
        _inSpecialization = saved.InSpecialization;
        _inParallelSpecialization = saved.InParallelSpecialization;
        _specializingLinearParam = saved.LinearParameter;
        _specializingReuseLabel = saved.ReuseLabel;
        _specFreshInputNames = saved.FreshInputNames;
        _reuseTokens.Clear();
        _reuseTokens.AddRange(saved.ReuseTokens);
        _tcoCtx = saved.Tco;
        _annotationParamTypes = saved.AnnotationTypes;
        _annotationParamCursor = saved.AnnotationCursor;
        _annotationTargetLambda = saved.AnnotationTarget;
        _loweringTcoBackEdgeArguments = saved.BackEdgeArguments;
        _tcoArgumentDestination = saved.TcoArgumentDestination;
        _callArgumentCell = saved.CallArgumentCell;
        _arenaSuccessorJoin = saved.ArenaSuccessorJoin;
        _callArgumentRetainFrame = saved.CallArgumentRetainFrame;
        _suppressHoverRecording = saved.SuppressHover;
        _currentSourceExpr = saved.SourceExpression;
        _elementSpecializationTmcDeclines = saved.TmcDeclines;
        _elementSpecializationSelfReferences = saved.SelfReferences;
    }

    // Copies concrete parameter types with any remaining variable (a capability row, say) replaced by a
    // fresh one, so pinning a cached specialization never binds a variable belonging to one call site.
    private List<TypeRef> FreshenTypeVariables(IReadOnlyList<TypeRef> types)
    {
        var variables = new HashSet<int>();
        foreach (TypeRef type in types)
        {
            FtvType(type, variables);
        }

        var substitution = variables.ToDictionary(id => id, _ => NewTypeVar());
        return types.Select(type => ApplyInstSubst(type, substitution)).ToList();
    }

    private string ElementSpecializationTypeKey(TypeRef type)
    {
        return Prune(type) switch
        {
            TypeRef.TList list => $"List({ElementSpecializationTypeKey(list.Element)})",
            TypeRef.TTuple tuple => $"Tuple({string.Join(",", tuple.Elements.Select(ElementSpecializationTypeKey))})",
            TypeRef.TFun function => $"Fun({ElementSpecializationTypeKey(function.Arg)},{ElementSpecializationTypeKey(function.Ret)})",
            TypeRef.TPtr pointer => $"Ptr({ElementSpecializationTypeKey(pointer.Pointee)})",
            TypeRef.TNamedType named =>
                $"Named#{ElementSpecializationSymbolId(named.Symbol)}({string.Join(",", named.TypeArgs.Select(ElementSpecializationTypeKey))})",
            TypeRef.TTypeParam parameter => $"Param#{ElementSpecializationSymbolId(parameter.Symbol)}",
            TypeRef.TVar variable => $"Var#{variable.Id}",
            TypeRef other => Pretty(other),
        };
    }

    private int ElementSpecializationSymbolId(object symbol)
    {
        if (!_elementSpecializationSymbolIds.TryGetValue(symbol, out int id))
        {
            id = _elementSpecializationSymbolIds.Count;
            _elementSpecializationSymbolIds[symbol] = id;
        }

        return id;
    }
}
