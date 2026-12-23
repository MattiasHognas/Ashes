using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A value viewed by a name its scope binds is kept alive for the scope's result, whatever the
/// result is. In <c>let z = Jobs(names) in if i > 5 then acc else loop(i + 1)(z :: acc)</c> the one
/// value that leaves the scope is <c>acc</c>, which holds nothing of <c>z</c>, and the list
/// <c>names</c> kept for it was released by no one. The binding counts only when a result of its
/// body may name it, or a name derived from it. A tail self call is not a result of the scope: it
/// leaves through the back edge, which releases the iteration's owners itself
/// (<c>GRC_NO_SCOPERESULTNAMES</c>).
/// </summary>
public sealed partial class Lowering
{
    private readonly Dictionary<TcoContext, HashSet<Expr>> _tailSelfCallsByLoop = new(ReferenceEqualityComparer.Instance);

    private bool ScopeResultMayNameLet(Expr.Let let)
        => Environment.GetEnvironmentVariable("GRC_NO_SCOPERESULTNAMES") is not null
            || ScopeResultMayName(let.Body, [let.Name]);

    private bool ScopeResultMayName(Expr expression, HashSet<string> names)
    {
        switch (expression)
        {
            case Expr.Let let:
                if (MentionsAny(let.Value, names))
                {
                    names = [.. names, let.Name];
                }

                return ScopeResultMayName(let.Body, names);
            case Expr.If conditional:
                return ScopeResultMayName(conditional.Then, names) || ScopeResultMayName(conditional.Else, names);
            case Expr.Match match:
                bool viewed = MentionsAny(match.Value, names);
                foreach (MatchCase matchCase in match.Cases)
                {
                    HashSet<string> armNames = [.. names];
                    if (viewed)
                    {
                        CollectPatternBinders(matchCase.Pattern, armNames);
                    }

                    if (ScopeResultMayName(matchCase.Body, armNames))
                    {
                        return true;
                    }
                }

                return false;
            case Expr.Call when _tcoCtx is { Body: { } body } loop && TailSelfCallsOf(loop, body).Contains(expression):
                return false;
            default:
                return MentionsAny(expression, names);
        }
    }

    private bool MentionsAny(Expr expression, HashSet<string> names)
        => FreeVars(expression, new HashSet<string>(StringComparer.Ordinal)).Overlaps(names);

    private HashSet<Expr> TailSelfCallsOf(TcoContext loop, Expr body)
    {
        if (!_tailSelfCallsByLoop.TryGetValue(loop, out HashSet<Expr>? calls))
        {
            calls = new HashSet<Expr>(ReferenceEqualityComparer.Instance);
            CollectTailSelfCalls(body, loop, calls);
            _tailSelfCallsByLoop[loop] = calls;
        }

        return calls;
    }

    private static void CollectTailSelfCalls(Expr expression, TcoContext loop, HashSet<Expr> calls)
    {
        switch (expression)
        {
            case Expr.Let let when !string.Equals(let.Name, loop.SelfName, StringComparison.Ordinal):
                CollectTailSelfCalls(let.Body, loop, calls);
                break;
            case Expr.If conditional:
                CollectTailSelfCalls(conditional.Then, loop, calls);
                CollectTailSelfCalls(conditional.Else, loop, calls);
                break;
            case Expr.Match match:
                foreach (MatchCase matchCase in match.Cases)
                {
                    HashSet<string> binders = new(StringComparer.Ordinal);
                    CollectPatternBinders(matchCase.Pattern, binders);
                    if (!binders.Contains(loop.SelfName))
                    {
                        CollectTailSelfCalls(matchCase.Body, loop, calls);
                    }
                }

                break;
            case Expr.Call when TryUnwindSelfCall(expression, loop.SelfName, loop.ParamCount, out _):
                calls.Add(expression);
                break;
        }
    }
}
