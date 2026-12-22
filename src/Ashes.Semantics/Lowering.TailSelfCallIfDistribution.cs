using System.Collections.Immutable;
using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A tail self call whose one argument is an `if` (`go(n - 1)(if c then A else next)`) hands the
    // next iteration a joined value: no back-edge analysis sees the `let` or literal each branch
    // names, and the join's ownership is the weakest of its arms. The call is distributed over the
    // `if` (`if c then go(n - 1)(A) else go(n - 1)(next)`) before any analysis runs, so each branch is a
    // back edge of its own. Only when every other argument is a variable, a literal or arithmetic on
    // them: each path still evaluates every argument once, and nothing with an effect moves past the
    // condition (GRC_NO_TAILCALLIFDISTRIBUTION).
    private static bool TailCallIfDistributionEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_TAILCALLIFDISTRIBUTION") is null;

    private static Program DistributeTailSelfCallsOverIf(Program program)
    {
        if (!TailCallIfDistributionEnabled)
        {
            return program;
        }

        bool anyChanged = false;
        List<TopLevelItem> items = new(program.Items.Count);
        foreach (TopLevelItem item in program.Items)
        {
            TopLevelItem rewritten = item switch
            {
                TopLevelItem.LetDecl binding => DistributeInLetDecl(binding),
                TopLevelItem.RecursiveGroup group => DistributeInRecursiveGroup(group),
                _ => item,
            };
            anyChanged |= !ReferenceEquals(rewritten, item);
            items.Add(rewritten);
        }

        Expr? body = program.Body;
        Expr? distributedBody = body is null ? null : DistributeTailSelfCalls(body);
        anyChanged |= !ReferenceEquals(body, distributedBody);
        return anyChanged ? program with { Items = items, Body = distributedBody! } : program;
    }

    private static TopLevelItem DistributeInLetDecl(TopLevelItem.LetDecl binding)
    {
        Expr value = DistributeTailSelfCalls(binding.Value);
        if (binding.IsRecursive)
        {
            value = DistributeInFunction(binding.Name, value);
        }

        if (ReferenceEquals(value, binding.Value))
        {
            return binding;
        }

        TopLevelItem.LetDecl rewritten = binding with { Value = value };
        AstSpans.Set(rewritten, AstSpans.GetOrDefault(binding));
        AstSpans.SetLetDeclExtent(rewritten, AstSpans.GetLetDeclExtentOrDefault(binding));
        return rewritten;
    }

    private static TopLevelItem DistributeInRecursiveGroup(TopLevelItem.RecursiveGroup group)
    {
        bool changed = false;
        List<(string Name, Expr Value)> bindings = new(group.Bindings.Count);
        foreach ((string name, Expr value) in group.Bindings)
        {
            Expr distributed = DistributeInFunction(name, DistributeTailSelfCalls(value));
            changed |= !ReferenceEquals(distributed, value);
            bindings.Add((name, distributed));
        }

        if (!changed)
        {
            return group;
        }

        TopLevelItem.RecursiveGroup rewritten = group with { Bindings = bindings };
        AstSpans.Set(rewritten, AstSpans.GetOrDefault(group));
        AstSpans.SetRecursiveGroupExtent(rewritten, AstSpans.GetRecursiveGroupExtentOrDefault(group));
        return rewritten;
    }

    // Every nested `let recursive` of an expression; subtrees without one keep their identity.
    private static Expr DistributeTailSelfCalls(Expr expression)
    {
        bool changed = false;
        Expr Visit(Expr child)
        {
            Expr distributed = DistributeTailSelfCalls(child);
            changed |= !ReferenceEquals(distributed, child);
            return distributed;
        }

        Expr mapped = expression is Expr.Match match
            ? MapMatchKeepingFlags(match, Visit, Visit)
            : MapChildExpressions(expression, Visit);
        Expr result = changed ? mapped : expression;
        if (result is not Expr.LetRecursive recursive)
        {
            return result;
        }

        Expr value = DistributeInFunction(recursive.Name, recursive.Value);
        return ReferenceEquals(value, recursive.Value)
            ? result
            : CopyLetRecursiveSpans(recursive, recursive with { Value = value });
    }

    private static Expr.Match MapMatchKeepingFlags(Expr.Match match, Func<Expr, Expr> mapValue, Func<Expr, Expr> mapBody)
    {
        Expr.Match rebuilt = match with
        {
            Value = mapValue(match.Value),
            Cases = [.. match.Cases.Select(arm => arm with
            {
                Body = mapBody(arm.Body),
                Guard = arm.Guard is null ? null : mapValue(arm.Guard),
            })],
        };
        AstSpans.Set(rebuilt, AstSpans.GetOrDefault(match));
        return rebuilt;
    }

    private static Expr DistributeInFunction(string self, Expr value)
    {
        if (value is not Expr.Lambda lambda || string.Equals(lambda.ParamName, self, StringComparison.Ordinal))
        {
            return value;
        }

        Expr body = lambda.Body is Expr.Lambda
            ? DistributeInFunctionBody(self, lambda.Body, 1)
            : DistributeTail(new TailScope(self, 1, []), lambda.Body);
        return ReferenceEquals(body, lambda.Body)
            ? value
            : CopyLambdaSpans(lambda, lambda with { Body = body });
    }

    private static Expr DistributeInFunctionBody(string self, Expr body, int arity)
    {
        if (body is not Expr.Lambda lambda)
        {
            return DistributeTail(new TailScope(self, arity, []), body);
        }

        if (string.Equals(lambda.ParamName, self, StringComparison.Ordinal))
        {
            return body;
        }

        Expr inner = DistributeInFunctionBody(self, lambda.Body, arity + 1);
        return ReferenceEquals(inner, lambda.Body)
            ? body
            : CopyLambdaSpans(lambda, lambda with { Body = inner });
    }
}

