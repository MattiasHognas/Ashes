using System.Collections.Immutable;
using Ashes.Frontend;

namespace Ashes.Semantics;

// A closure that took a resource with it out of the scope that opened it closes the resource when
// the binding of the closure ends. That is right only for the closure's last holder, and a binding
// of a call's result is not always one: `let f = pick(v) in f(1)` where `pick` returns a closure
// bound elsewhere, or its own argument, or one it read out of a list, closed the file under every
// other holder, whose reads then failed.
// A binding closes resources only when its value is proven to be a closure nothing else holds: a
// function literal, a call of a named function whose every result is one (a literal, such a call, a
// `let` of one returned as it is), or an `if`, `match` or `let` choosing among those; a match arm's
// binding only when the matched value is a tuple, list or constructor written there out of such
// values. Any other binding leaves a resource dropper alone, so the resource stays open; what it
// owes a closure without one, the release of counted captures, is unchanged
// (GRC_NO_UNPROVENCLOSUREOWNER).
public sealed partial class Lowering
{
    private static bool UnprovenClosureOwnerRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_UNPROVENCLOSUREOWNER") is null;

    // The number of arguments after which the function a `let` binds returns a closure nothing else
    // holds, -1 when that is not proven. Decided where the `let` is, so the names its body calls are
    // the ones in scope there.
    private int FreshClosureResultArity(Expr.Let let)
    {
        if (!UnprovenClosureOwnerRuleEnabled || let.Value is not Expr.Lambda lambda)
        {
            return -1;
        }

        ImmutableDictionary<string, bool> locals = ImmutableDictionary.Create<string, bool>(StringComparer.Ordinal)
            .SetItem(let.Name, false);
        int arity = 0;
        Expr body = lambda;
        while (body is Expr.Lambda stage)
        {
            locals = locals.SetItem(stage.ParamName, false);
            body = stage.Body;
            arity++;
        }

        return IsFreshClosureExpr(body, locals) ? arity : -1;
    }

    // Whether the expression's value is a closure no other value holds. `locals` are the names bound
    // inside the expression being judged, with whether each is such a closure itself.
    private bool IsFreshClosureExpr(Expr expression, ImmutableDictionary<string, bool> locals)
    {
        switch (expression)
        {
            case Expr.Lambda:
                return true;
            case Expr.Var variable:
                return locals.TryGetValue(variable.Name, out bool fresh) && fresh;
            case Expr.Let let:
                return IsFreshClosureExpr(let.Body, locals.SetItem(let.Name, IsFreshClosureExpr(let.Value, locals)));
            case Expr.LetRecursive recursive:
                return IsFreshClosureExpr(recursive.Body, locals.SetItem(recursive.Name, false));
            case Expr.If conditional:
                return IsFreshClosureExpr(conditional.Then, locals) && IsFreshClosureExpr(conditional.Else, locals);
            case Expr.Match match:
                return match.Cases.All(matchCase => IsFreshClosureExpr(matchCase.Body, WithUnprovenNames(locals, PatternBindings(matchCase.Pattern))));
            case Expr.Call call:
                List<Expr> arguments = [];
                return CollectCallArgs(call, arguments) is Expr.Var root
                    && !locals.ContainsKey(root.Name)
                    && FreshClosureArityOf(root.Name) == arguments.Count;
            default:
                return false;
        }
    }

    // A name out of scope where it is called (a body lowered apart from where it was written) is the
    // top-level function of that name the call itself is resolved to.
    private readonly Dictionary<string, int> _topLevelFreshClosureArity = new(StringComparer.Ordinal);

    private int FreshClosureArityOf(string name)
        => Lookup(name) is { } callee
            ? callee.FreshClosureArity
            : _topLevelFunctionRefs.ContainsKey(name) ? _topLevelFreshClosureArity.GetValueOrDefault(name, -1) : -1;

    private static ImmutableDictionary<string, bool> WithUnprovenNames(ImmutableDictionary<string, bool> locals, IEnumerable<string> names)
    {
        foreach (string name in names)
        {
            locals = locals.SetItem(name, false);
        }

        return locals;
    }

    // Whether every closure a pattern can read out of the matched value is one nothing else holds:
    // the value is written there as a tuple, a list or a constructor of such closures and literals.
    private bool IsAggregateOfFreshClosures(Expr matchValue)
    {
        ImmutableDictionary<string, bool> none = ImmutableDictionary.Create<string, bool>(StringComparer.Ordinal);
        switch (matchValue)
        {
            case Expr.TupleLit tuple:
                return tuple.Elements.All(IsFreshClosureOrLiteral);
            case Expr.ListLit list:
                return list.Elements.All(IsFreshClosureOrLiteral);
            case Expr.Call call:
                List<Expr> arguments = [];
                return CollectCallArgs(call, arguments) is Expr.Var root
                    && _constructorSymbols.ContainsKey(root.Name)
                    && arguments.TrueForAll(IsFreshClosureOrLiteral);
            default:
                return false;
        }

        bool IsFreshClosureOrLiteral(Expr element)
            => element is Expr.IntLit or Expr.StrLit or Expr.BoolLit || IsFreshClosureExpr(element, none);
    }

    private void NoteLetClosureOwnerProof(Expr.Let let)
    {
        if (UnprovenClosureOwnerRuleEnabled
            && _ownershipScopes.Peek().TryGetValue(let.Name, out OwnershipInfo? info)
            && IsFunctionOwnership(info))
        {
            info.ProvenLastClosureHolder = IsFreshClosureExpr(let.Value, ImmutableDictionary.Create<string, bool>(StringComparer.Ordinal));
        }
    }

    private void NoteArmClosureOwnerProof(string name, Expr matchValue)
    {
        if (UnprovenClosureOwnerRuleEnabled
            && _ownershipScopes.Peek().TryGetValue(name, out OwnershipInfo? info)
            && IsFunctionOwnership(info))
        {
            info.ProvenLastClosureHolder = IsAggregateOfFreshClosures(matchValue);
        }
    }

    // The cleanup of a closure binding: one not proven the last holder leaves resource droppers alone.
    private IrInst.CleanupResource ClosureOwnerCleanup(int closureTemp, OwnershipInfo info)
        => new(closureTemp, info.TypeName, KeepsResources: UnprovenClosureOwnerRuleEnabled && !info.ProvenLastClosureHolder);

    private void FinishClosureMarks(IrFunction entry)
    {
        MarkGeneralRcOwnedResultClosures(entry);
        ClearClosureOwnerMarksWithoutResourceDroppers(entry);
    }

    // A program that made no resource dropper has nothing for the mark to keep: its cleanups are the
    // ones written before the rule.
    private void ClearClosureOwnerMarksWithoutResourceDroppers(IrFunction entry)
    {
        if (_closureDropperLabels.Count > 0)
        {
            return;
        }

        ClearClosureOwnerMarks(entry.Instructions);
        foreach (IrFunction function in _funcs)
        {
            ClearClosureOwnerMarks(function.Instructions);
        }
    }

    private static void ClearClosureOwnerMarks(List<IrInst> instructions)
    {
        for (int index = 0; index < instructions.Count; index++)
        {
            if (instructions[index] is IrInst.CleanupResource { KeepsResources: true } cleanup)
            {
                instructions[index] = cleanup with { KeepsResources = false };
            }
        }
    }
}
