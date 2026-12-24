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
