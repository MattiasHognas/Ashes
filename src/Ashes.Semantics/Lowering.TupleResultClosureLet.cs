using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A let-bound closure the let's result hands out: the binding itself, or an element of the tuple
    // the let chain returns (`let f = given (k) -> lengths(xs)(k) in (f, n)`). Kept in the arena,
    // the tuple's closure borrowed the reference-counted values it captures, and nothing released
    // them once the caller dropped the tuple. The closure is counted only when every other element
    // has a closed layout, so the tuple itself becomes a counted one that owns it; beside an element
    // of a type still open the tuple stays in the arena, where a counted closure would never be
    // released (GRC_NO_TUPLERESULTCLOSURELET).
    private bool IsEscapingBindingResult(Expr body, string bindingName)
    {
        if (IsDirectBindingResult(body, bindingName))
        {
            return true;
        }

        if (Environment.GetEnvironmentVariable("GRC_NO_TUPLERESULTCLOSURELET") is not null)
        {
            return false;
        }

        Dictionary<string, Expr> chain = new(StringComparer.Ordinal);
        Expr current = body;
        while (current is Expr.Let nested && !string.Equals(nested.Name, bindingName, StringComparison.Ordinal))
        {
            chain[nested.Name] = nested.Value;
            current = nested.Body;
        }

        return current is Expr.TupleLit tuple
            && tuple.Elements.Any(element => IsDirectBindingResult(element, bindingName))
            && tuple.Elements.All(element => IsDirectBindingResult(element, bindingName) || HasClosedLayoutOperands(element, chain));
    }

    // Every name the element reads is in scope with a closed layout type, or is bound later in the
    // chain to a closure literal (counted by this rule at its own let) or to a value whose own names
    // have closed layouts.
    private bool HasClosedLayoutOperands(Expr element, Dictionary<string, Expr> chain)
    {
        foreach (string name in FreeVars(element, new HashSet<string>(StringComparer.Ordinal)))
        {
            if (chain.TryGetValue(name, out Expr? value))
            {
                if (value is not Expr.Lambda && !HasClosedLayoutOperands(value, new Dictionary<string, Expr>(StringComparer.Ordinal)))
                {
                    return false;
                }

                continue;
            }

            if (_scopes.Peek().TryGetValue(name, out Binding? binding) && ContainsUnresolvedLayoutType(binding.Type, []))
            {
                return false;
            }
        }

        return true;
    }
}
