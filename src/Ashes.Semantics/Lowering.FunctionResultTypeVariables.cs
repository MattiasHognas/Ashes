using Ashes.Frontend;

namespace Ashes.Semantics;

// `let ans i st = match st with | (k, s, _) -> (k, s, [])`: the type of `ans` has a variable for the
// element of the list, which stands in no parameter. The function is generic in it, but nothing a
// caller hands over can become such an element, so every value the function answers is without one:
// an empty list, an error without its other side. A function answering a call of `ans` held a result
// whose type still had the variable, a type without a known layout, so it could neither copy the
// result nor release its argument whole. The variable is taken to be Int inside the function, as one
// only a binding of a value generalizes is (Lowering.ValueTypeVariables.cs), and the function's
// binding generalizes it again (GRC_NO_FUNCTIONRESULTVARIABLEPIN). A variable of a parameter, of a
// parameter of a function in the result, of a type with a function in its fields, of a capability or
// of a trait goal stays open, and so does a result that is a bare variable.
public sealed partial class Lowering
{
    private static bool FunctionResultVariablePinEnabled
        => ValueTypeVariablePinEnabled && Environment.GetEnvironmentVariable("GRC_NO_FUNCTIONRESULTVARIABLEPIN") is null;

    // The callee as the source names it: a call routed to a copy of a generic function has a root of
    // its own, which stands nowhere in the source, so its site would not be found again.
    private Expr WrittenCallRoot(Expr rootExpr)
        => FunctionResultVariablePinEnabled
            && rootExpr is Expr.Var routed
            && _routedRootOrigins.TryGetValue(routed.Name, out Expr? origin)
                ? origin
                : rootExpr;

    private const int ValueReadSiteCount = -5;

    // A read of a generalized value (`given (x) -> st`, st holding an empty list) and an empty list
    // literal have a variable of their own, which is taken to be Int where nothing settles it.
    private void RecordOrPinValueType(Expr expression, TypeRef type)
    {
        if (FunctionResultVariablePinEnabled && Prune(type) is not TypeRef.TFun)
        {
            RecordOrPinCallResultType(expression, ValueReadSiteCount, type);
        }
    }

    private TypeRef InstantiateValueRead(Expr.Var reference, TypeScheme scheme)
    {
        TypeRef type = Instantiate(scheme);
        RecordOrPinValueType(reference, type);
        return type;
    }

    // The empty list a literal's cells end in, or the whole literal without elements.
    private (int Temp, TypeRef Type) LowerListLiteralEnd(Expr.ListLit list, TypeRef elementType)
    {
        (int temp, TypeRef type) = LowerEmptyList();
        Unify(type, new TypeRef.TList(elementType));
        if (list.Elements.Count == 0)
        {
            RecordOrPinValueType(list, type);
        }

        return (temp, type);
    }

    // Whether the site takes the type the discovery pass proved. A body lowered in place of a call,
    // or for one caller's types, is not the function the variable was generalized by: its caller may
    // want the result at another type. A value's own site takes a stand-in alone.
    private bool TakesProvenType(int argumentCount, TypeRef proven)
        => !FunctionResultVariablePinEnabled
            || (!((_inliningInProgress.Count > 0 || _inSpecialization) && HoldsStandIn(proven, _valueStandIns.Contains))
                && (argumentCount != ValueReadSiteCount || HoldsStandIn(proven, _shownVariables.ContainsKey)));

    private static bool HoldsStandIn(TypeRef type, Func<TypeRef, bool> isStandIn)
        => type switch
        {
            TypeRef.TInt => isStandIn(type),
            TypeRef.TList list => HoldsStandIn(list.Element, isStandIn),
            TypeRef.TTuple tuple => tuple.Elements.Any(element => HoldsStandIn(element, isStandIn)),
            TypeRef.TNamedType named => named.TypeArgs.Any(argument => HoldsStandIn(argument, isStandIn)),
            _ => false,
        };

    // Notes a function's quantified variables: those of its result alone with the ones of values.
    private void NoteFunctionQuantifiedVariables(TypeScheme scheme)
    {
        IEnumerable<int> variables = scheme.Quantified.Select(variable => variable.Id);
        if (!FunctionResultVariablePinEnabled || Prune(scheme.Body) is not TypeRef.TFun)
        {
            _quantifiedVariables.UnionWith(variables);
            return;
        }

        _valueQuantifiedVariables.UnionWith(variables);
        NoteFunctionVariablesOfValue(scheme.Body);
    }

    private void NoteFunctionParameterVariables(TypeRef.TFun function)
    {
        FtvType(function.Arg, _quantifiedVariables);
        if (function.Row is not null)
        {
            FtvType(function.Row, _quantifiedVariables);
        }
    }

    // A function's type with a variable of its own for each stand-in of its result.
    private TypeRef ReopenResultStandIns(TypeRef type)
        => FunctionResultVariablePinEnabled && _valueStandIns.Count > 0 && Prune(type) is TypeRef.TFun
            ? ReopenValueStandIns(type, new Dictionary<TypeRef, TypeRef>(ReferenceEqualityComparer.Instance))
            : type;
}
