using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// Type copies of trait-constrained generic functions. A dictionary-passing body is compiled once with
/// its evidence and every value of a constrained type variable abstract, so what it allocates around
/// those values (the closure an evidence application returns, an option holding an abstract element)
/// stays outside the reference-counting contract. Every dictionary-passing top-level function is
/// therefore a constrained specialization candidate, whether or not its generic body declined
/// anything: a call that settles its parameter types runs a copy where each trait goal resolves to its
/// instance and no dictionary is passed.
/// </summary>
public sealed partial class Lowering
{
    // GRC_NO_CONSTRAINEDTYPECOPIES: register every dictionary-passing top-level function.
    private static bool ConstrainedTypeCopiesEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CONSTRAINEDTYPECOPIES") is null;

    // A dictionary-passing function whose every constrained type variable occurs in its own curried
    // parameters: a call that settles those parameters settles each trait goal. One whose constraint
    // lives only in its result (a function returned at an open type) keeps the dictionary path.
    private bool ConstrainedTypeCopyEligible(bool usesTraitDictionary, Expr value, TypeScheme? scheme)
    {
        if (!ConstrainedTypeCopiesEnabled || !usesTraitDictionary || value is not Expr.Lambda lambda || scheme is null)
        {
            return false;
        }

        HashSet<int> parameterVariables = [];
        TypeRef stage = Prune(scheme.Body);
        for (int index = 0; index < CountLambdaChain(lambda) && stage is TypeRef.TFun function; index++)
        {
            FtvType(function.Arg, parameterVariables);
            stage = Prune(function.Ret);
        }

        HashSet<int> constraintVariables = [];
        foreach (TraitConstraint constraint in scheme.Constraints)
        {
            foreach (TypeRef argument in constraint.TypeArgs)
            {
                FtvType(argument, constraintVariables);
            }
        }

        return constraintVariables.IsSubsetOf(parameterVariables);
    }
}

public sealed partial class Lowering
{
    // GRC_NO_CONSTRAINEDCOPYCAPTURES: a constrained copy of a function that captures other top-level
    // bindings is lowered in its definition scope with the dictionary-taking closure's capture list.
    private static bool ConstrainedCopyCapturesEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CONSTRAINEDCOPYCAPTURES") is null;

    // A dictionary-passing function's generic closure is the lambda that takes its dictionaries; its
    // environment holds what the function captures. The copy's outermost lambda takes that environment
    // verbatim, so its captures resolve in the definition scope and the call hands it the generic
    // closure's environment.
    private ElementSpecializationCandidate WithDefinitionCaptures(string name, ElementSpecializationCandidate candidate)
    {
        if (!ConstrainedCopyCapturesEnabled
            || _lambdaDepth != 0
            || !_functionNameByLabel.TryGetValue(_lastLoweredLambdaLabel, out string? labelledName)
            || !string.Equals(labelledName, name, StringComparison.Ordinal)
            || !_closureLayoutsByLabel.TryGetValue(_lastLoweredLambdaLabel, out var layout)
            || layout.Records != 0
            || layout.Captures.Count == 0)
        {
            return candidate;
        }

        return candidate with
        {
            Captures = layout.Captures,
            DefinitionScopes = _scopes.ToArray(),
            DefinitionKnownLabels = _knownFunctionLabelsBySlot,
        };
    }

    // The environment a constrained copy's closure takes: the generic closure's, read from the root
    // lowered without its evidence, or none for a function that captures nothing.
    private (int Temp, int SizeBytes) ConstrainedCopyEnvironment(ElementSpecializationCandidate candidate, Expr rootExpression)
    {
        if (candidate.Captures is not { Count: > 0 })
        {
            int none = NewTemp();
            Emit(new IrInst.LoadConstInt(none, 0));
            return (none, 0);
        }

        _constrainedRoutingDepth++;
        try
        {
            ((int genericTemp, _), _) = LowerTraitDictionaryCallRoot(rootExpression);
            return TypeCopyEnvironment(candidate, genericTemp);
        }
        finally
        {
            _constrainedRoutingDepth--;
        }
    }
}

public sealed partial class Lowering
{
    // Whether the call site can read the environment the copy takes: a capturing function's generic
    // closure must be in scope, which it is not inside a copy lowered in an isolated scope.
    private bool ReachesGenericEnvironment(ElementSpecializationCandidate candidate, string name)
        => candidate.Captures is not { Count: > 0 } || Lookup(name) is not null;
}


public sealed partial class Lowering
{
    // GRC_NO_CONSTRAINEDVALUECOPIES: a call argument naming a candidate at settled types is its copy.
    private static bool ConstrainedValueCopiesEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CONSTRAINEDVALUECOPIES") is null;

