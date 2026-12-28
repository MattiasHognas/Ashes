namespace Ashes.Semantics;

// `let kept = keep(100)([])`, `keep` making a list of results that are errors throughout, so `kept`
// has the type `List(Result(Err, a))` for every `a`. A binding generalizes such a variable, and each
// use takes it as it needs, but a value is made once: nothing in it is an `a`. Its call's result type
// still held the variable, a type without a known layout, so no owner was given to the value and
// nobody released it. The call takes the variable to be Int as it does one nothing generalizes
// (Lowering.NeverFixedTypeVariables.cs), and the binding generalizes it again, so its uses, and the
// type shown, are what they were (GRC_NO_VALUETYPEVARIABLEPIN). A function's variables stay open: its
// body is run at whatever type a caller takes.
public sealed partial class Lowering
{
    // The variables only bindings of values generalize, in the discovery pass.
    private readonly HashSet<int> _valueQuantifiedVariables = [];

    // The variables each of them stands for now, while the call sites are resolved.
    private readonly HashSet<int> _valueGeneralizedVariables = [];

    // The ones some function generalizes or a trait goal names, resolved with them.
    private HashSet<int> _functionGeneralizedVariables = [];

    // The stand-ins a binding of a value generalizes again.
    private readonly HashSet<TypeRef> _valueStandIns = new(ReferenceEqualityComparer.Instance);

    private bool _generalizingValue;

    private static bool ValueTypeVariablePinEnabled
        => NeverFixedVariablePinEnabled && RuleSwitches.VALUETYPEVARIABLEPIN;

    private TypeScheme GeneralizeLetBindingType(TypeRef type, IReadOnlyList<TraitConstraint> constraints)
    {
        _generalizingValue = ValueTypeVariablePinEnabled && constraints.Count == 0 && type is not TypeRef.TFun;
        try
        {
            return GeneralizeBindingType(_generalizingValue && _valueStandIns.Count > 0
                ? ReopenValueStandIns(type, new Dictionary<TypeRef, TypeRef>(ReferenceEqualityComparer.Instance))
                : type, constraints);
        }
        finally
        {
            _generalizingValue = false;
        }
    }

    // A function in the value (`[given (u) -> "a"]`, a list of `a -> Str`) is handed an `a` by each
    // use, so the variables of its parameters are a function's; one of its result alone (`[given (u)
    // -> (1, [])]`) stands for no value.
    private void NoteFunctionVariablesOfValue(TypeRef type)
    {
        switch (Prune(type))
        {
            case TypeRef.TList list:
                NoteFunctionVariablesOfValue(list.Element);
                break;
            case TypeRef.TTuple tuple:
                foreach (TypeRef element in tuple.Elements)
                {
                    NoteFunctionVariablesOfValue(element);
                }

                break;
            case TypeRef.TNamedType named:
                NoteFunctionVariablesOfFields(named);
                foreach (TypeRef argument in named.TypeArgs)
                {
                    NoteFunctionVariablesOfValue(argument);
                }

                break;
            case TypeRef.TVar:
                break;
            case TypeRef.TFun function when FunctionResultVariablePinEnabled && Prune(function.Ret) is not TypeRef.TVar:
                NoteFunctionParameterVariables(function);
                NoteFunctionVariablesOfValue(function.Ret);
                break;
            case TypeRef other:
                FtvType(other, _quantifiedVariables);
                break;
        }
    }

    // A user type may use its parameter as a function's argument out of sight (`type Act(a) = | Act(a
    // -> Str)`): the variables of one that may hold a closure are a function's too.
    private void NoteFunctionVariablesOfFields(TypeRef.TNamedType named)
    {
        if (DeclaresFunctionField(named, new HashSet<string>(StringComparer.Ordinal)))
        {
            FtvType(named, _quantifiedVariables);
        }
    }

    // Whether a function type is written in the type's fields, or in those of a type they name.
    private bool DeclaresFunctionField(TypeRef type, HashSet<string> visited)
        => Prune(type) switch
        {
            TypeRef.TList list => DeclaresFunctionField(list.Element, visited),
            TypeRef.TTuple tuple => tuple.Elements.Any(element => DeclaresFunctionField(element, visited)),
            TypeRef.TNamedType named => named.TypeArgs.Any(argument => DeclaresFunctionField(argument, visited))
                || (visited.Add(named.Symbol.Name)
                    && named.Symbol.Constructors.Any(constructor => constructor.ParameterTypes.Any(field => DeclaresFunctionField(field, visited)))),
            TypeRef.TVar or TypeRef.TTypeParam or TypeRef.TInt or TypeRef.TUInt or TypeRef.TFloat or TypeRef.TRune
                or TypeRef.TBool or TypeRef.TStr or TypeRef.TBytes or TypeRef.TBigInt or TypeRef.TNever => false,
            _ => true,
        };

    private void ResolveValueGeneralizedVariables()
    {
        _valueGeneralizedVariables.Clear();
        foreach (int variable in _valueQuantifiedVariables)
        {
            FtvType(new TypeRef.TVar(variable), _valueGeneralizedVariables);
        }
    }

    private void NoteValueStandIn(int variable, TypeRef standIn)
    {
        if (_valueGeneralizedVariables.Contains(variable) && !StandsForItsOnlyUse(variable))
        {
            _valueStandIns.Add(standIn);
        }
    }

    private static bool NeverFixedSpecializationEnabled
        => RuleSwitches.NEVERFIXEDSPECIALIZATION;

