using System.Collections.Immutable;
using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// The exits of a loop for the retain of a borrowed closure result, read through a `let` that only
/// renames a parameter of the loop. The loop of a mutually recursive group binds each member's
/// parameters that way (<c>let st = slot2 in if i == n then st else pong(i + 1)(n)(st)</c>), so a
/// member returning its closure parameter before any back edge was not seen as returning a value
/// the loop only borrows: the result was handed to the caller as its own with no reference behind
/// it, and the caller's release of the argument freed the closure it then returned (a crash in a
/// plain run). The exit is read as the parameter the name stands for
/// (<c>GRC_NO_BORROWEDEXITTHROUGHPARAMETERLET</c>).
/// </summary>
public sealed partial class Lowering
{
    private List<Expr> BorrowedResultExits(Expr.Lambda function)
        => [.. DirectBorrowedResultExits(function), .. BorrowedExitsThroughChosenLets(function)];

    // A let naming a choice one arm of which is a value the function borrows (`let a = match op(i)
    // with | Some(x) -> (given (u) -> x(u) + ".") | None -> st in a`): the function answers that
    // value, and named only by the let it was handed to the caller without a reference
    // (GRC_NO_BORROWEDEXITTHROUGHCHOSENLET). The exits of the let's value are read where the let
    // stands; a name a pattern or a lambda binds in between is none the function borrows.
    private static List<Expr> BorrowedExitsThroughChosenLets(Expr.Lambda function)
    {
        List<Expr> exits = [];
        if (Environment.GetEnvironmentVariable("GRC_NO_BORROWEDEXITTHROUGHCHOSENLET") is null)
        {
            CollectExitsThroughChosenLets(function.Body, new ExitScope([], new HashSet<Expr>(ReferenceEqualityComparer.Instance)), throughLet: false, exits);
        }

        return exits;
    }

    // The names bound around an expression, each with the let's value and the scope that value
    // stands in, or null for a name bound another way.
    // `WalkedValues` holds the let values read already: a value's exits are the same whoever names it,
    // and read once for each mention a chain of choices between a name and itself doubled at each let.
    private sealed record ExitScope(ImmutableList<(string Name, Expr? Value, ExitScope? Scope)> Names, HashSet<Expr> WalkedValues)
    {
        public ExitScope With(string name, Expr? value) => new(Names.Add((name, value, this)), WalkedValues);
    }

    private static void CollectExitsThroughChosenLets(Expr expression, ExitScope scope, bool throughLet, List<Expr> exits)
    {
        switch (expression)
        {
            case Expr.If choice:
                CollectExitsThroughChosenLets(choice.Then, scope, throughLet, exits);
                CollectExitsThroughChosenLets(choice.Else, scope, throughLet, exits);
                break;
            case Expr.Let let:
                CollectExitsThroughChosenLets(let.Body, scope.With(let.Name, let.Value), throughLet, exits);
                break;
            case Expr.Match match:
                foreach (MatchCase matchCase in match.Cases)
                {
                    HashSet<string> binders = new(StringComparer.Ordinal);
                    CollectPatternBinders(matchCase.Pattern, binders);
                    CollectExitsThroughChosenLets(matchCase.Body, binders.Aggregate(scope, (inner, name) => inner.With(name, null)), throughLet, exits);
                }

                break;
            case Expr.Var variable when scope.Names.FindLast(bound => string.Equals(bound.Name, variable.Name, StringComparison.Ordinal)) is { Name: not null } bound:
                if (bound is { Value: { } value, Scope: { } around } && scope.WalkedValues.Add(value))
                {
                    CollectExitsThroughChosenLets(value, around, throughLet: true, exits);
                }

                break;
            case Expr.Var when throughLet:
                exits.Add(expression);
                break;
        }
    }

    private List<Expr> DirectBorrowedResultExits(Expr.Lambda function)
    {
        List<Expr> exits = [];
        string selfName = _borrowedResultLoop?.SelfName ?? string.Empty;
        if (_borrowedResultLoop is not { } loop
            || Environment.GetEnvironmentVariable("GRC_NO_BORROWEDEXITTHROUGHPARAMETERLET") is not null)
        {
            CollectLoopExitLeaves(function.Body, selfName, exits, 0);
            return exits;
        }

        ImmutableDictionary<string, string> renamed = ImmutableDictionary.Create<string, string>(StringComparer.Ordinal);
        foreach (string parameter in loop.ParamNames)
        {
            renamed = renamed.SetItem(parameter, parameter);
        }

        CollectExitLeavesThroughParameterLets(function.Body, selfName, renamed, exits, 0);
        return exits;
    }

    // `renamed` maps each name in scope that is a parameter of the loop, or a `let` of nothing but
    // such a name, to the parameter. A binder of any other value takes its name out.
    private static void CollectExitLeavesThroughParameterLets(
        Expr expression,
        string selfName,
        ImmutableDictionary<string, string> renamed,
        List<Expr> exits,
        int depth)
    {
        switch (expression)
        {
            case Expr.If choice when depth < 256:
                CollectExitLeavesThroughParameterLets(choice.Then, selfName, renamed, exits, depth + 1);
                CollectExitLeavesThroughParameterLets(choice.Else, selfName, renamed, exits, depth + 1);
                break;
            case Expr.Let let when depth < 256:
                ImmutableDictionary<string, string> inner = let.Value is Expr.Var value && renamed.TryGetValue(value.Name, out string? parameter)
                    ? renamed.SetItem(let.Name, parameter)
                    : renamed.Remove(let.Name);
                CollectExitLeavesThroughParameterLets(let.Body, selfName, inner, exits, depth + 1);
                break;
            case Expr.Match match when depth < 256:
                foreach (MatchCase matchCase in match.Cases)
                {
                    HashSet<string> binders = new(StringComparer.Ordinal);
                    CollectPatternBinders(matchCase.Pattern, binders);
                    CollectExitLeavesThroughParameterLets(matchCase.Body, selfName, renamed.RemoveRange(binders), exits, depth + 1);
                }

                break;
            case Expr.Call call when IsSelfCall(call, selfName):
                break;
            case Expr.Var variable when renamed.TryGetValue(variable.Name, out string? named):
                exits.Add(new Expr.Var(named));
                break;
            default:
                exits.Add(expression);
                break;
        }
    }
}
