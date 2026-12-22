namespace Ashes.Semantics;

// A successor handed to the back edge by name (`let again = match next with | Full(s) -> Full(s) ..
// in loop(n - 1)(again)`) is copied without a literal to tell which children its cell owns, and the
// copy released every reference-counted child of the dying cell. A child the cell stored as a bare
// read of another value's field (a binder matched out of a `let` bound cell, whose owner is that
// cell's own source) or through a retain left without effect was only borrowed: the copy's retain is
// the only reference the cell's child gained, and the release took the owner's. Such a child is not
// released when any cell reaching the successor stores it that way (GRC_NO_BORROWEDSUCCESSORCHILD).
public sealed partial class Lowering
{
    private static bool BorrowedSuccessorChildRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_BORROWEDSUCCESSORCHILD") is null;

    private bool NamedSuccessorBorrowsChild(int successorTemp, ConstructorSymbol constructor, int fieldIndex)
    {
        if (!BorrowedSuccessorChildRuleEnabled
            || _successorCopyParameterSlots is not { } parameterSlots
            || !ReferenceEquals(_successorCopyBody, _inst)
            || !TryCollectSuccessorCells(successorTemp, parameterSlots, out List<int> cells))
        {
            return false;
        }

        foreach (int cell in cells)
        {
            int allocation = FindLastInstruction(instruction => instruction is IrInst.AllocAdt { RuntimeManaged: false } adt && adt.Target == cell);
            if (allocation >= 0
                && ((IrInst.AllocAdt)_inst[allocation]).Tag == GetConstructorTag(constructor)
                && ConstructionFieldSource(cell, fieldIndex) is int stored
                && (IsBareFieldRead(stored) || IsUnrealizedConstructionRetain(stored)))
            {
                return true;
            }
        }

        return false;
    }
}
