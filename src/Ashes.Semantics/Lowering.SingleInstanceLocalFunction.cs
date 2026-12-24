using Ashes.Frontend;

namespace Ashes.Semantics;

// `let f n = given (acc) -> acc + n in f(u)` inside a function: the binding generalizes `f`, so the
// closure its body makes is compiled once for every type `n` could have, with a capture no
// normalizer can copy, and its label is recorded at the open type `a -> a`. Such a label keeps
// every function type it could be an instance of out of counted data for the whole program, though
// `f` is only ever applied at Int. The discovery pass records the type every read of such a
// binding takes; when all of them settle on one closed type, the emitting pass lowers the function
// at that type, as if its parameters were annotated, and the binding generalizes nothing
// (GRC_NO_SINGLEINSTANCELOCALFUNCTION). A binding read at two types, at a type still open (the
// function handed on uninstantiated), or not read at all is generalized as before.
public sealed partial class Lowering
{
    private static bool SingleInstanceLocalFunctionEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_SINGLEINSTANCELOCALFUNCTION") is null;

    // Discovery pass: the schemes of the local functions that were generalized, and the type each
    // read instantiated one at.
    private readonly Dictionary<TypeScheme, string> _generalizedLocalFunctionKeys = new(ReferenceEqualityComparer.Instance);

    private readonly List<(string Key, TypeRef Instance)> _pendingLocalFunctionInstances = [];

    private readonly Dictionary<string, (string Name, int Position)> _localFunctionTraitKeys = new(StringComparer.Ordinal);

    // Above zero while a binding's type is only looked at: such an instance is no read.
    private int _bindingTypeInspectionDepth;

    private readonly List<(string Key, TypeRef Instance)> _inspectedLocalFunctionInstances = [];

    // Emitting pass: the one closed type of each such function, by its binding's span.
    private readonly Dictionary<string, TypeRef> _singleInstanceLocalFunctionTypes = new(StringComparer.Ordinal);

    // Emitting pass: the functions lowered at their settled type, and whether none may be.
    private readonly List<string> _settledLocalFunctionNames = [];

    private bool _settlesNoLocalFunctions;

    private string? LocalFunctionKey(Expr.Let let)
    {
        if (!SingleInstanceLocalFunctionEnabled
            || (_lambdaDepth == 0 && !IsLiftedLocalFunction(let.Name))
            || let.Value is not Expr.Lambda
            || let.TypeAnnotation is not null)
        {
            return null;
        }

        // A declaration's extent is not kept by every rewrite of the top level; the name of a lifted
        // function is one of a kind.
        if (IsLiftedLocalFunction(let.Name))
        {
            return let.Name;
        }

        TextSpan span = AstSpans.GetOrDefault(let);
        return span.Length == 0 || _derivedSpans.Contains(span) ? null : $"{span.Start}:{span.End}";
    }

    // A function lifted to the top level is lowered as a top-level one, generic where it is: its calls
    // make copies of it for their types. It is settled where being generic costs what it does not cost
    // a local one: a dictionary parameter, or a closure result of an open type.
    private bool SettlesAsLocalFunction(Expr.Let let, TypeScheme scheme)
    {
        if (!IsLiftedLocalFunction(let.Name) || scheme.Constraints.Count > 0)
        {
            return true;
        }

        TypeRef result = Prune(scheme.Body);
        for (int stage = CountSourceLambdaParameters(let.Value); stage > 0 && result is TypeRef.TFun function; stage--)
        {
            result = Prune(function.Ret);
        }

        return HasFreeTypeVariables(result) && IsOrHoldsClosureInSight(result);
    }

    private void NoteGeneralizedLocalFunction(Expr.Let let, TypeScheme scheme)
    {
        if (_collectInferredTraitElaboration
            && scheme.Quantified.Count > 0
            && SettlesAsLocalFunction(let, scheme)
            && LocalFunctionKey(let) is { } key)
        {
            _generalizedLocalFunctionKeys[scheme] = key;
            _localFunctionTraitKeys[key] = TraitBindingKey(let);
        }
    }

