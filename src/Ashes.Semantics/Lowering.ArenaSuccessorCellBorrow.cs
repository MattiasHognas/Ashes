using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// The head duplicate of an arena successor cell over an arena-placed loop. A tail self-call
/// argument consing a pattern-bound string onto an arena parameter
/// (`name :: more -> sccs(order)(more)(name :: component)(components)`) built an arena cell that took
/// the pattern owner's duplicate of its head. A string is protected even when its root parameter
/// stays in the arena, so the duplicate became a retain, and an arena cell releases nothing: every
/// iteration left one reference behind.
///
/// Where the binding's root parameter and the parameter the cell becomes both stay in the arena,
/// the cell borrows its head as the root's own arena cells do: the root's cells hold no reference
/// either, so the string's owner is outside the loop and outlives every arena cell the loop builds
/// over it, and the result leaves the loop through the boundary copy that takes references of its
/// own. The duplicate stays an unplaced marker.
/// </summary>
public sealed partial class Lowering
{
    private static bool ArenaSuccessorCellBorrowEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ARENASUCCESSORCELLBORROW") is null;

    // The tail self-call argument being lowered (LowerTcoArgumentForSlot).
    private Expr? _tcoArgumentExpression;

    // Per function: the pattern-owner duplicates an arena successor cell took of its head, with the
    // loop parameter slot the cell becomes.
    private readonly Dictionary<object, Dictionary<int, int>> _arenaSuccessorCellDuplicatesByFunction =
        new(ReferenceEqualityComparer.Instance);

    private Dictionary<int, int> ArenaSuccessorCellDuplicates
    {
        get
        {
            if (!_arenaSuccessorCellDuplicatesByFunction.TryGetValue(PatternOwnerDuplicateScopeKey, out Dictionary<int, int>? duplicates))
            {
                duplicates = [];
                _arenaSuccessorCellDuplicatesByFunction[PatternOwnerDuplicateScopeKey] = duplicates;
            }

            return duplicates;
        }
    }

    private void RecordArenaSuccessorCellHeadDuplicate(Expr.Cons cons, int cellTemp, int headDuplicate)
    {
        (TcoContext Loop, int Slot)? destination = _tcoArgumentDestination is { } argumentDestination
            && _tcoArgumentExpression is not null
            && IsArenaSuccessorCell(StripOrSelf(_tcoArgumentExpression), cons)
                ? argumentDestination
                : SuccessorLetCellDestinationOf(cons) ?? SuccessorDestinationHolding(cons);
        if (headDuplicate < 0
            || !ArenaSuccessorCellBorrowEnabled
            || !GeneralRcEnabled
            || destination is not (TcoContext loop, int slot)
            || !ReferenceEquals(_tcoCtx, loop)
            || _callArgumentRetainFrame is not null
            || IsRuntimeManagedResultTemp(cellTemp)
            || DefinitionOf(cellTemp) is not IrInst.Alloc { RuntimeManaged: false }
            || DefinitionOf(headDuplicate) is not IrInst.RcDup { RuntimeManaged: false })
        {
            return;
        }

        ArenaSuccessorCellDuplicates[headDuplicate] = slot;
    }

    private static bool ArenaSuccessorTupleCellBorrowEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ARENASUCCESSORTUPLECELLBORROW") is null;

    // The cell is the tail self-call argument itself, or an element of a tuple literal that is
    // (`drive(rest)((insert(k)(x)(m), x :: acc))`): a tuple parameter that stays in the arena holds
    // its elements in the arena as a list parameter holds its cells, and leaves the loop through
    // the same boundary copy (GRC_NO_ARENASUCCESSORTUPLECELLBORROW).
    private bool IsArenaSuccessorCell(Expr argument, Expr.Cons cons)
        => IsArenaSuccessorChainCell(argument, cons)
            || (ArenaSuccessorTupleCellBorrowEnabled
                && argument is Expr.TupleLit tuple
                && tuple.Elements.Any(element => IsArenaSuccessorChainCell(StripOrSelf(element), cons)));

    private static bool ArenaSuccessorTupleElementBorrowEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ARENASUCCESSORTUPLEELEMENTBORROW") is null;

    // A tuple literal that is the tail self-call argument itself takes the pattern owners'
    // duplicates of its bare elements (`drive(rest)((insert(k)(x)(m), x :: acc, first))`): it is an
    // arena successor as a cell is, so an element read out of the arena parameter borrows from the
    // same root and leaves the loop through the same boundary copy
    // (GRC_NO_ARENASUCCESSORTUPLEELEMENTBORROW).
    private void RecordArenaSuccessorTupleElementDuplicates(
        Expr.TupleLit tuple,
        int tupleTemp,
        List<(int Temp, TypeRef Type)> duplicates,
        IReadOnlyList<LoweredValue> elements)
    {
        if (duplicates.Count == 0
            || !ArenaSuccessorTupleElementBorrowEnabled
            || !ArenaSuccessorCellBorrowEnabled
            || !GeneralRcEnabled
            || (ArenaSuccessorItself(tuple) ?? SuccessorDestinationHolding(tuple)) is not (TcoContext loop, int slot)
            || !ReferenceEquals(_tcoCtx, loop)
            || _callArgumentRetainFrame is not null
            || IsRuntimeManagedResultTemp(tupleTemp)
            || DefinitionOf(tupleTemp) is not IrInst.Alloc { RuntimeManaged: false })
        {
            return;
        }

        foreach ((int temp, TypeRef _) in duplicates)
        {
            if (elements.Any(element => element.Temp == temp)
                && DefinitionOf(temp) is IrInst.RcDup { RuntimeManaged: false })
            {
                ArenaSuccessorCellDuplicates[temp] = slot;
            }
        }
    }