    // The same for the types a call routes to a copy of a generic function by: a copy made for the
    // stand-in owns the cells it builds, which the generic body, compiled for every type, cannot.
    // A variable no binding generalizes stands for nothing in the same way: `total(keep(20)([]))(0)`,
    // the list of errors handed straight on instead of through a let, ran the generic `keep`, and
    // every error it put into the list was released by nobody (GRC_NO_NEVERFIXEDSPECIALIZATION).
    private TypeRef FixValueVariables(TypeRef resolved)
        => !ValueTypeVariablePinEnabled || (_valueGeneralizedVariables.Count == 0 && !NeverFixedSpecializationEnabled)
            ? resolved
            : resolved switch
            {
                TypeRef.TVar variable when (NeverFixedSpecializationEnabled || _valueGeneralizedVariables.Contains(variable.Id))
                    && !_functionGeneralizedVariables.Contains(variable.Id) => NeverFixedStandIn(variable.Id),
                TypeRef.TList list => new TypeRef.TList(FixValueVariables(list.Element)),
                TypeRef.TTuple tuple => new TypeRef.TTuple([.. tuple.Elements.Select(FixValueVariables)]),
                TypeRef.TNamedType named => new TypeRef.TNamedType(named.Symbol, [.. named.TypeArgs.Select(FixValueVariables)]),
                TypeRef.TFun function when FunctionResultVariablePinEnabled
                    => function with { Arg = FixValueVariables(function.Arg), Ret = FixValueVariables(function.Ret) },
                _ => resolved,
            };

    // The type with a variable of its own for each stand-in.
    private TypeRef ReopenValueStandIns(TypeRef type, Dictionary<TypeRef, TypeRef> opened)
    {
        TypeRef pruned = Prune(type);
        if (_valueStandIns.Contains(pruned))
        {
            if (!opened.TryGetValue(pruned, out TypeRef? variable))
            {
                variable = NewTypeVar();
                opened[pruned] = variable;
            }

            return variable;
        }

        switch (pruned)
        {
            case TypeRef.TList list:
                return new TypeRef.TList(ReopenValueStandIns(list.Element, opened));
            case TypeRef.TTuple tuple:
                return new TypeRef.TTuple([.. tuple.Elements.Select(element => ReopenValueStandIns(element, opened))]);
            case TypeRef.TNamedType named:
                return new TypeRef.TNamedType(named.Symbol, [.. named.TypeArgs.Select(argument => ReopenValueStandIns(argument, opened))]);
            case TypeRef.TFun function when FunctionResultVariablePinEnabled:
                KeepParameterStandIns(function.Arg);
                return function with { Ret = ReopenValueStandIns(function.Ret, opened) };
            default:
                return pruned;
        }
    }

    // A stand-in of a parameter's type is no variable of the result alone. A dispatch loop lowered at
    // the one type its uses take (`ping i n st = if i == n then st else .. pong ..`, a `P(Str) ->
    // P(Str)`) had the variable opened again in the result and not in the parameter: the texts of a
    // state handed through were then read as parts no value has. No binding opens it from here on: a
    // caller's own result (`walk n = ping(0)(n)(mk(900))`) holds the parameter's texts too
    // (GRC_NO_PARAMETERSTANDINSTAYS).
    private void KeepParameterStandIns(TypeRef parameter)
    {
        if (_dispatchSlotStandIns.Count > 0 && RuleSwitches.PARAMETERSTANDINSTAYS)
        {
            KeepAggregateParameterStandIns(parameter);
            _ = HoldsStandIn(PruneConstraintType(parameter), standIn =>
            {
                if (_dispatchSlotStandIns.Contains(standIn))
                {
                    _ = _valueStandIns.Remove(standIn);
                }

                return false;
            });
        }
    }

    // A stand-in that is itself a type with parts (`ping i n st = if i == n then st else pong ..`
    // used at `Maybe(Str)` alone: the whole state is the variable) is told from another value of its
    // type by reference, so it is looked for in the parameter's own type and not in a rebuilt one.
    // Unseen, it was opened again in the result alone, `ping : Int -> Int -> Maybe(Str) -> a`: a
    // caller's binding of the answer (`let kept = walk(3)`) had no layout to own it by, and the
    // counted state the loop answered was released by nobody
    // (GRC_NO_AGGREGATEPARAMETERSTANDINSTAYS).
    private void KeepAggregateParameterStandIns(TypeRef parameter)
    {
        if (!RuleSwitches.AGGREGATEPARAMETERSTANDINSTAYS)
        {
            return;
        }

        TypeRef pruned = Prune(parameter);
        if (_dispatchSlotStandIns.Contains(pruned))
        {
            _ = _valueStandIns.Remove(pruned);
        }

        switch (pruned)
        {
            case TypeRef.TList list:
                KeepAggregateParameterStandIns(list.Element);
                break;
            case TypeRef.TTuple tuple:
                foreach (TypeRef element in tuple.Elements)
                {
                    KeepAggregateParameterStandIns(element);
                }

                break;
            case TypeRef.TNamedType named:
                foreach (TypeRef argument in named.TypeArgs)
                {
                    KeepAggregateParameterStandIns(argument);
                }

                break;
        }
    }

    // The stand-ins of the dispatch loops' slots (Lowering.DispatchSlotUses.cs), by reference. Any
    // other function's stand-in is opened by its binding as before: a local loop of one function is
    // compiled at its one instance by a rule of its own.
    private readonly HashSet<TypeRef> _dispatchSlotStandIns = new(ReferenceEqualityComparer.Instance);
}