public sealed partial class Lowering
{
    // The function's name, its arity, and the names the `let`s on the way to a tail position bound.
    private sealed record TailScope(string Self, int Arity, ImmutableHashSet<string> Lets)
    {
        public bool Shadows(string name) => string.Equals(name, Self, StringComparison.Ordinal);
    }

    // The tail positions of a function body: `if` branches, `match` arms and `let` bodies, until a
    // binding shadows the function's own name.
    private static Expr DistributeTail(TailScope scope, Expr expression)
    {
        switch (expression)
        {
            case Expr.If conditional:
                {
                    Expr then = DistributeTail(scope, conditional.Then);
                    Expr otherwise = DistributeTail(scope, conditional.Else);
                    return ReferenceEquals(then, conditional.Then) && ReferenceEquals(otherwise, conditional.Else)
                        ? expression
                        : WithSpanOf(conditional, conditional with { Then = then, Else = otherwise });
                }
            case Expr.Match match when !match.Cases.Any(arm => PatternBinds(arm.Pattern, scope.Self)):
                return DistributeInMatchArms(scope, match);
            case Expr.Let binding when !scope.Shadows(binding.Name):
                {
                    Expr body = DistributeTail(scope with { Lets = scope.Lets.Add(binding.Name) }, binding.Body);
                    return ReferenceEquals(body, binding.Body)
                        ? expression
                        : CopyLetSpans(binding, binding with { Body = body });
                }
            case Expr.LetRecursive recursive when !scope.Shadows(recursive.Name):
                {
                    Expr body = DistributeTail(scope with { Lets = scope.Lets.Remove(recursive.Name) }, recursive.Body);
                    return ReferenceEquals(body, recursive.Body)
                        ? expression
                        : CopyLetRecursiveSpans(recursive, recursive with { Body = body });
                }
            case Expr.Call call:
                return DistributeSelfCallOverConsChoice(scope, call) ?? DistributeSelfCall(scope, call);
            default:
                return expression;
        }
    }