    // A local loop is such a function too: `let recursive keep i acc = .. keep(i - 1)(find(lists)(i)
    // :: acc)`, whose list's type says nothing of the `Ok` no round makes, was lowered at the open
    // type, where its list has no layout: every counted result a round put into it was released by
    // nobody. Its self calls are at its own type, so only the reads outside it count
    // (GRC_NO_SINGLEINSTANCELOCALRECURSION). One with a trait requirement keeps its dictionaries, and
    // the coroutine helper of an async body its task.
    private string? LocalRecursionKey(Expr.LetRecursive binding)
    {
        if (!SingleInstanceLocalFunctionEnabled
            || Environment.GetEnvironmentVariable("GRC_NO_SINGLEINSTANCELOCALRECURSION") is not null
            || _lambdaDepth == 0
            || binding.Value is not Expr.Lambda
            || binding.TypeAnnotation is not null
            || IsInferredTraitBinding(binding)
            || Lookup(binding.Name) is { CoroutineHelperArity: > 0 })
        {
            return null;
        }

        TextSpan span = AstSpans.GetOrDefault(binding);
        return span.Length == 0 || _derivedSpans.Contains(span) ? null : $"{LocalRecursionMark}{span.Start}:{span.End}";
    }

    private void NoteGeneralizedLocalRecursion(Expr.LetRecursive binding, TypeScheme scheme)
    {
        if (_collectInferredTraitElaboration
            && scheme.Quantified.Count > 0
            && scheme.Constraints.Count == 0
            && CollectsPartlyOpenValues(scheme.Body, CountSourceLambdaParameters(binding.Value))
            && LocalRecursionKey(binding) is { } key)
        {
            _generalizedLocalFunctionKeys[scheme] = key;
            _localFunctionTraitKeys[key] = TraitBindingKey(binding);
        }
    }

    // Whether a parameter is a list of values with an open part (`List(Result(Err, a))`), and no
    // other parameter is such a value itself: a loop handing one tuple with an open part round
    // answers it as it was handed in, which its callers have rules of their own for.
    private bool CollectsPartlyOpenValues(TypeRef type, int arity)
    {
        bool collects = false;
        bool handsValueRound = false;
        TypeRef stage = Prune(type);
        for (; arity > 0 && stage is TypeRef.TFun function; arity--, stage = Prune(function.Ret))
        {
            TypeRef parameter = Prune(function.Arg);
            if (IsListOfPartlyOpenValues(parameter))
            {
                collects = true;
            }
            else if (parameter is TypeRef.TTuple or TypeRef.TNamedType && ContainsUnresolvedLayoutType(parameter, []))
            {
                handsValueRound = true;
            }
        }

        // `let recursive older i last before = if i == 0 then before :: last :: [] else older(i -
        // 1)(failed(i))(last)`: the values handed round end in a list the loop makes itself, which it
        // could not count at the open type (GRC_NO_SINGLEINSTANCELISTEDSTATE).
        return handsValueRound
            ? IsListOfPartlyOpenValues(stage) && Environment.GetEnvironmentVariable("GRC_NO_SINGLEINSTANCELISTEDSTATE") is null
            : collects;
    }

    private bool IsListOfPartlyOpenValues(TypeRef type)
        => type is TypeRef.TList list
            && Prune(list.Element) is TypeRef.TTuple or TypeRef.TNamedType
            && ContainsUnresolvedLayoutType(list.Element, []);

    private TypeRef? SettledLocalRecursiveType(Expr.LetRecursive binding, bool usesTraitDictionary)
    {
        if (_collectInferredTraitElaboration
            || usesTraitDictionary
            || _singleInstanceLocalFunctionTypes.Count == 0
            || LocalRecursionKey(binding) is not { } key
            || !_singleInstanceLocalFunctionTypes.TryGetValue(key, out TypeRef? discovered))
        {
            return null;
        }

        _settledLocalFunctionNames.Add(binding.Name);
        return OpenInferredTraitHintFunctionRows(TranslateProvenType(discovered) ?? discovered);
    }

