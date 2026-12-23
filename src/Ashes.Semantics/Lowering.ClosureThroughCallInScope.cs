using Ashes.Frontend;

namespace Ashes.Semantics;

// A closure a `let` binds to the result of a call that was handed another closure still in scope
// (`let f = same(g) in f(2)`) may be that closure, or hold it. Closing its resources at the end of
// its own scope closed the file under the closure handed in, whose later reads failed. Such a
// binding is left alone, as one held by a named value is: the closure handed in closes at the end
// of its own scope (GRC_NO_CLOSURETHROUGHCALLCLEANUP).
public sealed partial class Lowering
{
    private static bool ClosureThroughCallRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CLOSURETHROUGHCALLCLEANUP") is null;

    private void NoteClosureBoundThroughCall(Expr.Let let)
    {
        if (!ClosureThroughCallRuleEnabled
            || !_ownershipScopes.Peek().TryGetValue(let.Name, out OwnershipInfo? info)
            || !IsFunctionOwnership(info))
        {
            return;
        }

        info.HeldByNamedValue |= HandsScopedClosureToCall(let.Value, let.Name);
    }

    // The call may be the value itself or what a branch of it ends in.
    private bool HandsScopedClosureToCall(Expr expression, string boundName)
    {
        if (expression is Expr.Call call)
        {
            List<Expr> arguments = [];
            CollectCallArgs(call, arguments);
            return arguments.Exists(argument => ReadsScopedClosure(argument, boundName));
        }

        return expression is Expr.If or Expr.Match or Expr.Let
            && EnumerateChildren(expression).Any(child => HandsScopedClosureToCall(child, boundName));
    }

    private bool ReadsScopedClosure(Expr expression, string boundName)
    {
        if (expression is Expr.Var variable)
        {
            return !string.Equals(variable.Name, boundName, StringComparison.Ordinal)
                && LookupOwnedValue(variable.Name) is { IsDropped: false } owner
                && IsFunctionOwnership(owner);
        }

        return expression is Expr.TupleLit or Expr.ListLit or Expr.Cons or Expr.Call
            && EnumerateChildren(expression).Any(child => ReadsScopedClosure(child, boundName));
    }
}