    // A name an arm's pattern binds is no longer the `let`'s.
    private static Expr DistributeInMatchArms(TailScope scope, Expr.Match match)
    {
        bool changed = false;
        List<MatchCase> arms = new(match.Cases.Count);
        foreach (MatchCase arm in match.Cases)
        {
            TailScope armScope = scope with { Lets = scope.Lets.Except(scope.Lets.Where(name => PatternBinds(arm.Pattern, name))) };
            Expr body = DistributeTail(armScope, arm.Body);
            changed |= !ReferenceEquals(body, arm.Body);
            arms.Add(arm with { Body = body });
        }

        return changed ? WithSpanOf(match, match with { Cases = arms }) : match;
    }

    // One branch, or a branch of a nested `if`, names a `let` of the iteration: the value a back edge
    // analysis would follow into its binding. A choice between parameters, pattern bindings or
    // fresh values stays one back edge, where the choice-accumulator facts classify it.
    private static bool BranchNamesTailLet(TailScope scope, Expr branch)
        => branch switch
        {
            Expr.Var variable => scope.Lets.Contains(variable.Name),
            Expr.If conditional => BranchNamesTailLet(scope, conditional.Then) || BranchNamesTailLet(scope, conditional.Else),
            _ => false,
        };

    // A branch that is a number, a boolean or arithmetic: the choice is a scalar, which no back-edge
    // analysis owns, and splitting it only doubles the back edge.
    private static bool HasScalarBranch(Expr branch)
        => branch switch
        {
            Expr.If conditional => HasScalarBranch(conditional.Then) || HasScalarBranch(conditional.Else),
            Expr.IntLit or Expr.UIntLit or Expr.FloatLit or Expr.BoolLit or Expr.RuneLit
                or Expr.Add or Expr.Subtract or Expr.Multiply or Expr.Divide or Expr.Modulo
                or Expr.BitwiseAnd or Expr.BitwiseOr or Expr.BitwiseXor or Expr.ShiftLeft or Expr.ShiftRight or Expr.BitwiseNot
                or Expr.Equal or Expr.NotEqual or Expr.LessThan or Expr.LessOrEqual or Expr.GreaterThan or Expr.GreaterOrEqual
                or Expr.LogicalNot => true,
            _ => false,
        };

    private static Expr DistributeSelfCall(TailScope scope, Expr.Call call)
    {
        string self = scope.Self;
        int arity = scope.Arity;
        var calls = new List<Expr.Call>();
        Expr head = call;
        while (head is Expr.Call applied)
        {
            calls.Add(applied);
            head = applied.Func;
        }

        calls.Reverse();
        if (head is not Expr.Var { Name: var name }
            || !string.Equals(name, self, StringComparison.Ordinal)
            || calls.Count != arity)
        {
            return call;
        }

        int branching = -1;
        for (int i = 0; i < calls.Count; i++)
        {
            if (calls[i].Arg is Expr.If || TupleIfElement(calls[i].Arg) >= 0)
            {
                if (branching >= 0)
                {
                    return call;
                }

                branching = i;
            }
            else if (!IsDistributableArgument(calls[i].Arg))
            {
                return call;
            }
        }

        if (branching < 0 || BranchingConditional(calls[branching].Arg) is not { } conditional
            || !BranchNamesTailLet(scope, conditional) || HasScalarBranch(conditional))
        {
            return call;
        }

        Expr then = DistributeTail(scope, RebuildSelfCall(head, calls, branching, BranchArgument(calls[branching].Arg, conditional.Then)));
        Expr otherwise = DistributeTail(scope, RebuildSelfCall(head, calls, branching, BranchArgument(calls[branching].Arg, conditional.Else)));
        return WithSpanOf(conditional, conditional with { Then = then, Else = otherwise });
    }

