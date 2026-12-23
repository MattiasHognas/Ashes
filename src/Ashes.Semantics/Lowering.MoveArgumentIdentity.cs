using System.Diagnostics;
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
    // not know, is not the binding. The test rests on every use being a node of its own.
    private static bool IsUseOfScopeBinding(Expr.Var argument, Expr scope)
    {
        if (!MoveArgumentIdentityEnabled)
        {
            return true;
        }

        Debug.Assert(
            NodeOccurrences(argument, scope, underBinders: true) <= 1,
            $"The use of {argument.Name} passed as an argument stands at more than one place of its scope.");
        return NodeOccurrences(argument, scope, underBinders: false) > 0;
    }

    // How often the node stands in the expression; with `underBinders` unset, only where no binder of
    // its name is passed on the way.
    private static int NodeOccurrences(Expr.Var argument, Expr expression, bool underBinders)
    {
        string name = argument.Name;
        switch (expression)
        {
            case Expr.Var variable:
                return ReferenceEquals(variable, argument) ? 1 : 0;
            case Expr.If conditional:
                return NodeOccurrences(argument, conditional.Cond, underBinders)
                    + NodeOccurrences(argument, conditional.Then, underBinders)
                    + NodeOccurrences(argument, conditional.Else, underBinders);
            case Expr.Call call:
                return NodeOccurrences(argument, call.Func, underBinders) + NodeOccurrences(argument, call.Arg, underBinders);
            case Expr.Lambda lambda:
                return !underBinders && string.Equals(lambda.ParamName, name, StringComparison.Ordinal)
                    ? 0
                    : NodeOccurrences(argument, lambda.Body, underBinders);
            case Expr.Match match:
                return NodeOccurrencesInMatch(argument, match, underBinders);
            default:
                return NodeOccurrencesInBinding(argument, expression, underBinders);
        }
    }

    private static int NodeOccurrencesInMatch(Expr.Var argument, Expr.Match match, bool underBinders)
    {
        int occurrences = NodeOccurrences(argument, match.Value, underBinders);
        foreach (MatchCase matchCase in match.Cases)
        {
            if (underBinders || !PatternBinds(matchCase.Pattern, argument.Name))
            {
                occurrences += NodeOccurrences(argument, matchCase.Body, underBinders)
                    + (matchCase.Guard is null ? 0 : NodeOccurrences(argument, matchCase.Guard, underBinders));
            }
        }

        return occurrences;
    }

    private static int NodeOccurrencesInBinding(Expr.Var argument, Expr expression, bool underBinders)
    {
        bool Rebinds(string bound) => !underBinders && string.Equals(bound, argument.Name, StringComparison.Ordinal);
        switch (expression)
        {
            case Expr.Let let:
                return NodeOccurrences(argument, let.Value, underBinders)
                    + (Rebinds(let.Name) ? 0 : NodeOccurrences(argument, let.Body, underBinders));
            case Expr.LetResult letResult:
                return NodeOccurrences(argument, letResult.Value, underBinders)
                    + (Rebinds(letResult.Name) ? 0 : NodeOccurrences(argument, letResult.Body, underBinders));
            case Expr.LetRecursive recursive:
                return Rebinds(recursive.Name)
                    ? 0
                    : NodeOccurrences(argument, recursive.Value, underBinders) + NodeOccurrences(argument, recursive.Body, underBinders);
            case RecursiveGroupExpr group:
                return group.Bindings.Any(binding => Rebinds(binding.Name))
                    ? 0
                    : NodeOccurrences(argument, group.Body, underBinders)
                        + group.Bindings.Sum(binding => NodeOccurrences(argument, binding.Value, underBinders));
            default:
                // Operators and literals bind nothing; any other form is not known here.
                return EnumerateChildren(expression).Sum(child => NodeOccurrences(argument, child, underBinders));
        }
    }
}
