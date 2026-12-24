using System.Collections.Immutable;
using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// Type copies of generic functions whose shared body cannot manage what it returns. A generic body
/// is compiled once, and a value whose type is a type variable is an untagged word there: a result
/// whose layout still contains a type variable cannot be normalized at the return, so the body's
/// owned slots stay unreleased. A call that fixes the function's parameter types routes to a copy
/// lowered from the function's own source at those types, where every layout is resolved and the
/// full ownership contract applies. The copy shares the element specialization's cache and body
/// lowering; what it adds is the environment: a top-level function that references other top-level
/// bindings captures them, and the copy is lowered with the generic function's own capture list, so
/// the call site hands it the generic closure's environment unchanged.
/// </summary>
public sealed partial class Lowering
{
    // Copies of functions that return a closure (a curried worker such as Map.setStr's), judged by
    // the closure's final result (GRC_NO_RETURNEDCLOSURETYPECOPIES).
    private static bool ReturnedClosureTypeCopiesEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_RETURNEDCLOSURETYPECOPIES") is null;

    private static bool GenericTypeCopiesEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_GENERICTYPECOPIES") is null;

    // The final capture list and adoption record count of every lowered lambda, by label.
    private readonly Dictionary<string, (IReadOnlyList<string> Captures, int Records)> _closureLayoutsByLabel =
        new(StringComparer.Ordinal);

    // The capture list the next lowered lambda takes verbatim: a type copy's outermost lambda, whose
    // environment is the generic closure's.
    private IReadOnlyList<string>? _forcedCopyCaptures;

    // Labels of type copies, whose captures are never pruned: their layout is the generic closure's.
    private readonly HashSet<string> _forcedCaptureLabels = new(StringComparer.Ordinal);

    private void RecordClosureLayout(string label, IReadOnlyList<string> captures, int recordCount)
    {
        _closureLayoutsByLabel[label] = (captures, recordCount);
        NoteStaticClosureLabel(label, captures, recordCount);
    }

    private bool KeepsForcedCaptures(string label) => _forcedCaptureLabels.Contains(label);

    // The capture list of the lambda being lowered: the forced one when a type copy's outermost
    // lambda is lowered, else null.
    private List<string>? TakeForcedCopyCaptures()
    {
        if (_forcedCopyCaptures is not { } forced)
        {
            return null;
        }

        _forcedCopyCaptures = null;
        return [.. forced];
    }

    /// <summary>
    /// Registers a top-level generic function whose result, once every curried parameter is applied,
    /// holds a type variable inside a list, tuple or named type: the shared body cannot normalize it.
    /// Every variable of that result must occur in a parameter, so the call's parameter types settle
    /// it. A function already registered as an element specialization candidate keeps that role.
    /// </summary>
    private void TryRegisterGenericTypeCopyCandidate(string name, Expr binder, Expr value, TypeScheme? scheme, int unroutedTypeCopyCallsBefore, int unresolvedLetsBefore = int.MaxValue, int abstractResultKeptSlotsBefore = int.MaxValue, int abstractCallResultArgumentsBefore = int.MaxValue)
    {
        if (!GenericTypeCopiesEnabled
            || !_configuration.EnableElementSpecialization
            || _lambdaDepth != 0
            || _elementSpecializationDepth != 0
            || value is not Expr.Lambda lambda
            || scheme is null
            || scheme.Constraints.Count > 0
            || _traitDictionaryFunctions.ContainsKey(name)
            || _dictFunctions.ContainsKey(name)
            || ArrowNeedsCapability(scheme.Body)
            || (_elementSpecializationCandidates.TryGetValue(name, out ElementSpecializationCandidate? existing)
                && ReferenceEquals(existing.Binder, binder)
                && !LeavesResultTypeOpen(scheme.Body, CountLambdaChain(lambda)))
            || !_functionNameByLabel.TryGetValue(_lastLoweredLambdaLabel, out string? labelledName)
            || !string.Equals(labelledName, name, StringComparison.Ordinal)
            || !_closureLayoutsByLabel.TryGetValue(_lastLoweredLambdaLabel, out var layout)
            || layout.Records != 0)
        {
            return;
        }

        int chainArity = CountLambdaChain(lambda);
        bool resultTyped = LeavesResultTypeOpen(scheme.Body, chainArity);
        bool partialOnly = !resultTyped
            && !HasUnresolvedResultLayout(scheme.Body, chainArity)
            && !BindsUnresolvedLayoutLet(unresolvedLetsBefore)
            && !KeepsOwnedSlotsBehindSettledAbstractResult(scheme.Body, chainArity, abstractResultKeptSlotsBefore)
            && !PassesAbstractCallResultArgument(scheme.Body, chainArity, abstractCallResultArgumentsBefore);
        bool settlesInnerCopies = partialOnly && SettlesUnroutedTypeCopyCalls(scheme.Body, chainArity, unroutedTypeCopyCallsBefore);
        partialOnly &= !settlesInnerCopies;
        if (partialOnly && !ReturnedStageCapturesVariable(scheme.Body, chainArity))
        {
            return;
        }

        _elementSpecializationCandidates[name] = new ElementSpecializationCandidate(
            name,
            _lastLoweredLambdaLabel,
            binder,
            lambda,
            chainArity)
        {
            TypeCopy = true,
            ResultTyped = resultTyped,
            Captures = layout.Captures,
            DefinitionScopes = layout.Captures.Count == 0 ? null : _scopes.ToArray(),
            DefinitionKnownLabels = _knownFunctionLabelsBySlot,
            Scheme = scheme,
            PartialOnly = partialOnly,
        };

        NotePartialCopyCandidate(_elementSpecializationCandidates[name]);
    }

