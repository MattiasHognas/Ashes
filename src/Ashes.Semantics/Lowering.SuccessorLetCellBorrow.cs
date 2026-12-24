using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// The arena successor cell borrow (Lowering.ArenaSuccessorCellBorrow) for a cell a `let` binds
/// whose body is the loop's tail self call handing the name on as it is (`let next = match xs with
/// | x :: rest -> x :: rest | .. in loop(n - 1)(next)`): the cell becomes that parameter exactly as
/// a cell written in the argument does, so its head duplicate of a pattern owner stays a borrow
/// under the same proof, decided where the pattern owners are placed: the owner's root parameter
/// and the parameter the cell becomes both stay in the arena, so no cell the loop reads its head
/// out of holds a reference or is released by the loop, the string's owner is outside the loop and
/// outlives the call, and the result leaves through the boundary copy that takes references of its
/// own (GRC_NO_SUCCESSORLETCELLBORROW).
/// </summary>
public sealed partial class Lowering
{
    private static bool SuccessorLetCellBorrowEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORLETCELLBORROW") is null;

    private sealed record SuccessorLetCellDestination(TcoContext Loop, int Slot, Expr Value);

    private SuccessorLetCellDestination? _successorLetCells;

    // The destinations of the enclosing lets' values, restored once each value is lowered.
    private readonly Stack<SuccessorLetCellDestination?> _outerSuccessorLetCells = new();

    private void EnterSuccessorLetCells(Expr.Let let)
    {
        _outerSuccessorLetCells.Push(_successorLetCells);
        _successorLetCells = FindSuccessorLetCells(let);
    }

    private void LeaveSuccessorLetCells()
        => _successorLetCells = _outerSuccessorLetCells.Count > 0 ? _outerSuccessorLetCells.Pop() : null;

    private SuccessorLetCellDestination? FindSuccessorLetCells(Expr.Let let)
    {
        SuccessorLetCellDestination? outer = null;
        if (!SuccessorLetCellBorrowEnabled
            || !ArenaSuccessorCellBorrowEnabled
            || _tcoCtx is not { } loop
            || _inliningInProgress.Count > 0)
        {
            return outer;
        }

        List<Expr> arguments = [];
        if (CollectCallArgs(StripOrSelf(let.Body), arguments) is not Expr.Var root
            || !string.Equals(root.Name, loop.SelfName, StringComparison.Ordinal)
            || arguments.Count != loop.ParamCount
            || arguments.Count > loop.ParamSlots.Count)
        {
            return outer;
        }

        int index = arguments.FindIndex(argument => HandsNameOn(argument, let.Name));
        if (index < 0 || arguments.FindLastIndex(argument => MentionsName(argument, let.Name)) != index
            || arguments.FindIndex(argument => MentionsName(argument, let.Name)) != index)
        {
            return outer;
        }

        return new SuccessorLetCellDestination(loop, loop.ParamSlots[index], let.Value);
    }

    // The argument is the name, or is built with it (`loop(i + 1)(n)(st)((part, f))`): the let's value
    // becomes a part of the same parameter (GRC_NO_ARENASUCCESSORNESTEDBORROW).
    private bool HandsNameOn(Expr argument, string name)
        => IsVariableNamed(StripOrSelf(argument), name)
            || (Environment.GetEnvironmentVariable("GRC_NO_ARENASUCCESSORNESTEDBORROW") is null
                && PartsWrittenInto(argument).Any(part => IsVariableNamed(part, name)));

    private static bool MentionsName(Expr expression, string name) => ExprMentionsName(expression, name, 0);

    // A cell in result position of the let's value (through its `match` arms, `if` branches and
    // inner `let` bodies), or an inner cell of a chain written there.
    private (TcoContext Loop, int Slot)? SuccessorLetCellDestinationOf(Expr.Cons cons)
    {
        if (_successorLetCells is not { } destination)
        {
            return null;
        }

        Stack<Expr> pending = new();
        pending.Push(destination.Value);
        while (pending.Count > 0)
        {
            Expr expression = StripOrSelf(pending.Pop());
            switch (expression)
            {
                case Expr.Cons when IsArenaSuccessorChainCell(expression, cons):
                    return (destination.Loop, destination.Slot);
                case Expr.If conditional:
                    pending.Push(conditional.Then);
                    pending.Push(conditional.Else);
                    break;
                case Expr.Match match:
                    foreach (MatchCase matchCase in match.Cases)
                    {
                        pending.Push(matchCase.Body);
                    }

                    break;
                case Expr.Let inner:
                    pending.Push(inner.Body);
                    break;
            }
        }

        return null;
    }
}
