using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool LetBoundExitCellEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_LETBOUNDEXITCELL") is null;

    // The cons a loop body binds with `let` in tail position and returns by name from one of its exits
    // (`let finished = component :: components in match order with | [] -> finished | ...`), while
    // the value is lowered.
    private Expr.Cons? _letBoundExitCell;

    // The let-bound cells lowered as a loop's exit cell: their tail took a reference of its own to the
    // parameter it conses onto.
    private readonly HashSet<Expr.Cons> _letBoundExitCells = new(ReferenceEqualityComparer.Instance);

    // The let value a loop returns by name is the cell the loop returns, as `| [] -> first :: acc` is:
    // an arena cell there would hold references to the loop's list parameters, which the loop releases
    // at that exit, so the cell would point at freed values. It is placed as the loop exit cell is.
    private Expr.Cons? LetBoundExitCellOf(Expr.Let let, bool inTailPosition)
        => LetBoundExitCellEnabled
            && inTailPosition
            && _tcoCtx is not null
            && let.Value is Expr.Cons cons
            && ReturnsBindingByName(let.Body, let.Name)
                ? cons
                : null;

    private void NoteLetBoundExitCell(Expr.Cons cons, bool exitCell)
    {
        if (!exitCell || !ReferenceEquals(cons, _letBoundExitCell))
        {
            return;
        }

        _letBoundExitCells.Add(cons);
    }

    // A back edge handing on a let-bound exit cell: the cell holds a reference of its own to the
    // parameter it conses onto, so the parameter's predecessor is still released at the back edge.
    private bool[] LetBoundExitCellArguments(List<Expr> collectedArgs)
        => collectedArgs
            .Select(argument => TryGetLetBoundValue(argument) is Expr.Cons cons && _letBoundExitCells.Contains(cons))
            .ToArray();

    private static bool ReturnsBindingByName(Expr expression, string name) => expression switch
    {
        Expr.Var variable => string.Equals(variable.Name, name, StringComparison.Ordinal),
        Expr.Match match => match.Cases.Any(matchCase => ReturnsBindingByName(matchCase.Body, name)),
        Expr.If conditional => ReturnsBindingByName(conditional.Then, name) || ReturnsBindingByName(conditional.Else, name),
        Expr.Let let => !string.Equals(let.Name, name, StringComparison.Ordinal) && ReturnsBindingByName(let.Body, name),
        _ => false,
    };
}