    // Whether the final result, past the function's own curried parameters and any closure it returns,
    // holds a type variable below its root, with every variable of it bound by an own parameter.
    private bool HasUnresolvedResultLayout(TypeRef functionType, int arity)
    {
        var parameterVariables = new HashSet<int>();
        TypeRef result = Prune(functionType);
        for (int index = 0; index < arity; index++)
        {
            if (result is not TypeRef.TFun function)
            {
                return false;
            }

            FtvType(function.Arg, parameterVariables);
            result = Prune(function.Ret);
        }

        while (result is TypeRef.TFun returned && ReturnedClosureTypeCopiesEnabled)
        {
            result = Prune(returned.Ret);
        }

        if (result is TypeRef.TFun or TypeRef.TVar or TypeRef.TTypeParam || !ValueTypeRemainsAbstract(result))
        {
            return false;
        }

        var resultVariables = new HashSet<int>();
        FtvType(result, resultVariables);
        return resultVariables.Count > 0 && resultVariables.IsSubsetOf(parameterVariables);
    }

    // Partial-application copies of a function whose final result settles without its parameters'
    // type variables while a returned stage captures a parameter of quantified type
    // (GRC_NO_CAPTUREDVARIABLETYPECOPIES).
    private static bool CapturedVariableTypeCopiesEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CAPTUREDVARIABLETYPECOPIES") is null;

    // Whether a call applying this many arguments routes to the candidate: a saturating call for a
    // full copy, a partial application whose applied parameters hold a type variable for a
    // partial-only one.
    private bool AppliesEnoughArguments(ElementSpecializationCandidate candidate, int argumentCount)
    {
        if (!candidate.PartialOnly)
        {
            return argumentCount >= candidate.ChainArity;
        }

        return argumentCount < candidate.ChainArity
            && candidate.Scheme is { } scheme
            && AppliedParametersHoldVariable(scheme.Body, argumentCount);
    }

    private bool AppliedParametersHoldVariable(TypeRef functionType, int argumentCount)
    {
        var variables = new HashSet<int>();
        TypeRef stage = Prune(functionType);
        for (int index = 0; index < argumentCount && stage is TypeRef.TFun function; index++)
        {
            FtvType(function.Arg, variables);
            stage = Prune(function.Ret);
        }

        return variables.Count > 0;
    }

    // Whether a stage before the last captures a parameter of quantified type while the final result
    // holds no variable the parameters leave unbound: the stage a partial application returns is a
    // closure whose capture layout only a copy at the call's types resolves.
    private bool ReturnedStageCapturesVariable(TypeRef functionType, int arity)
    {
        if (!CapturedVariableTypeCopiesEnabled || arity < 2)
        {
            return false;
        }

        var capturedVariables = new HashSet<int>();
        var parameterVariables = new HashSet<int>();
        TypeRef result = Prune(functionType);
        for (int index = 0; index < arity; index++)
        {
            if (result is not TypeRef.TFun function)
            {
                return false;
            }

            FtvType(function.Arg, index < arity - 1 ? capturedVariables : parameterVariables);
            result = Prune(function.Ret);
        }

        parameterVariables.UnionWith(capturedVariables);
        var resultVariables = new HashSet<int>();
        FtvType(result, resultVariables);
        return capturedVariables.Count > 0 && resultVariables.IsSubsetOf(parameterVariables);
    }
    // The environment the routed copy's closure carries: none for an empty-environment function, else
    // the environment of the generic closure the call's root evaluated to.
    private (int Temp, int SizeBytes) TypeCopyEnvironment(ElementSpecializationCandidate candidate, int calleeTemp)
    {
        int environmentTemp = NewTemp();
        if (candidate.Captures is not { Count: > 0 } captures)
        {
            Emit(new IrInst.LoadConstInt(environmentTemp, 0));
            return (environmentTemp, 0);
        }

        Emit(new IrInst.LoadMemOffset(environmentTemp, calleeTemp, 8));
        return (environmentTemp, captures.Count * 8);
    }

