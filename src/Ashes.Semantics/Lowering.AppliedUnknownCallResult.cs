using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// The result of a call of a function parameter (<c>pick(xs)</c>) has no known type until something
/// uses it, so a call whose result a <c>let</c> names and applies
/// (<c>let f = pick(xs) in f(Unit)</c>) was made before the result was known to be a closure: it
/// neither asked for the closure nor took it, and a counted one was released by nobody. A result
/// that is applied can only be a function, so its type is made one at the call
/// (GRC_NO_APPLIEDUNKNOWNCALLRESULT).
/// </summary>
public sealed partial class Lowering
{
    private static bool AppliedUnknownCallResultEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_APPLIEDUNKNOWNCALLRESULT") is null;

    // By a call bound to a name, the name and the expression it is visible in. The expression is
    // searched only when the call's result has no known type.
    private readonly Dictionary<Expr, (string Name, Expr Scope)> _namedCallResults = new(ReferenceEqualityComparer.Instance);

    private void NoteNamedCallResult(string name, Expr value, Expr scope)
    {
        if (AppliedUnknownCallResultEnabled && value is Expr.Call)
        {
            _namedCallResults[value] = (name, scope);
        }
    }

    // The calls the lets of a function body bind, nested functions excluded: each is a body of its own.
    private void NoteNamedCallResultsOf(Expr body)
    {
        for (Expr? current = body; current is not null; current = LetBodyOf(current))
        {
            if (current is Expr.Let let)
            {
                NoteNamedCallResult(let.Name, let.Value, let.Body);
            }

            Expr? next = LetBodyOf(current);
            foreach (Expr child in BinderScanChildren(current))
            {
                if (child is not Expr.Lambda && !ReferenceEquals(child, next))
                {
                    NoteNamedCallResultsOf(child);
                }
            }
        }
    }

    private static Expr? LetBodyOf(Expr expression)
        => expression switch
        {
            Expr.Let let => let.Body,
            Expr.LetRecursive recursive => recursive.Body,
            _ => null,
        };

    // Whether the name, as this scope binds it, is the function of a call. A rebinding hides it.
    private static bool AppliesName(Expr expression, string name)
    {
        if (expression is Expr.Call { Func: Expr.Var function } && string.Equals(function.Name, name, StringComparison.Ordinal))
        {
            return true;
        }

        return expression switch
        {
            Expr.Lambda lambda when string.Equals(lambda.ParamName, name, StringComparison.Ordinal) => false,
            Expr.Let let when string.Equals(let.Name, name, StringComparison.Ordinal) => AppliesName(let.Value, name),
            Expr.LetRecursive recursive when string.Equals(recursive.Name, name, StringComparison.Ordinal) => false,
            Expr.Match match => AppliesName(match.Value, name) || match.Cases.Any(matchCase => ArmAppliesName(matchCase, name)),
            _ => BinderScanChildren(expression).Any(child => AppliesName(child, name)),
        };
    }

    private static bool ArmAppliesName(MatchCase matchCase, string name)
    {
        HashSet<string> binders = new(StringComparer.Ordinal);
        CollectPatternBinders(matchCase.Pattern, binders);
        return !binders.Contains(name)
            && (AppliesName(matchCase.Body, name) || (matchCase.Guard is { } guard && AppliesName(guard, name)));
    }

    private TypeRef AppliedCallResultType(Expr.Call call, TypeRef resultType)
    {
        if (Prune(resultType) is TypeRef.TVar
            && _namedCallResults.TryGetValue(call, out (string Name, Expr Scope) named)
            && AppliesName(named.Scope, named.Name))
        {
            Unify(resultType, CreateLambdaTypes().Item4);
        }

        return Prune(resultType);
    }
}