    private (TcoContext Loop, int Slot)? ArenaSuccessorItself(Expr.TupleLit tuple)
        => _tcoArgumentExpression is { } argument && ReferenceEquals(StripOrSelf(argument), tuple) ? _tcoArgumentDestination : null;

    // The parameter a cell written anywhere in a successor becomes a part of: in an arm of a match or
    // an if, inside another tuple, list or constructor, or in the value of the `let` the successor
    // names (`loop(i + 1)(n)(st)((match st with | (s, js) -> (s, [s]), f))`). The part becomes the
    // same arena parameter as a cell that is the whole successor, and the proof does not depend on
    // how deep it is written (GRC_NO_ARENASUCCESSORNESTEDBORROW).
    private (TcoContext Loop, int Slot)? SuccessorDestinationHolding(Expr part)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_ARENASUCCESSORNESTEDBORROW") is not null)
        {
            return null;
        }

        if (_tcoArgumentExpression is { } argument
            && _tcoArgumentDestination is { } destination
            && PartsWrittenInto(argument).Contains(part))
        {
            return destination;
        }

        return _successorLetCells is { } bound && PartsWrittenInto(bound.Value).Contains(part)
            ? (bound.Loop, bound.Slot)
            : null;
    }

    private readonly Dictionary<Expr, HashSet<Expr>> _partsWrittenInto = new(ReferenceEqualityComparer.Instance);

    // Every expression the successor's value is built of, outside a call's arguments, collected once: a
    // large literal asks for each of its parts.
    private HashSet<Expr> PartsWrittenInto(Expr successor)
    {
        if (_partsWrittenInto.TryGetValue(successor, out HashSet<Expr>? parts))
        {
            return parts;
        }

        parts = new HashSet<Expr>(ReferenceEqualityComparer.Instance);
        Stack<Expr> pending = new();
        pending.Push(successor);
        while (pending.Count > 0)
        {
            Expr current = StripOrSelf(pending.Pop());
            if (!parts.Add(current))
            {
                continue;
            }

            foreach (Expr inner in PartsHandedOn(current))
            {
                pending.Push(inner);
            }
        }

        _partsWrittenInto[successor] = parts;
        return parts;
    }

    private IEnumerable<Expr> PartsHandedOn(Expr expression)
        => expression switch
        {
            Expr.If conditional => [conditional.Then, conditional.Else],
            Expr.Match match => match.Cases.Select(matchCase => matchCase.Body),
            Expr.Let let => [let.Value, let.Body],
            Expr.Cons cell => [cell.Head, cell.Tail],
            Expr.TupleLit tuple => tuple.Elements,
            Expr.ListLit list => list.Elements,
            Expr.Call call when IsConstructorExpression(call) => ConstructorArgumentsOf(call),
            _ => [],
        };

    // The same for a constructor's field.
    private void RecordArenaSuccessorFieldDuplicate(Expr argument, int duplicateTemp)
    {
        if (ArenaSuccessorCellBorrowEnabled
            && GeneralRcEnabled
            && _callArgumentRetainFrame is null
            && DefinitionOf(duplicateTemp) is IrInst.RcDup { RuntimeManaged: false }
            && SuccessorDestinationHolding(StripOrSelf(argument)) is (TcoContext loop, int slot)
            && ReferenceEquals(_tcoCtx, loop))
        {
            ArenaSuccessorCellDuplicates[duplicateTemp] = slot;
        }
    }

    private static bool ArenaSuccessorChainCellBorrowEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ARENASUCCESSORCHAINCELLBORROW") is null;

    // The cell is the successor expression itself, or an inner cell of a cons chain written in
    // place as that successor (`x :: x :: acc`): every cell of the chain becomes part of the same
    // arena parameter and leaves the loop through the same boundary copy
    // (GRC_NO_ARENASUCCESSORCHAINCELLBORROW).
    private bool IsArenaSuccessorChainCell(Expr successor, Expr.Cons cons)
    {
        Expr current = successor;
        while (true)
        {
            if (ReferenceEquals(current, cons))
            {
                return true;
            }

            if (!ArenaSuccessorChainCellBorrowEnabled || current is not Expr.Cons outer)
            {
                return false;
            }

            current = StripOrSelf(outer.Tail);
        }
    }

    // True when a pattern owner's duplicate is an arena successor cell's head that stays a borrow:
    // the owner's root parameter and the cell's parameter both ended up in the arena.
    private bool ArenaSuccessorCellBorrowsDuplicate(TcoContext tco, PatternBindingPlacementSite site, int duplicateTemp)
        => site.RootParameterSlot >= 0
            && !tco.IsRuntimeManagedSlot(site.RootParameterSlot)
            && !site.HeldByReferenceCountedTuple
            && ArenaSuccessorCellDuplicates.TryGetValue(duplicateTemp, out int slot)
            && !tco.IsRuntimeManagedSlot(slot);
}