    // Lowers a type copy in the scope its function was defined in, so its captures resolve to the
    // same bindings and its environment layout is the generic closure's.
    private void EnterTypeCopyScope(ElementSpecializationCandidate candidate, string label, string cacheKey)
    {
        if (candidate.ResultTyped && TypeCopyPinScopeEnabled)
        {
            _pinScopesOutsideOpenResultCopies.Push(_typeCopyPinScope);
            _typeCopyPinScope = "|" + cacheKey;
        }
        else if ((candidate.TypeCopy || ScopesAccumulatorCopyPins(candidate)) && TypeCopyPinScopeEnabled)
        {
            _typeCopyPinScope += "|" + cacheKey;
        }

        if (candidate.DefinitionScopes is not { } scopes)
        {
            return;
        }

        _scopes.Clear();
        for (int index = scopes.Length - 1; index >= 0; index--)
        {
            _scopes.Push(scopes[index]);
        }

        _forcedCopyCaptures = candidate.Captures;
        _definitionScopeKnownLabels = candidate.DefinitionKnownLabels;
        _forcedCaptureLabels.Add(label);
    }

    private void LeaveTypeCopyPinScope(string cacheKey)
    {
        string suffix = "|" + cacheKey;
        if (cacheKey.StartsWith(OpenResultCopyMark, StringComparison.Ordinal) && _pinScopesOutsideOpenResultCopies.TryPop(out string? outer))
        {
            _typeCopyPinScope = outer;
            return;
        }

        if (_typeCopyPinScope.EndsWith(suffix, StringComparison.Ordinal))
        {
            _typeCopyPinScope = _typeCopyPinScope[..^suffix.Length];
        }
    }

    // Whether what the discovery pass settled at this call fixes every parameter still abstract here.
    // A type copy's call pins those types only then: a partial pin inside a generic body would bind
    // that shared body's own variables to one call's types without routing anywhere.
    private bool ProvenTypesSettleEveryParameter(Expr rootExpression, List<TypeRef> parameterTypes)
    {
        if (_collectInferredTraitElaboration)
        {
            return true;
        }

        if (CallResultTypeKey(rootExpression, parameterTypes.Count) is not { } key
            || !_provenSpecializationTypes.TryGetValue(key, out List<TypeRef>? proven)
            || proven.Count != parameterTypes.Count)
        {
            return false;
        }

        for (int index = 0; index < proven.Count; index++)
        {
            if (ValueTypeRemainsAbstract(parameterTypes[index]) && ValueTypeRemainsAbstract(proven[index]))
            {
                return false;
            }
        }

        return true;
    }

    // The code labels the top-level frame knows for its function slots, read while a type copy's
    // captures resolve in the scope its function was defined in: the frame lowering the copy is a
    // different one, and its own slot labels describe other bindings.
    private IReadOnlyDictionary<int, string>? _definitionScopeKnownLabels;

    private bool TryResolveDefinitionScopeLabel(string name, out string label)
    {
        label = "";
        int? slot = Lookup(name) switch
        {
            Binding.Self self => SelfBindingLabel(self, out label),
            Binding.Local local => local.Slot,
            Binding.Scheme scheme => scheme.Slot,
            _ => null,
        };
        return label.Length > 0
            || (slot is { } known
                && _definitionScopeKnownLabels is { } labels
                && labels.TryGetValue(known, out label!));
    }

    private static int? SelfBindingLabel(Binding.Self self, out string label)
    {
        label = self.FuncLabel;
        return null;
    }

    // A recursive type copy's self binding takes the function's whole type at the copy's parameter
    // types, its result included, before the body is lowered: a self call then has the concrete
    // result a hand-written function of those types would see, not a variable settled only once
    // the body is done.
    private void SeedTypeCopySelfType(ElementSpecializationCandidate candidate, TypeRef recursiveType, IReadOnlyList<TypeRef> parameterTypes)
    {
        if (!candidate.TypeCopy || candidate.Scheme is not { } scheme)
        {
            return;
        }

        TypeRef instantiated = InstantiateScheme(scheme).Body;
        TypeRef stage = instantiated;
        foreach (TypeRef parameterType in parameterTypes.Take(candidate.ChainArity))
        {
            if (Prune(stage) is not TypeRef.TFun function)
            {
                return;
            }

            Unify(function.Arg, parameterType);
            stage = function.Ret;
        }

        if (candidate.ResultTyped)
        {
            Unify(stage, parameterTypes[^1]);
        }

        Unify(recursiveType, instantiated);
    }
}
