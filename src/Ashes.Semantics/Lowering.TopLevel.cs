using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private void RegisterInlinableFunctions(IReadOnlyList<TopLevelItem> valueItems)
    {
        foreach (var item in valueItems)
        {
            // The grained data-parallel combinators: capture their stripped multi-parameter recursive
            // lambda so each concrete-typed call site can generate a monomorphic parallel specialization.
            // mapGrained is grain+f+xs (arity 3); reduceGrained is grain+combine+identity+f+xs (arity 5).
            if (item is TopLevelItem.LetDecl { IsRecursive: true } parLet
                && (string.Equals(parLet.Name, ParallelMapGrainedName, StringComparison.Ordinal)
                    || string.Equals(parLet.Name, ParallelReduceGrainedName, StringComparison.Ordinal))
                && RegisterInlinableStrip(parLet.Value) is Expr.Lambda parLam)
            {
                int arity = string.Equals(parLet.Name, ParallelMapGrainedName, StringComparison.Ordinal) ? 3 : 5;
                _parallelSpecializable[parLet.Name] = (parLam, arity);
            }

            if (item is TopLevelItem.LetDecl { IsRecursive: false } let && RegisterInlinableStrip(let.Value) is Expr.Lambda lam)
            {
                RegisterInlinableNonRecursiveLet(let, lam);
                RegisterTotalityCallbackCandidate(let, lam);
            }

            // A recursive lambda chain is a candidate for in-place-reuse specialization when its
            // final argument is a unique accumulator. Earlier arguments are configuration values.
            else if (item is TopLevelItem.LetDecl { IsRecursive: true } recursiveLet
                && RegisterInlinableStrip(recursiveLet.Value) is Expr.Lambda recursiveLambda)
            {
                RegisterRecursiveReuseCandidate(recursiveLet.Name, recursiveLambda);
                RecordSpecializableDefinition(recursiveLet.Name, AstSpans.GetOrDefault(recursiveLet));
            }
            else if (item is TopLevelItem.RecursiveGroup { Bindings.Count: 1 } group
                && RegisterInlinableStrip(group.Bindings[0].Value) is Expr.Lambda groupLam)
            {
                RegisterRecursiveReuseCandidate(group.Bindings[0].Name, groupLam);
                if (AstSpans.GetRecursiveGroupBindingNamesOrDefault(group) is [TextSpan groupName, ..])
                {
                    RecordSpecializableDefinition(group.Bindings[0].Name, groupName);
                }
            }
        }
    }

    private void RegisterRecursiveReuseCandidate(string name, Expr.Lambda lambda)
    {
        List<string> parameters = CollectLambdaParams(lambda);
        _specializableFunctions[name] = (lambda, parameters[^1], parameters.Count);
        if (parameters.Count > 1)
        {
            _freshCompositionOnlySpecializable.Add(name);
        }
    }

    // Strip the import stitcher's intra-module alias prefix (let helper = Ashes_Mod_helper in ...)
    // so a stdlib function's value is seen as the clean lambda it is — otherwise the reuse
    // registries below never recognise stdlib functions (Map.set etc.), since their value is a
    // chain of alias `let`s rather than a Lambda. On an unhandled shape, fall back to the raw value
    // (the function just isn't registered for reuse — correct, only unoptimized).
    private static Expr RegisterInlinableStrip(Expr value)
    {
        try
        {
            return StripModuleAliasPrefix(value);
        }
        catch (NotSupportedException)
        {
            return value;
        }
    }

    private void RegisterInlinableNonRecursiveLet(TopLevelItem.LetDecl let, Expr.Lambda lam)
    {
        // A non-recursive function that returns a nested recursive single-param function
        // (the Map.set shape) is specialized, not inlined; any other plain function is an
        // inline candidate for helper rebuilds inside a reuse arm.
        if (TryGetNestedRecursiveReturn(lam, out var nestedParam, out var nestedArgCount))
        {
            _specializableFunctions[let.Name] = (lam, nestedParam, nestedArgCount);
            RecordSpecializableDefinition(let.Name, AstSpans.GetOrDefault(let));
        }
        else if (ExprHasCallOrAggregate(GetInnermostBody(lam)))
        {
            // Only inline helpers that can contribute an allocation. Non-allocating accessor /
            // arithmetic helpers are resolved as by-label calls in specializations instead (see
            // _topLevelFunctionRefs), which keeps the specialized function small.
            _inlinableFunctions[let.Name] = (CollectLambdaParams(lam), GetInnermostBody(lam));
            _inlinableDefiningValues[let.Name] = let.Value;
        }

        // Capability-generic: inline at concrete call sites so a parameterized capability
        // operation resolves to its provider. Registered independently of the reuse-inline
        // filter above (which requires an allocation).
        if (BodyPerformsProvidedParameterizedCapability(GetInnermostBody(lam)))
        {
            _inlinableFunctions.TryAdd(let.Name, (CollectLambdaParams(lam), GetInnermostBody(lam)));
            _inlinableDefiningValues.TryAdd(let.Name, let.Value);
            _capabilityGenericInline.Add(let.Name);
        }

    }

    /// <summary>
    /// Registers functions bound in the entry expression's leading let-chain for the same reuse
    /// registries as flat top-level items. When the import stitcher combines modules with the user
    /// program, the user's top-level declarations arrive as a nested let-pyramid in the program
    /// BODY (not as TopLevelItems), so without this walk user-defined functions could never be
    /// reuse-specialized or helper-inlined — only stitched module (Ashes_*) functions could.
    /// Shadow safety: the registries are name-keyed, so a name bound more than once anywhere in
    /// the body (any let/lambda/pattern binder) is never registered.
    /// </summary>
    private void RegisterEntryBodyFunctions(Expr body)
    {
        var candidates = RegisterEntryBodyCollectCandidates(body);
        if (candidates.Count == 0)
        {
            return;
        }

        var registerable = RegisterEntryBodyComputeRegisterable(candidates);
        RegisterEntryBodyRegisterCandidates(candidates, registerable);
    }

    // Collect the entry let-chain's function candidates: single-binder (unshadowed) lambda
    // bindings not already registered from a flat top-level item.
    private List<(string Name, bool IsRecursive, Expr.Lambda Lam)> RegisterEntryBodyCollectCandidates(Expr body)
    {
        var binderCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        CountBinders(body, binderCounts);

        var candidates = new List<(string Name, bool IsRecursive, Expr.Lambda Lam)>();
        var cur = body;
        while (cur is Expr.Let or Expr.LetRecursive)
        {
            (string name, bool isRecursive, Expr value, Expr next) = cur switch
            {
                Expr.Let l => (l.Name, false, l.Value, l.Body),
                Expr.LetRecursive lr => (lr.Name, true, lr.Value, lr.Body),
                _ => throw new InvalidOperationException(),
            };

            if (binderCounts.GetValueOrDefault(name) == 1
                && !_specializableFunctions.ContainsKey(name)
                && !_inlinableFunctions.ContainsKey(name)
                && value is Expr.Lambda lam)
            {
                candidates.Add((name, isRecursive, lam));
            }

            cur = next;
        }

        return candidates;
    }

    // A candidate is REGISTERABLE iff every free variable of its body resolves at an inline or
    // specialization site — i.e. is a stitched module binding, a constructor, an
    // already-registered function, or another registerable candidate. (A registerable function
    // therefore captures nothing that isn't globally resolvable, so it reaches _topLevelFunctionRefs
    // as an empty-env by-label callee.) Referencing any OTHER user sibling — a captured value, a
    // non-registerable helper — would fail to lower inside a spec (the earlier bug this gate guards),
    // so drop it. Compute the maximal registerable set by removing violators to a fixpoint.
    private HashSet<string> RegisterEntryBodyComputeRegisterable(List<(string Name, bool IsRecursive, Expr.Lambda Lam)> candidates)
    {
        var candidateNames = new HashSet<string>(candidates.Select(c => c.Name), StringComparer.Ordinal);
        var freeVarsByName = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var (name, _, lam) in candidates)
        {
            freeVarsByName[name] = FreeVars(lam, new HashSet<string>(StringComparer.Ordinal) { name });
        }

        bool GloballyResolvable(string n) =>
            _topLevelBindingNames.Contains(n)
            || _constructorSymbols.ContainsKey(n)
            || _specializableFunctions.ContainsKey(n)
            || _inlinableFunctions.ContainsKey(n);

        var registerable = new HashSet<string>(candidateNames, StringComparer.Ordinal);
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (var name in candidateNames)
            {
                if (!registerable.Contains(name))
                {
                    continue;
                }

                if (freeVarsByName[name].Any(fv => !GloballyResolvable(fv) && !registerable.Contains(fv)))
                {
                    registerable.Remove(name);
                    changed = true;
                }
            }
        }

        return registerable;
    }

    // Register each registerable candidate, in let-chain order, exactly like a flat top-level item:
    // the nested-recursive-return / recursive-lambda-chain shapes become reuse specializations, and
    // any other non-recursive helper with an allocating body becomes an inlinable rebuild helper.
    private void RegisterEntryBodyRegisterCandidates(
        List<(string Name, bool IsRecursive, Expr.Lambda Lam)> candidates,
        HashSet<string> registerable)
    {
        foreach (var (name, isRecursive, lam) in candidates)
        {
            if (!registerable.Contains(name))
            {
                continue;
            }

            if (!isRecursive)
            {
                if (TryGetNestedRecursiveReturn(lam, out var nestedParam, out var nestedArgCount))
                {
                    _specializableFunctions[name] = (lam, nestedParam, nestedArgCount);
                }
                else if (ExprHasCallOrAggregate(GetInnermostBody(lam)))
                {
                    _inlinableFunctions[name] = (CollectLambdaParams(lam), GetInnermostBody(lam));
                    _inlinableDefiningValues[name] = lam;
                }

                // Capability monomorphization (see RegisterInlinableFunctions): inline at concrete
                // call sites so a parameterized capability operation resolves to its provider.
                if (BodyPerformsProvidedParameterizedCapability(GetInnermostBody(lam)))
                {
                    _inlinableFunctions.TryAdd(name, (CollectLambdaParams(lam), GetInnermostBody(lam)));
                    _inlinableDefiningValues.TryAdd(name, lam);
                    _capabilityGenericInline.Add(name);
                }

            }
            else
            {
                RegisterRecursiveReuseCandidate(name, lam);
            }
        }
    }

    /// <summary>
    /// Counts every binder occurrence (let / let recursive / lambda parameter / match-pattern variable)
    /// by name across an expression tree. Walks record properties reflectively so new Expr shapes
    /// are covered by default.
    /// </summary>
    private static void CountBinders(object? node, Dictionary<string, int> counts)
    {
        if (node is null or string)
        {
            return;
        }

        void Bump(string n) => counts[n] = counts.GetValueOrDefault(n) + 1;
        switch (node)
        {
            case Expr.Let l: Bump(l.Name); break;
            case Expr.LetResult lr: Bump(lr.Name); break;
            case Expr.LetRecursive lrec: Bump(lrec.Name); break;
            case Expr.Lambda lam: Bump(lam.ParamName); break;
            case Pattern.Var pv: Bump(pv.Name); break;
        }

        if (node is System.Runtime.CompilerServices.ITuple tuple)
        {
            for (int i = 0; i < tuple.Length; i++)
            {
                CountBinders(tuple[i], counts);
            }

            return;
        }

        if (node is System.Collections.IEnumerable seq)
        {
            foreach (var item in seq)
            {
                CountBinders(item, counts);
            }

            return;
        }

        if (node is not (Expr or Pattern or MatchCase or HandlerArm))
        {
            return;
        }

        foreach (var prop in node.GetType().GetProperties())
        {
            if (prop.GetIndexParameters().Length > 0)
            {
                continue;
            }

            var t = prop.PropertyType;
            if (typeof(Expr).IsAssignableFrom(t)
                || typeof(Pattern).IsAssignableFrom(t)
                || typeof(MatchCase).IsAssignableFrom(t)
                || (typeof(System.Collections.IEnumerable).IsAssignableFrom(t) && t != typeof(string)))
            {
                CountBinders(prop.GetValue(node), counts);
            }
        }
    }

    /// <summary>
    /// Detects the nested-recursive-return shape and the parameter to specialize on. Two forms:
    /// <list type="bullet">
    /// <item><b>Bare</b> (<c>Map.set</c>): a chain of outer parameter lambdas whose innermost body is
    /// <c>let recursive go = (given m -> _) in go</c> — the recursive worker returned bare. The caller
    /// applies the accumulator to the returned worker, so <c>argCount = outerParams + 1</c>.</item>
    /// <item><b>Eta-applied</b> (<c>HashMap.set</c>): the worker is instead returned as
    /// <c>… in go(map)</c>, where <c>map</c> is the last outer parameter. This just forwards a fresh
    /// outer accumulator straight into the worker, so the worker's own parameter is still the linear
    /// reuse root, but the accumulator is already an outer argument, so <c>argCount = outerParams</c>.</item>
    /// </list>
    /// In both forms a chain of leading non-recursive <c>let</c> bindings before the <c>let recursive</c>
    /// (e.g. <c>let target = hashKey(newKey)</c>) is peeled: those lower once in the outer function
    /// before the worker is created and do not affect the accumulator's linearity. Outputs the
    /// worker's parameter to specialize on and the total number of arguments the full application takes.
    /// </summary>
    private static bool TryGetNestedRecursiveReturn(Expr.Lambda lam, out string linearParam, out int argCount)
    {
        linearParam = "";
        argCount = 0;
        Expr body = lam;
        var outerParams = new List<string>();
        while (body is Expr.Lambda inner)
        {
            outerParams.Add(inner.ParamName);
            body = inner.Body;
        }

        // Peel leading non-recursive lets (hoisted per-call setup like the composite hash key).
        while (body is Expr.Let { Body: var letBody })
        {
            body = letBody;
        }

        if (body is not Expr.LetRecursive { Value: Expr.Lambda recursiveValue } letRecursive
            || recursiveValue.Body is Expr.Lambda)
        {
            return false;
        }

        // Bare return `in go`: the caller supplies the accumulator as one extra argument.
        if (letRecursive.Body is Expr.Var recursiveRef
            && string.Equals(letRecursive.Name, recursiveRef.Name, StringComparison.Ordinal))
        {
            linearParam = recursiveValue.ParamName;
            argCount = outerParams.Count + 1;
            return true;
        }

        // Eta return `in go(lastOuterParam)`: the accumulator is already the last outer argument,
        // forwarded verbatim into the worker, whose own parameter stays the linear reuse root.
        if (letRecursive.Body is Expr.Call { Func: Expr.Var etaFunc, Arg: Expr.Var etaArg }
            && string.Equals(etaFunc.Name, letRecursive.Name, StringComparison.Ordinal)
            && outerParams.Count > 0
            && string.Equals(etaArg.Name, outerParams[^1], StringComparison.Ordinal))
        {
            linearParam = recursiveValue.ParamName;
            argCount = outerParams.Count;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Records every top-level value-binding name and reports duplicates (ASH013). The recorded set
    /// later lets <see cref="LowerVar"/> distinguish a forward reference from an unknown identifier.
    /// </summary>
    private void CollectTopLevelBindingNames(IReadOnlyList<TopLevelItem> valueItems)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in valueItems)
        {
            switch (item)
            {
                case TopLevelItem.LetDecl let:
                    RegisterTopLevelBindingName(let.Name, let.Value, seen);
                    break;
                case TopLevelItem.RecursiveGroup group:
                    foreach (var (name, value) in group.Bindings)
                    {
                        RegisterTopLevelBindingName(name, value, seen);
                    }

                    break;
            }
        }
    }

    private void RegisterTopLevelBindingName(string name, Expr valueForSpan, HashSet<string> seen)
    {
        _topLevelBindingNames.Add(name);
        if (!seen.Add(name))
        {
            ReportDiagnostic(GetSpan(valueForSpan), $"Duplicate top-level binding '{name}'.", DuplicateTopLevelBindingCode);
        }
    }

    private Expr DesugarTopLevel(IReadOnlyList<TopLevelItem> valueItems, Expr? trailingBody)
    {
        // A program may omit the trailing expression (e.g. a module that only declares bindings);
        // synthesize a unit value so the entry point is well-typed and produces no output.
        Expr body = trailingBody ?? new Expr.Var("Unit");

        NoteTopLevelFunctionDefinitions(valueItems);
        for (int i = valueItems.Count - 1; i >= 0; i--)
        {
            body = valueItems[i] switch
            {
                TopLevelItem.LetDecl { IsRecursive: true } let => DesugarTopLevelLetRecursive(let, body),
                TopLevelItem.LetDecl let => DesugarTopLevelLet(let, body),
                TopLevelItem.RecursiveGroup group => DesugarRecursiveGroup(group, body),
                _ => body
            };
        }

        return body;
    }

    private static Expr.Let DesugarTopLevelLet(TopLevelItem.LetDecl declaration, Expr body)
    {
        var result = new Expr.Let(declaration.Name, declaration.Value, body)
        {
            TypeAnnotation = declaration.TypeAnnotation,
            Requires = declaration.Requires,
        };
        AstSpans.SetLetName(result, AstSpans.GetOrDefault(declaration));
        // The node is synthesized here, so the declaration's extent is the only thing that can give it a
        // span. Without one, every instruction the binding emits is unpositioned — a flat top-level
        // declaration had no line for a breakpoint to bind to — and a diagnostic blamed on the binding
        // falls back to offset 0, the first stitched standard-library module. The extent matches what a
        // `let ... in` form records for itself, so both forms are attributed the same way.
        AstSpans.Set(result, AstSpans.GetLetDeclExtentOrDefault(declaration));
        return result;
    }

    private static Expr.LetRecursive DesugarTopLevelLetRecursive(
        TopLevelItem.LetDecl declaration,
        Expr body)
    {
        var result = new Expr.LetRecursive(declaration.Name, declaration.Value, body)
        {
            TypeAnnotation = declaration.TypeAnnotation,
            Requires = declaration.Requires,
        };
        AstSpans.SetLetRecursiveName(result, AstSpans.GetOrDefault(declaration));
        AstSpans.Set(result, AstSpans.GetLetDeclExtentOrDefault(declaration));
        return result;
    }

    /// <summary>
    /// Desugars a mutual-recursion group (<c>let recursive X = ... and Y = ...</c>) into a marker node that
    /// lowering handles directly. The parser only emits a <see cref="TopLevelItem.RecursiveGroup"/> for a
    /// genuine multi-binding <c>and</c> group (or a degenerate one-binding group), whose bindings must
    /// all see one another — a property that nesting independent <c>let recursive</c> forms cannot express.
    /// The group's names are also in scope for the continuation (subsequent declarations and the
    /// trailing expression) under Model-A scoping; <paramref name="body"/> carries that continuation.
    /// </summary>
    private Expr DesugarRecursiveGroup(TopLevelItem.RecursiveGroup group, Expr body)
    {
        var result = new RecursiveGroupExpr(
            group.Bindings,
            AstSpans.GetRecursiveGroupBindingNamesOrDefault(group),
            body)
        {
            TypeAnnotations = group.TypeAnnotations,
            Requires = group.Requires,
        };
        AstSpans.Set(result, AstSpans.GetRecursiveGroupExtentOrDefault(group));
        return result;
    }

    /// <summary>
    /// Internal-only AST node carrying a mutual-recursion binding group plus its continuation. It only
    /// ever appears at the top level (never inside a lambda/async body). Lowering and whole-program
    /// ownership registration/call-census walkers handle it explicitly.
    /// </summary>
    private sealed record RecursiveGroupExpr(
        IReadOnlyList<(string Name, Expr Value)> Bindings,
        IReadOnlyList<TextSpan> BindingNameSpans,
        Expr Body) : Expr
    {
        public IReadOnlyList<TypeExpr?> TypeAnnotations { get; init; } = [];
        public IReadOnlyList<IReadOnlyList<TraitConstraintSyntax>> Requires { get; init; } = [];
    }

    /// <summary>
    /// Shared lowering state for the members of a mutual-recursion group. Every member is compiled to
    /// its own IR function but they all share one identical environment, so a member can rebuild any
    /// sibling's closure from its own env pointer (see <see cref="LowerLambdaCore"/>).
    /// </summary>
    private sealed class RecursiveGroupContext
    {
        public required IReadOnlyList<string> SharedCaptures { get; init; }
        public required int SharedEnvPtrTemp { get; init; }
        public required IReadOnlyList<RecursiveGroupMember> Members { get; init; }

        // A type copy of the group, lowered in a frame other than the one that defined it: its
        // captures resolve their code labels in the defining scope.
        public bool DefinitionScopeLabels { get; init; }
    }

    private sealed record RecursiveGroupMember(
        string Name,
        string Label,
        TypeRef Type,
        TextSpan Span,
        IReadOnlyList<TraitConstraint> Requirements);

    private sealed record RecursiveGroupSetup(
        string[] Labels,
        RecursiveGroupMember[] Members,
        int[] Slots,
        RecursiveGroupContext Context);

    /// <summary>
    /// Lowers a mutually-recursive binding group. All member names are introduced with fresh type
    /// variables before any right-hand side is inferred (so each body sees every member), every body is
    /// lowered against one shared environment, and the names then stay in scope — monomorphically, as
    /// the single <c>let recursive</c> form already does — for the continuation.
    /// </summary>
    private (int, TypeRef) LowerRecursiveGroup(
        RecursiveGroupExpr group,
        LoweredValueRequest request)
    {
        RegisterRecursiveGroupHoverParameterNames(group);
        int unroutedTypeCopyCallsBefore = _unroutedAbstractTypeCopyCalls;
        var evidence = PrepareRecursiveGroupTraitEvidence(group);
        var bindings = evidence.Bindings;
        var groupNames = new HashSet<string>(bindings.Select(b => b.Name), StringComparer.Ordinal);

        var recordTypes = LowerRecursiveGroupFreshTypes(bindings);
        ResolvedBindingSignature[] signatures = ResolveRecursiveGroupSignatures(
            group,
            recordTypes,
            evidence.UsesDictionary);
        var (sharedCaptures, sharedEnvPtrTemp) = LowerRecursiveGroupSharedEnv(bindings, groupNames);
        RecursiveGroupSetup setup = CreateRecursiveGroupSetup(
            group, recordTypes, signatures, sharedCaptures, sharedEnvPtrTemp);
        AwaitHolderMembers(bindings, recordTypes, setup.Labels, evidence.UsesDictionary);

        IReadOnlyList<TraitConstraint>[] inferredRequirements = LowerRecursiveGroupMembers(
            bindings,
            recordTypes,
            signatures,
            setup.Labels,
            setup.Members,
            setup.Slots,
            setup.Context,
            request.WithoutExpectedType(),
            evidence.UsesDictionary,
            evidence.DictionaryInfos,
            out bool[] needsLateTraitTypeHints);
        PropagateRecursiveDemands(group, inferredRequirements);
        ReplaceRecursiveGroupEvidenceRequirements(
            inferredRequirements,
            signatures,
            evidence.UsesDictionary);

        PushTraitConstraintScope();
        var tcoSlots = evidence.UsesDictionary.Any(usesDictionary => usesDictionary)
            ? null
            : TryLowerMutualRecursionTco(group, bindings, recordTypes, groupNames, setup);
        _ = PopTraitConstraintScope();

        TypeScheme[] schemes = FinalizeRecursiveGroupSchemes(
            group,
            recordTypes,
            signatures,
            inferredRequirements,
            evidence.UsesDictionary,
            needsLateTraitTypeHints);

        // The members remain monomorphic to one another while their bodies are inferred, then expose
        // the jointly generalized constrained schemes to the continuation.
        PushRecursiveGroupContinuationScope(bindings, setup, schemes, tcoSlots);
        TryRegisterRecursiveGroupTypeCopies(group, bindings, setup, schemes, tcoSlots is null && !evidence.UsesDictionary.Any(usesDictionary => usesDictionary), unroutedTypeCopyCallsBefore);
        var (bodyTemp, bodyType) = LowerExpr(group.Body, request);
        _scopes.Pop();
        return (bodyTemp, bodyType);
    }

    private void PushRecursiveGroupContinuationScope(
        IReadOnlyList<(string Name, Expr Value)> bindings,
        RecursiveGroupSetup setup,
        TypeScheme[] schemes,
        int[]? tcoSlots)
    {
        var child = _scopes.Peek();
        for (int i = 0; i < bindings.Count; i++)
        {
            int memberSlot = tcoSlots?[i] ?? setup.Slots[i];
            child = child.SetItem(
                bindings[i].Name,
                new Binding.Scheme(memberSlot, schemes[i], setup.Members[i].Span));
        }
        _scopes.Push(child);
    }

    private void RegisterRecursiveGroupHoverParameterNames(RecursiveGroupExpr group)
    {
        for (int index = 0; index < group.Bindings.Count; index++)
        {
            TextSpan nameSpan = index < group.BindingNameSpans.Count
                ? group.BindingNameSpans[index]
                : GetSpan(group.Bindings[index].Value);
            RegisterHoverParameterNames(nameSpan, group.Bindings[index].Value);
            RegisterHoverParameterNames(GetSpan(group.Bindings[index].Value), group.Bindings[index].Value);
        }
    }

    private static void ReplaceRecursiveGroupEvidenceRequirements(
        IReadOnlyList<TraitConstraint>[] inferred,
        IReadOnlyList<ResolvedBindingSignature> signatures,
        IReadOnlyList<bool> usesDictionary)
    {
        for (int index = 0; index < inferred.Length; index++)
        {
            if (usesDictionary[index])
            {
                inferred[index] = signatures[index].Requirements;
            }
        }
    }

    private (IReadOnlyList<(string Name, Expr Value)> Bindings,
        bool[] UsesDictionary,
        TraitDictionaryFunctionInfo?[] DictionaryInfos)
        PrepareRecursiveGroupTraitEvidence(RecursiveGroupExpr group)
    {
        List<(string Name, Expr Value)> bindings = [];
        bool[] usesDictionary = new bool[group.Bindings.Count];
        var dictionaryInfos = new TraitDictionaryFunctionInfo?[group.Bindings.Count];
        for (int index = 0; index < group.Bindings.Count; index++)
        {
            (string name, Expr value) = group.Bindings[index];
            usesDictionary[index] = _traitDictionaryFunctions.TryGetValue(
                name,
                out TraitDictionaryFunctionInfo? info);
            dictionaryInfos[index] = info;
            bindings.Add((
                name,
                usesDictionary[index]
                    ? TransformTraitDictionaryValue(
                        value,
                        info!,
                        threadDictionaryFunctions: true)
                    : value));
        }
        return (bindings, usesDictionary, dictionaryInfos);
    }

    private RecursiveGroupSetup CreateRecursiveGroupSetup(
        RecursiveGroupExpr group,
        TypeRef[] recordTypes,
        ResolvedBindingSignature[] signatures,
        IReadOnlyList<string> sharedCaptures,
        int sharedEnvPtrTemp)
    {
        var labels = new string[group.Bindings.Count];
        var members = new RecursiveGroupMember[group.Bindings.Count];
        var slots = new int[group.Bindings.Count];
        for (int i = 0; i < group.Bindings.Count; i++)
        {
            labels[i] = $"recgroup_{_nextLambdaId++}_{group.Bindings[i].Name}";
            members[i] = new RecursiveGroupMember(
                group.Bindings[i].Name,
                labels[i],
                recordTypes[i],
                GetSpan(group.Bindings[i].Value),
                signatures[i].Requirements);
            slots[i] = NewLocal();
            _knownFunctionLabelsBySlot[slots[i]] = labels[i];
            _functionNameByLabel[labels[i]] = group.Bindings[i].Name;
            RegisterOwnershipFunctionLabel(labels[i], GetRecursiveGroupMemberKey(group, i));
        }
        return new RecursiveGroupSetup(
            labels,
            members,
            slots,
            new RecursiveGroupContext
            {
                SharedCaptures = sharedCaptures,
                SharedEnvPtrTemp = sharedEnvPtrTemp,
                Members = members,
            });
    }

    private ResolvedBindingSignature[] ResolveRecursiveGroupSignatures(
        RecursiveGroupExpr group,
        TypeRef[] recordTypes,
        IReadOnlyList<bool> usesTraitDictionary)
    {
        var signatures = new ResolvedBindingSignature[group.Bindings.Count];
        for (int i = 0; i < signatures.Length; i++)
        {
            TypeExpr? annotation = i < group.TypeAnnotations.Count ? group.TypeAnnotations[i] : null;
            IReadOnlyList<TraitConstraintSyntax> requirements = i < group.Requires.Count
                ? group.Requires[i]
                : [];
            signatures[i] = ResolveBindingSignature(annotation, requirements, GetSpan(group.Bindings[i].Value));
            if (signatures[i].Type is not null && !usesTraitDictionary[i])
            {
                Unify(recordTypes[i], signatures[i].Type!);
            }
            else if (signatures[i].Type is not null && EarlyDictionaryMemberSignatureEnabled)
            {
                Unify(recordTypes[i], BehindHiddenDictionaryParameters(
                    signatures[i].Type!,
                    _traitDictionaryFunctions[group.Bindings[i].Name].Dictionaries.Count));
            }
        }
        return signatures;
    }

    private static bool EarlyDictionaryMemberSignatureEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_EARLYDICTIONARYMEMBERSIGNATURE") is null;

    // A dictionary-taking member's own type: its source signature behind one fresh parameter per
    // hidden dictionary. Unified before the members are lowered, as a member without dictionaries
    // is, a sibling's call result has its type while the calling member is lowered (a member
    // lowered before the sibling it calls took the result as an unsettled type, and kept the
    // closure stages it was handed over as possible results, leaking them).
    private TypeRef BehindHiddenDictionaryParameters(TypeRef signature, int dictionaryCount)
    {
        TypeRef type = signature;
        for (int dictionary = 0; dictionary < dictionaryCount; dictionary++)
        {
            type = new TypeRef.TFun(NewTypeVar(), type) { Row = NewTypeVar() };
        }
        return type;
    }

    private TypeScheme[] FinalizeRecursiveGroupSchemes(
        RecursiveGroupExpr group,
        TypeRef[] recordTypes,
        ResolvedBindingSignature[] signatures,
        IReadOnlyList<TraitConstraint>[] inferredRequirements,
        IReadOnlyList<bool> usesTraitDictionary,
        IReadOnlyList<bool> needsLateTraitTypeHints)
    {
        var schemes = new TypeScheme[group.Bindings.Count];
        for (int i = 0; i < schemes.Length; i++)
        {
            TypeRef schemeType = recordTypes[i];
            if (usesTraitDictionary[i] && signatures[i].Type is not null)
            {
                int dictionaryCount = _traitDictionaryFunctions[group.Bindings[i].Name].Dictionaries.Count;
                TypeRef cursor = recordTypes[i];
                for (int dictionary = 0; dictionary < dictionaryCount; dictionary++)
                {
                    cursor = Prune(cursor) is TypeRef.TFun function ? function.Ret : cursor;
                }
                Unify(signatures[i].Type!, cursor);
                schemeType = signatures[i].Type!;
            }
            IReadOnlyList<TraitConstraint> requirements = SelectBindingConstraints(
                IsInferredTraitBinding(group.Bindings[i].Name, group.Bindings[i].Value)
                    ? signatures[i].Requirements
                    : inferredRequirements[i],
                signatures[i].Requirements,
                schemeType,
                GetSpan(group.Bindings[i].Value),
                suppressDiagnostics: SuppressSourceConstraintDiagnostics(group.Bindings[i].Name));
            schemes[i] = GeneralizeBindingType(Prune(schemeType), requirements);
            RecordGenericAdoptionBindingType(new FuncKey(GetCanonicalBinder(group), i), schemeType);
            RegisterRecursiveDemandScheme(group.Bindings[i].Value, schemes[i]);
            if (usesTraitDictionary[i])
            {
                RegisterTraitDictionaryScheme(schemes[i], _traitDictionaryFunctions[group.Bindings[i].Name]);
            }
            RecordInferredTraitBindingElaboration(
                (group.Bindings[i].Name, AstSpans.GetOrDefault(group.Bindings[i].Value).Start),
                schemes[i],
                signatures[i].Requirements,
                inferredRequirements[i],
                needsLateTraitTypeHints[i]);
            ValidateBindingConstraintBoundary(
                schemes[i],
                GetSpan(group.Bindings[i].Value));
            RecordHoverScheme(
                i < group.BindingNameSpans.Count
                    ? group.BindingNameSpans[i]
                    : GetSpan(group.Bindings[i].Value),
                group.Bindings[i].Name,
                schemes[i],
                GetDeclaredHoverParameterNames(group.Bindings[i].Value));
        }
        return schemes;
    }

    // HM recursive-group rule, part 1: introduce a fresh type for every member up front. Function
    // members get an arrow shape so call sites refine arg/return before the body is solved.
    private TypeRef[] LowerRecursiveGroupFreshTypes(IReadOnlyList<(string Name, Expr Value)> bindings)
    {
        var recordTypes = new TypeRef[bindings.Count];
        for (int i = 0; i < bindings.Count; i++)
        {
            recordTypes[i] = FindInnermostLambdaUnderLets(bindings[i].Value) is not null
                ? new TypeRef.TFun(NewTypeVar(), NewTypeVar()) { Row = NewTypeVar() }
                : NewTypeVar();
        }

        return recordTypes;
    }

    private (List<string> SharedCaptures, int SharedEnvPtrTemp) LowerRecursiveGroupSharedEnv(
        IReadOnlyList<(string Name, Expr Value)> bindings,
        HashSet<string> groupNames)
    {
        // The shared environment is the union of each member body's free variables, minus the group
        // names themselves (siblings are reached by symbol, never captured). Order is fixed here and
        // reused for every member so the env layout is identical across the group.
        var sharedCaptures = new List<string>();
        var seenCaptures = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (_, value) in bindings)
        {
            foreach (var name in FreeVars(value, groupNames))
            {
                if (seenCaptures.Add(name)
                    && Lookup(name) is Binding.Local or Binding.Env or Binding.EnvScheme or Binding.Self or Binding.Scheme)
                {
                    sharedCaptures.Add(name);
                }
            }
        }

        // Build the shared env once, at the group site, where the captured names are still in scope.
        int sharedEnvPtrTemp = NewTemp();
        if (sharedCaptures.Count == 0)
        {
            Emit(new IrInst.LoadConstInt(sharedEnvPtrTemp, 0)); // null env
        }
        else
        {
            Emit(new IrInst.Alloc(sharedEnvPtrTemp, sharedCaptures.Count * 8));
            for (int i = 0; i < sharedCaptures.Count; i++)
            {
                bool wasSuppressingTraitConstraints = _suppressTraitConstraintCollection;
                _suppressTraitConstraintCollection = true;
                var (capTemp, _) = LowerVar(new Expr.Var(sharedCaptures[i]));
                _suppressTraitConstraintCollection = wasSuppressingTraitConstraints;
                Emit(new IrInst.StoreMemOffset(sharedEnvPtrTemp, i * 8, capTemp));
            }
        }

        return (sharedCaptures, sharedEnvPtrTemp);
    }

    private IReadOnlyList<TraitConstraint>[] LowerRecursiveGroupMembers(
        IReadOnlyList<(string Name, Expr Value)> bindings,
        TypeRef[] recordTypes,
        ResolvedBindingSignature[] signatures,
        string[] labels,
        RecursiveGroupMember[] members,
        int[] slots,
        RecursiveGroupContext groupContext,
        LoweredValueRequest request,
        IReadOnlyList<bool> usesTraitDictionary,
        IReadOnlyList<TraitDictionaryFunctionInfo?> dictionaryInfos,
        out bool[] needsLateTraitTypeHints)
    {
        // Mutual recursion is reached through closure calls, not the single-function tail-call loop, so
        // disable TCO while lowering the group bodies.
        var savedTcoCtx = _tcoCtx;
        _tcoCtx = null;

        var inferredRequirements = new IReadOnlyList<TraitConstraint>[bindings.Count];
        needsLateTraitTypeHints = new bool[bindings.Count];
        for (int i = 0; i < bindings.Count; i++)
        {
            _awaitedHolderMembers.Remove(labels[i]);
            if (usesTraitDictionary[i])
            {
                BindTraitDictionaryParameterConstraints(
                    dictionaryInfos[i]!,
                    signatures[i].SourceOrderedRequirements);
            }
            var value = bindings[i].Value;
            int firstDemand = _traitDemands.Count;
            var savedAnnotationParamTypes = _annotationParamTypes;
            var savedAnnotationParamCursor = _annotationParamCursor;
            _annotationParamTypes = SeedRecursiveGroupMemberParameters(
                value,
                usesTraitDictionary[i] ? null : signatures[i].Type,
                usesTraitDictionary[i] ? null : recordTypes[i]);
            _annotationParamCursor = 0;
            PushTraitConstraintScope();
            if (value is not Expr.Lambda lambda)
            {
                ReportDiagnostic(GetSpan(value), "let recursive currently requires a function value.");
                var (fallbackTemp, fallbackType) = LowerExpr(value, request);
                inferredRequirements[i] = PopTraitConstraintScope(out needsLateTraitTypeHints[i]);
                _annotationParamTypes = savedAnnotationParamTypes;
                _annotationParamCursor = savedAnnotationParamCursor;
                Unify(recordTypes[i], fallbackType);
                Emit(new IrInst.StoreLocal(slots[i], fallbackTemp));
                RecordLocalDebugInfo(slots[i], bindings[i].Name, recordTypes[i]);
                continue;
            }

            var (closureTemp, closureType) = LowerLambdaCore(
                lambda,
                selfName: null,
                selfType: null,
                stackAllocateClosure: false,
                recursiveGroup: groupContext,
                forcedLabel: labels[i],
                request: request);
            inferredRequirements[i] = PopTraitConstraintScope(out needsLateTraitTypeHints[i]);
            RememberRecursiveDemands(value, firstDemand);
            _annotationParamTypes = savedAnnotationParamTypes;
            _annotationParamCursor = savedAnnotationParamCursor;
            Unify(recordTypes[i], closureType);
            RecordHoverType(members[i].Span, bindings[i].Name, recordTypes[i]);
            RecordLocalDebugInfo(slots[i], bindings[i].Name, recordTypes[i]);
            Emit(new IrInst.StoreLocal(slots[i], closureTemp));
        }

        _tcoCtx = savedTcoCtx;
        return inferredRequirements;
    }

    private static string DispatchArgName(int index) => $"__recgroup_arg{index}";

    private static string WrapperArgName(int index) => $"__recgroup_w{index}";

    /// <summary>
    /// Attempts to compile a mutually-recursive group as a single self-recursive dispatch loop so
    /// mutual tail calls stop growing the stack. Returns one wrapper slot per member when the
    /// transform was applied, or <c>null</c> to keep the closure-based lowering produced above.
    /// <para>
    /// Eligible groups have at least two members, all function values of at least one parameter,
    /// and at least one cross-member tail call. The dispatch function carries one parameter slot
    /// per position where every member's parameter type agrees, and one slot per distinct type at
    /// a position where they differ (or where only some members have a parameter at all). Every
    /// slot keeps a single well-defined type, so the existing single-function TCO — including its
    /// arena copy-out and runtime-managed parameter handling — applies unchanged; a tail call
    /// fills the callee's slots with its arguments and every other slot with that slot type's
    /// default value, which is why a non-shared slot's type must have one (see
    /// <see cref="TryBuildDefaultValueExpr"/>). A group with a non-shared slot of any other type,
    /// or whose members' result types differ (the dispatch's match arms must unify), keeps the
    /// closure path.
    /// </para>
    /// <para>
    /// Only tail calls are redirected into the dispatch loop. A member body may also reference a
    /// sibling outside tail position (a call whose result it inspects, a partial application, or a
    /// reference from a nested lambda); those keep targeting the group's ordinary closure-lowered
    /// members in <paramref name="setup"/>, which were already emitted before this transform runs,
    /// so the dispatch body is lowered with every member name bound to its closure slot.
    /// </para>
    /// </summary>
    private int[]? TryLowerMutualRecursionTco(
        RecursiveGroupExpr group,
        IReadOnlyList<(string Name, Expr Value)> bindings,
        TypeRef[] recordTypes,
        HashSet<string> groupNames,
        RecursiveGroupSetup setup)
    {
        if (bindings.Count < 2)
        {
            return null;
        }

        if (!MutualRecursionTcoTryGetLambdas(bindings, out var lambdas, out int[] arities))
        {
            return null;
        }

        if (!MutualRecursionTcoTryBuildSlotLayout(bindings, recordTypes, arities, out MutualRecursionSlotLayout? layout))
        {
            return null;
        }

        var tagOf = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < bindings.Count; i++)
        {
            tagOf[bindings[i].Name] = i;
        }

        // At least one genuine cross-member tail call — otherwise single-function TCO already covers it.
        bool hasCrossMemberTailCall = false;
        for (int i = 0; i < bindings.Count && !hasCrossMemberTailCall; i++)
        {
            var called = new HashSet<string>(StringComparer.Ordinal);
            CollectGroupTailCalls(GetInnermostBody(lambdas[i]), groupNames, tagOf, layout, called);
            hasCrossMemberTailCall = called.Any(name => !string.Equals(name, bindings[i].Name, StringComparison.Ordinal));
        }

        if (!hasCrossMemberTailCall)
        {
            return null;
        }

        return MutualRecursionTcoLowerDispatchAndWrappers(
            group, bindings, recordTypes, lambdas, groupNames, tagOf, layout, setup);
    }

    // All members must be lambdas of at least unary arity; arities may differ between members.
    private static bool MutualRecursionTcoTryGetLambdas(
        IReadOnlyList<(string Name, Expr Value)> bindings,
        out Expr.Lambda[] lambdas,
        out int[] arities)
    {
        lambdas = new Expr.Lambda[bindings.Count];
        arities = new int[bindings.Count];
        for (int i = 0; i < bindings.Count; i++)
        {
            if (bindings[i].Value is not Expr.Lambda lam)
            {
                return false;
            }

            lambdas[i] = lam;
            arities[i] = CountLambdaChain(lam);
        }

        return true;
    }

    /// <summary>
    /// The dispatch function's parameter slots for a merged mutual-recursion group. Slots are
    /// ordered position-major: at each parameter position, one slot per distinct (structurally
    /// compared) parameter type among the members that have a parameter there. A slot is shared
    /// when every member maps to it, which is exactly the layout a group of identical signatures
    /// always had; any other slot needs a default value at every call that does not target one of
    /// its members.
    /// </summary>
    /// <param name="SlotTypes">Each slot's parameter type, pruned.</param>
    /// <param name="SlotOf">Per member, per parameter position, the slot index.</param>
    /// <param name="Arities">Per member, its parameter count.</param>
    private sealed record MutualRecursionSlotLayout(
        IReadOnlyList<TypeRef> SlotTypes,
        int[][] SlotOf,
        int[] Arities)
    {
        public int SlotCount => SlotTypes.Count;

        /// <summary>The parameter position of <paramref name="member"/> that maps to <paramref name="slot"/>, or -1.</summary>
        public int ParamOfSlot(int member, int slot)
        {
            int[] slots = SlotOf[member];
            for (int k = 0; k < slots.Length; k++)
            {
                if (slots[k] == slot)
                {
                    return k;
                }
            }

            return -1;
        }
    }

    // Builds the dispatch slot layout, or fails when a non-shared slot's type has no default value
    // or the members' result types do not agree.
    private bool MutualRecursionTcoTryBuildSlotLayout(
        IReadOnlyList<(string Name, Expr Value)> bindings,
        TypeRef[] recordTypes,
        int[] arities,
        [NotNullWhen(true)] out MutualRecursionSlotLayout? layout)
    {
        layout = null;
        if (!MutualRecursionTcoTryGetMemberParamTypes(bindings.Count, recordTypes, arities, out List<TypeRef>[] paramTypes))
        {
            return false;
        }

        var slotTypes = new List<TypeRef>();
        var slotOf = new int[bindings.Count][];
        for (int i = 0; i < bindings.Count; i++)
        {
            slotOf[i] = new int[arities[i]];
        }

        int maxArity = arities.Max();
        for (int position = 0; position < maxArity; position++)
        {
            if (!MutualRecursionTcoTryAssignPositionSlots(position, paramTypes, arities, slotTypes, slotOf))
            {
                layout = AlignedMutualRecursionSlots(paramTypes, arities);
                return layout is not null;
            }
        }

        layout = new MutualRecursionSlotLayout(slotTypes, slotOf, arities);
        return true;
    }

    // Unwraps each member's parameter types, failing when a member's inferred type does not expose
    // its full arity or when the members' result types differ (every member body becomes one arm of
    // the dispatch match, so their result types must unify).
    private bool MutualRecursionTcoTryGetMemberParamTypes(
        int memberCount,
        TypeRef[] recordTypes,
        int[] arities,
        out List<TypeRef>[] paramTypes)
    {
        paramTypes = new List<TypeRef>[memberCount];
        TypeRef? firstResultType = null;
        for (int i = 0; i < memberCount; i++)
        {
            if (!TryGetArrowParamTypes(recordTypes[i], arities[i], out var memberParamTypes))
            {
                return false;
            }

            paramTypes[i] = memberParamTypes;
            TypeRef resultType = ArrowResultType(recordTypes[i], arities[i]);
            if (firstResultType is null)
            {
                firstResultType = resultType;
            }
            else if (!TypesStructurallyEqual(firstResultType, resultType))
            {
                return false;
            }
        }

        return true;
    }

    // Appends one slot per distinct parameter type at <paramref name="position"/> among the members
    // that have a parameter there, failing when a slot not shared by every member has a type with
    // no default value.
    private bool MutualRecursionTcoTryAssignPositionSlots(
        int position,
        List<TypeRef>[] paramTypes,
        int[] arities,
        List<TypeRef> slotTypes,
        int[][] slotOf)
    {
        var classes = new List<(TypeRef Type, List<int> Members)>();
        for (int i = 0; i < paramTypes.Length; i++)
        {
            if (position >= arities[i])
            {
                continue;
            }

            TypeRef type = paramTypes[i][position];
            int classIndex = classes.FindIndex(c => TypesStructurallyEqual(c.Type, type));
            if (classIndex < 0)
            {
                classes.Add((type, new List<int>()));
                classIndex = classes.Count - 1;
            }

            classes[classIndex].Members.Add(i);
        }

        foreach ((TypeRef type, List<int> members) in classes)
        {
            bool shared = members.Count == paramTypes.Length;
            if (!shared && !TryBuildDefaultValueExpr(type, out _))
            {
                return false;
            }

            int slot = slotTypes.Count;
            slotTypes.Add(type);
            foreach (int member in members)
            {
                slotOf[member][position] = slot;
            }
        }

        return true;
    }

    /// <summary>Unwraps <paramref name="arity"/> arrows of a (curried) function type and returns the pruned result type.</summary>
    private TypeRef ArrowResultType(TypeRef type, int arity)
    {
        TypeRef current = Prune(type);
        for (int i = 0; i < arity && current is TypeRef.TFun fn; i++)
        {
            current = Prune(fn.Ret);
        }

        return current;
    }

    /// <summary>
    /// Synthesizes a default value expression for a dispatch slot whose type has one: the zero of
    /// each scalar type, the empty string, and the empty list. A user-declared type, tuple, function,
    /// or unresolved type variable has no default the compiler can construct, so a non-shared slot
    /// of such a type disqualifies the group from the merged loop.
    /// </summary>
    private bool TryBuildDefaultValueExpr(TypeRef type, [NotNullWhen(true)] out Expr? value)
    {
        value = Prune(type) switch
        {
            TypeRef.TInt => new Expr.IntLit(0),
            TypeRef.TBool => new Expr.BoolLit(false),
            TypeRef.TFloat => new Expr.FloatLit(0.0),
            TypeRef.TStr => new Expr.StrLit(""),
            TypeRef.TRune => new Expr.RuneLit(0),
            TypeRef.TUInt unsigned => new Expr.UIntLit(0, unsigned.Bits),
            TypeRef.TList => new Expr.ListLit([]),
            _ => null,
        };
        return value is not null;
    }

    // The dispatch loop is summarized like a source function (GRC_NO_DISPATCHFACTS turns it off), so its
    // parameters are placed from the same structural facts an ordinary recursive loop's are: a fresh
    // reference-counted value a member hands its sibling then has an owner the loop releases.
    private TcoContext CreateDispatchTcoContext(RecursiveGroupExpr group, Expr.Lambda dispatchLambda, string dispatchName, int paramCount)
    {
        List<string> parameterNames = CollectLambdaParams(dispatchLambda);
        if (Environment.GetEnvironmentVariable("GRC_NO_DISPATCHFACTS") is not null
            || RegisterSynthesizedLoopFunction(dispatchLambda, dispatchName, _maFunctionOrigins[GetRecursiveGroupMemberKey(group, 0)], GetRecursiveGroupMemberKey(group, 0)) is not { } key)
        {
            return new TcoContext(dispatchName, paramCount, parameterNames) { InTailPosition = false };
        }

        TcoContext tco = CreateRecursiveTcoContext(dispatchName, key, parameterNames, paramCount);
        tco.Body = GetInnermostBody(dispatchLambda);
        RecomputeTcoParameterFlow(tco, routed: false);
        return tco;
    }

    private int[] MutualRecursionTcoLowerDispatchAndWrappers(
        RecursiveGroupExpr group,
        IReadOnlyList<(string Name, Expr Value)> bindings,
        TypeRef[] recordTypes,
        Expr.Lambda[] lambdas,
        HashSet<string> groupNames,
        Dictionary<string, int> tagOf,
        MutualRecursionSlotLayout layout,
        RecursiveGroupSetup setup)
    {
        // Synthesize and lower the dispatch function.
        string dispatchName = $"__recgroup_dispatch_{_nextLambdaId++}";
        var dispatchLambda = BuildDispatchLambda(bindings, lambdas, groupNames, tagOf, dispatchName, layout);

        int dispatchSlot = NewLocal();
        var dispatchRecursiveType = (TypeRef)new TypeRef.TFun(NewTypeVar(), NewTypeVar()) { Row = NewTypeVar() };

        // The dispatch body still contains every non-tail sibling reference of the member bodies
        // (RewriteGroupTailCalls only redirects tail calls). Those must resolve to the group's
        // closure-lowered members, which are already stored in their slots and stay monomorphic at
        // this point — the schemes are generalized only after this transform — so bind each member
        // name to its slot here, exactly as the continuation scope does with the wrapper slots later.
        var dispatchScope = _scopes.Peek();
        for (int i = 0; i < bindings.Count; i++)
        {
            dispatchScope = dispatchScope.SetItem(
                bindings[i].Name,
                new Binding.Local(setup.Slots[i], recordTypes[i], setup.Members[i].Span));
        }

        dispatchScope = dispatchScope.SetItem(
            dispatchName,
            new Binding.Local(dispatchSlot, dispatchRecursiveType));
        _scopes.Push(dispatchScope);

        RecordOrPinDispatchSlotTypes(group, layout.SlotTypes);
        int paramCount = layout.SlotCount + 1; // the dispatch tag plus the parameter slots
        var savedTcoCtx = _tcoCtx;
        _tcoCtx = HasTailSelfCalls(GetInnermostBody(dispatchLambda), dispatchName, paramCount)
            ? CreateDispatchTcoContext(group, dispatchLambda, dispatchName, paramCount)
            : null;
        var (dispatchTemp, dispatchType) = LowerMutualRecursionDispatch(dispatchLambda, layout.SlotTypes, () => LowerLambdaCore(
            dispatchLambda,
            dispatchName,
            dispatchRecursiveType,
            stackAllocateClosure: false,
            forcedLabel: dispatchName,
            originSeed: CreateMutualRecursionDispatchOriginSeed(group, bindings, layout.SlotCount)));
        _tcoCtx = savedTcoCtx;
        Unify(dispatchRecursiveType, dispatchType);
        Emit(new IrInst.StoreLocal(dispatchSlot, dispatchTemp));
        _knownFunctionLabelsBySlot[dispatchSlot] = dispatchName;

        // Synthesize and lower one wrapper per member: given p… -> dispatch(tag, slots…).
        int[] wrapperSlots = LowerMutualRecursionWrappers(
            group,
            bindings,
            recordTypes,
            tagOf,
            layout,
            dispatchName);

        _scopes.Pop(); // dispatchScope — dispatchName must not leak into the continuation.
        return wrapperSlots;
    }

    private int[] LowerMutualRecursionWrappers(
        RecursiveGroupExpr group,
        IReadOnlyList<(string Name, Expr Value)> bindings,
        TypeRef[] recordTypes,
        IReadOnlyDictionary<string, int> tagOf,
        MutualRecursionSlotLayout layout,
        string dispatchName)
    {
        var wrapperSlots = new int[bindings.Count];
        for (int i = 0; i < bindings.Count; i++)
        {
            Expr.Lambda wrapper = BuildDispatchWrapper(dispatchName, tagOf[bindings[i].Name], layout);
            FuncKey function = GetRecursiveGroupMemberKey(group, i);
            SourceFunctionOrigin source = _maFunctionOrigins[function];
            var (wrapperTemp, wrapperType) = LowerLambdaCore(
                wrapper,
                selfName: null,
                selfType: null,
                stackAllocateClosure: false,
                originSeed: CreateGeneratedSourceSeed(
                    IrFunctionOriginKind.MutualRecursionWrapper,
                    source,
                    ResolvePrimaryFunctionLabel(source),
                    $"wrapper:{source.DeclarationOffset}",
                    wrapper));
            string wrapperLabel = _lastLoweredLambdaLabel;
            Unify(recordTypes[i], wrapperType);
            int slot = NewLocal();
            Emit(new IrInst.StoreLocal(slot, wrapperTemp));
            RecordLocalDebugInfo(slot, bindings[i].Name, recordTypes[i]);
            _knownFunctionLabelsBySlot[slot] = wrapperLabel;
            _functionNameByLabel[wrapperLabel] = bindings[i].Name;
            RegisterOwnershipFunctionLabel(wrapperLabel, function);
            wrapperSlots[i] = slot;
        }

        return wrapperSlots;
    }

    /// <summary>
    /// Builds <c>given which -> given slot0 -> … -> match which with | 0 -> body0 | … | _ -> bodyN</c>,
    /// where each arm is a member body with its parameters rebound to that member's dispatch slots
    /// and its in-group tail calls redirected to <paramref name="dispatchName"/>.
    /// </summary>
    private Expr.Lambda BuildDispatchLambda(
        IReadOnlyList<(string Name, Expr Value)> bindings,
        Expr.Lambda[] lambdas,
        HashSet<string> groupNames,
        Dictionary<string, int> tagOf,
        string dispatchName,
        MutualRecursionSlotLayout layout)
    {
        var cases = new List<MatchCase>(bindings.Count);
        for (int i = 0; i < bindings.Count; i++)
        {
            var origParams = CollectLambdaParams(lambdas[i]);
            var inner = GetInnermostBody(lambdas[i]);
            Expr armBody = RewriteGroupTailCalls(inner, groupNames, tagOf, dispatchName, layout);
            for (int j = layout.Arities[i] - 1; j >= 0; j--)
            {
                armBody = new Expr.Let(origParams[j], new Expr.Var(DispatchArgName(layout.SlotOf[i][j])), armBody);
            }

            // The final member is the wildcard arm so the integer dispatch match is exhaustive.
            Pattern pattern = i == bindings.Count - 1 ? new Pattern.Wildcard() : new Pattern.IntLit(i);
            cases.Add(new MatchCase(pattern, armBody));
        }

        Expr body = new Expr.Match(new Expr.Var(DispatchWhichName), cases);
        for (int slot = layout.SlotCount - 1; slot >= 0; slot--)
        {
            body = new Expr.Lambda(DispatchArgName(slot), body);
        }

        return new Expr.Lambda(DispatchWhichName, body);
    }

    /// <summary>
    /// Builds <c>given w0 -> … -> dispatch(tag, slots…)</c>, the per-member entry wrapper: the
    /// member's own slots receive its parameters and every other slot its type's default value.
    /// </summary>
    private Expr.Lambda BuildDispatchWrapper(string dispatchName, int tag, MutualRecursionSlotLayout layout)
    {
        int arity = layout.Arities[tag];
        var wrapperArgs = new List<Expr>(arity);
        for (int j = 0; j < arity; j++)
        {
            wrapperArgs.Add(new Expr.Var(WrapperArgName(j)));
        }

        Expr body = BuildDispatchCall(dispatchName, tag, wrapperArgs, layout);
        for (int j = arity - 1; j >= 0; j--)
        {
            body = new Expr.Lambda(WrapperArgName(j), body);
        }

        return (Expr.Lambda)body;
    }

    /// <summary>
    /// Builds <c>dispatch(tag)(slot0)…(slotN)</c> for a call of member <paramref name="tag"/> with
    /// <paramref name="args"/>: the member's slots take its arguments in order, and every slot no
    /// parameter of the member maps to takes that slot type's default value.
    /// </summary>
    private Expr BuildDispatchCall(string dispatchName, int tag, IReadOnlyList<Expr> args, MutualRecursionSlotLayout layout)
    {
        Expr call = new Expr.Call(new Expr.Var(dispatchName), new Expr.IntLit(tag));
        for (int slot = 0; slot < layout.SlotCount; slot++)
        {
            int param = layout.ParamOfSlot(tag, slot);
            Expr slotValue;
            if (param >= 0)
            {
                slotValue = args[param];
            }
            else if (!TryBuildDefaultValueExpr(layout.SlotTypes[slot], out slotValue!))
            {
                throw new InvalidOperationException(
                    $"Mutual-recursion dispatch slot {slot} has no default value; the layout gate should have declined this group.");
            }

            call = new Expr.Call(call, slotValue);
        }

        return call;
    }

    /// <summary>
    /// Rewrites fully-applied in-group member calls that sit in tail position into calls to the
    /// dispatch function, leaving non-tail occurrences (which still target the group's
    /// closure-lowered members, bound by name in the dispatch scope) untouched. Only tail-position
    /// nodes are traversed.
    /// </summary>
    private Expr RewriteGroupTailCalls(Expr expr, HashSet<string> groupNames, Dictionary<string, int> tagOf, string dispatchName, MutualRecursionSlotLayout layout)
    {
        switch (expr)
        {
            case Expr.If iff:
                return iff with
                {
                    Then = RewriteGroupTailCalls(iff.Then, groupNames, tagOf, dispatchName, layout),
                    Else = RewriteGroupTailCalls(iff.Else, groupNames, tagOf, dispatchName, layout),
                };
            case Expr.Match m:
                return m with
                {
                    Cases = m.Cases
                        .Select(c => c with { Body = RewriteGroupTailCalls(c.Body, groupNames, tagOf, dispatchName, layout) })
                        .ToList(),
                };
            case Expr.Let l:
                return l with { Body = RewriteGroupTailCalls(l.Body, groupNames, tagOf, dispatchName, layout) };
            case Expr.LetRecursive l:
                return l with { Body = RewriteGroupTailCalls(l.Body, groupNames, tagOf, dispatchName, layout) };
            case Expr.LetResult l:
                return l with { Body = RewriteGroupTailCalls(l.Body, groupNames, tagOf, dispatchName, layout) };
            case Expr.Call call:
                var args = new List<Expr>();
                var root = CollectCallArgs(call, args);
                if (root is Expr.Var v && groupNames.Contains(v.Name) && args.Count == layout.Arities[tagOf[v.Name]])
                {
                    return BuildDispatchCall(dispatchName, tagOf[v.Name], args, layout);
                }

                return expr;
            default:
                return expr;
        }
    }

    /// <summary>Collects the names of group members tail-called (fully applied) within an expression.</summary>
    private void CollectGroupTailCalls(Expr expr, HashSet<string> groupNames, Dictionary<string, int> tagOf, MutualRecursionSlotLayout layout, HashSet<string> found)
    {
        switch (expr)
        {
            case Expr.If iff:
                CollectGroupTailCalls(iff.Then, groupNames, tagOf, layout, found);
                CollectGroupTailCalls(iff.Else, groupNames, tagOf, layout, found);
                break;
            case Expr.Match m:
                foreach (var c in m.Cases)
                {
                    CollectGroupTailCalls(c.Body, groupNames, tagOf, layout, found);
                }

                break;
            case Expr.Let l:
                CollectGroupTailCalls(l.Body, groupNames, tagOf, layout, found);
                break;
            case Expr.LetRecursive l:
                CollectGroupTailCalls(l.Body, groupNames, tagOf, layout, found);
                break;
            case Expr.LetResult l:
                CollectGroupTailCalls(l.Body, groupNames, tagOf, layout, found);
                break;
            case Expr.Call call:
                var args = new List<Expr>();
                var root = CollectCallArgs(call, args);
                if (root is Expr.Var v && groupNames.Contains(v.Name) && args.Count == layout.Arities[tagOf[v.Name]])
                {
                    found.Add(v.Name);
                }

                break;
        }
    }
}
