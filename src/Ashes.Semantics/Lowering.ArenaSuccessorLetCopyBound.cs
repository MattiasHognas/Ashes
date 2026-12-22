using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // The arena copy an arena successor closure stores of a counted `let` owner is taken on every
    // iteration. An owner that shares cells with a value persisting across iterations
    // (`let xs = push(x)(acc)` over the accumulator `acc`) grows with the loop, so its copy made a
    // flat loop quadratic in memory. The copy is taken only where its cost is that of the
    // iteration's own work: a type whose values are bounded graphs, or a `let` of the loop body
    // whose value reads nothing but scalars and top-level functions, so every cell of it was built
    // by this iteration. Any other owner is kept out of the back-edge drops, as it was before the
    // copy existed (GRC_NO_ARENASUCCESSORLETCOPYBOUND).
    private bool ArenaSuccessorLetCopyIsBounded(Expr.Lambda lambda, string capture, TypeRef type)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_ARENASUCCESSORLETCOPYBOUND") is not null
            || HasBoundedCopy(type, []))
        {
            return true;
        }

        return _tcoCtx is { Body: { } body }
            && EnclosingLetValue(body, capture, lambda) is { } value
            && FreeVars(value, new HashSet<string>(StringComparer.Ordinal)).All(IsScalarOrTopLevelFunctionName);
    }

    private bool IsScalarOrTopLevelFunctionName(string name)
    {
        Binding? binding = Lookup(name);
        if (binding is null)
        {
            return false;
        }

        if (Prune(binding.Type) is not TypeRef.TFun)
        {
            return CanArenaReset(Prune(binding.Type));
        }

        return binding is Binding.Self or Binding.Intrinsic or Binding.ExternalFunction
            || TryResolveKnownFunctionLabel(name, out string label)
                && _closureLayoutsByLabel.TryGetValue(label, out var layout)
                && layout.Captures.Count == 0
                && layout.Records == 0;
    }

    // The value of the innermost `let` of the name whose body holds the closure literal: the walk
    // descends, through binding forms and calls, into the one child holding the literal.
    private static Expr? EnclosingLetValue(Expr root, string name, Expr.Lambda lambda)
    {
        Expr? value = null;
        Expr expression = root;
        while (!ReferenceEquals(expression, lambda))
        {
            Expr? next = BinderScanChildren(expression).FirstOrDefault(child => ContainsNode(child, lambda));
            if (next is null)
            {
                return null;
            }

            if (expression is Expr.Let let
                && ReferenceEquals(next, let.Body)
                && string.Equals(let.Name, name, StringComparison.Ordinal))
            {
                value = let.Value;
            }

            expression = next;
        }

        return value;
    }
}