    // A tuple argument one of whose elements is an `if`, every other a variable, a literal or
    // arithmetic on them (`go(n - 1)((if c then f else best, k + 1))`): the call is distributed over
    // that `if` too, each branch's call building its own tuple (GRC_NO_TAILCALLTUPLEIFDISTRIBUTION).
    private static int TupleIfElement(Expr argument)
    {
        if (argument is not Expr.TupleLit tuple
            || Environment.GetEnvironmentVariable("GRC_NO_TAILCALLTUPLEIFDISTRIBUTION") is not null)
        {
            return -1;
        }

        int[] branching = [.. Enumerable.Range(0, tuple.Elements.Count).Where(index => tuple.Elements[index] is Expr.If)];
        return branching is [int only]
            && Enumerable.Range(0, tuple.Elements.Count).All(index => index == only || IsDistributableArgument(tuple.Elements[index]))
                ? only
                : -1;
    }

    private static Expr.If? BranchingConditional(Expr argument)
        => argument is Expr.If conditional
            ? conditional
            : TupleIfElement(argument) is int index and >= 0 ? (Expr.If)((Expr.TupleLit)argument).Elements[index] : null;

    // The argument a branch's call passes: the branch itself, or the tuple with the branch in place
    // of the `if` and its other elements cloned.
    private static Expr BranchArgument(Expr argument, Expr branch)
    {
        if (argument is not Expr.TupleLit tuple)
        {
            return branch;
        }

        int index = TupleIfElement(argument);
        List<Expr> elements = [.. tuple.Elements.Select((element, position) => position == index ? branch : CloneDistributableArgument(element))];
        return WithSpanOf(tuple, tuple with { Elements = elements });
    }

    // Each branch's call gets nodes of its own: analyses key facts by the node.
    private static Expr.Call RebuildSelfCall(Expr head, List<Expr.Call> calls, int branching, Expr argument)
    {
        Expr current = CloneDistributableArgument(head);
        for (int i = 0; i < calls.Count; i++)
        {
            current = WithSpanOf(calls[i], calls[i] with
            {
                Func = current,
                Arg = i == branching ? argument : CloneDistributableArgument(calls[i].Arg),
            });
        }

        return (Expr.Call)current;
    }

    private static Expr CloneDistributableArgument(Expr argument)
        => argument is Expr.Var or Expr.QualifiedVar or Expr.IntLit or Expr.UIntLit or Expr.FloatLit or Expr.StrLit
            or Expr.RuneLit or Expr.BoolLit
            ? WithSpanOf(argument, argument with { })
            : MapChildExpressions(argument, CloneDistributableArgument);

    // A variable, a literal or arithmetic on them: evaluating it on either side of the condition
    // neither allocates beyond its own value nor can fail.
    private static bool IsDistributableArgument(Expr argument)
        => argument switch
        {
            Expr.Var or Expr.QualifiedVar or Expr.IntLit or Expr.UIntLit or Expr.FloatLit or Expr.StrLit
                or Expr.RuneLit or Expr.BoolLit => true,
            Expr.Add x => IsDistributableArgument(x.Left) && IsDistributableArgument(x.Right),
            Expr.Subtract x => IsDistributableArgument(x.Left) && IsDistributableArgument(x.Right),
            Expr.Multiply x => IsDistributableArgument(x.Left) && IsDistributableArgument(x.Right),
            Expr.BitwiseAnd x => IsDistributableArgument(x.Left) && IsDistributableArgument(x.Right),
            Expr.BitwiseOr x => IsDistributableArgument(x.Left) && IsDistributableArgument(x.Right),
            Expr.BitwiseXor x => IsDistributableArgument(x.Left) && IsDistributableArgument(x.Right),
            Expr.BitwiseNot x => IsDistributableArgument(x.Operand),
            _ => false,
        };

    private static T WithSpanOf<T>(Expr source, T target)
        where T : Expr
    {
        AstSpans.Set(target, AstSpans.GetOrDefault(source));
        return target;
    }
}
