using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool LetBoundSuccessorKeepRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_LETBOUNDSUCCESSORKEEP") is null;

    private static bool LetBoundCallSuccessorKeepRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_LETBOUNDCALLSUCCESSORKEEP") is null;

    // A call whose result a `let` of the loop body names (`let made = entry(v)(supply) in
    // loop(rest)(made :: entries)`): a successor the loop keeps in the arena that accumulates the
    // name onto its parameter borrows the result at every iteration, as an arm's binder of a
    // matched call result does, so the result is kept until the function returns.
    private void CollectArenaSuccessorsNamingLetBoundCall(Expr body, Expr.Call call, TcoContext tco, List<int> ordinals)
    {
        if (!LetBoundCallSuccessorKeepRuleEnabled || FindLetBoundToCellOver(body, call) is not { } let)
        {
            return;
        }

        HashSet<string> binders = new(StringComparer.Ordinal) { let.Name };
        AddLetBoundNamesReachingBinders(let.Body, binders);
        CollectArenaSuccessorsNamingBinder(let.Body, binders, tco, ordinals);
    }

    // The `let` whose value is the call, or a chain of cons cells with the call as a head
    // (`let next = entry(v)(supply) :: entries`).
    private static Expr.Let? FindLetBoundToCellOver(Expr root, Expr.Call call)
    {
        Stack<Expr> pending = new();
        pending.Push(root);
        while (pending.Count > 0)
        {
            Expr expression = pending.Pop();
            if (expression is Expr.Let let)
            {
                Expr value = let.Value;
                while (value is Expr.Cons cons && !ReferenceEquals(cons.Head, call))
                {
                    value = cons.Tail;
                }

                if (ReferenceEquals(value, call) || value is Expr.Cons)
                {
                    return let;
                }
            }

            if (expression is Expr.Lambda && !ReferenceEquals(expression, root))
            {
                continue;
            }

            foreach (Expr child in BinderScanChildren(expression))
            {
                pending.Push(child);
            }
        }

        return null;
    }

    // The names a successor argument names, with every name a `let` of the loop body binds
    // replaced by what its value names, transitively: a successor bound before the self call
    // (`let next = (variable, v) :: renaming in loop(rest)(next)`) accumulates onto its parameter
    // exactly as the same value written in the argument's place does.
    private HashSet<string> NamedThroughLoopLets(HashSet<string> named, TcoContext tco)
    {
        if (!LetBoundSuccessorKeepRuleEnabled || tco.Body is not { } body)
        {
            return named;
        }

        HashSet<string> expanded = new(named, StringComparer.Ordinal);
        bool grew = true;
        while (grew)
        {
            grew = false;
            Stack<Expr> pending = new();
            pending.Push(body);
            while (pending.Count > 0)
            {
                Expr expression = pending.Pop();
                if (expression is Expr.Lambda)
                {
                    continue;
                }

                if (expression is Expr.Let let && expanded.Contains(let.Name))
                {
                    foreach (string name in FreeVars(let.Value, new HashSet<string>(StringComparer.Ordinal)))
                    {
                        grew |= expanded.Add(name);
                    }
                }

                foreach (Expr child in BinderScanChildren(expression))
                {
                    pending.Push(child);
                }
            }
        }

        return expanded;
    }
}
