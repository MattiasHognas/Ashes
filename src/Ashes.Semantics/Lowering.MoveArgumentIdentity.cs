using Ashes.Frontend;

namespace Ashes.Semantics;

// Whether a variable passed as an argument is the binding the move proof speaks of, and not another
// binding of the same name. The proof counts the uses of a parameter (or of a let) by name and stops
// counting where the name is bound again, so a use under a lambda parameter, a pattern or a let of that
// name counted as no use at all, while the argument written there was taken for the parameter: the
// callee then held a value somebody else still read for its own and rebuilt it in place.
public sealed partial class Lowering
{
    private static bool MoveArgumentIdentityEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_MOVEARGUMENTIDENTITY") is null;

    // True when `argument`, this very node, stands in `scope` where `argument.Name` still means what it
    // means at the top of `scope`. A node the walk does not reach, or reaches only through a form it does
    // not know, is not the binding.
    private static bool IsUseOfScopeBinding(Expr.Var argument, Expr scope)
        => !MoveArgumentIdentityEnabled || OccursUnshadowed(argument, scope);

    private static bool OccursUnshadowed(Expr.Var argument, Expr expression)
    {
        string name = argument.Name;
        switch (expression)
        {
            case Expr.Var variable:
                return ReferenceEquals(variable, argument);
            case Expr.If conditional:
                return OccursUnshadowed(argument, conditional.Cond)
                    || OccursUnshadowed(argument, conditional.Then)
                    || OccursUnshadowed(argument, conditional.Else);
            case Expr.Call call:
                return OccursUnshadowed(argument, call.Func) || OccursUnshadowed(argument, call.Arg);
            case Expr.Lambda lambda:
                return !string.Equals(lambda.ParamName, name, StringComparison.Ordinal)
                    && OccursUnshadowed(argument, lambda.Body);
            case Expr.Match match:
                return OccursUnshadowedInMatch(argument, match);
            default:
                return OccursUnshadowedInBinding(argument, expression);
        }
    }

    private static bool OccursUnshadowedInMatch(Expr.Var argument, Expr.Match match)
    {
        if (OccursUnshadowed(argument, match.Value))
        {
            return true;
        }

        foreach (MatchCase matchCase in match.Cases)
        {
            if (!PatternBinds(matchCase.Pattern, argument.Name)
                && (OccursUnshadowed(argument, matchCase.Body)
                    || (matchCase.Guard is not null && OccursUnshadowed(argument, matchCase.Guard))))
            {
                return true;
            }
        }

        return false;
    }

    private static bool OccursUnshadowedInBinding(Expr.Var argument, Expr expression)
    {
        string name = argument.Name;
        switch (expression)
        {
            case Expr.Let let:
                return OccursUnshadowed(argument, let.Value)
                    || (!string.Equals(let.Name, name, StringComparison.Ordinal) && OccursUnshadowed(argument, let.Body));
            case Expr.LetResult letResult:
                return OccursUnshadowed(argument, letResult.Value)
                    || (!string.Equals(letResult.Name, name, StringComparison.Ordinal) && OccursUnshadowed(argument, letResult.Body));
            case Expr.LetRecursive recursive:
                return !string.Equals(recursive.Name, name, StringComparison.Ordinal)
                    && (OccursUnshadowed(argument, recursive.Value) || OccursUnshadowed(argument, recursive.Body));
            case RecursiveGroupExpr group:
                return !group.Bindings.Any(binding => string.Equals(binding.Name, name, StringComparison.Ordinal))
                    && (OccursUnshadowed(argument, group.Body)
                        || group.Bindings.Any(binding => OccursUnshadowed(argument, binding.Value)));
            default:
                // Operators and literals bind nothing; any other form is not known here.
                foreach (Expr child in EnumerateChildren(expression))
                {
                    if (OccursUnshadowed(argument, child))
                    {
                        return true;
                    }
                }

                return false;
        }
    }
}