    private void NoteLocalFunctionInstance(TypeScheme scheme, TypeRef instance)
    {
        // A closure's environment takes the function with its scheme, and each read inside the closure
        // instantiates that scheme itself.
        if (_captureFillLambda is not null || !_generalizedLocalFunctionKeys.TryGetValue(scheme, out string? key))
        {
            return;
        }

        if (_bindingTypeInspectionDepth == 0)
        {
            _pendingLocalFunctionInstances.Add((key, instance));
        }
        else
        {
            _inspectedLocalFunctionInstances.Add((key, instance));
        }
    }

    // An inspected type is no read, but what looked at it may have fixed part of it: a function is
    // settled only when each inspected instance could still be the settled type.
    private void RejectInspectionsApartFromSettledTypes(Lowering discovery, Dictionary<string, TypeRef> settled, HashSet<string> rejected)
    {
        foreach ((string key, TypeRef instance) in discovery._inspectedLocalFunctionInstances)
        {
            if (settled.TryGetValue(key, out TypeRef? type)
                && !rejected.Contains(key)
                && !new ClosureTypeUnifier().Unifies(discovery.ResolveTypeDeep(instance), type))
            {
                TraceLocalFunction("local function kept general, inspected", key, discovery.Pretty(discovery.ResolveTypeDeep(instance)));
                rejected.Add(key);
            }
        }
    }

    // The lowering that settled local functions is given up when it reports an error the discovery
    // pass did not: the program is lowered again with every local function generalized, and that
    // lowering's errors are the program's. An error that goes away with the settled types is a
    // fault of this rule, named by the assertion.
    private IrProgram LowerAgainWithoutSettledLocalFunctions(Program program, int errorsBefore, Func<Lowering> createRelowering)
    {
        _diag.TruncateTo(errorsBefore);
        Lowering general = createRelowering();
        general._settlesNoLocalFunctions = true;
        IrProgram lowered = general.Lower(program);
        System.Diagnostics.Debug.Assert(
            general._diag.StructuredErrors.Count > 0,
            $"A local function was settled on a type one of its reads does not have: {string.Join(", ", _settledLocalFunctionNames)}");
        foreach (DiagnosticEntry error in general._diag.StructuredErrors)
        {
            _diag.Error(error.Span, error.Message, error.Code);
        }

        return lowered;
    }

    private bool SettledLocalFunctionsFailed(int errorsBefore)
        => _settledLocalFunctionNames.Count > 0 && _diag.StructuredErrors.Count > errorsBefore;

    // A key every read of which settled on the same closed type; a key read at differing types, or
    // lowered more than once with differing reads, is left out. A settled function is no longer
    // elaborated with the dictionaries its generalized scheme asked for: at one closed type its
    // operations resolve where they stand.
    // The loops come behind the call sites' types, once the variables nothing settles have their
    // stand-ins (Lowering.NeverFixedTypeVariables.cs): `let kept = keep(100)([])` holds errors alone,
    // and what `keep` is read at still has the variable of the `Ok` side.
    private void CopySingleInstanceLocalFunctions(Lowering discovery, bool recursions)
    {
        if (_settlesNoLocalFunctions)
        {
            return;
        }

        HashSet<string> rejected = new(StringComparer.Ordinal);
        Dictionary<string, TypeRef> settled = new(StringComparer.Ordinal);
        foreach ((string key, TypeRef instance) in discovery._pendingLocalFunctionInstances)
        {
            if (IsLocalRecursionKey(key) != recursions)
            {
                continue;
            }

            TypeRef resolved = discovery.ResolveTypeDeep(instance);
            if (recursions)
            {
                resolved = discovery.FixStagesOfLocalRecursion(resolved);
            }

            if (resolved is not TypeRef.TFun
                || discovery.HasFreeTypeVariables(resolved)
                || discovery.ContainsUnresolvedLayoutType(resolved, [])
                || settled.TryGetValue(key, out TypeRef? earlier) && !TypesStructurallyEqual(earlier, resolved))
            {
                TraceLocalFunction("local function kept general", key, discovery.Pretty(resolved));
                rejected.Add(key);
                continue;
            }

            settled[key] = resolved;
        }

        RejectInspectionsApartFromSettledTypes(discovery, settled, rejected);
        foreach ((string key, TypeRef type) in settled)
        {
            if (!rejected.Contains(key))
            {
                _singleInstanceLocalFunctionTypes[key] = type;
                (string Name, int Position) traitKey = discovery._localFunctionTraitKeys[key];
                discovery._inferredTraitBindingElaborations.Remove(traitKey);
                discovery._inferredTraitBindingTypeHints.Remove(traitKey);
                discovery._discoveredBindingConstraints.Remove(traitKey);
                TraceLocalFunction("single-instance local function", key, discovery.Pretty(type));
            }
        }

        if (!recursions)
        {
            SettleRecordedVariablesOfLocalFunctions(discovery, rejected);
        }
    }

