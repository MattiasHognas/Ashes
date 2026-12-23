using Ashes.Frontend;

namespace Ashes.Semantics;

// A loop's exit hands the reference of a counted parameter on with the result when the two are the
// same value. A loop whose every exit names a closure parameter it does not hold counted, and
// only ever replaces by a closure literal (`if i <= 0 then w else go(i - 1)(next)(given (u) ->
// a(u) + w(u))`), returns either a wrapper it made, which is no parameter's value, or the closure
// its caller passed, which the caller holds. Called with one closure for both positions
// (`go(n)(w)(w)`), the counted position's reference went with a result that needed none, and the
// caller, told nothing, left it behind: the closure with all it captures on every call. Such a
// loop releases every counted parameter at its exit (GRC_NO_CALLERHELDLOOPRESULT).
public sealed partial class Lowering
{
    private bool ExitNamesOnlyCallerHeldParameters(Expr.Lambda lam, TcoContext tco)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_CALLERHELDLOOPRESULT") is not null || tco.Body is not { } body)
        {
            return false;
        }

        List<Expr?> nodes = [.. EnumerateFlowNodes(body)];
        List<Expr> terminals = [];
        Expr scope = GetInnermostBody(lam);
        CollectFreshEscapeTerminals(scope, terminals);
        if (nodes.Contains(null) || terminals.Count == 0)
        {
            return false;
        }

        bool named = false;
        foreach (Expr terminal in terminals)
        {
            if (TryUnwindSelfCall(terminal, tco.SelfName, tco.ParamNames.Count, out _))
            {
                continue;
            }

            if (terminal is not Expr.Var exit || !IsParameterItself(exit, scope) || !IsCallerHeldClosureParameter(tco, nodes, scope, exit.Name))
            {
                return false;
            }

            named = true;
        }

        return named;
    }

    // A parameter of a function type the loop does not hold counted, shadowed by no let, whose
    // successor at every step is the parameter itself or a closure literal.
    private bool IsCallerHeldClosureParameter(TcoContext tco, List<Expr?> nodes, Expr scope, string name)
    {
        int ordinal = tco.ParamNames.IndexOf(name);
        if (ordinal < 0
            || ordinal >= tco.ParamSlots.Count
            || !tco.IsVisibleParameterOrdinal(ordinal)
            || tco.IsRuntimeManagedSlot(tco.ParamSlots[ordinal])
            || !tco.ParamTypes.TryGetValue(ordinal, out TypeRef? type)
            || Prune(type) is not TypeRef.TFun
            || nodes.OfType<Expr.Let>().Any(let => string.Equals(let.Name, name, StringComparison.Ordinal)))
        {
            return false;
        }

        foreach (Expr? node in nodes)
        {
            if (node is not null
                && TryUnwindSelfCall(node, tco.SelfName, tco.ParamNames.Count, out List<Expr> arguments)
                && arguments[ordinal] is not Expr.Lambda
                && !(arguments[ordinal] is Expr.Var same && IsNamed(same, name) && IsParameterItself(same, scope)))
            {
                return false;
            }
        }

        return true;
    }

    // The name read where it still means the loop's parameter: a use under a lambda parameter, a
    // pattern, a let or a recursive binding of that name is another value, and so is a node the
    // walk does not reach.
    private static bool IsParameterItself(Expr.Var use, Expr scope)
        => NodeOccurrences(use, scope, underBinders: false) > 0;
}
