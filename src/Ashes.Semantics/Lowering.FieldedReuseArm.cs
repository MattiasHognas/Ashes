using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // Direct in-place reuse saves storage only where a matched cell with fields becomes dead:
    // a nullary cell has nothing to rewrite, and an arm that still reads the accumulator keeps
    // its cell alive. An accumulator without such an arm is left to the other placements.
    private static bool DirectReuseHasFieldedDeadArm(Expr body, string accumulator)
    {
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GRC_NO_NULLARYREUSEACCUMULATOR")))
        {
            return true;
        }

        switch (body)
        {
            case Expr.If i:
                return DirectReuseHasFieldedDeadArm(i.Then, accumulator)
                    || DirectReuseHasFieldedDeadArm(i.Else, accumulator);
            case Expr.Let l:
                return DirectReuseHasFieldedDeadArm(l.Value, accumulator)
                    || DirectReuseHasFieldedDeadArm(l.Body, accumulator);
            case Expr.LetRecursive lr:
                return DirectReuseHasFieldedDeadArm(lr.Body, accumulator);
            case Expr.Match m:
                return MatchHasFieldedDeadArm(m, accumulator);
            default:
                return false;
        }
    }

    // A changing generic variant the loop can own on the reference-counted heap is reserved for
    // that placement, as region specialization is: rewritten in the arena, its cells would hold the
    // iteration's counted parts without a reference of their own, and every earlier iteration's
    // value they came out of would have to stay alive. The result type is not known yet when the
    // scan runs, so the reservation leaves the exit contract to the placement itself.
    private bool DirectReuseKeepsArenaPlacement(Expr body, TcoContext tco, Binding.Local accumulator, string name)
        => DirectReuseHasFieldedDeadArm(body, name)
            && (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GRC_NO_GENERICVARIANTDIRECTREUSE"))
                || !ReserveGenericVariantLoopRoot(tco, accumulator));

    private static bool MatchHasFieldedDeadArm(Expr.Match match, string accumulator)
    {
        bool onAccumulator = match.Value is Expr.Var v
            && string.Equals(v.Name, accumulator, StringComparison.Ordinal);
        foreach (MatchCase matchCase in match.Cases)
        {
            bool shadowed = PatternBindings(matchCase.Pattern)
                .Any(name => string.Equals(name, accumulator, StringComparison.Ordinal));
            if (onAccumulator
                && matchCase.Pattern is Pattern.Constructor { Patterns.Count: > 0 }
                && !ExprReferencesName(matchCase.Body, accumulator, shadowed))
            {
                return true;
            }

            if (!shadowed && DirectReuseHasFieldedDeadArm(matchCase.Body, accumulator))
            {
                return true;
            }
        }

        return false;
    }
}
