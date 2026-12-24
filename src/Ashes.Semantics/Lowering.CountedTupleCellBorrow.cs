namespace Ashes.Semantics;

/// <summary>
/// A constructor written as an element of a tuple that is built counted beside another element
/// (<c>let w = (Name(r), cells(3)([])) in loop(..)</c>, <c>r</c> matched out of the loop's
/// parameter) is an arena cell the tuple copies onto the reference-counted heap. The copy retains
/// each field for itself and nothing reads the arena cell afterwards. Lifetime placement, seeing
/// the copy, took the cell for one whose children are released and made the store of a borrowed
/// binding retain it: one reference of the binding left behind at every turn. The cell, and each
/// arena cell written in its fields, is named to placement as a cell copied without a release, so
/// the store borrows the owner until the copy has read the field
/// (<c>GRC_NO_COUNTEDTUPLECELLBORROW</c>).
/// </summary>
public sealed partial class Lowering
{
    private static bool CountedTupleCellBorrowEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_COUNTEDTUPLECELLBORROW") is null;

    private void NoteCellCopiedIntoCountedTuple(int cellTemp)
    {
        if (!CountedTupleCellBorrowEnabled || DefinitionOf(cellTemp) is not IrInst.AllocAdt { RuntimeManaged: false })
        {
            return;
        }

        NameCellCopiedWithoutRelease(cellTemp);
        for (int index = 0; index < _inst.Count; index++)
        {
            if (_inst[index] is IrInst.SetAdtField field && field.Ptr == cellTemp && field.Source != cellTemp)
            {
                NoteCellCopiedIntoCountedTuple(field.Source);
            }
        }
    }
}
