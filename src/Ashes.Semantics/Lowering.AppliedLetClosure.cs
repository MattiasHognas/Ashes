using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A lambda under a `let`, applied where it is written (`(let s = f(x) in given (u) -> s)(y)`), is
    // lowered as the `let` around the application (`let s = f(x) in (given (u) -> s)(y)`). The value
    // is evaluated first either way. As the callee of the call the lambda left its `let`, so it was
    // made on the reference-counted heap with a reference to the bound value, and nothing released it
    // behind the call; inside the `let` it is a lambda applied in place, whose closure is on the
    // stack, and the `let` releases its value at its end (GRC_NO_APPLIEDLETCLOSURE).
    private static bool AppliedLetClosureRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_APPLIEDLETCLOSURE") is null;

    private (int, TypeRef)? TryLowerAppliedLetClosure(
        Expr.Call call,
        Expr rootExpr,
        List<Expr> collectedArgs,
        LoweredValueRequest request)
    {
        if (rootExpr is not Expr.Let || !AppliedLetClosureRuleEnabled)
        {
            return null;
        }

        List<Expr.Let> bindings = [];
        Expr closure = rootExpr;
        while (closure is Expr.Let { IsAwaitBinding: false } binding)
        {
            bindings.Add(binding);
            closure = binding.Body;
        }

        // `let g = given (u) -> s in g` names the lambda first; the call then goes through the name.
        if (closure is not Expr.Lambda && !(closure is Expr.Var named && NamesLambdaBinding(bindings, named.Name)))
        {
            return null;
        }

        TextSpan span = GetSpan(call);
        List<Expr.Let> aliases = [];
        Expr lowered = closure;
        for (int i = 0; i < collectedArgs.Count; i++)
        {
            Expr argument = collectedArgs[i];
            if (bindings.Exists(binding => ExprMentionsName(argument, binding.Name, 0)))
            {
                // The argument reads an outer variable one of the bindings shadows. A plain read can
                // be named in front of them; anything else would change the order of evaluation.
                if (argument is not Expr.Var)
                {
                    return null;
                }

                Expr.Let alias = new($"__applied_argument_{span.Start}_{i}", argument, argument);
                aliases.Add(alias);
                argument = new Expr.Var(alias.Name);
                AstSpans.Set(argument, span);
            }

            lowered = new Expr.Call(lowered, argument);
            AstSpans.Set(lowered, span);
        }

        for (int i = bindings.Count - 1; i >= 0; i--)
        {
            lowered = bindings[i] with { Body = lowered };
            AstSpans.Set(lowered, GetSpan(bindings[i]));
        }

        for (int i = aliases.Count - 1; i >= 0; i--)
        {
            lowered = aliases[i] with { Body = lowered };
            AstSpans.Set(lowered, span);
        }

        return LowerExpr(lowered, request).AsPair();
    }

    private static bool NamesLambdaBinding(List<Expr.Let> bindings, string name)
        => bindings.FindLast(binding => string.Equals(binding.Name, name, StringComparison.Ordinal)) is { Value: Expr.Lambda };
}
