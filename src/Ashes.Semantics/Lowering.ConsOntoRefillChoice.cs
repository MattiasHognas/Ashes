using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A self call that puts cells in front of a choice between a call's result and the parameter
/// (<c>loop(a :: (if c then append(xs)(acc) else acc))</c>) refills the list as cells in front of
/// the call itself do. The choice was no edge the analysis knew, so the list stayed in the arena,
/// where no back edge releases what a call built for it (<c>GRC_NO_CONSONTOREFILLCHOICE</c>).
/// </summary>
public sealed partial class Lowering
{
    private static bool IsConsOntoRefillChoice(
        Expr structural,
        int ordinal,
        IReadOnlyDictionary<string, int> parameterScope,
        IReadOnlyDictionary<string, int> tailOwners)
        => Environment.GetEnvironmentVariable("GRC_NO_CONSONTOREFILLCHOICE") is null
            && LastTailOf(structural) is Expr.If or Expr.Match
            && RefillsOrHandsOn(LastTailOf(structural), ordinal, parameterScope, tailOwners, out bool refills)
            && refills;

    private static Expr LastTailOf(Expr expression)
    {
        while (expression is Expr.Cons cons)
        {
            expression = cons.Tail;
        }

        return expression;
    }

    // Every arm ends in a call's result, the parameter, its consumed tail or the empty list, with or
    // without cells in front; refills when one ends in a call's result.
    private static bool RefillsOrHandsOn(
        Expr expression,
        int ordinal,
        IReadOnlyDictionary<string, int> parameterScope,
        IReadOnlyDictionary<string, int> tailOwners,
        out bool refills)
    {
        refills = false;
        switch (LastTailOf(expression))
        {
            case Expr.Call:
                refills = true;
                return true;
            case Expr.Var name:
                return (parameterScope.TryGetValue(name.Name, out int parameter) && parameter == ordinal)
                    || (tailOwners.TryGetValue(name.Name, out int owner) && owner == ordinal);
            case Expr.ListLit { Elements.Count: 0 }:
                return true;
            case Expr.If conditional:
                bool thenKnown = RefillsOrHandsOn(conditional.Then, ordinal, parameterScope, tailOwners, out bool thenRefills);
                bool elseKnown = RefillsOrHandsOn(conditional.Else, ordinal, parameterScope, tailOwners, out bool elseRefills);
                refills = thenRefills || elseRefills;
                return thenKnown && elseKnown;
            case Expr.Match match:
                foreach (MatchCase matchCase in match.Cases)
                {
                    HashSet<string> binders = new(StringComparer.Ordinal);
                    CollectPatternBinders(matchCase.Pattern, binders);
                    if (binders.Any(binder => parameterScope.ContainsKey(binder) || tailOwners.ContainsKey(binder))
                        || !RefillsOrHandsOn(matchCase.Body, ordinal, parameterScope, tailOwners, out bool armRefills))
                    {
                        return false;
                    }

                    refills |= armRefills;
                }

                return true;
            default:
                return false;
        }
    }
}
