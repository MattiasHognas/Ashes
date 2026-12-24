using Ashes.Frontend;

namespace Ashes.Semantics;

// `| x :: _ -> let a = x in a`: the arm's result is the binder `x` under a second name. What a
// branch result needs (a reference of its own, the release of its parent, a copy) is decided from
// the result expression after the branch is lowered, when the lets of its chain are out of scope:
// `a` then names nothing, the result was taken for a value nobody owns, and the arm released the
// list with the text it returned. The result of a let chain is therefore read through the chain's
// aliases: a variable a let of the chain bound to another variable is that variable, and a
// variable the chain bound to a value of its own is none an enclosing scope knows, even where one
// there has the same name (GRC_NO_LETALIASRESULT).
public sealed partial class Lowering
{
    private static bool LetAliasResultEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_LETALIASRESULT") is null;

    // The expression a chain of lets yields, a variable among them resolved to what it aliases.
    private Expr ResultThroughLetAliases(Expr body)
    {
        Dictionary<string, string?>? bound = null;
        Expr result = body;
        while (result is Expr.Let let)
        {
            bound ??= new Dictionary<string, string?>(StringComparer.Ordinal);
            bound[let.Name] = let.Value is Expr.Var source
                ? (bound.TryGetValue(source.Name, out string? earlier) ? earlier : source.Name)
                : null;
            result = let.Body;
        }

        result = ThroughTextReadAsBytes(result);
        if (!LetAliasResultEnabled
            || bound is null
            || result is not Expr.Var variable
            || !bound.TryGetValue(variable.Name, out string? aliased))
        {
            return result;
        }

        // A target names what it named where the chain began, which is what it names again where
        // the chain has ended, whether or not a later let of the chain bound the name anew. A value
        // the chain made itself has no name there at all, though one outside may spell the same.
        Expr.Var resolved = new(aliased ?? LetChainOwnValueName);
        AstSpans.Set(resolved, AstSpans.GetOrDefault(variable));
        return resolved;
    }

    // No binding has this name: the result of a let chain that is a value the chain bound itself.
    private const string LetChainOwnValueName = "<let chain value>";
}
