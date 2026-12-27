using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool ShortCircuitTailAnalysisEnabled
        => RuleSwitches.SHORTCIRCUITTAILANALYSIS;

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
        if (IsBindingChainLink(expression))
        {
            return DesugarShortCircuitBindingChain(expression);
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

    private static bool IsBindingChainLink(Expr expression)
        => expression is Expr.Let or Expr.LetResult or Expr.LetRecursive or RecursiveGroupExpr;

    // A program's top-level declarations become one chain of bindings, each the body of the one
    // before it. The chain is walked in a loop, so its length is not bounded by the native stack:
    // the bound values are rewritten on the way in and the bindings rebuilt on the way out.
    private static Expr DesugarShortCircuitBindingChain(Expr first)
    {
        List<(Expr Binding, List<Expr> Values)> chain = [];
        Expr current = first;
        while (IsBindingChainLink(current))
        {
            (List<Expr> values, Expr body) = current switch
            {
                Expr.Let let => ([DesugarShortCircuit(let.Value)], let.Body),
                Expr.LetResult let => ([DesugarShortCircuit(let.Value)], let.Body),
                Expr.LetRecursive let => ([DesugarShortCircuit(let.Value)], let.Body),
                RecursiveGroupExpr group => (group.Bindings.Select(binding => DesugarShortCircuit(binding.Value)).ToList(), group.Body),
                _ => throw new InvalidOperationException("Expected a binding expression."),
            };
            chain.Add((current, values));
            current = body;
        }

        Expr result = DesugarShortCircuit(current);
        for (int index = chain.Count - 1; index >= 0; index--)
        {
            (Expr binding, List<Expr> values) = chain[index];
            result = WithDesugaredChildren(binding, values, result);
        }

        return result;
    }

    private static Expr WithDesugaredChildren(Expr binding, List<Expr> values, Expr body)
    {
        if (binding is RecursiveGroupExpr group)
        {
            if (ReferenceEquals(body, group.Body)
                && group.Bindings.Zip(values).All(pair => ReferenceEquals(pair.First.Value, pair.Second)))
            {
                return group;
            }

            RecursiveGroupExpr rewritten = group with
            {
                Bindings = [.. group.Bindings.Zip(values, (source, value) => (source.Name, value))],
                Body = body,
            };
            AstSpans.Set(rewritten, AstSpans.GetOrDefault(group));
            return rewritten;
        }

        // A binding's children are mapped in order: its value, then its body.
        Expr[] children = [values[0], body];
        int position = 0;
        bool changed = false;
        Expr mapped = MapChildExpressions(binding, child =>
        {
            Expr desugared = children[position++];
            changed |= !ReferenceEquals(desugared, child);
            return desugared;
        });
        return changed ? mapped : binding;
    }
}
