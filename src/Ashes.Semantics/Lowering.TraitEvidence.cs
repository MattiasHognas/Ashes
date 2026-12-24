using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private sealed record TraitDictionaryShape(
        TraitSymbol Trait,
        IReadOnlyList<TraitMethodSymbol> Methods,
        IReadOnlyList<TraitDictionaryShape> Supertraits,
        int ConstraintOrdinal,
        int SourceOrdinal,
        string ConstraintSyntaxKey,
        string Path);

    private sealed record TraitDictionaryFunctionInfo(
        string Name,
        string SourcePath,
        int SourceOffset,
        IReadOnlyList<TraitDictionaryShape> Dictionaries);

    private readonly Dictionary<string, TraitDictionaryFunctionInfo> _traitDictionaryFunctions =
        new(StringComparer.Ordinal);

    private readonly Dictionary<string, (Expr.Lambda Lambda, TextSpan Definition)> _traitOperatorSpecializableFunctions =
        new(StringComparer.Ordinal);

    private readonly Dictionary<(string Name, int Position), TraitDictionaryFunctionInfo>
        _traitDictionaryFunctionsByBinding = [];

    private readonly Dictionary<(string Name, int Position), TraitDictionaryFunctionInfo>
        _traitDictionaryFunctionsByRecursiveBinding = [];

    private readonly Dictionary<TypeScheme, TraitDictionaryFunctionInfo> _traitDictionaryFunctionsByScheme =
        new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<TraitDictionaryFunctionInfo, IReadOnlyList<TraitConstraint>>
        _traitDictionaryDefinitionConstraints = new(ReferenceEqualityComparer.Instance);

    private sealed record TraitDictionaryParameterMetadata(
        TraitDictionaryShape Shape,
        TraitConstraint? Constraint);

    private sealed record ActiveTraitDictionaryParameter(
        string ParameterName,
        TraitDictionaryParameterMetadata Metadata);

    private readonly Dictionary<string, TraitDictionaryParameterMetadata> _traitDictionaryParameterMetadata =
        new(StringComparer.Ordinal);

    private readonly HashSet<string> _selectedTraitMethodBindings = new(StringComparer.Ordinal);

    private readonly HashSet<string> _borrowedTraitDictionaryBindings = new(StringComparer.Ordinal);

    private readonly HashSet<IrInst> _traitEvidenceConstructionInstructions =
        new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<string, List<ActiveTraitDictionaryParameter>> _activeTraitDictionaryParameters =
        new(StringComparer.Ordinal);
    private readonly Dictionary<Expr, Dictionary<TraitSymbol, string[]>>
        _selectedTraitMethodDependencies = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<TraitInstanceSymbol, IReadOnlyList<TraitMethodSymbol>>
        _traitMethodConstructionOrders = new(ReferenceEqualityComparer.Instance);
    private int _suppressActiveTraitDictionaryReferenceDepth;

    private sealed record ActiveTraitImplementationMethod(
        TraitConstraint Constraint,
        string Method,
        string BindingName);

    private readonly List<ActiveTraitImplementationMethod> _activeTraitImplementationMethods = [];
    private readonly Dictionary<string, TypeRef> _generatedTraitRecursiveTypes =
        new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _activeTraitImplementationOrdinals =
        new(StringComparer.Ordinal);

    // A concrete instance method's implementation lambda, lowered once per construction context and
    // shared by every later construction of the same dictionary: the later site rebuilds only the
    // environment and the closure object over the function this record names.
    private sealed record SharedTraitMethodLambda(
        string Label,
        IReadOnlyList<string> Captures,
        bool StackAllocateClosure,
        bool BodyRuntimeManaged);

    private readonly Dictionary<string, SharedTraitMethodLambda> _sharedTraitMethodLambdas =
        new(StringComparer.Ordinal);

    // The key and self-tie name of the implementation lambda about to be lowered, read and cleared
    // by the first LowerLambdaCore whose recursive name is that self-tie.
    private (string Key, string SelfName)? _pendingSharedTraitMethodLambda;

    private sealed record InferredTraitBindingElaboration(
        TypeExpr TypeAnnotation,
        IReadOnlyList<TraitConstraintSyntax> Requirements);

    private readonly Dictionary<(string Name, int Position), InferredTraitBindingElaboration>
        _inferredTraitBindingElaborations = [];

    // The discovery pass can fully resolve a trait-bearing binding to a concrete monotype even when
    // no residual trait constraint remains to elaborate. Preserve that type solely as an emission
    // hint: operators and evidence calls earlier in the body must see types learned later by HM
    // inference, but the binding must not become a user-written annotation or acquire a hidden
    // dictionary parameter.
    private readonly Dictionary<(string Name, int Position), TypeExpr>
        _inferredTraitBindingTypeHints = [];

    // The annotations the compiler writes for bindings: the ones the discovery pass infers for
    // unannotated bindings and the trait signatures it checks implementations against. They name
    // types the user did not write, so they are not checked against the binding module's imports.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TypeExpr, TypeExpr>
        CompilerWrittenAnnotations = new();

    // A trait goal whose type was still a variable when its use site was lowered, recorded by the
    // discovery pass so the emitting pass can pin it. Inference can learn such a type AFTER the use
    // site — a comparison inside an expression whose later part is what fixes the operand's type — and
    // a single pass reaching that site has no way to know whether the variable is genuinely ambiguous or
    // merely not determined yet. The discovery pass lowers the whole program, so by its end the
    // substitution answers that question; what it proved concrete is carried over here.
    private readonly List<(string Key, TraitConstraint Constraint)> _pendingAmbiguousTraitGoals = [];

    private readonly Dictionary<string, TraitConstraint> _provenAmbiguousTraitGoalTypes =
        new(StringComparer.Ordinal);

    // How often the emitting pass has asked for each site's proven type: the ordinal of the lowering
    // a site proven per lowering is pinned for.
    private readonly Dictionary<string, int> _pinnedAmbiguousTraitGoalOccurrences =
        new(StringComparer.Ordinal);

    /// <summary>
    /// The goals recorded during this pass whose type the pass's own substitution has since resolved to a
    /// concrete one. Read off the discovery pass once it has lowered everything. A site lowered more
    /// than once that resolved to different types (a shipped implementation's body, lowered once per
    /// dictionary it is built for) is proven per lowering instead, under the site's key and the
    /// lowering's ordinal (<see cref="AmbiguousTraitGoalOccurrenceKey"/>): the emitting pass lowers
    /// the site in the same order, and one type pinned for every lowering would force it on the
    /// others.
    /// </summary>
    private Dictionary<string, TraitConstraint> ResolveProvenAmbiguousTraitGoals()
    {
        var proven = new Dictionary<string, TraitConstraint>(StringComparer.Ordinal);
        var byOccurrence = new Dictionary<string, TraitConstraint>(StringComparer.Ordinal);
        var occurrences = new Dictionary<string, int>(StringComparer.Ordinal);
        var conflicting = new HashSet<string>(StringComparer.Ordinal);
        foreach ((string key, TraitConstraint constraint) in _pendingAmbiguousTraitGoals)
        {
            int occurrence = occurrences.GetValueOrDefault(key);
            occurrences[key] = occurrence + 1;
            TraitConstraint resolved = PruneTraitConstraint(constraint);
            if (!resolved.TypeArgs.All(argument => !ContainsFreeTypeVariable(argument)))
            {
                continue;
            }

            byOccurrence[AmbiguousTraitGoalOccurrenceKey(key, occurrence)] = resolved;
            if (proven.TryGetValue(key, out TraitConstraint? earlier)
                && !earlier.TypeArgs.Zip(resolved.TypeArgs).All(pair => TypesStructurallyEqual(pair.First, pair.Second)))
            {
                conflicting.Add(key);
            }

            proven[key] = resolved;
        }

        foreach (string key in conflicting)
        {
            proven.Remove(key);
        }

        foreach ((string occurrenceKey, TraitConstraint resolved) in byOccurrence)
        {
            string key = occurrenceKey[..occurrenceKey.LastIndexOf('#')];
            if (conflicting.Contains(key))
            {
                proven[occurrenceKey] = resolved;
            }
        }

        return proven;
    }

    private static string AmbiguousTraitGoalOccurrenceKey(string key, int occurrence) => $"{key}#{occurrence}";

    private static bool ContainsFreeTypeVariable(TypeRef type) => type switch
    {
        TypeRef.TVar => true,
        TypeRef.TList list => ContainsFreeTypeVariable(list.Element),
        TypeRef.TPtr pointer => ContainsFreeTypeVariable(pointer.Pointee),
        TypeRef.TTuple tuple => tuple.Elements.Any(ContainsFreeTypeVariable),
        TypeRef.TFun function => ContainsFreeTypeVariable(function.Arg) || ContainsFreeTypeVariable(function.Ret),
        TypeRef.TNamedType named => named.TypeArgs.Any(ContainsFreeTypeVariable),
        _ => false,
    };

    // The discovery pass lowers the unelaborated source and therefore sees the operations that
    // justify every written requires clause. Dictionary emission replaces those operations with
    // ordinary closure calls, so the emitting pass must not try to validate the same boundary from
    // the rewritten body a second time.
    private bool _sourceTraitConstraintBoundariesValidated;

    // The written-versus-inferred requirement mismatches this pass found on source bindings, kept so a
    // pass that can still see unelaborated evidence can hand its findings to one that cannot.
    private readonly List<DiagnosticEntry> _sourceConstraintBoundaryDiagnostics = [];

    private TraitEvidenceAnnotations BuildTraitEvidenceAnnotations()
    {
        TraitDictionaryFunctionInfo[] functions = _traitDictionaryFunctions.Values
            .Concat(_traitDictionaryFunctionsByBinding.Values)
            .Concat(_traitDictionaryFunctionsByRecursiveBinding.Values)
            .DistinctBy(info => $"{info.SourcePath}:{info.SourceOffset}:{info.Name}:{string.Join(",", info.Dictionaries.Select(dictionary => dictionary.Trait.QualifiedName))}", StringComparer.Ordinal)
            .OrderBy(info => info.SourcePath, StringComparer.Ordinal)
            .ThenBy(info => info.SourceOffset)
            .ThenBy(info => info.Name, StringComparer.Ordinal)
            .ToArray();
        TraitDictionaryAbiAnnotation[] parameters = functions
            .SelectMany(info => info.Dictionaries.Select((dictionary, index) =>
                new TraitDictionaryAbiAnnotation(
                    info.Name,
                    info.SourcePath,
                    info.SourceOffset,
                    index,
                    dictionary.Trait.QualifiedName,
                    dictionary.Methods.Select(method => method.Name).ToArray(),
                    dictionary.Supertraits.Select(supertrait => supertrait.Trait.QualifiedName).ToArray())))
            .ToArray();
        TraitResolutionAnnotation[] resolutions = _concreteTraitEvidenceCache.Values
            .OfType<TraitEvidencePlan.Instance>()
            .OrderBy(plan => TraitConstraint.StableKey(plan.Goal), StringComparer.Ordinal)
            .Select(plan => new TraitResolutionAnnotation(
                FormatTraitConstraint(plan.Goal),
                plan.SelectedInstance.Provenance.ModuleName,
                plan.SelectedInstance.Provenance.SourcePath,
                AstSpans.GetOrDefault(plan.SelectedInstance.DeclaringSyntax).Start))
            .ToArray();
        return new TraitEvidenceAnnotations(parameters, resolutions);
    }

    private void RegisterTraitDictionaryFunctions(Program program)
    {
        RegisterDeclaredTraitDictionaryFunctions(program.Items);
        RegisterEntryTraitDictionaryFunctions(program.Body);
        RegisterDeepTraitDictionaryFunctions(program);
    }

    private void RegisterDeclaredTraitDictionaryFunctions(IReadOnlyList<TopLevelItem> items)
    {
        foreach (TopLevelItem item in items)
        {
            switch (item)
            {
                case TopLevelItem.LetDecl { IsRecursive: true } binding:
                    RegisterTraitOperatorSpecializableFunction(binding.Name, binding.Value, AstSpans.GetOrDefault(binding));
                    RegisterTraitDictionaryFunction(
                        binding.Name,
                        binding.Requires,
                        GetSpan(binding.Value),
                        recursiveBindingKey: (
                            binding.Name,
                            AstSpans.GetOrDefault(binding.Value).Start));
                    break;
                case TopLevelItem.LetDecl binding:
                    RegisterTraitOperatorSpecializableFunction(binding.Name, binding.Value, AstSpans.GetOrDefault(binding));
                    RegisterTraitDictionaryFunction(
                        binding.Name,
                        binding.Requires,
                        GetSpan(binding.Value),
                        (binding.Name, AstSpans.GetOrDefault(binding.Value).Start));
                    break;
                case TopLevelItem.RecursiveGroup group:
                    for (int index = 0; index < group.Bindings.Count; index++)
                    {
                        RegisterTraitOperatorSpecializableFunction(
                            group.Bindings[index].Name,
                            group.Bindings[index].Value,
                            GetSpan(group.Bindings[index].Value));
                        RegisterTraitDictionaryFunction(
                            group.Bindings[index].Name,
                            index < group.Requires.Count ? group.Requires[index] : [],
                            GetSpan(group.Bindings[index].Value),
                            recursiveBindingKey: (
                                group.Bindings[index].Name,
                                AstSpans.GetOrDefault(group.Bindings[index].Value).Start));
                    }
                    break;
            }
        }

    }

    private void RegisterEntryTraitDictionaryFunctions(Expr body)
    {
        Expr cursor = body;
        while (cursor is Expr.Let or Expr.LetRecursive)
        {
            switch (cursor)
            {
                case Expr.Let binding:
                    RegisterTraitOperatorSpecializableFunction(binding.Name, binding.Value, AstSpans.GetLetNameOrDefault(binding));
                    RegisterTraitDictionaryFunction(
                        binding.Name,
                        binding.Requires,
                        GetSpan(binding),
                        TraitBindingKey(binding));
                    cursor = binding.Body;
                    break;
                case Expr.LetRecursive binding:
                    RegisterTraitOperatorSpecializableFunction(binding.Name, binding.Value, AstSpans.GetLetRecursiveNameOrDefault(binding));
                    RegisterTraitDictionaryFunction(
                        binding.Name,
                        binding.Requires,
                        GetSpan(binding),
                        recursiveBindingKey: TraitBindingKey(binding));
                    cursor = binding.Body;
                    break;
            }
        }
    }

    private void RegisterTraitOperatorSpecializableFunction(string name, Expr value, TextSpan definition)
    {
        if (RegisterInlinableStrip(value) is Expr.Lambda lambda
            && ExpressionContainsMappedTraitOperator(lambda))
        {
            _traitOperatorSpecializableFunctions[name] = (lambda, definition);
        }
    }

    // A call names a registered top-level function only when its name resolves, through the scopes in
    // force, to the binding that very definition introduced: a parameter or a local let of the same
    // name is another value, whatever its type. A name no scope binds (inside a copy lowered in an
    // isolated scope) is the top-level one (GRC_NO_TRAITOPERATORDEFINITIONIDENTITY).
    private bool ResolvesToTopLevelDefinition(string name, TextSpan definition)
        => Environment.GetEnvironmentVariable("GRC_NO_TRAITOPERATORDEFINITIONIDENTITY") is not null
            || BindingIsDefinition(Lookup(name), definition);

    private static bool BindingIsDefinition(Binding? binding, TextSpan definition)
        => binding switch
        {
            null => true,
            Binding.Scheme or Binding.EnvScheme or Binding.Self => binding.DefinitionSpan is { } span && span.Equals(definition),
            _ => false,
        };

    private void RegisterDeepTraitDictionaryFunctions(Program program)
    {
        void Visit(Expr expression)
        {
            switch (expression)
            {
                case Expr.Let binding:
                    RegisterTraitDictionaryFunction(
                        binding.Name,
                        binding.Requires,
                        GetSpan(binding),
                        TraitBindingKey(binding),
                        overwriteGlobal: false);
                    break;
                case Expr.LetRecursive binding:
                    RegisterTraitDictionaryFunction(
                        binding.Name,
                        binding.Requires,
                        GetSpan(binding),
                        recursiveBindingKey: TraitBindingKey(binding),
                        overwriteGlobal: false);
                    break;
            }
            _ = MapChildExpressions(expression, child =>
            {
                Visit(child);
                return child;
            });
        }

        foreach (TopLevelItem item in program.Items)
        {
            if (item is TopLevelItem.LetDecl binding)
            {
                Visit(binding.Value);
            }
            else if (item is TopLevelItem.RecursiveGroup group)
            {
                foreach ((_, Expr value) in group.Bindings)
                {
                    Visit(value);
                }
            }
        }
        if (program.Body is not null)
        {
            Visit(program.Body);
        }
    }

    private Program ElaborateInferredTraitBindings(Program program, bool scheduleStrictStages = true)
    {
        var discoveryDiagnostics = new Diagnostics();
        var discovery = new Lowering(
            discoveryDiagnostics,
            _importedStdModules,
            _moduleAliases,
            _constructorModulesByName,
            _configuration with { EnableReuse = false },
            enableInferredTraitElaboration: false,
            collectInferredTraitElaboration: true,
            enableTraitValidationPass: false,
            includeTraitValidationBindings: true,
            emitTraitDictionaries: false,
            isTraitValidationSubpass: false);
        CopySourceContextTo(discovery);
        IrProgram discoveredProgram = discovery.Lower(program);
        Program staged = scheduleStrictStages ? discovery.ScheduleStrictPartialStages(program) : program;
        if (!ReferenceEquals(staged, program)) return ElaborateInferredTraitBindings(staged, scheduleStrictStages: false);
        if (discoveryDiagnostics.StructuredErrors.Count > 0)
        {
            if (discovery._immediateEvidenceError)
            {
                _failedImmediateEvidenceProgram = discoveredProgram;
            }
            // The discovery pass is the only one that still sees which operations justify each written
            // requires clause, so take its boundary findings rather than letting this pass re-derive
            // them. Re-deriving them reads bodies whose evidence dictionary emission has already
            // discharged, which makes every written clause look unjustified and blames bindings whose
            // clauses are justified.
            foreach (DiagnosticEntry boundary in discovery._sourceConstraintBoundaryDiagnostics)
            {
                _diag.Error(boundary.Span, boundary.Message, boundary.Code);
            }
            _sourceTraitConstraintBoundariesValidated = true;
            return program;
        }

        _traitValidationCompletedDuringElaboration = true;
        _sourceTraitConstraintBoundariesValidated = true;

        // Carried unconditionally: a goal this pass could only resolve once it had lowered everything is
        // exactly what the emitting pass cannot work out on its own, and a program can need this without
        // needing any binding rewritten.
        foreach ((string key, TraitConstraint constraint) in discovery.ResolveProvenAmbiguousTraitGoals())
        {
            _provenAmbiguousTraitGoalTypes[key] = constraint;
        }

        CopyProvenCallSiteTypes(discovery);

        if (discovery._inferredTraitBindingElaborations.Count == 0
            && discovery._inferredTraitBindingTypeHints.Count == 0)
        {
            return program;
        }

        CopyInferredTraitElaborations(discovery);
        return _inferredTraitBindingElaborations.Count == 0
            ? program
            : RewriteInferredTraitBindings(program);
    }

    private void CopyInferredTraitElaborations(Lowering source)
    {
        CopyDiscoveredEvidenceVariables(source);
        _inferredTraitBindingElaborations.Clear();
        foreach (((string name, int position) key, InferredTraitBindingElaboration value) in
                 source._inferredTraitBindingElaborations)
        {
            _inferredTraitBindingElaborations[key] = value;
        }

        _inferredTraitBindingTypeHints.Clear();
        foreach (((string name, int position) key, TypeExpr value) in
                 source._inferredTraitBindingTypeHints)
        {
            _inferredTraitBindingTypeHints[key] = value;
        }
    }

    private Program RewriteInferredTraitBindings(Program program)
    {
        Expr Rewrite(Expr expression)
        {
            Expr rewritten = MapChildExpressions(expression, Rewrite);
            AstSpans.Set(rewritten, AstSpans.GetOrDefault(expression));
            if (rewritten is Expr.Let binding
                && _inferredTraitBindingElaborations.TryGetValue(
                    TraitBindingKey(binding),
                    out InferredTraitBindingElaboration? letElaboration))
            {
                return CopyLetSpans(
                    binding,
                    new Expr.Let(binding.Name, binding.Value, binding.Body)
                    {
                        TypeAnnotation = letElaboration.TypeAnnotation,
                        Requires = letElaboration.Requirements,
                        SugarParams = binding.SugarParams,
                    });
            }
            if (rewritten is Expr.LetRecursive recursive
                && _inferredTraitBindingElaborations.TryGetValue(
                    TraitBindingKey(recursive),
                    out InferredTraitBindingElaboration? recursiveElaboration))
            {
                return CopyLetRecursiveSpans(
                    recursive,
                    new Expr.LetRecursive(recursive.Name, recursive.Value, recursive.Body)
                    {
                        TypeAnnotation = recursiveElaboration.TypeAnnotation,
                        Requires = recursiveElaboration.Requirements,
                        SugarParams = recursive.SugarParams,
                    });
            }
            return rewritten;
        }

        IReadOnlyList<TopLevelItem> items = program.Items
            .Select(item => RewriteInferredTraitBindingItem(item, Rewrite))
            .ToArray();
        // Declaration-only modules deliberately have no trailing expression. Program.Body keeps a
        // non-null facade for historical consumers, but its backing value is null in that case, so
        // the trait elaboration rewrite must preserve the absence instead of descending into it.
        Expr? body = program.Body;
        return program with { Items = items, Body = body is null ? null! : Rewrite(body) };
    }

    private TopLevelItem RewriteInferredTraitBindingItem(
        TopLevelItem item,
        Func<Expr, Expr> rewrite)
    {
        return item switch
        {
            TopLevelItem.LetDecl binding => RewriteInferredTraitLet(binding, rewrite),
            TopLevelItem.RecursiveGroup group => RewriteInferredTraitRecursiveGroup(group, rewrite),
            TopLevelItem.Provide provider => RewriteInferredTraitProvider(provider, rewrite),
            TopLevelItem.Trait trait => RewriteInferredTraitDefaults(trait, rewrite),
            TopLevelItem.Implementation implementation => RewriteInferredTraitImplementation(implementation, rewrite),
            _ => item,
        };
    }

    private TopLevelItem.LetDecl RewriteInferredTraitLet(
        TopLevelItem.LetDecl binding,
        Func<Expr, Expr> rewrite)
    {
        TopLevelItem.LetDecl rewritten = binding with { Value = rewrite(binding.Value) };
        if (_inferredTraitBindingElaborations.TryGetValue(
                (binding.Name, AstSpans.GetOrDefault(binding.Value).Start),
                out InferredTraitBindingElaboration? elaboration))
        {
            rewritten = rewritten with
            {
                TypeAnnotation = elaboration.TypeAnnotation,
                Requires = elaboration.Requirements,
            };
        }
        AstSpans.Set(rewritten, AstSpans.GetOrDefault(binding));
        return rewritten;
    }

    private TopLevelItem.RecursiveGroup RewriteInferredTraitRecursiveGroup(
        TopLevelItem.RecursiveGroup group,
        Func<Expr, Expr> rewrite)
    {
        TypeExpr?[] annotations = Enumerable.Range(0, group.Bindings.Count)
            .Select(index => index < group.TypeAnnotations.Count
                ? group.TypeAnnotations[index]
                : null)
            .ToArray();
        IReadOnlyList<TraitConstraintSyntax>[] requirements = Enumerable.Range(0, group.Bindings.Count)
            .Select(index => index < group.Requires.Count
                ? group.Requires[index]
                : (IReadOnlyList<TraitConstraintSyntax>)[])
            .ToArray();
        for (int index = 0; index < group.Bindings.Count; index++)
        {
            (string name, Expr value) = group.Bindings[index];
            if (_inferredTraitBindingElaborations.TryGetValue(
                    (name, AstSpans.GetOrDefault(value).Start),
                    out InferredTraitBindingElaboration? elaboration))
            {
                annotations[index] = elaboration.TypeAnnotation;
                requirements[index] = elaboration.Requirements;
            }
        }
        TopLevelItem.RecursiveGroup rewritten = group with
        {
            Bindings = group.Bindings.Select(binding =>
                (binding.Name, Value: rewrite(binding.Value))).ToArray(),
            TypeAnnotations = annotations,
            Requires = requirements,
        };
        AstSpans.Set(rewritten, AstSpans.GetOrDefault(group));
        AstSpans.SetRecursiveGroupBindingNames(
            rewritten,
            AstSpans.GetRecursiveGroupBindingNamesOrDefault(group));
        return rewritten;
    }

    private static TopLevelItem.Provide RewriteInferredTraitProvider(
        TopLevelItem.Provide provider,
        Func<Expr, Expr> rewrite)
    {
        ProvideDecl declaration = provider.Decl with
        {
            Bindings = provider.Decl.Bindings.Select(binding =>
                binding with { Implementation = rewrite(binding.Implementation) }).ToArray(),
        };
        AstSpans.Set(declaration, AstSpans.GetOrDefault(provider.Decl));
        return provider with { Decl = declaration };
    }

    private static TopLevelItem.Trait RewriteInferredTraitDefaults(
        TopLevelItem.Trait trait,
        Func<Expr, Expr> rewrite)
    {
        TraitMethodDecl RewriteMethod(TraitMethodDecl method)
        {
            if (method.DefaultImplementation is null) return method;
            TraitMethodDecl rewritten = method with
            {
                DefaultImplementation = rewrite(method.DefaultImplementation),
            };
            AstSpans.Set(rewritten, AstSpans.GetOrDefault(method));
            return rewritten;
        }

        TraitDecl declaration = trait.Decl with
        {
            Methods = trait.Decl.Methods.Select(RewriteMethod).ToArray(),
        };
        AstSpans.Set(declaration, AstSpans.GetOrDefault(trait.Decl));
        return trait with { Decl = declaration };
    }

    private static TopLevelItem.Implementation RewriteInferredTraitImplementation(
        TopLevelItem.Implementation implementation,
        Func<Expr, Expr> rewrite)
    {
        TraitImplementationMethodBinding RewriteBinding(TraitImplementationMethodBinding binding)
        {
            TraitImplementationMethodBinding rewritten = binding with
            {
                Implementation = rewrite(binding.Implementation),
            };
            AstSpans.Set(rewritten, AstSpans.GetOrDefault(binding));
            return rewritten;
        }

        TraitImplementationDecl declaration = implementation.Decl with
        {
            Bindings = implementation.Decl.Bindings.Select(RewriteBinding).ToArray(),
        };
        AstSpans.Set(declaration, AstSpans.GetOrDefault(implementation.Decl));
        return implementation with { Decl = declaration };
    }

    private void RecordInferredTraitBindingElaboration(
        Expr.Let binding,
        TypeScheme scheme,
        IReadOnlyList<TraitConstraint> writtenRequirements,
        IReadOnlyList<TraitConstraint> encounteredRequirements,
        bool needsLateTypeHint = false)
    {
        NoteStrictPartialBinding(binding, scheme);
        if (_collectInferredTraitElaboration
            && !_topLevelBindingNames.Contains(binding.Name)
            && binding.Value is Expr.Var)
        {
            return;
        }
        if (_collectInferredTraitElaboration
            && IsSyntheticModuleValueBinding(binding))
        {
            return;
        }
        RecordInferredTraitBindingElaboration(
            TraitBindingKey(binding),
            scheme,
            writtenRequirements,
            encounteredRequirements,
            needsLateTypeHint);
    }

    private static bool IsSyntheticModuleValueBinding(Expr.Let binding) =>
        binding.Value is Expr.Let
        {
            Name: var aliasName,
            Value: Expr.Var { Name: var exportedName },
            Body: Expr.Var { Name: var returnedName },
        }
        && string.Equals(aliasName, returnedName, StringComparison.Ordinal)
        && exportedName.StartsWith($"{binding.Name}_", StringComparison.Ordinal);

    private void RecordInferredTraitBindingElaboration(
        Expr.LetRecursive binding,
        TypeScheme scheme,
        IReadOnlyList<TraitConstraint> writtenRequirements,
        IReadOnlyList<TraitConstraint> encounteredRequirements,
        bool needsLateTypeHint = false)
        => RecordInferredTraitBindingElaboration(
            TraitBindingKey(binding),
            scheme,
            writtenRequirements,
            encounteredRequirements,
            needsLateTypeHint);

    private void RecordInferredTraitBindingElaboration(
        (string Name, int Position) key,
        TypeScheme scheme,
        IReadOnlyList<TraitConstraint> writtenRequirements,
        IReadOnlyList<TraitConstraint> encounteredRequirements,
        bool needsLateTypeHint = false)
    {
        bool closedMonomorphicHint = encounteredRequirements.Count > 0
            && !ValueTypeRemainsAbstract(scheme.Body)
            && TraitTypeOperations.FreeVariables(scheme).Count == 0;
        // A copy at concrete types lowers a binding's own source again: what it settles there describes the
        // copy, never the binding, whose generic lowering reads these hints.
        if (!_collectInferredTraitElaboration
            || _elementSpecializationDepth != 0
            || writtenRequirements.Count > 0
            || scheme.Constraints.Count == 0 && !needsLateTypeHint && !closedMonomorphicHint)
        {
            return;
        }

        Dictionary<int, string> variableNames = scheme.Quantified
            .Select((variable, index) => (variable.Id, Name: $"inferredTraitT{index}"))
            .ToDictionary(item => item.Id, item => item.Name);
        TypeExpr annotation = ConvertInferredTypeToSyntax(scheme.Body, variableNames);
        CompilerWrittenAnnotations.AddOrUpdate(annotation, annotation);
        if (scheme.Constraints.Count == 0)
        {
            _inferredTraitBindingTypeHints[key] = annotation;
            return;
        }
        TraitConstraintSyntax[] requirements = scheme.Constraints
            .Select(constraint => new TraitConstraintSyntax(
                constraint.Trait.QualifiedName,
                constraint.TypeArgs.Select(argument =>
                    ConvertInferredTypeToSyntax(argument, variableNames)).ToArray()))
            .ToArray();
        _discoveredBindingConstraints[key] = scheme.Constraints;
        _inferredTraitBindingElaborations[key] =
            new InferredTraitBindingElaboration(annotation, requirements);
    }

    private TypeRef? ResolveInferredTraitBindingTypeHint(string name, Expr value)
    {
        bool found = _inferredTraitBindingTypeHints.TryGetValue(
            (name, AstSpans.GetOrDefault(value).Start),
            out TypeExpr? annotation);
        TypeRef? resolved = found
            ? OpenInferredTraitHintFunctionRows(
                ResolveBindingSignature(annotation!, [], GetSpan(value)).Type!)
            : null;
        return resolved;
    }

    private TypeRef OpenInferredTraitHintFunctionRows(TypeRef type) =>
        type switch
        {
            TypeRef.TFun function => new TypeRef.TFun(
                OpenInferredTraitHintFunctionRows(function.Arg),
                OpenInferredTraitHintFunctionRows(function.Ret))
            {
                Row = NewTypeVar(),
            },
            TypeRef.TList list => new TypeRef.TList(
                OpenInferredTraitHintFunctionRows(list.Element)),
            TypeRef.TTuple tuple => new TypeRef.TTuple(
                tuple.Elements.Select(OpenInferredTraitHintFunctionRows).ToArray()),
            TypeRef.TNamedType named => new TypeRef.TNamedType(
                named.Symbol,
                named.TypeArgs.Select(OpenInferredTraitHintFunctionRows).ToArray()),
            TypeRef.TPtr pointer => new TypeRef.TPtr(
                OpenInferredTraitHintFunctionRows(pointer.Pointee)),
            _ => type,
        };

    private static (string Name, int Position) TraitBindingKey(Expr.Let binding) =>
        (binding.Name, AstSpans.GetOrDefault(binding.Value).Start);

    private static (string Name, int Position) TraitBindingKey(Expr.LetRecursive binding) =>
        (binding.Name, AstSpans.GetOrDefault(binding.Value).Start);

    private bool IsInferredTraitBinding(Expr.LetRecursive binding) =>
        _inferredTraitBindingElaborations.ContainsKey(TraitBindingKey(binding));

    private bool IsInferredTraitBinding(string name, Expr value) =>
        _inferredTraitBindingElaborations.ContainsKey(
            (name, AstSpans.GetOrDefault(value).Start));

    private (bool Uses, bool Inferred, TraitDictionaryFunctionInfo? Info) GetLetTraitEvidence(
        Expr.Let binding)
    {
        bool inferred = _inferredTraitBindingElaborations.ContainsKey(TraitBindingKey(binding));
        bool registered = _traitDictionaryFunctionsByBinding.TryGetValue(
            TraitBindingKey(binding),
            out TraitDictionaryFunctionInfo? info);
        return (registered, inferred, info);
    }

    private void RegisterTraitDictionaryScheme(
        TypeScheme scheme,
        TraitDictionaryFunctionInfo? info)
    {
        if (info is not null)
        {
            if (_traitDictionaryDefinitionConstraints.TryGetValue(info, out IReadOnlyList<TraitConstraint>? requirements))
            {
                TraitDictionaryShape[] dictionaries = new TraitDictionaryShape[info.Dictionaries.Count];
                for (int index = 0; index < dictionaries.Length; index++)
                {
                    TraitConstraint requirement = PruneTraitConstraint(requirements[index]);
                    int constraintOrdinal = -1;
                    for (int candidate = 0; candidate < scheme.Constraints.Count; candidate++)
                    {
                        if (TraitResolutionConstraintsEqual(requirement, PruneTraitConstraint(scheme.Constraints[candidate])))
                        {
                            constraintOrdinal = candidate;
                            break;
                        }
                    }
                    if (constraintOrdinal < 0)
                    {
                        ReportDiagnostic(
                            new TextSpan(info.SourceOffset, 0),
                            $"Internal trait evidence ABI for '{info.Name}' lost a declared dictionary requirement.",
                            InvalidTraitDeclarationCode);
                        return;
                    }
                    // Physical parameter order was fixed from the declaration's syntax. Inference
                    // can allocate the corresponding variables in a different order, so a slot's
                    // requirement need not have the same ordinal in the generalized scheme.
                    dictionaries[index] = info.Dictionaries[index] with { ConstraintOrdinal = constraintOrdinal };
                }
                info = info with { Dictionaries = dictionaries };
            }
            _traitDictionaryFunctionsByScheme[scheme] = info;
            _traitDictionarySchemeByDefinition[EvidenceThunkKey(info)] = scheme;
        }
    }

    private void CopyTraitDictionarySchemeRegistration(TypeScheme source, TypeScheme target)
    {
        if (_traitDictionaryFunctionsByScheme.TryGetValue(source, out TraitDictionaryFunctionInfo? info))
        {
            _traitDictionaryFunctionsByScheme[target] = info;
        }
    }

    private void RegisterTraitDictionarySchemeForLet(
        Expr.Let binding,
        TypeScheme scheme)
    {
        (bool uses, _, TraitDictionaryFunctionInfo? info) = GetLetTraitEvidence(binding);
        if (uses)
        {
            RegisterTraitDictionaryScheme(scheme, info);
            return;
        }

        // Project stitching introduces ordinary aliases for exported functions. The alias stores
        // the same raw closure, including its hidden evidence parameters, so its freshly generalized
        // scheme must retain the original dictionary ABI. Do not copy the ABI inside an active
        // dictionary scope: there LowerVar has already applied the ambient evidence and the stored
        // value is an ordinary source-level function.
        if ((_activeTraitDictionaryParameters.Count == 0 || _unappliedConstrainedAliases.ContainsKey(binding.Value))
            && !_annotatedDictionaryFunctionLets.ContainsKey(binding)
            && ResolveSpecializableCalleeName(ConstrainedAliasValue(binding)) is { } aliasTarget
            && TryGetTraitDictionaryInfo(
                aliasTarget,
                Lookup(aliasTarget),
                out TraitDictionaryFunctionInfo? aliasInfo))
        {
            RegisterTraitDictionaryScheme(scheme, aliasInfo);
        }
    }

    private bool TryGetTraitDictionaryInfo(
        string name,
        Binding? binding,
        out TraitDictionaryFunctionInfo? info)
    {
        TypeScheme? scheme = binding switch
        {
            Binding.Scheme local => local.S,
            Binding.EnvScheme environment => environment.S,
            _ => null,
        };
        if (scheme is not null)
        {
            return _traitDictionaryFunctionsByScheme.TryGetValue(scheme, out info);
        }
        if (binding is Binding.Self && _topLevelBindingNames.Contains(name) || binding is null)
        {
            return _traitDictionaryFunctions.TryGetValue(name, out info);
        }
        info = null;
        return false;
    }

    private TypeExpr ConvertInferredTypeToSyntax(
        TypeRef type,
        IDictionary<int, string> variableNames)
    {
        type = PruneConstraintType(type);
        return type switch
        {
            TypeRef.TInt => new TypeExpr.Named("Int"),
            TypeRef.TUInt unsigned => new TypeExpr.Named($"u{unsigned.Bits}"),
            TypeRef.TFloat => new TypeExpr.Named("Float"),
            TypeRef.TBigInt => new TypeExpr.Named("BigInt"),
            TypeRef.TStr => new TypeExpr.Named("Str"),
            TypeRef.TRune => new TypeExpr.Named("Rune"),
            TypeRef.TBytes => new TypeExpr.Named("Bytes"),
            TypeRef.TBool => new TypeExpr.Named("Bool"),
            TypeRef.TNever => new TypeExpr.Named("Never"),
            TypeRef.TList list => new TypeExpr.Applied(
                "List",
                [ConvertInferredTypeToSyntax(list.Element, variableNames)]),
            TypeRef.TTuple { Elements.Count: 0 } => new TypeExpr.UnitType(),
            TypeRef.TTuple tuple => new TypeExpr.TupleType(tuple.Elements.Select(element =>
                ConvertInferredTypeToSyntax(element, variableNames)).ToArray()),
            TypeRef.TFun function => ConvertInferredFunctionTypeToSyntax(function, variableNames),
            TypeRef.TVar variable => new TypeExpr.Named(GetInferredTypeVariableName(variable.Id, variableNames)),
            TypeRef.TNamedType named when named.TypeArgs.Count == 0 => new TypeExpr.Named(named.Symbol.Name),
            TypeRef.TNamedType named => new TypeExpr.Applied(
                named.Symbol.Name,
                named.TypeArgs.Select(argument => ConvertInferredTypeToSyntax(argument, variableNames)).ToArray()),
            TypeRef.TTypeParam parameter => new TypeExpr.Named(parameter.Symbol.Name),
            TypeRef.TOpaque opaque => new TypeExpr.Named(opaque.Name),
            TypeRef.TPtr pointer => new TypeExpr.Applied(
                "Ptr",
                [ConvertInferredTypeToSyntax(pointer.Pointee, variableNames)]),
            _ => throw new InvalidOperationException(
                $"Cannot elaborate inferred trait evidence for type '{Pretty(type)}'."),
        };
    }

    private TypeExpr ConvertInferredFunctionTypeToSyntax(
        TypeRef.TFun function,
        IDictionary<int, string> variableNames)
    {
        var arrow = new TypeExpr.Arrow(
            ConvertInferredTypeToSyntax(function.Arg, variableNames),
            ConvertInferredTypeToSyntax(function.Ret, variableNames));
        TypeRef? row = function.Row is null ? null : PruneConstraintType(function.Row);
        if (row is null)
        {
            return arrow;
        }

        if (row is not TypeRef.TVar && row is not TypeRef.TRow)
        {
            throw new InvalidOperationException("A function capability row must be a row or row variable.");
        }

        // Flatten before reading: a row that unification extended through its tail is a chain of
        // nested TRows (`{ConsoleIO | {UnsafeFfi | b}}`), and reading only the outer
        // Capabilities/Tail would drop the inner capabilities AND, since that tail is not a bare
        // variable, silently write a closed row — which pass 2 then resolves as a written
        // restriction and rejects every capability the inner rows carried (a spurious ASH018).
        var (rowCapabilities, rowTail) = NormalizeRow(row);
        CapabilityRefSyntax[] capabilities = rowCapabilities
            .OrderBy(capability => capability.Symbol.Name, StringComparer.Ordinal)
            .Select(capability => new CapabilityRefSyntax(
                capability.Symbol.Name,
                capability.Args.Select(argument => ConvertInferredTypeToSyntax(argument, variableNames)).ToArray()))
            .ToArray();
        string? tailName = rowTail is null
            ? null
            : GetInferredTypeVariableName(rowTail.Id, variableNames);
        return arrow with { Needs = new NeedsRowSyntax(capabilities, tailName) };
    }

    private static string GetInferredTypeVariableName(
        int id,
        IDictionary<int, string> variableNames)
    {
        if (!variableNames.TryGetValue(id, out string? name))
        {
            name = $"inferredTraitT{variableNames.Count}";
            variableNames[id] = name;
        }
        return name;
    }

    private void RegisterTraitDictionaryFunction(
        string name,
        IReadOnlyList<TraitConstraintSyntax> requirements,
        TextSpan span,
        (string Name, int Position)? bindingKey = null,
        (string Name, int Position)? recursiveBindingKey = null,
        bool overwriteGlobal = true)
    {
        if (requirements.Count == 0)
        {
            return;
        }

        TraitDictionaryShape[] shapes = requirements
            .Select((requirement, ordinal) => CreateTraitDictionaryShape(requirement, ordinal, span, overwriteGlobal ? RootEvidencePath : NestedEvidencePath(span)))
            .Where(shape => shape is not null)
            .Cast<TraitDictionaryShape>()
            .OrderBy(shape => shape.Trait.QualifiedName, StringComparer.Ordinal)
            .ThenBy(shape => shape.ConstraintSyntaxKey, StringComparer.Ordinal)
            .Select((shape, ordinal) => ReordinalTraitDictionaryShape(shape, ordinal))
            .ToArray();
        if (shapes.Length > 0)
        {
            TraitDeclarationProvenance provenance = ResolveDeclarationProvenance(span);
            var info = new TraitDictionaryFunctionInfo(
                name,
                provenance.SourcePath,
                span.Start,
                shapes);
            if (overwriteGlobal)
            {
                _traitDictionaryFunctions[name] = info;
            }
            if (bindingKey is not null)
            {
                _traitDictionaryFunctionsByBinding[bindingKey.Value] = info;
            }
            if (recursiveBindingKey is not null)
            {
                _traitDictionaryFunctionsByRecursiveBinding[recursiveBindingKey.Value] = info;
            }
        }
    }

    private TraitDictionaryShape? CreateTraitDictionaryShape(
        TraitConstraintSyntax requirement,
        int ordinal,
        TextSpan span,
        string path)
    {
        TraitSymbol? trait = LookupTrait(requirement.TraitName, span);
        return trait is null
            ? null
            : CreateTraitDictionaryShape(
                trait,
                ordinal,
                TraitConstraintSyntaxStableKey(requirement),
                path,
                new HashSet<string>(StringComparer.Ordinal));
    }

    private static TraitDictionaryShape CreateTraitDictionaryShape(
        TraitSymbol trait,
        int ordinal,
        string constraintSyntaxKey,
        string path,
        HashSet<string> includedTraits)
    {
        includedTraits.Add(trait.QualifiedName);
        TraitDictionaryShape[] supertraits = trait.Supertraits
            .Select(constraint => constraint.Trait)
            .Where(supertrait => !includedTraits.Contains(supertrait.QualifiedName))
            .OrderBy(supertrait => supertrait.QualifiedName, StringComparer.Ordinal)
            .Select((supertrait, index) => CreateTraitDictionaryShape(
                supertrait,
                ordinal,
                constraintSyntaxKey,
                $"{path}_{index}",
                includedTraits))
            .ToArray();
        return new TraitDictionaryShape(
            trait,
            trait.Methods.Values.OrderBy(method => method.Name, StringComparer.Ordinal).ToArray(),
            supertraits,
            ordinal,
            ordinal,
            constraintSyntaxKey,
            path);
    }

    private static TraitDictionaryShape ReordinalTraitDictionaryShape(
        TraitDictionaryShape shape,
        int ordinal) =>
        shape with
        {
            ConstraintOrdinal = ordinal,
            Supertraits = shape.Supertraits.Select(supertrait =>
                ReordinalTraitDictionaryShape(supertrait, ordinal)).ToArray(),
        };

    private static string TraitConstraintSyntaxStableKey(TraitConstraintSyntax constraint) =>
        $"{constraint.TraitName}({string.Join(",", constraint.TypeArgs.Select(TraitTypeSyntaxStableKey))})";

    private static string TraitTypeSyntaxStableKey(TypeExpr type) => type switch
    {
        TypeExpr.Named named => named.Name,
        TypeExpr.Applied applied =>
            $"{applied.Name}({string.Join(",", applied.Args.Select(TraitTypeSyntaxStableKey))})",
        TypeExpr.Arrow arrow =>
            $"({TraitTypeSyntaxStableKey(arrow.From)}->{TraitTypeSyntaxStableKey(arrow.To)})",
        TypeExpr.TupleType tuple =>
            $"({string.Join(",", tuple.Elements.Select(TraitTypeSyntaxStableKey))})",
        TypeExpr.UnitType => "()",
        _ => type.GetType().Name,
    };

    private Expr TransformTraitDictionaryValue(
        Expr value,
        TraitDictionaryFunctionInfo info,
        bool threadRecursiveSelf = false,
        bool threadDictionaryFunctions = false)
    {
        // Select evidence for operators and qualified methods once argument types are known.
        // A constrained body can also call the same method at unrelated concrete types.
        Expr body = value;
        if (threadRecursiveSelf)
        {
            body = RewriteRecursiveTraitSelfReferences(body, info);
        }
        if (threadDictionaryFunctions)
        {
            body = RewriteTraitDictionaryFunctionReferences(body, info);
        }
        string[] parameterNames = info.Dictionaries
            .Select((_, index) => TraitEvidenceParameterName(info, index))
            .ToArray();
        for (int index = 0; index < parameterNames.Length; index++)
        {
            RegisterTraitDictionaryParameterMetadata(parameterNames[index], info.Dictionaries[index]);
        }
        NoteEvidenceThunkLiteral(body, info);
        return PrependStaticEvidenceParameters(
            body,
            parameterNames,
            (index, parameterName, inner) => DestructureTraitDictionary(
                info.Dictionaries[index],
                new Expr.Var(parameterName),
                inner));
    }

    private void RegisterTraitDictionaryParameterMetadata(
        string parameterName,
        TraitDictionaryShape shape)
    {
        _traitDictionaryParameterMetadata[parameterName] = new TraitDictionaryParameterMetadata(
            shape,
            Constraint: null);
        foreach (TraitMethodSymbol method in shape.Methods)
        {
            _borrowedTraitDictionaryBindings.Add(TraitRawMethodParameterName(shape, method.Name));
            _borrowedTraitDictionaryBindings.Add(TraitMethodParameterName(shape, method.Name));
        }
        for (int index = 0; index < shape.Supertraits.Count; index++)
        {
            _borrowedTraitDictionaryBindings.Add(TraitSuperDictionaryParameterName(shape, index));
            RegisterTraitDictionaryParameterMetadata(
                TraitSuperDictionaryParameterName(shape, index),
                shape.Supertraits[index]);
        }
    }

    private void BindTraitDictionaryParameterConstraints(
        TraitDictionaryFunctionInfo info,
        IReadOnlyList<TraitConstraint> sourceOrderedRequirements)
    {
        if (info.Dictionaries.All(shape => shape.SourceOrdinal < sourceOrderedRequirements.Count))
        {
            _traitDictionaryDefinitionConstraints[info] = info.Dictionaries
                .Select(shape => sourceOrderedRequirements[shape.SourceOrdinal])
                .ToArray();
        }
        for (int index = 0; index < info.Dictionaries.Count; index++)
        {
            TraitDictionaryShape shape = info.Dictionaries[index];
            TraitConstraint? constraint = shape.SourceOrdinal < sourceOrderedRequirements.Count
                ? sourceOrderedRequirements[shape.SourceOrdinal]
                : null;
            BindTraitDictionaryParameterConstraint(
                TraitEvidenceParameterName(info, index),
                shape,
                constraint);
        }
    }

    private void BindTraitDictionaryParameterConstraintsInAbiOrder(
        TraitDictionaryFunctionInfo info,
        IReadOnlyList<TraitConstraint> requirements)
    {
        for (int index = 0; index < info.Dictionaries.Count; index++)
        {
            int constraintOrdinal = info.Dictionaries[index].ConstraintOrdinal;
            BindTraitDictionaryParameterConstraint(
                TraitEvidenceParameterName(info, index),
                info.Dictionaries[index],
                constraintOrdinal < requirements.Count ? requirements[constraintOrdinal] : null);
        }
    }

    private void BindTraitDictionaryParameterConstraint(
        string parameterName,
        TraitDictionaryShape shape,
        TraitConstraint? constraint)
    {
        _traitDictionaryParameterMetadata[parameterName] = new TraitDictionaryParameterMetadata(
            shape,
            constraint);
        IReadOnlyDictionary<string, TypeRef>? substitution = constraint is null
            ? null
            : shape.Trait.TypeParameters
                .Select((parameter, index) => (parameter.Name, Type: constraint.TypeArgs[index]))
                .ToDictionary(item => item.Name, item => item.Type, StringComparer.Ordinal);
        for (int index = 0; index < shape.Supertraits.Count; index++)
        {
            TraitDictionaryShape superShape = shape.Supertraits[index];
            TraitConstraint? superConstraint = substitution is null
                ? null
                : shape.Trait.Supertraits
                    .Where(candidate => string.Equals(
                        candidate.Trait.QualifiedName,
                        superShape.Trait.QualifiedName,
                        StringComparison.Ordinal))
                    .Select(candidate => new TraitConstraint(
                        candidate.Trait,
                        candidate.TypeArgs.Select(type =>
                            SubstituteTraitParameters(type, substitution)).ToArray()))
                    .FirstOrDefault();
            BindTraitDictionaryParameterConstraint(
                TraitSuperDictionaryParameterName(shape, index),
                superShape,
                superConstraint);
        }
    }

    private Expr RewriteRecursiveTraitSelfReferences(Expr expression, TraitDictionaryFunctionInfo info)
    {
        Expr Rewrite(Expr current)
        {
            if (current is Expr.Var reference
                && string.Equals(reference.Name, info.Name, StringComparison.Ordinal))
            {
                Expr applied = reference;
                for (int index = 0; index < info.Dictionaries.Count; index++)
                {
                    Expr.Var evidence = new(TraitEvidenceParameterName(info, index));
                    AstSpans.Set(evidence, AstSpans.GetOrDefault(reference));
                    applied = new Expr.Call(
                        applied,
                        evidence);
                    AstSpans.Set(applied, AstSpans.GetOrDefault(reference));
                }
                return applied;
            }
            if (current is Expr.Lambda lambda
                && string.Equals(lambda.ParamName, info.Name, StringComparison.Ordinal))
            {
                return current;
            }
            return MapChildExpressions(current, Rewrite);
        }
        return Rewrite(expression);
    }

    private static string? GetMappedOperatorTraitName(Expr expression) => expression switch
    {
        Expr.Add => "Add",
        Expr.Subtract { Left: Expr.IntLit { Value: 0 } } => "Negate",
        Expr.Subtract => "Subtract",
        Expr.Multiply => "Multiply",
        Expr.Divide => "Divide",
        Expr.Modulo => "Remainder",
        Expr.LogicalNot => "Not",
        Expr.BitwiseAnd => "BitAnd",
        Expr.BitwiseOr => "BitOr",
        Expr.BitwiseXor => "BitXor",
        Expr.ShiftLeft => "ShiftLeft",
        Expr.ShiftRight => "ShiftRight",
        Expr.BitwiseNot => "BitwiseNot",
        Expr.Equal or Expr.NotEqual => "Eq",
        Expr.LessThan or Expr.LessOrEqual or Expr.GreaterThan or Expr.GreaterOrEqual => "Ord",
        _ => null,
    };

    private static string TraitMethodParameterName(TraitDictionaryShape shape, string method) =>
        $"__trait_{shape.ConstraintOrdinal}_{shape.Path}_{shape.Trait.Name}_{method}";

    private static string TraitRawMethodParameterName(TraitDictionaryShape shape, string method) =>
        TraitMethodParameterName(shape, method) + "_raw";

    private static string TraitSuperDictionaryParameterName(TraitDictionaryShape shape, int ordinal) =>
        $"__trait_{shape.ConstraintOrdinal}_{shape.Path}_super_{ordinal}";

    private Expr RewriteTraitDictionaryFunctionReferences(
        Expr expression,
        TraitDictionaryFunctionInfo enclosing)
    {
        Expr Rewrite(Expr reference)
        {
            Expr current = WithoutThreadedEvidence(reference, enclosing);
            if (current is Expr.Var or Expr.QualifiedVar
                && ResolveSpecializableCalleeName(current) is { } calleeName
                && _traitDictionaryFunctions.TryGetValue(calleeName, out TraitDictionaryFunctionInfo? callee)
                && TryMapTraitDictionaries(callee, enclosing, out int[]? dictionaryIndexes))
            {
                Expr applied = current;
                foreach (int dictionaryIndex in dictionaryIndexes)
                {
                    Expr.Var evidence = new(TraitEvidenceParameterName(enclosing, dictionaryIndex));
                    AstSpans.Set(evidence, AstSpans.GetOrDefault(current));
                    applied = new Expr.Call(
                        applied,
                        evidence);
                    AstSpans.Set(applied, AstSpans.GetOrDefault(current));
                }
                return applied;
            }
            if (current is Expr.Lambda lambda
                && _traitDictionaryFunctions.ContainsKey(lambda.ParamName))
            {
                return current;
            }
            return MapChildExpressions(current, Rewrite);
        }
        return Rewrite(expression);
    }

    private static bool TryMapTraitDictionaries(
        TraitDictionaryFunctionInfo callee,
        TraitDictionaryFunctionInfo enclosing,
        out int[] indexes)
    {
        List<int> mapped = [];
        foreach (TraitDictionaryShape needed in callee.Dictionaries)
        {
            int[] candidates = enclosing.Dictionaries
                .Select((candidate, ordinal) => (candidate, ordinal))
                .Where(item => string.Equals(
                    item.candidate.Trait.QualifiedName,
                    needed.Trait.QualifiedName,
                    StringComparison.Ordinal))
                .Select(item => item.ordinal)
                .ToArray();
            // A syntax-only pre-pass cannot safely map two evidence values for the same trait: the
            // callee's type variables may have different names from the caller's. Leave that call
            // untouched so lowering can match instantiated semantic constraints after its real
            // arguments have unified them.
            if (candidates.Length != 1)
            {
                indexes = [];
                return false;
            }
            mapped.Add(candidates[0]);
        }
        indexes = mapped.ToArray();
        return true;
    }

    private Expr DestructureTraitDictionary(
        TraitDictionaryShape shape,
        Expr dictionary,
        Expr body)
    {
        for (int index = shape.Supertraits.Count - 1; index >= 0; index--)
        {
            body = DestructureTraitDictionary(
                shape.Supertraits[index],
                new Expr.Var(TraitSuperDictionaryParameterName(shape, index)),
                body);
        }

        foreach (TraitMethodSymbol method in shape.Methods.Reverse())
        {
            TraitMethodDecl declaration = shape.Trait.DeclaringSyntax.Methods.Single(candidate =>
                string.Equals(candidate.Name, method.Name, StringComparison.Ordinal));
            body = new Expr.Let(
                TraitMethodParameterName(shape, method.Name),
                new Expr.Var(TraitRawMethodParameterName(shape, method.Name)),
                body)
            {
                TypeAnnotation = declaration.Signature,
            };
        }

        List<Pattern> fields = shape.Methods
            .Select(method => (Pattern)new Pattern.Var(TraitRawMethodParameterName(shape, method.Name)))
            .ToList();
        fields.AddRange(shape.Supertraits.Select((_, index) =>
            (Pattern)new Pattern.Var(TraitSuperDictionaryParameterName(shape, index))));
        Pattern pattern = fields.Count == 1 ? fields[0] : new Pattern.Tuple(fields);
        return new Expr.Match(dictionary, [new MatchCase(pattern, body)], GetSpan(dictionary).Start);
    }

    private IReadOnlyList<string>? EnterTraitDictionaryParameterScope(string parameterName)
    {
        if (!_traitDictionaryParameterMetadata.TryGetValue(
                parameterName,
                out TraitDictionaryParameterMetadata? metadata))
        {
            return null;
        }
        List<string> enteredTraits = [];
        void Enter(TraitDictionaryParameterMetadata current, string currentParameter)
        {
            if (!_activeTraitDictionaryParameters.TryGetValue(
                    current.Shape.Trait.QualifiedName,
                    out List<ActiveTraitDictionaryParameter>? parameters))
            {
                parameters = [];
                _activeTraitDictionaryParameters[current.Shape.Trait.QualifiedName] = parameters;
            }
            parameters.Add(new ActiveTraitDictionaryParameter(currentParameter, current));
            enteredTraits.Add(current.Shape.Trait.QualifiedName);
            for (int index = 0; index < current.Shape.Supertraits.Count; index++)
            {
                string superParameter = TraitSuperDictionaryParameterName(current.Shape, index);
                TraitDictionaryParameterMetadata superMetadata =
                    _traitDictionaryParameterMetadata[superParameter];
                Enter(
                    superMetadata,
                    superParameter);
            }
        }
        Enter(metadata, parameterName);
        return enteredTraits;
    }

    private void ExitTraitDictionaryParameterScope(IReadOnlyList<string>? traitNames)
    {
        if (traitNames is null)
        {
            return;
        }
        foreach (string traitName in traitNames.Reverse())
        {
            List<ActiveTraitDictionaryParameter> parameters =
                _activeTraitDictionaryParameters[traitName];
            parameters.RemoveAt(parameters.Count - 1);
            if (parameters.Count == 0)
            {
                _activeTraitDictionaryParameters.Remove(traitName);
            }
        }
    }

    private (int Temp, TypeRef Type)? TryLowerActiveTraitMethod(
        TraitConstraint constraint,
        TraitMethodSymbol method,
        bool exactOnly = false)
    {
        ActiveTraitDictionaryParameter? active = FindActiveTraitDictionaryParameter(constraint, exactOnly);
        if (active is null)
        {
            return null;
        }
        // The method result can be the only occurrence of the trait parameter.
        // Choosing a supplied dictionary also fixes that result to its supplied type.
        if (active.Metadata.Constraint is { } supplied)
        {
            for (int i = 0; i < constraint.TypeArgs.Count; i++)
            {
                Unify(constraint.TypeArgs[i], supplied.TypeArgs[i]);
            }
        }
        string methodName = TraitMethodParameterName(active.Metadata.Shape, method.Name);
        if (Lookup(methodName) is null && Lookup(active.ParameterName) is not null)
        {
            // A nested instance can use a different method than the operator in the
            // enclosing source (list inequality uses element equality). The packed
            // dictionary has the complete interface even if the closure did not capture
            // the local alias for this particular method.
            return SelectTraitDictionaryMethod(
                LowerExpr(new Expr.Var(active.ParameterName)).AsPair(), constraint.Trait, method);
        }
        return LowerExpr(new Expr.Var(methodName)).AsPair();
    }

    /// <summary>
    /// The hidden dictionary parameter in scope that supplies <paramref name="constraint"/>: the
    /// one bound to the same pruned constraint, or, unless <paramref name="exactOnly"/>, the sole
    /// parameter of that trait when the requirement is still abstract and inference has not yet
    /// identified its type variable with the parameter's. The fallback is only sound for
    /// requirements that static resolution cannot supply; a concrete requirement must never take
    /// it, since the parameter's evidence is for whatever type the caller instantiated.
    /// </summary>
    private ActiveTraitDictionaryParameter? FindActiveTraitDictionaryParameter(
        TraitConstraint constraint,
        bool exactOnly = false)
    {
        if (!_activeTraitDictionaryParameters.TryGetValue(
                constraint.Trait.QualifiedName,
                out List<ActiveTraitDictionaryParameter>? activeParameters))
        {
            return null;
        }
        ActiveTraitDictionaryParameter? exact = activeParameters.LastOrDefault(parameter =>
            parameter.Metadata.Constraint is { } activeConstraint
            && TraitResolutionConstraintsEqual(
                PruneTraitConstraint(activeConstraint),
                PruneTraitConstraint(constraint)));
        if (exact is not null || exactOnly)
        {
            return exact;
        }
        return activeParameters.Count == 1 ? activeParameters[0] : null;
    }

    private (int Temp, TypeRef Type)? TryLowerTraitDictionaryFunctionCall(
        Expr rootExpression,
        IReadOnlyList<Expr> arguments,
        TextSpan span,
        TypeRef? expectedType)
    {
        (int Temp, TypeRef Type)? explicitCall = TryLowerExplicitTraitDictionaryFunctionCall(rootExpression, arguments, span);
        if (explicitCall is not null) return explicitCall;
        if (arguments.Count == 0
            || ResolveSpecializableCalleeName(rootExpression) is not { } functionName
            || !TryGetTraitDictionaryInfo(functionName, Lookup(functionName), out TraitDictionaryFunctionInfo? info))
        {
            return null;
        }
        ((int functionTemp, TypeRef functionType) function, IReadOnlyList<TraitConstraint> instantiatedConstraints) =
            LowerTraitDictionaryCallRoot(rootExpression);
        PreconstrainCallResultType(function.functionType, arguments.Count, expectedType);
        RecordConstrainedCallTypes(rootExpression, arguments.Count, function.functionType);
        bool evidenceNeedsLaterArgumentTypes = TraitEvidenceNeedsLaterArgumentTypes(instantiatedConstraints);
        (List<int> Temps, TypeRef Result, List<HandedOverDictionaryArgument> HandedOver)? loweredArguments = LowerTraitDictionaryRealArguments(
            arguments,
            function.functionType,
            functionName,
            span);
        if (loweredArguments is null)
        {
            return ReturnNeverWithDummyTemp();
        }
        MarkLateTraitTypeHintIfNeeded(evidenceNeedsLaterArgumentTypes);
        PinDictionaryCallConstraintTypes(rootExpression, instantiatedConstraints, function.functionType);
        if (TryLowerConcreteTraitOperatorSpecializedCall(
                functionName,
                function.functionType,
                arguments,
                loweredArguments.Value,
                instantiatedConstraints,
                span) is { } specialized)
        {
            return specialized;
        }
        List<int> dictionaries = BuildResolvedTraitDictionaryArguments(
            functionName,
            info!,
            instantiatedConstraints,
            span);

        TakeReferencesBehindEvidenceCall(arguments, loweredArguments.Value.Temps, function.functionType, loweredArguments.Value.Result);
        (int Temp, TypeRef Type) result = ApplyTraitDictionaryCallChain(rootExpression, function.functionTemp, dictionaries, loweredArguments.Value, functionType: function.functionType);
        KeepReferencesBehindEvidenceCall(arguments, result.Temp);
        return result;
    }

    // The dictionary call's chain: the dictionaries, then the real arguments. Every closure the chain
    // returns before its last argument is an intermediate stage the call alone holds; with one
    // dictionary the dictionary-applied closure is the first of them.
    private (int Temp, TypeRef Type) ApplyTraitDictionaryCallChain(
        Expr rootExpression,
        int functionTemp,
        List<int> dictionaries,
        (List<int> Temps, TypeRef Result, List<HandedOverDictionaryArgument> HandedOver) loweredArguments,
        bool releasesIntermediateStages = true,
        TypeRef? functionType = null)
    {
        TypeRef resultType = Prune(loweredArguments.Result);
        ChainStageRequests requests = DecideChainStageRequests(rootExpression, dictionaries.Count, loweredArguments.Temps.Count, releasesIntermediateStages, resultType);
        // Without real arguments the last evidence application's closure is the result itself.
        bool resultIsEvidenceStage = loweredArguments.Temps.Count == 0;
        bool requestsLastEvidence = requests.HandOver
            || requests.CopiesStages
            || (resultIsEvidenceStage && dictionaries.Count > 0 && RequestsStaticEvidenceResultHandOver(resultType));
        int applied = ApplyStaticEvidenceArgumentsInWindow(resultType, functionTemp, dictionaries, requestsLastEvidence, out int stageMaskCellTemp, out DictionaryCallWindow window);
        applied = CopyEvidenceStageIntoArena(requests, applied, functionType, ref stageMaskCellTemp);

        // A requested stage is the caller's to release when its callee hands it over; the
        // intermediate-stage release below never answers for these chains (their result is a
        // function, or they apply several dictionaries), so the two never release one stage.
        List<(int Stage, int MaskCell)> requestedStages = resultIsEvidenceStage ? [] : [(applied, stageMaskCellTemp)];
        List<int> stageTemps = dictionaries.Count == 1 ? [applied] : [];
        int handOverMaskCellTemp = resultIsEvidenceStage ? stageMaskCellTemp : -1;
        for (int i = 0; i < loweredArguments.Temps.Count; i++)
        {
            int next = NewTemp();
            NoteUnknownStageOwnersOfChain(rootExpression, dictionaries.Count + loweredArguments.Temps.Count, i == loweredArguments.Temps.Count - 1, resultType);
            if (i == loweredArguments.Temps.Count - 1 && requests.ArenaStringResult && ArenaStringResultEnabled)
            {
                // The string is asked for as an arena copy, which holds nothing of the stages.
                EmitClosureCall(next, applied, loweredArguments.Temps[i], borrowsArgument: false, requestsArenaResult: true);
            }
            else if (i == loweredArguments.Temps.Count - 1)
            {
                handOverMaskCellTemp = EmitStaticEvidenceResultCall(next, applied, loweredArguments.Temps[i], resultType, takesOwnedResult: window.CursorSlot >= 0);
                MarkArgumentsOfHeapFreeResultBorrowed([.. requestedStages.Skip(1).Select(stage => stage.Stage), next], resultType);
            }
            else if (requests.HandOver && IntermediateEvidenceStageRequestEnabled)
            {
                requestedStages.Add((next, EmitWholeResultRequestingClosureCall(next, applied, loweredArguments.Temps[i])));
            }
            else if (requests.CopiesStages && IntermediateEvidenceStageRequestEnabled)
            {
                next = ReplaceHandedOverStageByArenaCopy(next, EmitWholeResultRequestingClosureCall(next, applied, loweredArguments.Temps[i]), ChainStageType(functionType, i + 1));
            }
            else
            {
                Emit(new IrInst.CallClosure(next, applied, loweredArguments.Temps[i]));
                MarkEarlierArgumentOfHeapFreeResultBorrowed(next, resultType);
            }

            applied = next;
            if (i < loweredArguments.Temps.Count - 1 && stageTemps.Count > 0)
            {
                stageTemps.Add(next);
            }
        }

        HandOverDictionaryCallArgumentsToOwnedSlots(loweredArguments.HandedOver, resultType);
        int resultTemp = FinishDictionaryCallResultOfCall(rootExpression, () => FinishDictionaryCallResult(window, applied, resultType, handOverMaskCellTemp));
        resultTemp = ReleaseRequestedChainStages(requestedStages, requests.StringResult, requests.TupleResult, resultTemp, resultType);
        if (releasesIntermediateStages)
        {
            resultTemp = ReleaseIntermediateStagesOfDictionaryChain(rootExpression, stageTemps, resultTemp, resultType, requests.StagesAskedFor);
        }
        return (resultTemp, resultType);
    }

    private static bool DictionaryCallOwnedResultEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_DICTIONARYCALLOWNEDRESULT") is null;

    // The arena window a dictionary call taking its result over opens before its first application;
    // both slots are -1 for a call that takes its result as a bare value.
    private readonly record struct DictionaryCallWindow(int CursorSlot, int EndSlot);

    // A dictionary call's result of the contract's types is taken like any other call's: the callee
    // normalized it to hold references of its own and says so in its closure's header, so the call
    // keeps it in an owned slot, and a result the header does not report owned is normalized into
    // one. Taken as a bare value, as a result of any other type is, it had no owner.
    private DictionaryCallWindow OpenDictionaryCallWindow(TypeRef resultType)
    {
        if (!DictionaryCallOwnedResultEnabled || _inCoroutineBody || !IsGeneralRcValueType(resultType))
        {
            return new DictionaryCallWindow(-1, -1);
        }

        DictionaryCallWindow window = new(NewLocal(), NewLocal());
        Emit(new IrInst.SaveArenaState(window.CursorSlot, window.EndSlot));
        return window;
    }

    // The evidence applications of a dictionary call, behind the window its result is taken in.
    private int ApplyStaticEvidenceArgumentsInWindow(
        TypeRef resultType,
        int functionTemp,
        List<int> dictionaries,
        bool requestLastHandOver,
        out int handOverMaskCellTemp,
        out DictionaryCallWindow window)
    {
        window = OpenDictionaryCallWindow(resultType);
        return ApplyStaticEvidenceArguments(functionTemp, dictionaries, requestLastHandOver, out handOverMaskCellTemp);
    }

    private int FinishDictionaryCallResult(DictionaryCallWindow window, int applied, TypeRef resultType, int handOverMaskCellTemp = -1)
        => window.CursorSlot >= 0 && IsGeneralRcValueType(resultType)
            ? LowerGeneralRcCallResult(window.CursorSlot, window.EndSlot, applied, resultType, calleeReturnsOwned: false)
            : NormalizeStaticEvidenceResult(applied, resultType, handOverMaskCellTemp);

    private static bool OperatorCopyArenaStringEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_OPERATORCOPYARENASTRING") is null;

    private (int Temp, TypeRef Type)? TryLowerConcreteTraitOperatorSpecializedCall(
        string functionName,
        TypeRef functionType,
        IReadOnlyList<Expr> arguments,
        (List<int> Temps, TypeRef Result, List<HandedOverDictionaryArgument> HandedOver) loweredArguments,
        IReadOnlyList<TraitConstraint> constraints,
        TextSpan span)
    {
        if (!TrySelectTraitOperatorSpecializationLambda(
                functionName,
                arguments.Count,
                constraints,
                span,
                out Expr.Lambda specializationLambda))
        {
            return null;
        }

        List<TypeRef> concreteParameterTypes = CollectAppliedParameterTypes(
            functionType,
            arguments.Count);
        if (concreteParameterTypes.Count != arguments.Count
            || concreteParameterTypes.Any(ValueTypeRemainsAbstract)
            || constraints.Count == 0
            || constraints.Any(constraint => !CanPrimitiveSpecializeConstraint(constraint, span))
            || !ParametersFixOperatorCopyConstraints(functionName, concreteParameterTypes, constraints))
        {
            return null;
        }

        if (GetOrCreateTraitOperatorSpecialization(functionName, specializationLambda, functionType, concreteParameterTypes) is not { } label)
        {
            return null;
        }

        TypeRef resultType = Prune(loweredArguments.Result);
        bool takesOwnedResult = TraitOperatorCopyReturnsOwnedResult(label, arguments.Count, resultType);
        int windowCursorSlot = takesOwnedResult ? NewLocal() : -1;
        int windowEndSlot = takesOwnedResult ? NewLocal() : -1;
        if (takesOwnedResult)
        {
            Emit(new IrInst.SaveArenaState(windowCursorSlot, windowEndSlot));
        }

        bool arenaStringResult = !takesOwnedResult && OperatorCopyArenaStringEnabled && resultType is TypeRef.TStr;
        bool arenaValueResult = !takesOwnedResult && DictionaryChainRequestsArenaResult(resultType);
        // The copy returns a string on the reference-counted heap unless asked for an arena copy,
        // and this call takes the result as an arena value.
        List<int> stageTemps = [];
        bool asksArenaResult = (arenaStringResult || arenaValueResult) && loweredArguments.Temps.Count > 0;
        int applied = ApplyOperatorCopyArguments(label, loweredArguments.Temps, asksArenaResult, stageTemps);
        HandOverDictionaryCallArgumentsToOwnedSlots(loweredArguments.HandedOver, resultType);
        if (takesOwnedResult)
        {
            int ownedTemp = LowerGeneralRcCallResult(windowCursorSlot, windowEndSlot, applied, resultType, calleeReturnsOwned: true);
            ReleaseOperatorCopyStages(label, stageTemps, ownedTemp, resultType, takesOwnedResult: true, arenaStringResult: false);
            return (ownedTemp, resultType);
        }

        ReleaseOperatorCopyStages(label, stageTemps, applied, resultType, takesOwnedResult: false, arenaStringResult);
        RecordTraitOperatorCopyRuntimeManagedResult(label, arguments.Count, applied, resultType, OperatorCopyArenaStringAnswerEnabled ? asksArenaResult : arenaValueResult && asksArenaResult);
        return (NormalizeStaticEvidenceResult(applied, resultType), resultType);
    }

    private static bool TraitOperatorCopyFreshResultRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_TRAITOPERATORCOPYFRESHRESULT") is null;

    private static bool ArenaRequestedOperatorCopyResultRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ARENAREQUESTEDOPERATORCOPYRESULT") is null;

    // A call that asked for its text in the arena got an arena text, whatever the copy's body returns
    // unasked. Recorded as counted, `join([given (x) -> a])("")` in a function's `let` was returned
    // without a copy across the reset of the arena it lies in, and the next call wrote over it
    // (GRC_NO_OPERATORCOPYARENASTRINGANSWER).
    private static bool OperatorCopyArenaStringAnswerEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_OPERATORCOPYARENASTRINGANSWER") is null;

    // A copy lowered at concrete types whose compiled body returns its result on the
    // reference-counted heap (a string built by its loop) hands the caller a fresh value no slot
    // owns, as a direct call to a runtime-managed function does: recorded so, a reading consumer
    // (a byte length, a print, a concat operand) releases it once read. A call that asked for an
    // arena result receives the copy's arena copy, so it records nothing to release.
    private void RecordTraitOperatorCopyRuntimeManagedResult(string label, int argumentCount, int resultTemp, TypeRef resultType, bool askedArenaResult)
    {
        if (TraitOperatorCopyFreshResultRuleEnabled
            && !(askedArenaResult && ArenaRequestedOperatorCopyResultRuleEnabled)
            && Prune(resultType) is not TypeRef.TFun
            && IsConcretelyRuntimeManageableResultType(resultType)
            && TryGetCompiledFunctionResultRuntimeManaged(label, argumentCount, out bool runtimeManaged)
            && runtimeManaged)
        {
            RecordCallResultTempOwnership(
                resultTemp,
                resultType,
                runtimeManagedResult: true,
                normalizedRuntimeManagedResult: false,
                BuiltinRegistry.BytesOwnershipProvenance.Unknown);
        }
    }

    // A copy lowered at concrete types returns a result of the contract's types as its own function
    // does: normalized, holding its own references. The call takes that result over into an owned
    // slot like any call to a function known to return its result owned, where the dictionary call
    // it stands in for returned an arena value nobody owns.
    private bool TraitOperatorCopyReturnsOwnedResult(string label, int argumentCount, TypeRef resultType)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_TRAITOPERATORCOPYOWNEDRESULT") is not null
            || _inCoroutineBody
            || !IsGeneralRcValueType(resultType))
        {
            return false;
        }

        for (int stage = 1; stage < argumentCount; stage++)
        {
            if (!_functionReturnedClosureLabels.TryGetValue(label, out string? returned))
            {
                return false;
            }

            label = returned;
        }

        return _generalRcOwnedResultLabels.Contains(label);
    }

    private bool TrySelectTraitOperatorSpecializationLambda(
        string functionName,
        int argumentCount,
        IReadOnlyList<TraitConstraint> constraints,
        TextSpan span,
        out Expr.Lambda lambda)
    {
        lambda = null!;
        if (!_configuration.EnableTraitOperatorSpecialization || _inTraitOperatorSpecialization)
        {
            return false;
        }
        if (TryGetSpecializableFunction(functionName, out var reuseSpecialization))
        {
            if (_inSpecialization
                || reuseSpecialization.ArgCount != argumentCount
                || !ExpressionContainsMappedTraitOperator(reuseSpecialization.Lambda)
                || !PreservesAffineStringAppendOptimization(reuseSpecialization.Lambda, constraints, span))
            {
                return false;
            }
            lambda = reuseSpecialization.Lambda;
            return true;
        }

        if (constraints.Count != 1)
        {
            return false;
        }
        if (!_traitOperatorSpecializableFunctions.TryGetValue(functionName, out (Expr.Lambda Lambda, TextSpan Definition) entry)
            || !ResolvesToTopLevelDefinition(functionName, entry.Definition))
        {
            return false;
        }

        Expr.Lambda registered = entry.Lambda;
        if (CountLambdaChain(registered) != argumentCount
            || CollectReuseSpecializationCaptures(registered, functionName).Count > 0)
        {
            return false;
        }
        lambda = registered;
        return true;
    }

    private bool PreservesAffineStringAppendOptimization(
        Expr.Lambda lambda,
        IReadOnlyList<TraitConstraint> constraints,
        TextSpan span)
    {
        bool resolvesStringAdd = constraints.Any(constraint =>
            string.Equals(constraint.Trait.Name, "Add", StringComparison.Ordinal)
            && constraint.TypeArgs.Count == 1
            && Prune(constraint.TypeArgs[0]) is TypeRef.TStr
            && ResolveTraitEvidence(PruneTraitConstraint(constraint), span, [], 0)
                is TraitEvidencePlan.Instance);
        if (!resolvesStringAdd
            || !_maFunctionKeyByLambda.TryGetValue(lambda, out FuncKey ownershipFunction))
        {
            return false;
        }
        return GetTcoParameterOrdinalFacts(ownershipFunction).AffineSelfAppendOnly.Count > 0;
    }

    private List<TypeRef> CollectAppliedParameterTypes(TypeRef functionType, int argumentCount)
    {
        List<TypeRef> types = [];
        TypeRef cursor = Prune(functionType);
        for (int index = 0; index < argumentCount; index++)
        {
            if (cursor is not TypeRef.TFun function)
            {
                return [];
            }
            types.Add(Prune(function.Arg));
            cursor = Prune(function.Ret);
        }
        return types;
    }

    private bool CanPrimitiveSpecializeConstraint(TraitConstraint constraint, TextSpan span)
    {
        TraitConstraint concrete = PruneTraitConstraint(constraint);
        return concrete.TypeArgs.Count == 1
            && !ValueTypeRemainsAbstract(concrete.TypeArgs[0])
            && SupportsPrimitiveOperatorSpecialization(
                concrete.Trait.Name,
                Prune(concrete.TypeArgs[0]))
            && ResolveTraitEvidence(concrete, span, [], 0) is TraitEvidencePlan.Instance;
    }

    private string? GetOrCreateTraitOperatorSpecialization(
        string functionName,
        Expr.Lambda lambda,
        TypeRef functionType,
        IReadOnlyList<TypeRef> concreteParameterTypes)
    {
        string cacheKey = functionName + "|" + string.Join(
            ",",
            concreteParameterTypes.Select(type => Pretty(Prune(type))));
        if (_traitOperatorSpecializations.TryGetValue(cacheKey, out string? cached))
        {
            return UsableTraitOperatorSpecialization(cacheKey, cached);
        }

        string label = _traitOperatorSpecializations.Count == 0
            ? $"{functionName}__trait"
            : $"{functionName}__trait${_traitOperatorSpecializations.Count}";
        _traitOperatorSpecializations[cacheKey] = label;
        _traitOperatorSpecializationCaptures[label] = CollectReuseSpecializationCaptures(
            lambda,
            functionName);

        bool savedInSpecialization = _inSpecialization;
        bool savedInTraitOperatorSpecialization = _inTraitOperatorSpecialization;
        bool savedSuppressTraitConstraintCollection = _suppressTraitConstraintCollection;
        IReadOnlyList<TypeRef>? savedConcreteTypes = _specializationConcreteParamTypes;
        int savedParameterCursor = _specializationParamCursor;
        TcoContext? savedTco = _tcoCtx;
        int diagnosticsBefore = _diag.StructuredErrors.Count;
        _inSpecialization = true;
        _inTraitOperatorSpecialization = true;
        _suppressTraitConstraintCollection = true;
        _specializationConcreteParamTypes = concreteParameterTypes;
        _specializationParamCursor = 0;
        _tcoCtx = CreateTraitOperatorSpecializationTcoContext(lambda, functionName);
        try
        {
            int instructionsBefore = _inst.Count;
            Dictionary<int, LoweredTempOwnershipFact> savedTempOwnershipFacts =
                SnapshotTempOwnershipFacts();
            LowerTraitOperatorSpecializationLambda(
                lambda,
                functionName,
                functionType,
                label,
                cacheKey);
            if (_inst.Count > instructionsBefore)
            {
                _inst.RemoveRange(instructionsBefore, _inst.Count - instructionsBefore);
            }
            RestoreTempOwnershipFacts(savedTempOwnershipFacts);
        }
        finally
        {
            _inSpecialization = savedInSpecialization;
            _inTraitOperatorSpecialization = savedInTraitOperatorSpecialization;
            _suppressTraitConstraintCollection = savedSuppressTraitConstraintCollection;
            _specializationConcreteParamTypes = savedConcreteTypes;
            _specializationParamCursor = savedParameterCursor;
            _tcoCtx = savedTco;
        }
        return AbandonUnresolvedTraitOperatorCopy(cacheKey, diagnosticsBefore) ? null : label;
    }

    private static bool UnresolvedCopyDeclineEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_UNRESOLVEDCOPYDECLINE") is null;

    private readonly HashSet<string> _declinedTraitOperatorSpecializations = new(StringComparer.Ordinal);

    // A copy is lowered in the scope of its use: in a function that does not capture a name the copied
    // function reads, the name does not resolve and the copy reports it. Such a copy is abandoned with its
    // reports, and the generic call it would have replaced compiles; a copy made elsewhere is used only
    // where every name it captures resolves.
    private bool AbandonUnresolvedTraitOperatorCopy(string cacheKey, int diagnosticsBefore)
    {
        if (!UnresolvedCopyDeclineEnabled || _diag.StructuredErrors.Count <= diagnosticsBefore)
        {
            return false;
        }

        _diag.TruncateTo(diagnosticsBefore);
        _declinedTraitOperatorSpecializations.Add(cacheKey);
        return true;
    }

    private string? UsableTraitOperatorSpecialization(string cacheKey, string label)
        => !UnresolvedCopyDeclineEnabled
            || (!_declinedTraitOperatorSpecializations.Contains(cacheKey)
                && _traitOperatorSpecializationCaptures[label].All(name => Lookup(name) is not null))
            ? label
            : null;

    private TcoContext? CreateTraitOperatorSpecializationTcoContext(
        Expr.Lambda lambda,
        string functionName)
    {
        int parameterCount = CountLambdaChain(lambda);
        if (!HasTailSelfCalls(GetInnermostBody(lambda), functionName, parameterCount))
        {
            return null;
        }

        FuncKey? ownershipFunction = _maFunctionKeyByLambda.TryGetValue(
            lambda,
            out FuncKey registeredFunction)
                ? registeredFunction
                : null;
        var facts = GetTcoParameterOrdinalFacts(ownershipFunction);
        return new TcoContext(
            functionName,
            parameterCount,
            CollectLambdaParams(lambda),
            facts.LoopInvariant,
            facts.ArenaSelfContainedListRebuild,
            facts.FreshClosureRebuild,
            facts.BytesProvenanceSafeListRebuild,
            facts.AffineConsList,
            facts.ConsumedListTail,
            facts.BorrowInspectOnly,
            facts.AffineSelfAppendOnly,
            GetPatternBindingOwnershipFacts(ownershipFunction))
        {
            InTailPosition = false,
            OwnershipFunction = ownershipFunction,
        };
    }

    private int LowerTraitOperatorSpecializationClosure(string label)
    {
        IReadOnlyList<string> captures = _traitOperatorSpecializationCaptures[label];
        int environmentSize = captures.Count * 8;
        int environment = NewTemp();
        if (captures.Count == 0)
        {
            Emit(new IrInst.LoadConstInt(environment, 0));
        }
        else
        {
            Emit(new IrInst.Alloc(environment, environmentSize));
            for (int index = 0; index < captures.Count; index++)
            {
                (int captureTemp, _) = LowerVar(new Expr.Var(captures[index]));
                Emit(new IrInst.StoreMemOffset(environment, index * 8, captureTemp));
            }
        }

        int closure = NewTemp();
        Emit(new IrInst.MakeClosure(closure, label, environment, environmentSize));
        return closure;
    }

    private static bool TraitEvidenceNeedsLaterArgumentTypes(
        IEnumerable<TraitConstraint> constraints) =>
        constraints.Any(constraint => TraitTypeOperations.FreeVariables(
            new TypeScheme([], new TypeRef.TTuple(constraint.TypeArgs))).Count > 0);

    private void MarkLateTraitTypeHintIfNeeded(bool needed)
    {
        if (needed)
        {
            RequireLateTraitTypeHint();
        }
    }

    private (int Temp, TypeRef Type)? TryLowerTraitDictionaryReuseSpecialization(
        Expr.Call call,
        Expr rootExpression,
        List<Expr> arguments)
    {
        if (!_configuration.EnableReuse
            || ResolveSpecializableCalleeName(rootExpression) is not { } functionName
            || !TryGetTraitDictionaryInfo(functionName, Lookup(functionName), out TraitDictionaryFunctionInfo? info))
        {
            return null;
        }

        ReuseSpecializationQualification? qualification =
            QualifyReuseSpecializationCall(rootExpression, arguments);
        if (qualification is null)
        {
            return null;
        }
        if (qualification.Accepted
            && !CannotAttemptHigherOrderReuse(arguments, qualification.FunctionType)
            && SpecializableReferencesResolveToDefinitionScope(qualification.TargetFunction))
        {
            ((int functionTemp, TypeRef functionType) function, IReadOnlyList<TraitConstraint> constraints) =
                LowerTraitDictionaryCallRoot(rootExpression);
            Unify(function.functionType, qualification.FunctionType!);
            return LowerReuseSpecializedCall(
                qualification.TargetFunction,
                function.functionType,
                arguments,
                call,
                info,
                constraints,
                function.functionTemp);
        }
        if (ShouldRecordReuseSpecializationCandidateRejection(
                rootExpression,
                qualification.TargetFunction))
        {
            RecordReuseSpecializationCandidateRejection(qualification, call);
        }
        return null;
    }

    private ((int Temp, TypeRef Type) Function, IReadOnlyList<TraitConstraint> Constraints)
        LowerTraitDictionaryCallRoot(Expr rootExpression)
    {
        // The callee's own requirements are what its dictionaries are built from, so they are
        // collected into this scope even inside a body whose requirements are not (a copy lowered
        // at concrete types); the scope is popped here, so none of them reaches the enclosing one.
        PushTraitConstraintScope();
        bool savedSuppressTraitConstraintCollection = _suppressTraitConstraintCollection;
        _suppressTraitConstraintCollection = false;
        _suppressActiveTraitDictionaryReferenceDepth++;
        try
        {
            (int Temp, TypeRef Type) function = WithEvidenceApplicationRoot(rootExpression, () => LowerExpr(rootExpression).AsPair());
            _suppressTraitConstraintCollection = savedSuppressTraitConstraintCollection;
            IReadOnlyList<TraitConstraint> constraints = PopTraitConstraintScope();
            return (function, constraints);
        }
        finally
        {
            _suppressTraitConstraintCollection = savedSuppressTraitConstraintCollection;
            _suppressActiveTraitDictionaryReferenceDepth--;
        }
    }

    private (int Temp, TypeRef Type)? TryLowerExplicitTraitDictionaryFunctionCall(
        Expr rootExpression,
        IReadOnlyList<Expr> arguments,
        TextSpan span)
    {
        if (arguments.Count == 0
            || arguments[0] is not Expr.Var evidence
            || !evidence.Name.StartsWith("__trait_evidence_", StringComparison.Ordinal)
            || ResolveSpecializableCalleeName(rootExpression) is not { } functionName
            || !TryGetTraitDictionaryInfo(functionName, Lookup(functionName), out TraitDictionaryFunctionInfo? info)
            || arguments.Count < info!.Dictionaries.Count)
        {
            return null;
        }

        ((int functionTemp, TypeRef exposedType) function, IReadOnlyList<TraitConstraint> instantiatedConstraints) =
            LowerTraitDictionaryCallRoot(rootExpression);

        TypeRef exposedType = function.exposedType;
        if (Lookup(functionName) is Binding.Self)
        {
            for (int index = 0; index < info.Dictionaries.Count; index++)
            {
                exposedType = Prune(exposedType) is TypeRef.TFun hiddenParameter
                    ? hiddenParameter.Ret
                    : new TypeRef.TNever();
            }
        }
        // The real arguments go first: unifying them pins the instantiated constraints, which
        // decides whether the syntactically threaded evidence is the right supply for each one.
        IReadOnlyList<Expr> realArguments = arguments.Skip(info.Dictionaries.Count).ToArray();
        (List<int> Temps, TypeRef Result, List<HandedOverDictionaryArgument> HandedOver)? loweredArguments = LowerTraitDictionaryRealArguments(
            realArguments,
            exposedType,
            functionName,
            span);
        if (loweredArguments is null)
        {
            return ReturnNeverWithDummyTemp();
        }
        PinDictionaryEvidenceTypes(
            rootExpression,
            realArguments.Count == 0 ? DictionaryValueReadSiteCount : DictionaryCallConstraintSiteCount,
            instantiatedConstraints,
            exposedType);
        List<int> dictionaries = [];
        for (int index = 0; index < info.Dictionaries.Count; index++)
        {
            dictionaries.Add(LowerThreadedTraitDictionaryArgument(
                arguments[index],
                info.Dictionaries[index],
                instantiatedConstraints,
                span));
        }
        return ApplyExplicitTraitDictionaryChain(rootExpression, function.functionTemp, dictionaries, loweredArguments.Value, exposedType);
    }

    private (int Temp, TypeRef Type) ApplyExplicitTraitDictionaryChain(
        Expr rootExpression,
        int functionTemp,
        List<int> dictionaries,
        (List<int> Temps, TypeRef Result, List<HandedOverDictionaryArgument> HandedOver) loweredArguments,
        TypeRef functionType)
    {
        if (loweredArguments.Temps.Count == 0 && IsElementEvidenceRead(rootExpression) && !LoopLetKeepsCountedClosure(rootExpression, loweredArguments.Result))
        {
            // A function read this way with its evidence threaded syntactically (`clear` in `let h =
            // (clear, 1)`) goes into the aggregate as one whose evidence is resolved here does: its
            // counted closure was left to an arena aggregate that releases nothing
            // (GRC_NO_THREADEDELEMENTEVIDENCEREAD).
            TypeRef elementType = Prune(loweredArguments.Result);
            return (Environment.GetEnvironmentVariable("GRC_NO_THREADEDELEMENTEVIDENCEREAD") is null && elementType is TypeRef.TFun
                ? ApplyStaticEvidenceValue(functionTemp, dictionaries, elementType, rootExpression)
                : ApplyStaticEvidenceArguments(functionTemp, dictionaries), elementType);
        }
        if (ThreadedEvidenceHandOverEnabled)
        {
            return ApplyTraitDictionaryCallChain(rootExpression, functionTemp, dictionaries, loweredArguments, releasesIntermediateStages: false, functionType: functionType);
        }

        int applied = ApplyStaticEvidenceArgumentsInWindow(Prune(loweredArguments.Result), functionTemp, dictionaries, requestLastHandOver: false, out _, out DictionaryCallWindow window);
        foreach (int argumentTemp in loweredArguments.Temps)
        {
            int next = NewTemp();
            Emit(new IrInst.CallClosure(next, applied, argumentTemp));
            applied = next;
        }
        TypeRef resultType = Prune(loweredArguments.Result);
        HandOverDictionaryCallArgumentsToOwnedSlots(loweredArguments.HandedOver, resultType);
        return (FinishDictionaryCallResult(window, applied, resultType), resultType);
    }

    // A call threading its enclosing function's evidence takes the dictionary chain's hand-overs
    // too: the closure results and stages its callees hand over whole.
    private static bool ThreadedEvidenceHandOverEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_THREADEDEVIDENCEHANDOVER") is null;

    /// <summary>
    /// The dictionary for one requirement of a call whose evidence the enclosing function's
    /// rewrite threaded syntactically. That rewrite matches by trait name alone, so the threaded
    /// parameter is only the right supply while the requirement is still a bare type variable;
    /// once the real arguments have pinned it to a concrete type, or to a structure over the
    /// parameter's variable, the evidence is resolved from the requirement itself.
    /// </summary>
    private int LowerThreadedTraitDictionaryArgument(
        Expr threadedEvidence,
        TraitDictionaryShape shape,
        IReadOnlyList<TraitConstraint> instantiatedConstraints,
        TextSpan span)
    {
        TraitConstraint? constraint = shape.ConstraintOrdinal < instantiatedConstraints.Count
            ? PruneTraitConstraint(instantiatedConstraints[shape.ConstraintOrdinal])
            : null;
        if (constraint is not null && ExactlySuppliedThreadedEvidence(threadedEvidence, constraint) is { } supplied)
        {
            return LowerExpr(supplied).Temp;
        }

        if (constraint is null
            || !string.Equals(constraint.Trait.QualifiedName, shape.Trait.QualifiedName, StringComparison.Ordinal)
            || constraint.TypeArgs.All(argument => Prune(argument) is TypeRef.TVar))
        {
            return LowerExpr(threadedEvidence).Temp;
        }
        TraitEvidencePlan? plan = ResolveTraitEvidence(constraint, span, [], 0);
        return plan is null ? EmitDummyTemp() : BuildTraitDictionary(plan, span).Temp;
    }

    // A constrained binding whose value is not a lambda has no parameters for the binding's source
    // type to seed, so the value itself is lowered against that type, behind one arrow per hidden
    // dictionary parameter.
    private LoweredValueRequest WithTraitDictionaryValueType(
        LoweredValueRequest request,
        Expr sourceValue,
        TypeRef? sourceType,
        TraitDictionaryFunctionInfo info)
    {
        if (sourceType is null || sourceValue is Expr.Lambda)
        {
            return request;
        }
        TypeRef physicalType = sourceType;
        for (int index = 0; index < info.Dictionaries.Count; index++)
        {
            physicalType = new TypeRef.TFun(NewTypeVar(), physicalType) { Row = NewTypeVar() };
        }
        return request.WithExpectedType(physicalType);
    }

    private (int Temp, TypeRef Type)? TryLowerActiveTraitDictionaryReference(
        Expr.Var reference,
        Binding binding,
        LoweredValueRequest request)
    {
        if (_suppressActiveTraitDictionaryReferenceDepth > 0
            || !TryGetTraitDictionaryInfo(reference.Name, binding, out TraitDictionaryFunctionInfo? info))
        {
            return null;
        }

        int functionTemp = NewTemp();
        InstantiatedTypeScheme instantiated;
        switch (binding)
        {
            case Binding.Scheme local:
                Emit(new IrInst.LoadLocal(functionTemp, local.Slot));
                instantiated = InstantiateScheme(local.S);
                break;
            case Binding.EnvScheme environment:
                Emit(new IrInst.LoadEnv(functionTemp, environment.Index));
                instantiated = InstantiateScheme(environment.S);
                break;
            default:
                return null;
        }

        // The expected type identifies the reference's type variables with the enclosing binding's
        // before a dictionary is chosen: several requirements of one trait are told apart only by
        // their type arguments.
        UnifyExpectedType(instantiated.Body, request);
        if (instantiated.Constraints.Count != info!.Dictionaries.Count
            || HasRequirementSettledElsewhere(reference, instantiated)
            || instantiated.Constraints.Any(constraint =>
                FindActiveTraitDictionaryParameter(constraint) is null))
        {
            return null;
        }

        List<int> dictionaries = [];
        foreach (TraitDictionaryShape shape in info.Dictionaries)
        {
            TraitConstraint constraint = instantiated.Constraints[shape.ConstraintOrdinal];
            ActiveTraitDictionaryParameter active = FindActiveTraitDictionaryParameter(constraint)!;
            dictionaries.Add(LowerExpr(new Expr.Var(active.ParameterName)).Temp);
        }
        RequireTraitConstraints(instantiated.Constraints);
        return (ApplyStaticEvidenceValue(functionTemp, dictionaries, instantiated.Body, reference), instantiated.Body);
    }

    private (int Temp, TypeRef Type)? TryLowerTraitDictionaryFunctionValue(
        Expr expression,
        TypeRef expectedType)
    {
        if (!IsTraitDictionaryFunctionValue(expression, out string functionName)
            || !TryGetTraitDictionaryInfo(functionName, Lookup(functionName), out TraitDictionaryFunctionInfo? info))
        {
            return null;
        }

        if (TryBindConstrainedCopyArgument(expression, expectedType) is { } copied)
        {
            return LowerExpr(copied).AsPair();
        }

        ((int functionTemp, TypeRef functionType) function, IReadOnlyList<TraitConstraint> constraints) =
            LowerTraitDictionaryCallRoot(expression);
        Unify(expectedType, function.functionType);
        PinDictionaryEvidenceTypes(expression, DictionaryValueReadSiteCount, constraints, function.functionType);
        List<int> dictionaries = BuildResolvedTraitDictionaryArguments(
            functionName,
            info!,
            constraints,
            GetSpan(expression));
        TypeRef resultType = Prune(function.functionType);
        return (ApplyStaticEvidenceValue(function.functionTemp, dictionaries, resultType, expression, info), resultType);
    }

    private void PreconstrainKnownCallArgumentTypes(
        IReadOnlyList<Expr> arguments,
        TypeRef functionType)
    {
        TypeRef cursor = functionType;
        for (int index = 0; index < arguments.Count; index++)
        {
            cursor = Prune(cursor);
            if (cursor is TypeRef.TVar)
            {
                Unify(cursor, new TypeRef.TFun(NewTypeVar(), NewTypeVar()) { Row = AmbientRow });
                cursor = Prune(cursor);
            }
            if (cursor is not TypeRef.TFun function)
            {
                return;
            }

            using (SuppressUnificationDiagnostics())
            {
                ConstrainKnownExpressionType(arguments[index], function.Arg);
            }
            cursor = function.Ret;
        }
    }

    private void PreconstrainCallResultType(
        TypeRef functionType,
        int argumentCount,
        TypeRef? expectedType)
    {
        if (expectedType is null)
        {
            return;
        }
        TypeRef cursor = functionType;
        for (int index = 0; index < argumentCount; index++)
        {
            cursor = Prune(cursor);
            if (cursor is TypeRef.TVar)
            {
                Unify(cursor, new TypeRef.TFun(NewTypeVar(), NewTypeVar()) { Row = AmbientRow });
                cursor = Prune(cursor);
            }
            if (cursor is not TypeRef.TFun function)
            {
                return;
            }
            cursor = function.Ret;
        }

        // The result meets the expected type again once the arguments are applied
        // (LowerCallFinish); that unification carries the report.
        using (SuppressUnificationDiagnostics())
        {
            Unify(cursor, expectedType);
        }
    }

    private void UnifyExpectedType(TypeRef actualType, LoweredValueRequest request)
    {
        if (request.ExpectedType is not null)
        {
            UnifyUnderRequest(actualType, request.ExpectedType, request);
        }
    }

    // The unification a request's expected type asks for, silent when the requester reports the
    // mismatch itself.
    private void UnifyUnderRequest(TypeRef a, TypeRef b, LoweredValueRequest request)
    {
        if (!request.ExpectedTypeMismatchReportedByCaller)
        {
            Unify(a, b);
            return;
        }

        using (SuppressUnificationDiagnostics())
        {
            Unify(a, b);
        }
    }

    private void ConstrainKnownExpressionType(Expr expression, TypeRef expectedType)
    {
        TypeRef? known = TryGetKnownExpressionType(expression);
        if (known is not null)
        {
            Unify(expectedType, known);
            return;
        }

        TypeRef pruned = Prune(expectedType);
        if (expression is Expr.TupleLit tuple)
        {
            TypeRef[] elements = tuple.Elements.Select(_ => NewTypeVar()).ToArray();
            Unify(pruned, new TypeRef.TTuple(elements));
            for (int index = 0; index < tuple.Elements.Count; index++)
            {
                ConstrainKnownExpressionType(tuple.Elements[index], elements[index]);
            }
        }
        else if (expression is Expr.ListLit list)
        {
            TypeRef element = NewTypeVar();
            Unify(pruned, new TypeRef.TList(element));
            foreach (Expr item in list.Elements)
            {
                ConstrainKnownExpressionType(item, element);
            }
        }
        else if (TryDescribeConstructorExpression(expression, out ConstructorSymbol? constructor,
            out List<Expr>? arguments, out TypeRef.TNamedType? constructed)
            && constructor is not null && arguments is not null && constructed is not null)
        {
            Unify(pruned, constructed);
            for (int index = 0; index < arguments.Count; index++)
            {
                ConstrainKnownExpressionType(
                    arguments[index],
                    InstantiateConstructorParameterType(constructor, index, constructed));
            }
        }
    }

    private TypeRef? TryGetKnownExpressionType(Expr expression)
    {
        return expression switch
        {
            Expr.IntLit => new TypeRef.TInt(),
            Expr.UIntLit unsigned => new TypeRef.TUInt(unsigned.Bits),
            Expr.BigIntLit => new TypeRef.TBigInt(),
            Expr.FloatLit => new TypeRef.TFloat(),
            Expr.StrLit => new TypeRef.TStr(),
            Expr.RuneLit => new TypeRef.TRune(),
            Expr.BoolLit => new TypeRef.TBool(),
            Expr.Var variable => TryGetSourceBindingType(Lookup(variable.Name)),
            Expr.QualifiedVar qualified when ResolveSpecializableCalleeName(qualified) is { } resolved =>
                TryGetKnownBindingType(Lookup(resolved)),
            _ => null,
        };
    }

    private TypeRef? TryGetSourceBindingType(Binding? binding)
    {
        TypeRef? type = TryGetKnownBindingType(binding);
        return binding is { CoroutineHelperArity: > 0 } && type is not null
            ? CoroutineHelperSourceType(type, binding.CoroutineHelperArity)
            : type;
    }

    private TypeRef? CoroutineHelperSourceType(TypeRef type, int arity)
    {
        TypeRef pruned = Prune(type);
        if (arity == 0)
        {
            return pruned is TypeRef.TNamedType { Symbol.Name: "Task", TypeArgs.Count: 2 } task ? task.TypeArgs[1] : null;
        }
        return pruned is TypeRef.TFun function && CoroutineHelperSourceType(function.Ret, arity - 1) is { } result
            ? function with { Ret = result }
            : null;
    }

    private TypeRef? TryGetKnownBindingType(Binding? binding)
    {
        _bindingTypeInspectionDepth++;
        TypeRef? type = KnownBindingType(binding);
        _bindingTypeInspectionDepth--;
        return type;
    }

    private TypeRef? KnownBindingType(Binding? binding) => binding switch
    {
        Binding.Local local => local.Type,
        Binding.Env environment => environment.Type,
        Binding.Self self => self.Type,
        Binding.ExternalFunction external => external.Type,
        Binding.Scheme scheme => InstantiateScheme(scheme.S).Body,
        Binding.EnvScheme environment => InstantiateScheme(environment.S).Body,
        Binding.Intrinsic intrinsic => InstantiateScheme(intrinsic.S).Body,
        Binding.PreludeValue prelude => InstantiateScheme(prelude.S).Body,
        _ => null,
    };

    private bool IsTraitDictionaryFunctionValue(Expr expression, out string functionName)
    {
        functionName = string.Empty;
        if (expression is not (Expr.Var or Expr.QualifiedVar)
            || ResolveSpecializableCalleeName(expression) is not { } resolved
            || !TryGetTraitDictionaryInfo(resolved, Lookup(resolved), out _))
        {
            return false;
        }

        functionName = resolved;
        return true;
    }

    private List<int> BuildResolvedTraitDictionaryArguments(
        string functionName,
        TraitDictionaryFunctionInfo info,
        IReadOnlyList<TraitConstraint> constraints,
        TextSpan span) =>
        BuildResolvedTraitDictionaryValues(functionName, info, constraints, span)
            .Select(value => value.Temp)
            .ToList();

    private List<(int Temp, TypeRef Type)> BuildResolvedTraitDictionaryValues(
        string functionName,
        TraitDictionaryFunctionInfo info,
        IReadOnlyList<TraitConstraint> constraints,
        TextSpan span)
    {
        List<(int Temp, TypeRef Type)> dictionaries = [];
        foreach (TraitDictionaryShape shape in info.Dictionaries)
        {
            TraitConstraint? constraint = shape.ConstraintOrdinal < constraints.Count
                ? PruneTraitConstraint(constraints[shape.ConstraintOrdinal])
                : null;
            if (constraint is not null
                && !string.Equals(
                    constraint.Trait.QualifiedName,
                    shape.Trait.QualifiedName,
                    StringComparison.Ordinal))
            {
                constraint = null;
            }
            if (constraint is null)
            {
                ReportDiagnostic(
                    span,
                    $"Internal trait evidence ABI for '{functionName}' has no '{shape.Trait.QualifiedName}' constraint.",
                    InvalidTraitDeclarationCode);
                dictionaries.Add((EmitDummyTemp(), new TypeRef.TNever()));
                continue;
            }
            // Only a parameter bound to this exact requirement short-circuits resolution. A
            // requirement at a concrete type (or a structured type over the parameter's variable)
            // resolves statically; an abstract one comes back as a Parameter plan, which
            // BuildTraitDictionary supplies from the active parameters, lone fallback included.
            ActiveTraitDictionaryParameter? active = FindActiveTraitDictionaryParameter(constraint, exactOnly: true);
            if (active is not null)
            {
                dictionaries.Add(LowerExpr(new Expr.Var(active.ParameterName)).AsPair());
                continue;
            }
            TraitEvidencePlan? plan = ResolveTraitEvidence(constraint, span, [], 0);
            dictionaries.Add(plan is null
                ? (EmitDummyTemp(), new TypeRef.TNever())
                : BuildTraitDictionary(plan, span));
        }
        return dictionaries;
    }

    /// <summary>
    /// A constrained callee's arguments are lowered here rather than through
    /// <c>LowerAppliedClosureCall</c>, so none of the call-boundary ownership rules that path
    /// applies reach them. This restores the one whose absence is a use-after-free rather than a
    /// missed optimization: a binding this scope still owns, handed to a callee whose own result
    /// keeps it, is borrowed into that result while the binding's scope-exit release still fires.
    /// </summary>
    /// <remarks>
    /// The whole-parameter question, as at every other retain site — a callee whose result merely
    /// reaches the argument through destructured components references the children, not the
    /// argument, and the argument's own release already covers them. <paramref name="realIndex"/> is
    /// already summary-relative: the dictionaries were applied by
    /// <c>LowerTraitDictionaryArguments</c> and are not in this list.
    /// </remarks>
    private int RetainOwnedDictionaryCallArgumentKeptByResult(
        string functionName,
        int realIndex,
        Expr argument,
        int argumentTemp,
        TypeRef argumentType)
    {
        if (GetOwnershipSummary(functionName) is not { } summary
            || realIndex >= summary.Parameters.Count
            || !(summary.ResultReachesWhole(summary.Parameters[realIndex])
                || (summary.ResultReaches(summary.Parameters[realIndex]) && OwnsDictionaryCallClosureArgument(argumentType))))
        {
            return argumentTemp;
        }

        return DuplicateRuntimeManagedOwnedValueForTransfer(argument, argumentTemp, argumentType);
    }

    private (List<int> Temps, TypeRef Result, List<HandedOverDictionaryArgument> HandedOver)? LowerTraitDictionaryRealArguments(
        IReadOnlyList<Expr> arguments,
        TypeRef functionType,
        string functionName,
        TextSpan span)
    {
        PreconstrainKnownCallArgumentTypes(arguments, functionType);
        List<int> argumentTemps = [];
        List<HandedOverDictionaryArgument> handedOver = [];
        TypeRef resultType = functionType;
        foreach (Expr argument in arguments)
        {
            resultType = Prune(resultType);
            if (resultType is TypeRef.TVar)
            {
                Unify(resultType, new TypeRef.TFun(NewTypeVar(), NewTypeVar()));
                resultType = Prune(resultType);
            }
            if (resultType is not TypeRef.TFun function)
            {
                ReportDiagnostic(span, $"'{functionName}' applied to too many arguments.", DiagnosticCodes.TypeMismatch);
                return null;
            }
            (int argumentTemp, TypeRef argumentType) =
                TryLowerTraitDictionaryFunctionValue(argument, function.Arg)
                ?? LowerConstrainedCallArgument(
                    argument,
                    LoweredValueRequest.None.WithCallerReportedExpectedType(function.Arg)).AsPair();
            argumentTemp = CopyArgumentOfConstrainedStageIntoArena(
                argument, argumentTemp, argumentType, function, arguments.Count - argumentTemps.Count - 1);
            int ownerTemp = DuplicatePerceusPatternOwnerForAggregate(argument, argumentTemp);
            if (ownerTemp != argumentTemp)
            {
                handedOver.Add(new HandedOverDictionaryArgument(ownerTemp, function.Arg, Marker: true, ResultCannotReach: DictionaryCallResultCannotReach(functionName, argumentTemps.Count)));
            }
            int keptTemp = RetainOwnedDictionaryCallArgumentKeptByResult(
                functionName, argumentTemps.Count, argument, ownerTemp, function.Arg);
            if (keptTemp != ownerTemp)
            {
                handedOver.Add(new HandedOverDictionaryArgument(keptTemp, function.Arg, Marker: false));
            }
            else if (HandsFreshDictionaryCallArgumentOver(argument, argumentTemp, ownerTemp))
            {
                handedOver.Add(new HandedOverDictionaryArgument(argumentTemp, function.Arg, Marker: false, Fresh: true));
            }
            argumentTemps.Add(keptTemp);
            Unify(function.Arg, argumentType);
            SubsumeCalleeRow(function.Row, span);
            resultType = function.Ret;
        }
        return (argumentTemps, resultType, handedOver);
    }

    /// <summary>
    /// A reference a constrained call's argument took for the callee's result: a pattern owner's
    /// marker (<see cref="DuplicatePerceusPatternOwnerForAggregate"/>), a real retain only once the
    /// owner is placed, or a retain of an owned value
    /// (<see cref="RetainOwnedDictionaryCallArgumentKeptByResult"/>). A fresh one is the argument
    /// itself, a call's owned result.
    /// </summary>
    private readonly record struct HandedOverDictionaryArgument(int Temp, TypeRef Type, bool Marker, bool ResultCannotReach = false, bool Fresh = false);

    // A fresh reference-counted argument (a call's owned result) passed to a constrained callee
    // whose result does not keep it whole: the callee borrows it, and nothing else releases the
    // caller's reference, so it goes to an owned slot like a reference taken for the result.
    private bool HandsFreshDictionaryCallArgumentOver(Expr argument, int argumentTemp, int ownerTemp)
        => Environment.GetEnvironmentVariable("GRC_NO_DICTFRESHARG") is null
            && ownerTemp == argumentTemp
            && IsFreshRuntimeArgument(argument, argumentTemp);

    /// <summary>
    /// The owned slot a pattern owner's marker goes to: it holds zero until the marker turns out to
    /// be a real retain. One taken for the cell that replaces a loop parameter names the parameter: a
    /// parameter that became reference counted has the cell copied at the back edge, which settles
    /// the retain itself, so the slot keeps its zero.
    /// </summary>
    private sealed record HandedOverMarkerSlot(List<IrInst> Body, int MarkerTemp, int Slot, int ZeroTemp, (TcoContext Loop, int Slot)? ArenaParameter = null);

    private readonly List<HandedOverMarkerSlot> _handedOverMarkerSlots = [];

    /// <summary>
    /// A constrained callee neither adopts an argument nor reports whether it did, and its result
    /// is an arena value that never releases what it holds: the reference taken for that result
    /// goes to an owned slot, released once the function's result or the loop's successors hold
    /// references of their own, as an ordinary call's handed-over argument does.
    /// A result of unresolved layout (a generic body applying a constrained callee) may hold the
    /// argument as anything: the slot is released only where the function's own result is out of
    /// that call's reach.
    /// </summary>
    private void HandOverDictionaryCallArgumentsToOwnedSlots(List<HandedOverDictionaryArgument> handedOver, TypeRef resultType)
    {
        if (!GeneralRcEnabled
            || Environment.GetEnvironmentVariable("GRC_NO_DICTHANDEDSLOT") is not null
            || (ContainsUnresolvedLayoutType(Prune(resultType), []) && Environment.GetEnvironmentVariable("GRC_NO_DICTUNRESOLVEDSLOT") is not null))
        {
            return;
        }

        foreach (HandedOverDictionaryArgument argument in handedOver)
        {
            TypeRef valueType = Prune(argument.Type);
            if (!KeepsDictionaryCallArgumentInOwnedSlot(valueType, resultType)
                && !(argument.Fresh && KeepsFreshClosureBehindClosureFreeResult(valueType, resultType)))
            {
                continue;
            }

            int ownedSlot = NewLocal();
            int predecessorSlot = Environment.GetEnvironmentVariable("GRC_NO_DICTSLOTPREDECESSOR") is null
                ? SaveGeneralRcOwnedPredecessor(ownedSlot)
                : -1;
            int storedTemp = argument.Temp;
            if (argument.Marker)
            {
                storedTemp = NewTemp();
                Emit(new IrInst.LoadConstInt(storedTemp, 0));
            }

            Emit(new IrInst.StoreLocal(ownedSlot, storedTemp));
            if (argument.Marker)
            {
                _handedOverMarkerSlots.Add(new HandedOverMarkerSlot(_inst, argument.Temp, ownedSlot, storedTemp));
            }

            GeneralRcOwnedSlot owned = RegisterGeneralRcOwnedSlot(ownedSlot, valueType);
            RegisterGeneralRcOwnedPredecessor(predecessorSlot, valueType, owned.Binders, ownedSlot);
            if (argument.ResultCannotReach)
            {
                EmitGeneralRcOwnedSlotDrops([owned]);
            }
        }
    }

    // A constrained callee whose result provably never holds the argument at this position, as
    // itself or as any of its parts (`lookup(key)(entries)` returns a value of `entries`): the
    // reference a pattern owner took for the result is released right after the call. Parked, it
    // waited for successors to hold references of their own, which a loop arm keeping the call's
    // arena result in its accumulator never did.
    private bool DictionaryCallResultCannotReach(string functionName, int realIndex)
        => Environment.GetEnvironmentVariable("GRC_NO_DICTUNREACHEDRELEASE") is null
            && GetOwnershipSummary(functionName) is { } summary
            && realIndex < summary.Parameters.Count
            && summary.ResultReachFacts.ReachEnumerated
            && !summary.ResultReaches(summary.Parameters[realIndex]);

    /// <summary>
    /// Once the function's pattern owners are placed, a marker handed over to an owned slot that
    /// became a real retain is stored into it; one that stayed an identity took no reference.
    /// </summary>
    private void SettleHandedOverMarkerSlots()
    {
        for (int index = _handedOverMarkerSlots.Count - 1; index >= 0; index--)
        {
            HandedOverMarkerSlot entry = _handedOverMarkerSlots[index];
            if (!ReferenceEquals(entry.Body, _inst))
            {
                continue;
            }

            _handedOverMarkerSlots.RemoveAt(index);
            bool settledByBackEdge = entry.ArenaParameter is { } parameter && parameter.Loop.IsRuntimeManagedSlot(parameter.Slot);
            bool retained = !settledByBackEdge && _inst.Exists(instruction =>
                instruction is IrInst.RcDup { RuntimeManaged: true } duplicate && duplicate.Target == entry.MarkerTemp);
            int storeIndex = _inst.FindIndex(instruction => instruction is IrInst.StoreLocal store && store.Slot == entry.Slot && store.Source == entry.ZeroTemp);
            if (retained && storeIndex >= 0)
            {
                _inst[storeIndex] = new IrInst.StoreLocal(entry.Slot, entry.MarkerTemp);
            }
        }
    }

    private (int Temp, TypeRef Type) BuildTraitDictionary(TraitEvidencePlan plan, TextSpan span)
    {
        // Static evidence is compiler-generated support data, not a reconstruction of the source
        // value currently being matched. It must never consume a live Perceus token from that
        // source value: a dictionary tuple or one of its default-method closures can have a wholly
        // different layout and lifetime. Preserve the source tokens for the surrounding expression.
        ReuseToken[] sourceReuseTokens = _reuseTokens.ToArray();
        bool sourceInSpecialization = _inSpecialization;
        string? sourceSpecializingLinearParam = _specializingLinearParam;
        string? sourceSpecializingReuseLabel = _specializingReuseLabel;
        IReadOnlyList<TypeRef>? sourceConcreteParamTypes = _specializationConcreteParamTypes;
        int sourceParamCursor = _specializationParamCursor;
        HashSet<string>? sourceFreshInputNames = _specFreshInputNames;
        bool sourceSuppressHover = _suppressHoverRecording;
        int instructionStart = _inst.Count;
        _reuseTokens.Clear();
        _inSpecialization = false;
        _specializingLinearParam = null;
        _specializingReuseLabel = null;
        _specializationConcreteParamTypes = null;
        _specializationParamCursor = 0;
        _specFreshInputNames = null;
        // An implementation's methods are source code at the implemented type: a dictionary built inside a
        // type copy (whose own hovers are suppressed) may be the only lowering of them.
        _suppressHoverRecording = false;
        try
        {
            (int Temp, TypeRef Type) dictionary =
                BuildTraitDictionary(plan, span, new HashSet<string>(StringComparer.Ordinal));
            foreach (IrInst instruction in _inst.Skip(instructionStart))
            {
                if (instruction is IrInst.Alloc or IrInst.MakeClosure or IrInst.MakeClosureStack)
                {
                    _traitEvidenceConstructionInstructions.Add(instruction);
                }
            }
            return dictionary;
        }
        finally
        {
            _reuseTokens.Clear();
            _reuseTokens.AddRange(sourceReuseTokens);
            _inSpecialization = sourceInSpecialization;
            _specializingLinearParam = sourceSpecializingLinearParam;
            _specializingReuseLabel = sourceSpecializingReuseLabel;
            _specializationConcreteParamTypes = sourceConcreteParamTypes;
            _specializationParamCursor = sourceParamCursor;
            _specFreshInputNames = sourceFreshInputNames;
            _suppressHoverRecording = sourceSuppressHover;
        }
    }

    private (int Temp, TypeRef Type) BuildTraitDictionary(
        TraitEvidencePlan plan,
        TextSpan span,
        HashSet<string> includedTraits)
    {
        if (plan is TraitEvidencePlan.Parameter parameter)
        {
            ActiveTraitDictionaryParameter? active =
                FindActiveTraitDictionaryParameter(parameter.Constraint);
            if (active is not null)
            {
                return LowerExpr(new Expr.Var(active.ParameterName)).AsPair();
            }
            ReportDiagnostic(
                span,
                $"No hidden dictionary parameter supplies abstract requirement '{FormatTraitConstraint(parameter.Constraint)}'.",
                InvalidTraitDeclarationCode);
            return (EmitDummyTemp(), new TypeRef.TNever());
        }

        TraitEvidencePlan.Instance implementation = (TraitEvidencePlan.Instance)plan;
        includedTraits.Add(implementation.Goal.Trait.QualifiedName);
        Dictionary<string, (int Temp, TypeRef Type)> methodValues = new(StringComparer.Ordinal);
        _scopes.Push(_scopes.Peek());
        foreach (TraitMethodSymbol method in OrderTraitMethodsForConstruction(implementation, span))
        {
            (int Temp, TypeRef Type) methodValue = BuildTraitImplementationMethod(implementation, method, span);
            methodValues[method.Name] = methodValue;
            int slot = NewLocal();
            Emit(new IrInst.StoreLocal(slot, methodValue.Temp));
            string bindingName = TraitImplementationMethodBindingName(implementation.Goal.Trait, method.Name);
            _selectedTraitMethodBindings.Add(bindingName);
            SetCurrentScopeBinding(
                bindingName,
                new Binding.Local(slot, methodValue.Type, method.Span));
        }
        _scopes.Pop();
        List<(int Temp, TypeRef Type)> fields = implementation.Goal.Trait.Methods.Values
            .OrderBy(candidate => candidate.Name, StringComparer.Ordinal)
            .Select(method => methodValues[method.Name])
            .ToList();
        foreach (TraitEvidencePlan supertrait in implementation.Supertraits)
        {
            if (includedTraits.Add(supertrait.Goal.Trait.QualifiedName))
            {
                fields.Add(BuildTraitDictionary(supertrait, span, includedTraits));
            }
        }
        return PackTraitDictionaryFields(fields);
    }

    private IReadOnlyList<TraitMethodSymbol> OrderTraitMethodsForConstruction(
        TraitEvidencePlan.Instance plan,
        TextSpan span)
    {
        if (_traitMethodConstructionOrders.TryGetValue(
                plan.SelectedInstance,
                out IReadOnlyList<TraitMethodSymbol>? cached))
        {
            return cached;
        }

        List<TraitMethodSymbol> ordered = [];
        Dictionary<string, int> states = new(StringComparer.Ordinal);
        bool hasCycle = false;
        void Visit(TraitMethodSymbol method, List<string> trace)
        {
            int state = states.GetValueOrDefault(method.Name);
            if (state == 2)
            {
                return;
            }
            if (state == 1)
            {
                hasCycle = true;
                ReportDiagnostic(
                    span,
                    $"Trait method dependency cycle while constructing '{plan.Goal.Trait.Name}': {string.Join(" -> ", trace.Append(method.Name))}.",
                    TraitCycleCode);
                return;
            }
            states[method.Name] = 1;
            Expr? body = plan.SelectedInstance.MethodImplementations.GetValueOrDefault(method.Name)
                ?? method.DefaultImplementation;
            foreach (string dependency in CollectSelectedTraitMethodDependencies(body, plan.Goal.Trait)
                         .OrderBy(name => name, StringComparer.Ordinal))
            {
                if (string.Equals(dependency, method.Name, StringComparison.Ordinal))
                {
                    if (!plan.SelectedInstance.MethodImplementations.ContainsKey(method.Name))
                    {
                        ReportDiagnostic(
                            span,
                            $"Default method '{plan.Goal.Trait.Name}.{method.Name}' depends on itself without an implementation override.",
                            TraitCycleCode);
                    }
                    continue;
                }
                if (plan.Goal.Trait.Methods.TryGetValue(dependency, out TraitMethodSymbol? dependencyMethod))
                {
                    Visit(dependencyMethod, [.. trace, method.Name]);
                }
            }
            states[method.Name] = 2;
            ordered.Add(method);
        }
        foreach (TraitMethodSymbol method in plan.Goal.Trait.Methods.Values
                     .OrderBy(candidate => candidate.Name, StringComparer.Ordinal))
        {
            Visit(method, []);
        }
        return CacheTraitMethodConstructionOrder(plan.SelectedInstance, ordered, hasCycle);
    }

    private IReadOnlyList<TraitMethodSymbol> CacheTraitMethodConstructionOrder(
        TraitInstanceSymbol instance,
        IEnumerable<TraitMethodSymbol> ordered,
        bool hasCycle)
    {
        IReadOnlyList<TraitMethodSymbol> result = ordered
            .DistinctBy(method => method.Name, StringComparer.Ordinal)
            .ToArray();
        if (!hasCycle)
        {
            _traitMethodConstructionOrders[instance] = result;
        }
        return result;
    }

    private IEnumerable<string> CollectSelectedTraitMethodDependencies(Expr? expression, TraitSymbol trait)
    {
        if (expression is null)
        {
            return [];
        }
        if (_selectedTraitMethodDependencies.TryGetValue(
                expression,
                out Dictionary<TraitSymbol, string[]>? byTrait)
            && byTrait.TryGetValue(trait, out string[]? cached))
        {
            return cached;
        }

        HashSet<string> dependencies = new(StringComparer.Ordinal);
        void Visit(Expr current)
        {
            if (current is Expr.QualifiedVar reference
                && TryGetTraitMethod(reference, out TraitSymbol referencedTrait, out TraitMethodSymbol method)
                && string.Equals(referencedTrait.QualifiedName, trait.QualifiedName, StringComparison.Ordinal))
            {
                dependencies.Add(method.Name);
            }
            _ = MapChildExpressions(current, child =>
            {
                Visit(child);
                return child;
            });
        }
        Visit(expression);
        string[] result = [.. dependencies];
        byTrait ??= new Dictionary<TraitSymbol, string[]>(
            ReferenceEqualityComparer.Instance);
        byTrait[trait] = result;
        _selectedTraitMethodDependencies[expression] = byTrait;
        return result;
    }

    private static string TraitImplementationMethodBindingName(TraitSymbol trait, string method) =>
        $"__trait_selected_{trait.Name}_{method}";

    private (int Temp, TypeRef Type) BuildTraitImplementationMethod(
        TraitEvidencePlan.Instance plan,
        TraitMethodSymbol method,
        TextSpan span)
    {
        Expr? implementation = plan.SelectedInstance.MethodImplementations.GetValueOrDefault(method.Name)
            ?? method.DefaultImplementation;
        if (implementation is null)
        {
            ReportDiagnostic(
                span,
                $"Implementation of '{plan.Goal.Trait.Name}' has no method '{method.Name}'.",
                InvalidTraitImplementationDeclarationCode);
            return (EmitDummyTemp(), new TypeRef.TNever());
        }

        IReadOnlyDictionary<string, TypeRef> traitSubstitution = plan.Goal.Trait.TypeParameters
            .Select((parameter, index) => (parameter.Name, Type: plan.Goal.TypeArgs[index]))
            .ToDictionary(item => item.Name, item => item.Type, StringComparer.Ordinal);
        TypeRef expectedType = SubstituteTraitParameters(method.Scheme.Body, traitSubstitution);
        string selfName = EnterActiveTraitImplementation(plan.Goal, method.Name, expectedType);
        Expr loweredImplementation = RewriteSelectedTraitMethodReferences(
            implementation,
            plan,
            method,
            selfName);
        IReadOnlyList<TypeRef>? savedTypes = _annotationParamTypes;
        int savedCursor = _annotationParamCursor;
        Expr.Lambda? savedTarget = _annotationTargetLambda;
        Expr.Lambda? loweredLambda = FindSelectedImplementationLambda(loweredImplementation);
        if (loweredLambda is not null)
        {
            _annotationParamTypes = PeelAnnotationParamTypes(expectedType, CountLambdaChain(loweredLambda));
            _annotationParamCursor = 0;
            _annotationTargetLambda = loweredLambda;
        }
        PushTraitConstraintScope();
        Dictionary<string, TypeRef>? savedTypeParameterScope = _typeExprParamScope;
        _typeExprParamScope = ResolveSelectedMethodTypeParameterScope(
            plan, method, traitSubstitution);
        (int methodTemp, TypeRef methodType) methodValue =
            LowerSelectedTraitMethodImplementation(plan, method, loweredImplementation, selfName, savedTypeParameterScope);
        IReadOnlyList<TraitConstraint> methodRequirements = PopTraitConstraintScope();
        _annotationParamTypes = savedTypes;
        _annotationParamCursor = savedCursor;
        _annotationTargetLambda = savedTarget;
        using (PushDiagnosticSpan(GetSpan(implementation)))
        {
            Unify(expectedType, methodValue.methodType);
        }
        foreach (TraitConstraint requirement in methodRequirements)
        {
            _ = ResolveTraitEvidence(requirement, span, [], 0);
        }
        return (methodValue.methodTemp, Prune(expectedType));
    }

    // Lowers the rewritten implementation under the active self-tie, offering its lambda for
    // sharing when the plan is concrete, and restores the active-implementation state afterwards.
    private (int Temp, TypeRef Type) LowerSelectedTraitMethodImplementation(
        TraitEvidencePlan.Instance plan,
        TraitMethodSymbol method,
        Expr loweredImplementation,
        string selfName,
        Dictionary<string, TypeRef>? savedTypeParameterScope)
    {
        _pendingSharedTraitMethodLambda = SharedTraitMethodLambdaKey(plan, method) is { } sharedKey
            ? (sharedKey, selfName)
            : null;
        try
        {
            return LowerExpr(loweredImplementation).AsPair();
        }
        finally
        {
            _pendingSharedTraitMethodLambda = null;
            _activeTraitImplementationMethods.RemoveAt(_activeTraitImplementationMethods.Count - 1);
            _generatedTraitRecursiveTypes.Remove(selfName);
            _typeExprParamScope = savedTypeParameterScope;
        }
    }

    // The sharing key of a concrete instance method's implementation lambda: the goal, the method,
    // and the construction context the lambda's captures depend on — the enclosing instances
    // whose self-ties a nested construction may reach back to, the hidden dictionary parameters
    // every lambda captures while they are active, and the coroutine placement of the body. A
    // plan that still needs a hidden parameter is never shared: its body reads that site's own
    // evidence. The discovery pass shares too: its elaborations come from top-level bindings,
    // never from inside an implementation body.
    private string? SharedTraitMethodLambdaKey(TraitEvidencePlan.Instance plan, TraitMethodSymbol method)
    {
        if (!IsFullyConcreteEvidence(plan))
        {
            return null;
        }

        var key = new System.Text.StringBuilder();
        key.Append(TraitConstraint.StableKey(plan.Goal)).Append('|').Append(method.Name).Append('|');
        foreach (ActiveTraitImplementationMethod active in _activeTraitImplementationMethods)
        {
            key.Append(active.BindingName).Append(',');
        }
        key.Append('|');
        foreach (string parameter in _activeTraitDictionaryParameters
                     .OrderBy(item => item.Key, StringComparer.Ordinal)
                     .SelectMany(item => item.Value)
                     .Select(active => active.ParameterName))
        {
            key.Append(parameter).Append(',');
        }
        key.Append('|').Append(_inCoroutineBody ? 'c' : 'p');
        return key.ToString();
    }

    private Dictionary<string, TypeRef> ResolveSelectedImplementationSubstitution(
        TraitEvidencePlan.Instance plan)
    {
        var substitution = new Dictionary<string, TypeRef>(StringComparer.Ordinal);
        if (MatchInstanceHeadTypes(
                plan.SelectedInstance.Head.TypeArgs,
                plan.Goal.TypeArgs,
                substitution))
        {
            return substitution;
        }

        throw new InvalidOperationException(
            $"Selected implementation head no longer matches '{FormatTraitConstraint(plan.Goal)}'.");
    }

    private Dictionary<string, TypeRef> ResolveSelectedMethodTypeParameterScope(
        TraitEvidencePlan.Instance plan,
        TraitMethodSymbol method,
        IReadOnlyDictionary<string, TypeRef> traitSubstitution) =>
        plan.SelectedInstance.MethodImplementations.ContainsKey(method.Name)
            ? ResolveSelectedImplementationSubstitution(plan)
            : traitSubstitution.ToDictionary(
                item => item.Key,
                item => item.Value,
                StringComparer.Ordinal);

    private static Expr.Lambda? FindSelectedImplementationLambda(Expr expression) =>
        expression switch
        {
            Expr.Lambda lambda => lambda,
            Expr.Let binding => FindSelectedImplementationLambda(binding.Body),
            Expr.LetRecursive binding => FindSelectedImplementationLambda(binding.Value),
            _ => null,
        };

    private string EnterActiveTraitImplementation(
        TraitConstraint constraint,
        string method,
        TypeRef expectedType)
    {
        // Unique per constructed goal, not just per trait+method: building this instance's own
        // method can nest inside building another instance of the SAME trait+method (for example
        // Show(List(a))'s recursive `Show.show(tail)` and a self-referential ADT's own Show, whose
        // List(Self) field needs Show(List(Self)) again). A name shared across nesting levels lets
        // the inner LetRecursive shadow the outer one, so a reference correctly identified (via
        // FindActiveTraitImplementationMethod's type-aware match) as belonging to the OUTER
        // instance resolves, lexically, to the INNER instance's own self-closure instead —
        // silently calling the wrong instance's dictionary on a value of the wrong shape (or, once
        // made unreachable that way, "Undefined variable"). The ordinal is assigned once per goal
        // and method, so every construction of the same dictionary binds the same tie name and a
        // shared implementation lambda captures it under one name at every site.
        string ordinalKey = TraitConstraint.StableKey(constraint) + "|" + method;
        if (!_activeTraitImplementationOrdinals.TryGetValue(ordinalKey, out int ordinal))
        {
            ordinal = _activeTraitImplementationOrdinals.Count;
            _activeTraitImplementationOrdinals[ordinalKey] = ordinal;
        }
        string selfName = $"__trait_impl_{constraint.Trait.Name}_{method}_{ordinal}";
        // A method is made again inside itself for a part that reaches its type through another one
        // (`Node(List(Tree))`), once per way there; without end, its reference to itself was missed.
        System.Diagnostics.Debug.Assert(
            _activeTraitImplementationMethods.Count(active => string.Equals(active.BindingName, selfName, StringComparison.Ordinal)) < 16,
            $"The method {method} of {FormatTraitConstraint(constraint)} is lowered inside itself without end.");
        _activeTraitImplementationMethods.Add(new ActiveTraitImplementationMethod(constraint, method, selfName));
        _generatedTraitRecursiveTypes[selfName] = expectedType;
        return selfName;
    }

    private Expr RewriteSelectedTraitMethodReferences(
        Expr implementation,
        TraitEvidencePlan.Instance plan,
        TraitMethodSymbol method,
        string selfName)
    {
        TraitSymbol trait = plan.Goal.Trait;
        Expr Rewrite(Expr current)
        {
            if (current is Expr.QualifiedVar reference
                && IsSelectedTraitMethodReference(reference, trait, out TraitMethodSymbol referencedMethod))
            {
                if (string.Equals(referencedMethod.Name, method.Name, StringComparison.Ordinal))
                {
                    return current;
                }
                return new Expr.Var(TraitImplementationMethodBindingName(trait, referencedMethod.Name));
            }

            if (current is Expr.Lambda or Expr.Let or Expr.LetResult or Expr.LetRecursive)
            {
                return RewriteTraitBindingChain(current, Rewrite);
            }

            return MapChildExpressions(current, Rewrite);
        }

        // Always tie this instance's own binding, even when nothing in its own source literally
        // spells its trait+method name: a co-recursive pair of instances (e.g. the stdlib's
        // Eq(List(a)) requires {Eq(a)}, instantiated at a self-referential a=T whose own derived
        // Eq requires Eq(List(T)) again) can only terminate if at least one side of the pair has
        // a real, referenceable binding to close the loop through — skipping the tie whenever an
        // instance's own body has no direct self-reference left every such instance permanently
        // unaddressable, so the pair rebuilds each other without bound.
        Expr rewritten = Rewrite(implementation);
        TextSpan span = AstSpans.GetOrDefault(implementation);
        Expr.Var selfReference = new(selfName);
        AstSpans.Set(selfReference, span);
        Expr.LetRecursive recursiveImplementation = new(selfName, rewritten, selfReference);
        AstSpans.Set(recursiveImplementation, span);
        AstSpans.SetLetRecursiveName(recursiveImplementation, span);
        return recursiveImplementation;
    }

    private static Expr RewriteTraitBindingChain(Expr first, Func<Expr, Expr> rewrite)
    {
        List<Func<Expr, Expr>> rebuild = [];
        Expr current = first;
        while (TryPrepareTraitBindingRewrite(current, rewrite, rebuild, out Expr body))
        {
            current = body;
        }

        Expr rewritten = rewrite(current);
        for (int index = rebuild.Count - 1; index >= 0; index--)
        {
            rewritten = rebuild[index](rewritten);
        }
        return rewritten;
    }

    private static bool TryPrepareTraitBindingRewrite(
        Expr current,
        Func<Expr, Expr> rewrite,
        List<Func<Expr, Expr>> rebuild,
        out Expr body)
    {
        switch (current)
        {
            case Expr.Lambda lambda:
                rebuild.Add(next => CopyLambdaSpans(lambda, new Expr.Lambda(lambda.ParamName, next)
                {
                    ParamAnnotation = lambda.ParamAnnotation,
                }));
                body = lambda.Body;
                return true;
            case Expr.Let binding:
                Expr value = rewrite(binding.Value);
                rebuild.Add(next => CopyLetSpans(binding, new Expr.Let(binding.Name, value, next)
                {
                    TypeAnnotation = binding.TypeAnnotation,
                    Requires = binding.Requires,
                    SugarParams = binding.SugarParams,
                }));
                body = binding.Body;
                return true;
            case Expr.LetResult binding:
                Expr resultValue = rewrite(binding.Value);
                rebuild.Add(next => CopyLetResultSpans(
                    binding,
                    new Expr.LetResult(binding.Name, resultValue, next)));
                body = binding.Body;
                return true;
            case Expr.LetRecursive binding:
                Expr recursiveValue = rewrite(binding.Value);
                rebuild.Add(next => CopyLetRecursiveSpans(
                    binding,
                    new Expr.LetRecursive(binding.Name, recursiveValue, next)
                    {
                        TypeAnnotation = binding.TypeAnnotation,
                        Requires = binding.Requires,
                        SugarParams = binding.SugarParams,
                    }));
                body = binding.Body;
                return true;
            default:
                body = current;
                return false;
        }
    }

    private bool IsSelectedTraitMethodReference(
        Expr.QualifiedVar reference,
        TraitSymbol selectedTrait,
        out TraitMethodSymbol method)
    {
        if (TryGetTraitMethod(reference, out TraitSymbol referencedTrait, out method)
            && string.Equals(
                referencedTrait.QualifiedName,
                selectedTrait.QualifiedName,
                StringComparison.Ordinal))
        {
            return true;
        }

        bool namesSelectedTrait = string.Equals(
                reference.Module,
                selectedTrait.Name,
                StringComparison.Ordinal)
            || string.Equals(
                reference.Module,
                selectedTrait.QualifiedName,
                StringComparison.Ordinal)
            || reference.Module.EndsWith($".{selectedTrait.Name}", StringComparison.Ordinal);
        return namesSelectedTrait
            && selectedTrait.Methods.TryGetValue(reference.Name, out method!);
    }

    private IEnumerable<string> CollectActiveTraitMethodCaptures(Expr expression)
    {
        if (_activeTraitImplementationMethods.Count == 0)
        {
            return [];
        }

        HashSet<string> captures = new(StringComparer.Ordinal);
        Stack<Expr> pending = new();
        pending.Push(expression);
        while (pending.TryPop(out Expr? current))
        {
            if (current is Expr.QualifiedVar reference)
            {
                foreach (ActiveTraitImplementationMethod active in _activeTraitImplementationMethods)
                {
                    if (string.Equals(reference.Name, active.Method, StringComparison.Ordinal)
                        && IsSelectedTraitMethodReference(reference, active.Constraint.Trait, out _))
                    {
                        captures.Add(active.BindingName);
                    }
                }
            }
            _ = MapChildExpressions(current, child =>
            {
                pending.Push(child);
                return child;
            });
        }
        return captures;
    }

    private IEnumerable<string> CollectActiveTraitDictionaryOperatorCaptures(Expr expression, bool includeDictionary = false)
    {
        if (_activeTraitDictionaryParameters.Count == 0)
        {
            return [];
        }

        return CollectActiveTraitDictionaryOperatorCapturesCore(expression, includeDictionary);
    }

    private IEnumerable<string> CollectActiveTraitDictionaryOperatorCapturesCore(Expr expression, bool includeDictionary)
    {
        HashSet<string> captures = new(StringComparer.Ordinal);
        void Visit(Expr current)
        {
            (string Trait, string Method)? mapped = current is Expr.QualifiedVar reference
                && TryGetTraitMethod(reference, out TraitSymbol explicitTrait, out TraitMethodSymbol explicitMethod)
                    ? (explicitTrait.QualifiedName, explicitMethod.Name)
                    : current switch
                    {
                        Expr.Add => ("Add", "add"),
                        Expr.Subtract { Left: Expr.IntLit { Value: 0 } } => ("Negate", "negate"),
                        Expr.Subtract => ("Subtract", "subtract"),
                        Expr.Multiply => ("Multiply", "multiply"),
                        Expr.Divide => ("Divide", "divide"),
                        Expr.Modulo => ("Remainder", "remainder"),
                        Expr.LogicalNot => ("Not", "not"),
                        Expr.BitwiseAnd => ("BitAnd", "bitAnd"),
                        Expr.BitwiseOr => ("BitOr", "bitOr"),
                        Expr.BitwiseXor => ("BitXor", "bitXor"),
                        Expr.ShiftLeft => ("ShiftLeft", "shiftLeft"),
                        Expr.ShiftRight => ("ShiftRight", "shiftRight"),
                        Expr.BitwiseNot => ("BitwiseNot", "bitwiseNot"),
                        Expr.Equal => ("Eq", "equal"),
                        Expr.NotEqual => ("Eq", "notEqual"),
                        Expr.LessThan => ("Ord", "less"),
                        Expr.LessOrEqual => ("Ord", "lessOrEqual"),
                        Expr.GreaterThan => ("Ord", "greater"),
                        Expr.GreaterOrEqual => ("Ord", "greaterOrEqual"),
                        _ => null,
                    };
            if (mapped is { } operation)
            {
                AddTraitOperatorCaptures(operation, includeDictionary, captures);
            }
            _ = MapChildExpressions(current, child =>
            {
                Visit(child);
                return child;
            });
        }
        Visit(expression);
        return captures;
    }

    private void AddTraitOperatorCaptures((string Trait, string Method) operation, bool includeDictionary, HashSet<string> captures)
    {
        foreach ((string qualifiedName, List<ActiveTraitDictionaryParameter> parameters) in _activeTraitDictionaryParameters)
        {
            if (!string.Equals(qualifiedName, operation.Trait, StringComparison.Ordinal)
                && !qualifiedName.EndsWith($".{operation.Trait}", StringComparison.Ordinal))
            {
                continue;
            }
            foreach (ActiveTraitDictionaryParameter parameter in parameters)
            {
                captures.Add(TraitMethodParameterName(parameter.Metadata.Shape, operation.Method));
                if (includeDictionary)
                {
                    captures.Add(parameter.ParameterName);
                }
            }
        }
    }

    private (int Temp, TypeRef Type) PackTraitDictionaryFields(
        IReadOnlyList<(int Temp, TypeRef Type)> fields)
    {
        if (fields.Count == 1)
        {
            return fields[0];
        }
        int dictionaryTemp = NewTemp();
        Emit(new IrInst.Alloc(dictionaryTemp, fields.Count * 8));
        for (int index = 0; index < fields.Count; index++)
        {
            Emit(new IrInst.StoreMemOffset(dictionaryTemp, index * 8, fields[index].Temp));
        }
        return (dictionaryTemp, new TypeRef.TTuple(fields.Select(field => field.Type).ToArray()));
    }

    private (int Temp, TypeRef Type) SelectTraitDictionaryMethod(
        (int Temp, TypeRef Type) dictionary,
        TraitSymbol trait,
        TraitMethodSymbol method)
    {
        TraitMethodSymbol[] methods = trait.Methods.Values
            .OrderBy(candidate => candidate.Name, StringComparer.Ordinal)
            .ToArray();
        int index = Array.FindIndex(methods, candidate => string.Equals(
            candidate.Name,
            method.Name,
            StringComparison.Ordinal));
        if (methods.Length + trait.Supertraits.Count == 1)
        {
            return dictionary;
        }
        TypeRef fieldType = dictionary.Type is TypeRef.TTuple tuple
            ? tuple.Elements[index]
            : new TypeRef.TNever();
        int methodTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(methodTemp, dictionary.Temp, index * 8));
        return (methodTemp, fieldType);
    }
}
