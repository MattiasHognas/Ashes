using Ashes.Frontend;

namespace Ashes.Semantics;

// A helper that applies its closure parameter and answers what the closure answers
// (`let show v = v(Unit)`) was not known to let go of the parameter: a closure's result may hold the
// closure's captures. Spliced into the body of a specialization, such a helper left the counted
// closure it was handed (`show(let s = st(Unit) in given (u) -> s)`) to nobody. Where the result is
// a scalar or a text with a count of its own it holds nothing of the closure, and a closure the body
// does nothing with but apply is still the splice's own behind the body
// (GRC_NO_INLINEDAPPLIEDCLOSUREARGUMENT).
public sealed partial class Lowering
{
    private static bool InlinedAppliedClosureArgumentRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_INLINEDAPPLIEDCLOSUREARGUMENT") is null;

    private bool IsAppliedClosureBehindOwnResult(Expr body, string parameter, TypeRef argumentType, LoweredValue result)
        => InlinedAppliedClosureArgumentRuleEnabled
            && Prune(argumentType) is TypeRef.TFun
            && (CanArenaReset(result.Type)
                || (Prune(result.Type) is TypeRef.TStr
                    && IsRuntimeManagedResultTemp(result.Temp)
                    && !IsBorrowedOwnershipTemp(result.Temp)))
            && IsOnlyApplied(body, parameter);

    // Whether every mention of the name outside its own binding is the callee of a call. A mention
    // under a lambda captures the closure instead, and so does any the walk does not look into.
    private static bool IsOnlyApplied(Expr body, string name)
    {
        int applied = 0;
        void Visit(Expr expression)
        {
            if (expression is Expr.Lambda)
            {
                return;
            }

            if (expression is Expr.Call { Func: Expr.Var callee } && string.Equals(callee.Name, name, StringComparison.Ordinal))
            {
                applied++;
            }

            _ = MapChildExpressions(expression, child =>
            {
                Visit(child);
                return child;
            });
        }

        try
        {
            Visit(body);
            return applied > 0 && applied == CountNameOccurrences(body, name);
        }
        catch (NotSupportedException)
        {
            return false;
        }
    }
}
