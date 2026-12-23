using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A `let` a loop's self call hands on under a choice written in the argument
/// (<c>let a = match x with | h :: _ -> h :: st | [] -> st in loop(i + 1)(if i % 2 == 0 then a else
/// st)</c>) becomes the next round's parameter on the rounds that pick it, exactly as one the call
/// passes by its name does. Asked only for the name itself, the rules for a successor `let` took
/// the value for one the round keeps to itself: a cell in it borrowed the text matched out of a
/// counted owner, the back edge released that owner, and an arena parameter read the freed text
/// on a later round, a wrong value in a plain run. The name in result position of an `if` or a
/// `match` in the argument is passed as well (<c>GRC_NO_SUCCESSORLETUNDERCHOICE</c>).
/// </summary>
public sealed partial class Lowering
{
    private static bool ChoiceHandsNameOn(Expr argument, string name, int depth)
        => argument switch
        {
            Expr.Var passed => string.Equals(passed.Name, name, StringComparison.Ordinal),
            _ when depth >= 8 || Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORLETUNDERCHOICE") is not null => false,
            Expr.If conditional => ChoiceHandsNameOn(conditional.Then, name, depth + 1) || ChoiceHandsNameOn(conditional.Else, name, depth + 1),
            Expr.Match match => match.Cases.Any(matchCase => !PatternBindsName(matchCase.Pattern, name) && ChoiceHandsNameOn(matchCase.Body, name, depth + 1)),
            _ => false,
        };

    private static bool PatternBindsName(Pattern pattern, string name)
    {
        HashSet<string> binders = new(StringComparer.Ordinal);
        CollectPatternBinders(pattern, binders);
        return binders.Contains(name);
    }
}