    /// <summary>
    /// A constrained candidate passed as a call argument whose parameter type settles every one of
    /// the candidate's parameters is passed as its copy: the copy's closure is bound under a fresh
    /// name and the argument is replaced by that name, so every fact the call reads from the argument
    /// (its label, its ownership summary) describes the copy actually passed. Returns null when the
    /// argument keeps the evidence application.
    /// </summary>
    private Expr? TryBindConstrainedCopyArgument(Expr argument, TypeRef parameterType)
    {
        if (!ConstrainedValueCopiesEnabled
            || _constrainedSpecializationCandidates.Count == 0
            || _elementSpecializationDepth >= ElementSpecializationDepthLimit
            || argument is not (Expr.Var or Expr.QualifiedVar)
            || ResolveSpecializableCalleeName(argument) is not { } name
            || !_constrainedSpecializationCandidates.TryGetValue(name, out ConstrainedSpecializationCandidate? constrained)
            || !NamesConstrainedCandidate(name, constrained)
            || !ReachesGenericEnvironment(constrained.Copy, name))
        {
            return null;
        }

        ElementSpecializationCandidate candidate = constrained.Copy;
        List<TypeRef> parameterTypes = CollectAppliedParameterTypes(parameterType, candidate.ChainArity);
        if (parameterTypes.Count != candidate.ChainArity
            || parameterTypes.Exists(ValueTypeRemainsAbstract))
        {
            return null;
        }

        InstantiatedTypeScheme instantiated = InstantiateScheme(constrained.Scheme);
        TypeRef calleeType = instantiated.Body;
        Unify(parameterType, calleeType);
        if (!SettledCopyConstraintsResolve(instantiated.Constraints, argument)
            || GetOrCreateElementSpecialization(candidate, parameterTypes, constrained: true) is not { } label)
        {
            return null;
        }

        NoteConstrainedRoutedRead(constrained);
        (int environmentTemp, int environmentSize) = ConstrainedCopyEnvironment(candidate, argument);
        int closureTemp = NewTemp();
        Emit(new IrInst.MakeClosure(
            closureTemp,
            label,
            environmentTemp,
            environmentSize,
            ReturnsRuntimeManaged: _bodyRuntimeManagedByLabel.GetValueOrDefault(label),
            AcceptsRuntimeManagedArgument: _runtimeNormalizedFunctionArgumentLabels.Contains(label)));
        string rootName = $"__constrained_argument_{_elementSpecializations.Count}_{closureTemp}";
        int slot = NewLocal();
        Emit(new IrInst.StoreLocal(slot, closureTemp));
        _knownFunctionLabelsBySlot[slot] = label;
        _scopes.Push(_scopes.Pop().SetItem(rootName, new Binding.Local(slot, Prune(calleeType))));
        return new Expr.Var(rootName);
    }

    // A copy is made only for types every requirement of the candidate holds at: a concrete requirement
    // with no implementation is reported at the argument (ASH036, as the evidence application reports
    // it) and the argument keeps the evidence application (GRC_NO_SETTLEDCOPYCONSTRAINTCHECK).
    private bool SettledCopyConstraintsResolve(IReadOnlyList<TraitConstraint> constraints, Expr argument)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_SETTLEDCOPYCONSTRAINTCHECK") is not null)
        {
            return true;
        }

        bool resolved = true;
        foreach (TraitConstraint constraint in constraints)
        {
            TraitConstraint goal = PruneTraitConstraint(constraint);
            if (IsConcreteTraitConstraint(goal)
                && ResolveTraitEvidence(goal, AstSpans.GetOrDefault(argument), [], 0) is null)
            {
                resolved = false;
            }
        }
        return resolved;
    }
}

public sealed partial class Lowering
{
    private static bool ThreadsExplicitEvidence(List<Expr> arguments)
        => Environment.GetEnvironmentVariable("GRC_NO_CONSTRAINEDEVIDENCECALLGUARD") is null
            && arguments.Count > 0
            && arguments[0] is Expr.Var { Name: var evidence }
            && evidence.StartsWith("__trait_evidence_", StringComparison.Ordinal);
}

public sealed partial class Lowering
{
    // GRC_NO_CONSTRAINEDPARTIALCOPIES: a partial application of a constrained candidate routes to its
    // copy when the applied parameters settle every constrained type variable. The stage it returns
    // is the copy's closure, whose captures have the call's types: a value it captures is retained
    // like any captured value of a settled type, where the dictionary body's stage holds it raw.
    private static bool ConstrainedPartialCopiesEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CONSTRAINEDPARTIALCOPIES") is null;

    private bool RoutesConstrainedPartialApplication(ElementSpecializationCandidate candidate, int argumentCount)
        => ConstrainedPartialCopiesEnabled
            && argumentCount > 0
            && argumentCount < candidate.ChainArity;
}

public sealed partial class Lowering
{
    // A call whose root resolves to a registered constrained candidate records its parameter types like
    // a labelled generic function's, also where the candidate is in scope under its own name: a
    // literal or a call result then settles a partial application as a variable would
    // (GRC_NO_CONSTRAINEDCALLTYPES).
    private bool NamesRegisteredConstrainedCandidate(string name)
        => Environment.GetEnvironmentVariable("GRC_NO_CONSTRAINEDCALLTYPES") is null
            && (_constrainedSpecializationCandidates.TryGetValue(name, out ConstrainedSpecializationCandidate? constrained)
                    && NamesConstrainedCandidate(name, constrained)
                || NamesConstrainedTopLevelFunctionInDiscovery(name));

    // The discovery pass passes no dictionaries, so a constrained top-level function is an ordinary
    // labelled function there, in scope under its own name: its call sites are recorded for the
    // emitting pass, where it is a candidate.
    private bool NamesConstrainedTopLevelFunctionInDiscovery(string name)
        => _collectInferredTraitElaboration
            && _topLevelFunctionRefs.TryGetValue(name, out var reference)
            && reference.Scheme.Constraints.Count > 0
            && Lookup(name) is Binding.Scheme or Binding.EnvScheme;
}

public sealed partial class Lowering
{
    // GRC_NO_CONSTRAINEDOVERAPPLIEDCOPIES: a call applying more arguments than the candidate's own
    // lambda chain (`adder(4)(5)` where `adder x = given (y) -> x + y`) routes its chain to the copy and
    // applies the rest to the stage the copy returns. A call threading explicit evidence stays the
    // generic body's own dictionary call.
    private static bool RoutesConstrainedOverApplication(ElementSpecializationCandidate candidate, List<Expr> arguments)
        => Environment.GetEnvironmentVariable("GRC_NO_CONSTRAINEDOVERAPPLIEDCOPIES") is null
            && arguments.Count > candidate.ChainArity
            && !ThreadsExplicitEvidence(arguments);
}
