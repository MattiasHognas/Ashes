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
        => NeverFixedVariablePinEnabled && Environment.GetEnvironmentVariable("GRC_NO_VALUETYPEVARIABLEPIN") is null;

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
        if (_valueGeneralizedVariables.Contains(variable))
        {
            _valueStandIns.Add(standIn);
        }
    }

    // The same for the types a call routes to a copy of a generic function by: a copy made for the
    // stand-in owns the cells it builds, which the generic body, compiled for every type, cannot.
    private TypeRef FixValueVariables(TypeRef resolved)
        => !ValueTypeVariablePinEnabled || _valueGeneralizedVariables.Count == 0
            ? resolved
            : resolved switch
            {
                TypeRef.TVar variable when _valueGeneralizedVariables.Contains(variable.Id)
                    && !_functionGeneralizedVariables.Contains(variable.Id) => NeverFixedStandIn(variable.Id),
                TypeRef.TList list => new TypeRef.TList(FixValueVariables(list.Element)),
                TypeRef.TTuple tuple => new TypeRef.TTuple([.. tuple.Elements.Select(FixValueVariables)]),
                TypeRef.TNamedType named => new TypeRef.TNamedType(named.Symbol, [.. named.TypeArgs.Select(FixValueVariables)]),
                _ => resolved,
            };

    // The type with a variable of its own for each stand-in.
    private TypeRef ReopenValueStandIns(TypeRef type, Dictionary<TypeRef, TypeRef> opened)
    {
        TypeRef pruned = Prune(type);
        switch (pruned)
        {
            case TypeRef.TInt when _valueStandIns.Contains(pruned):
                if (!opened.TryGetValue(pruned, out TypeRef? variable))
                {
                    variable = NewTypeVar();
                    opened[pruned] = variable;
                }

                return variable;
            case TypeRef.TList list:
                return new TypeRef.TList(ReopenValueStandIns(list.Element, opened));
            case TypeRef.TTuple tuple:
                return new TypeRef.TTuple([.. tuple.Elements.Select(element => ReopenValueStandIns(element, opened))]);
            case TypeRef.TNamedType named:
                return new TypeRef.TNamedType(named.Symbol, [.. named.TypeArgs.Select(argument => ReopenValueStandIns(argument, opened))]);
            default:
                return pruned;
        }
    }
}