    private const string LocalRecursionMark = "recursive ";

    private static bool IsLocalRecursionKey(string key) => key.StartsWith(LocalRecursionMark, StringComparison.Ordinal);

    private TypeRef FixStagesOfLocalRecursion(TypeRef type)
        => !ValueTypeVariablePinEnabled
            ? type
            : type is TypeRef.TFun function
                ? function with { Arg = FixStagesOfLocalRecursion(function.Arg), Ret = FixStagesOfLocalRecursion(function.Ret) }
                : FixNeverFixedVariables(type, _functionGeneralizedVariables);

    // What the discovery pass recorded inside such a function (`let two x = let p = (given (z) ->
    // z + z, x) in match p with | (g, d) -> g(d)`) names the function's generalized variables, for
    // which its dictionary parameters no longer exist: the read of `p` was left without evidence and
    // the match took the closure still waiting for its dictionary for the tuple. The variables are
    // the settled type's parts, so every record made of them resolves to those
    // (GRC_NO_SETTLEDFUNCTIONVARIABLES).
    private void SettleRecordedVariablesOfLocalFunctions(Lowering discovery, HashSet<string> rejected)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_SETTLEDFUNCTIONVARIABLES") is not null)
        {
            return;
        }

        foreach ((TypeScheme scheme, string key) in discovery._generalizedLocalFunctionKeys)
        {
            if (!rejected.Contains(key) && _singleInstanceLocalFunctionTypes.TryGetValue(key, out TypeRef? type))
            {
                using (discovery.SuppressUnificationDiagnostics())
                {
                    discovery.Unify(scheme.Body, type);
                }
            }
        }
    }

    private static void TraceLocalFunction(string what, string key, string type)
    {
        if (Environment.GetEnvironmentVariable("ASHES_CLOSURE_DATA_TRACE") is not null)
        {
            Console.Error.WriteLine($"closure-data {what}: {key} {type}");
        }
    }

    private TypeRef? SingleInstanceLocalFunctionType(Expr.Let let)
        => !_collectInferredTraitElaboration
            && _singleInstanceLocalFunctionTypes.Count > 0
            && LocalFunctionKey(let) is { } key
            && _singleInstanceLocalFunctionTypes.TryGetValue(key, out TypeRef? type)
                ? type
                : null;

    // The function lowered with its parameters seeded from the type every read takes it at.
    private (int Temp, TypeRef Type) LowerSingleInstanceLocalFunction(Expr.Let let, LoweredValueRequest request, TypeRef discovered)
    {
        // The discovery pass's types name that pass's own declarations. With those in the parameters, a
        // derived method comparing a part of its type (`SemList(x) == SemList(y)`) did not know the
        // part's type for the one it was made for, and was lowered inside itself without end.
        TypeRef own = TranslateProvenType(discovered) ?? discovered;

        // The discovery pass's capability rows are its own variables; this pass infers them again.
        TypeRef type = OpenInferredTraitHintFunctionRows(own);
        _settledLocalFunctionNames.Add(let.Name);
        var savedAnnotationSeed = (_annotationParamTypes, _annotationParamCursor, _annotationTargetLambda);
        SeedLetAnnotationParameterTypes(type, let.Value, CountSourceLambdaParameters(let.Value), hiddenParameterCount: 0);
        (int valueTemp, TypeRef valueType) = LowerGeneralizableLetValue(let, request);
        RestoreLetRecursiveAnnotationSeed(savedAnnotationSeed);
        Unify(type, valueType);
        return (valueTemp, valueType);
    }
}
