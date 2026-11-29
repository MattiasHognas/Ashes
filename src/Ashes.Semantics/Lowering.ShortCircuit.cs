using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool ShortCircuitTailAnalysisEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_SHORTCIRCUITTAILANALYSIS") is null;

    // `a && b` is `if a then b else false`: the right operand is a tail position.
    private static Expr.If ShortCircuitAsIf(Expr.LogicalAnd and)
    {
        TextSpan span = GetSpan(and);
        Expr.BoolLit falseLit = new(false);
        AstSpans.Set(falseLit, span);
        Expr.If desugared = new(and.Left, and.Right, falseLit);
        AstSpans.Set(desugared, span);
        return desugared;
    }

    // `a || b` is `if a then true else b`: the right operand is a tail position.
    private static Expr.If ShortCircuitAsIf(Expr.LogicalOr or)
    {
        TextSpan span = GetSpan(or);
        Expr.BoolLit trueLit = new(true);
        AstSpans.Set(trueLit, span);
        Expr.If desugared = new(or.Left, trueLit, or.Right);
        AstSpans.Set(desugared, span);
        return desugared;
    }

    // Every analysis that finds tail self calls or classifies a loop's back edges walks `if`, `match`
    // and `let` tails. Rewriting `&&` and `||` into the `if` lowering builds for them, before any
    // analysis runs, gives the analyses and lowering one tail structure, so a back edge in a right
    // operand is seen by every walk. Subtrees without a short-circuit operator keep their identity.
    private static Program DesugarShortCircuitOperators(Program program, Func<TopLevelItem, Func<Expr, Expr>, TopLevelItem> rewriteItem)
    {
        if (!ShortCircuitTailAnalysisEnabled)
        {
            return program;
        }

        bool anyChanged = false;
        List<TopLevelItem> items = new(program.Items.Count);
        foreach (TopLevelItem item in program.Items)
        {
            bool itemChanged = false;
            TopLevelItem rewritten = rewriteItem(item, expression =>
            {
                Expr desugared = DesugarShortCircuit(expression);
                itemChanged |= !ReferenceEquals(desugared, expression);
                return desugared;
            });
            items.Add(itemChanged ? rewritten : item);
            anyChanged |= itemChanged;
        }

        Expr? body = program.Body;
        Expr? desugaredBody = body is null ? null : DesugarShortCircuit(body);
        anyChanged |= !ReferenceEquals(body, desugaredBody);
        return anyChanged ? program with { Items = items, Body = desugaredBody! } : program;
    }

    private static Expr DesugarShortCircuitExpression(Expr expression)
        => ShortCircuitTailAnalysisEnabled ? DesugarShortCircuit(expression) : expression;

    private static Expr DesugarShortCircuit(Expr expression)
    {
        if (expression is RecursiveGroupExpr group)
        {
            return DesugarShortCircuitGroup(group);
        }

        bool changed = false;
        Expr mapped = MapChildExpressions(expression, child =>
        {
            Expr desugared = DesugarShortCircuit(child);
            changed |= !ReferenceEquals(desugared, child);
            return desugared;
        });
        Expr result = changed ? mapped : expression;
        return result switch
        {
            Expr.LogicalAnd and => ShortCircuitAsIf(and),
            Expr.LogicalOr or => ShortCircuitAsIf(or),
            _ => result,
        };
    }

    private static Expr DesugarShortCircuitGroup(RecursiveGroupExpr group)
    {
        bool changed = false;
        List<(string Name, Expr Value)> bindings = new(group.Bindings.Count);
        foreach ((string name, Expr value) in group.Bindings)
        {
            Expr desugared = DesugarShortCircuit(value);
            changed |= !ReferenceEquals(desugared, value);
            bindings.Add((name, desugared));
        }

        Expr body = DesugarShortCircuit(group.Body);
        changed |= !ReferenceEquals(body, group.Body);
        if (!changed)
        {
            return group;
        }

        RecursiveGroupExpr rewritten = group with { Bindings = bindings, Body = body };
        AstSpans.Set(rewritten, AstSpans.GetOrDefault(group));
        return rewritten;
    }
}
