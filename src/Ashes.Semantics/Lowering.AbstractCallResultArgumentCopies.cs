using Ashes.Frontend;

namespace Ashes.Semantics;

// A generic function that passes a call's result of bare type-variable type on as an argument to
// another call (a sequential reduce: `combine(f(h))(rest)`): lowered once, the result is an untyped
// word the body can neither release nor hand over, so a counted result an instance returns (one that
// cannot make the arena copy the body asks for) is never released. Such a function is copied per
// concrete instantiation at its saturating calls, as a function with an unresolved result layout is:
// each copy sees the argument's type, and the call releases it as a hand-annotated function's would.
// A self call's argument is a loop or recursion parameter, managed as one, and is not counted
// (GRC_NO_ABSTRACTCALLRESULTARGUMENTCOPIES).
public sealed partial class Lowering
{
    private static bool AbstractCallResultArgumentCopiesEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ABSTRACTCALLRESULTARGUMENTCOPIES") is null;

    // The types of call results passed on as arguments inside a function body while their type was
    // a bare type variable; judged again once the function is lowered.
    private readonly List<TypeRef> _abstractCallResultArguments = [];

    private int AbstractCallResultArgumentCount => _abstractCallResultArguments.Count;

    private void NoteAbstractCallResultArgument(Expr rootExpr, Expr argument, TypeRef argumentType)
    {
        if (AbstractCallResultArgumentCopiesEnabled
            && _lambdaDepth > 0
            && _elementSpecializationDepth == 0
            && argument is Expr.Call
            && !(rootExpr is Expr.Var callee && Lookup(callee.Name) is Binding.Self)
            && Prune(argumentType) is TypeRef.TVar or TypeRef.TTypeParam)
        {
            _abstractCallResultArguments.Add(argumentType);
        }
    }

    // Whether the function just lowered passed such a result on whose type its own lowering left a
    // variable (generalized with the function), and every variable of the function's final result
    // is carried by a parameter's type, so a call fixing the parameter types settles the copy.
    private bool PassesAbstractCallResultArgument(TypeRef functionType, int arity, int countBefore)
    {
        if (!AbstractCallResultArgumentCopiesEnabled
            || _abstractCallResultArguments.Count <= countBefore
            || !_abstractCallResultArguments.Skip(countBefore).Any(type => Prune(type) is TypeRef.TVar || IsUnresolvedLoopState(type)))
        {
            return false;
        }

        HashSet<int> parameterVariables = [];
        TypeRef stage = Prune(functionType);
        for (int index = 0; index < arity; index++)
        {
            if (stage is not TypeRef.TFun function)
            {
                return false;
            }

            FtvType(function.Arg, parameterVariables);
            stage = Prune(function.Ret);
        }

        HashSet<int> resultVariables = [];
        FtvType(stage, resultVariables);
        return parameterVariables.Count > 0 && ResultVariablesSettleWithParameters(stage, resultVariables, parameterVariables);
    }
}
