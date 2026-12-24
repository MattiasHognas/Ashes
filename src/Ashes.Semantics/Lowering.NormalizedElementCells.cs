using Ashes.Frontend;

namespace Ashes.Semantics;

// An arena value a loop's counted tuple takes as an element (`let w = (Wrap([st, match st with | (s,
// js) -> ("p", js)]), st) in ..`) is copied onto the counted heap, and the copy takes a reference
// to every counted part however deep it stands. The cells in the arena, a tuple in a list in a
// constructor, took one for each part of the loop's parameter they store and give none up. They are
// withdrawn once the loop's placements are final, as those of a joined arm's cell are
// (GRC_NO_NORMALIZEDELEMENTCELLS).
public sealed partial class Lowering
{
    private readonly List<BorrowedScrutinee> _normalizedElementCells = [];

    private void NoteNormalizedElementCells(int elementTemp)
    {
        if (_tcoCtx is { } tco && Environment.GetEnvironmentVariable("GRC_NO_NORMALIZEDELEMENTCELLS") is null)
        {
            _normalizedElementCells.Add(new BorrowedScrutinee(tco, elementTemp));
        }
    }

    // A loop's exit answering what it takes out of a let's tuple (`let w = ([match st with | (s, _) ->
    // (s, [s])], i) in match w with | (a, _) -> a`) beside a round that hands on a counted value: the
    // exit's arm is copied for the join, not at the return, and the cells of the list are found
    // through the tuple only (GRC_NO_JOINCOPIEDCELLSTHROUGHLET).
    private void NoteJoinCopiedCellsReachedThroughLet(int cellTemp)
    {
        if (_tcoCtx is { } tco && Environment.GetEnvironmentVariable("GRC_NO_JOINCOPIEDCELLSTHROUGHLET") is null)
        {
            _normalizedElementCells.Add(new BorrowedScrutinee(tco, cellTemp));
        }
    }

    // A let's tuple the exit only reads (`let w = (s :: q, "z") in match w with | (a, z) ->
    // append(a)([z])`): the let's result holds references of its own and none of the tuple's cells,
    // which borrow from the loop's parameters until the exit releases them. A let whose body starts
    // another round hands its cells to the back edge and keeps their references
    // (GRC_NO_LETCELLSBEHINDOWNEDRESULT).
    private bool LetResultHoldsNoCellOfIt(Expr.Let? let, (int Temp, TypeRef Type) result)
    {
        bool ownedResult = IsRuntimeManagedResultTemp(result.Temp) || IsNormalizedJoinTemp(result.Temp) || HoldsNoPartOfSuccessorLet(result.Type);
        if (ownedResult && let is not null)
        {
            NoteCellsOfLetBehindOwnedResult(let);
        }

        return ownedResult;
    }

    private void NoteCellsOfLetBehindOwnedResult(Expr.Let let)
    {
        if (let.Value is not Expr.TupleLit
            || _tcoCtx is not { } tco
            || HasTailSelfCalls(let.Body, tco.SelfName, tco.ParamCount)
            || LocalSlotOf(let.Name) is not int slot
            || Environment.GetEnvironmentVariable("GRC_NO_LETCELLSBEHINDOWNEDRESULT") is not null)
        {
            return;
        }

        if (_inst.FindLast(instruction => instruction is IrInst.StoreLocal store && store.Slot == slot) is IrInst.StoreLocal bound)
        {
            _normalizedElementCells.Add(new BorrowedScrutinee(tco, bound.Source));
        }
    }

    private void WithdrawNormalizedElementCellRetains(TcoContext? tco)
    {
        List<BorrowedScrutinee> elements = _normalizedElementCells.FindAll(element => ReferenceEquals(element.Tco, tco));
        _ = _normalizedElementCells.RemoveAll(element => ReferenceEquals(element.Tco, tco));
        foreach (BorrowedScrutinee element in elements)
        {
            WithdrawRetainsOfCellsReachedThroughLet(element.CellTemp, tco);
        }
    }
}
