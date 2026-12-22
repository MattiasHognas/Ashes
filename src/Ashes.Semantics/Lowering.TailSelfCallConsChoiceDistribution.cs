using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A tail self call whose one argument conses a value onto a choice
    // (`go(rest)(Slot(fixed) :: (match acc with | first :: _ -> first :: acc | [] -> acc))`) hands the
    // next iteration a cell over a joined tail: no back-edge shape covers a cons whose tail is a
    // choice, so the accumulator stayed in the arena and the loop kept every predecessor. The head is
    // distributed over the choice and the call into its arms
    // (`match acc with | first :: _ -> go(rest)(Slot(fixed) :: first :: acc) | [] -> go(rest)(Slot(fixed) :: acc)`),
    // so each arm is a back edge growing the accumulator. Only when the head is a variable, a literal
    // or a tuple, list or record of them, the scrutinee or condition is a variable or such arithmetic,
    // no arm has a guard or binds a name the head or another argument reads, and every other argument
    // is distributable: each path still evaluates the head and every argument once, and nothing that
    // can fail or has an effect moves past the choice (GRC_NO_TAILCALLCONSCHOICEDISTRIBUTION).
    private static bool TailCallConsChoiceDistributionEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_TAILCALLCONSCHOICEDISTRIBUTION") is null;

    private static Expr? DistributeSelfCallOverConsChoice(TailScope scope, Expr.Call call)
    {
        if (!TailCallConsChoiceDistributionEnabled
            || SelfCallStages(scope, call) is not { } stages)
        {
            return null;
        }

        (Expr head, List<Expr.Call> calls) = stages;
        int branching = -1;
        for (int i = 0; i < calls.Count; i++)
        {
            if (calls[i].Arg is Expr.Cons { Tail: Expr.Match or Expr.If } cons && IsDistributableConsHead(cons.Head) && branching < 0)
            {
                branching = i;
            }
            else if (!IsDistributableArgument(calls[i].Arg))
            {
                return null;
            }
        }

        if (branching < 0)
        {
            return null;
        }

        Expr.Cons consed = (Expr.Cons)calls[branching].Arg;
        HashSet<string> read = new(StringComparer.Ordinal) { scope.Self };
        CollectNamesRead(consed.Head, read);
        for (int i = 0; i < calls.Count; i++)
        {
            if (i != branching)
            {
                CollectNamesRead(calls[i].Arg, read);
            }
        }

        Expr ArmCall(TailScope armScope, Expr tail)
        {
            Expr.Cons armCons = WithSpanOf(consed, new Expr.Cons(CloneDistributableArgument(consed.Head), tail));
            return DistributeTail(armScope, RebuildSelfCall(head, calls, branching, armCons));
        }

        return consed.Tail switch
        {
            Expr.If conditional when IsDistributableArgument(conditional.Cond) =>
                WithSpanOf(conditional, conditional with { Then = ArmCall(scope, conditional.Then), Else = ArmCall(scope, conditional.Else) }),
            Expr.Match match when IsDistributableArgument(match.Value)
                && match.Cases.All(arm => arm.Guard is null && !read.Any(name => PatternBinds(arm.Pattern, name))) =>
                DistributeConsChoiceArms(scope, match, ArmCall),
            _ => null,
        };
    }

    private static Expr DistributeConsChoiceArms(TailScope scope, Expr.Match match, Func<TailScope, Expr, Expr> armCall)
    {
        List<MatchCase> arms = new(match.Cases.Count);
        foreach (MatchCase arm in match.Cases)
        {
            TailScope armScope = scope with { Lets = scope.Lets.Except(scope.Lets.Where(name => PatternBinds(arm.Pattern, name))) };
            arms.Add(arm with { Body = armCall(armScope, arm.Body) });
        }

        return WithSpanOf(match, match with { Cases = arms });
    }

    // The function's own name applied to as many arguments as it takes, as the head and the stages.
    private static (Expr Head, List<Expr.Call> Calls)? SelfCallStages(TailScope scope, Expr.Call call)
    {
        List<Expr.Call> calls = [];
        Expr head = call;
        while (head is Expr.Call applied)
        {
            calls.Add(applied);
            head = applied.Func;
        }

        calls.Reverse();
        return head is Expr.Var { Name: var name }
            && string.Equals(name, scope.Self, StringComparison.Ordinal)
            && calls.Count == scope.Arity
                ? (head, calls)
                : null;
    }

    // A value built without a call: evaluating it in each arm instead of before the choice
    // allocates only itself and cannot fail.
    private static bool IsDistributableConsHead(Expr head)
        => head switch
        {
            Expr.Var or Expr.QualifiedVar or Expr.IntLit or Expr.UIntLit or Expr.FloatLit or Expr.StrLit
                or Expr.RuneLit or Expr.BoolLit => true,
            Expr.TupleLit tuple => tuple.Elements.All(IsDistributableConsHead),
            Expr.ListLit list => list.Elements.All(IsDistributableConsHead),
            Expr.RecordLit record => record.Fields.All(field => IsDistributableConsHead(field.Value)),
            _ => false,
        };

    private static void CollectNamesRead(Expr expression, HashSet<string> names)
    {
        switch (expression)
        {
            case Expr.Var variable:
                names.Add(variable.Name);
                return;
            case Expr.QualifiedVar qualified:
                names.Add(qualified.Module);
                return;
            default:
                foreach (Expr child in EnumerateChildren(expression))
                {
                    CollectNamesRead(child, names);
                }

                return;
        }
    }
}
