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

        ((int genericTemp, _), _) = LowerTraitDictionaryCallRoot(rootExpression);
        return TypeCopyEnvironment(candidate, genericTemp);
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
            || parameterTypes.Exists(ValueTypeRemainsAbstract)
            || GetOrCreateElementSpecialization(candidate, parameterTypes, constrained: true) is not { } label)
        {
            return null;
        }

        TypeRef calleeType = InstantiateScheme(constrained.Scheme).Body;
        Unify(parameterType, calleeType);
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
    // A binding with a definition site names the candidate only when that site is the candidate's own:
    // a local function of the same shape that shadows it is another function
    // (GRC_NO_CONSTRAINEDDEFINITIONMATCH).
    private static bool SameConstrainedDefinition(Binding binding, ConstrainedSpecializationCandidate constrained)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_CONSTRAINEDDEFINITIONMATCH") is not null
            || binding.DefinitionSpan is not { } span)
        {
            return true;
        }

        TextSpan? own = constrained.Copy.Binder switch
        {
            Expr.Let let => AstSpans.GetLetNameOrDefault(let),
            Expr.LetRecursive letRecursive => AstSpans.GetLetRecursiveNameOrDefault(letRecursive),
            _ => null,
        };
        return own is not { } definition || definition.Equals(span);
    }
}
