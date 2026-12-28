namespace Ashes.Semantics;

internal static partial class PerceusLifetimePlacement
{
    // The arena cells among the hints: successors of a tail self call whose copy at the back edge
    // retains every child for itself and releases none for the dying cell. A store into such a
    // cell borrows the owner whatever the function's other cells do.
    private static HashSet<int> SuccessorCellsCopiedWithoutRelease(List<IrInst> instructions, IReadOnlySet<IrInst>? hints)
    {
        var cells = new HashSet<int>();
        if (hints is null)
        {
            return cells;
        }

        foreach (IrInst instruction in instructions)
        {
            if (instruction is IrInst.AllocAdt { RuntimeManaged: false } cell && hints.Contains(cell))
            {
                cells.Add(cell.Target);
            }
        }

        return cells;
    }
}
