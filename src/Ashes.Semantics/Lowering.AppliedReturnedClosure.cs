using Ashes.Frontend;

namespace Ashes.Semantics;

// A call applying the counted closure its function returned, for a closure again
// (`let f = chosen(1)(2)`, `chosen i` returning its local function `over`, which returns a closure).
// The closure `chosen` returned is no curried stage of it but its result, with references of its own
// to what it captured, and the one it returns is counted as well: lowered as a chain of stages,
// neither had an owner. As the `let` the call stands for (`let g = chosen(1) in g(2)`), the binding
// owns the first and the second is taken as any call's closure result is
// (GRC_NO_APPLIEDRETURNEDCLOSURE).
public sealed partial class Lowering
{
    // Whether applying the first `applied` arguments completes the function's own call, with a
    // closure as the result of the whole chain; the function is lowered already.
    private bool AppliesReturnedClosure(Expr rootExpr, int argumentCount, int applied)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_APPLIEDRETURNEDCLOSURE") is not null
            || !GeneralRcEnabled
            || _inCoroutineBody
            || rootExpr is not Expr.Var variable
            || Lookup(variable.Name) is not { } binding
            || !TryResolveKnownFunctionLabel(rootExpr, out string label)
            || _curriedParameterCounts.GetValueOrDefault(label) != applied)
        {
            return false;
        }

        TypeRef type = Prune(binding.Type);
        for (int index = 0; index < argumentCount; index++)
        {
            if (type is not TypeRef.TFun function)
            {
                return false;
            }

            type = Prune(function.Ret);
        }

        return type is TypeRef.TFun result && !ContainsUnresolvedLayoutType(result, []);
    }
}
