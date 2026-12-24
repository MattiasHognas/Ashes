namespace Ashes.Semantics;

/// <summary>
/// A <c>let</c>'s arena cell over a part of the state that a successor written as a choice hands on
/// (<c>let a = Run(name = "w", go = st.go) in loop(i + 1)(n)(if i % 2 == 0 then a else st)(given (j)
/// -> show(st))</c>, <c>go</c> a closure). The name is not the successor, so the owner of the
/// <c>let</c> releases the retains of its cell at the back edge, and the copy of the successor releases
/// the children of the cell it was made of: on the rounds that choose <c>a</c> the state lost a
/// reference it still needed. Which value was chosen is known at run time only, so the owner's
/// release is passed over where the successor is the very cell and its copy released the child
/// (<c>GRC_NO_CHOSENLETCELLRETAINS</c>).
/// </summary>
public sealed partial class Lowering
{
    // By function, successor and field: the children the copy of a successor released.
    private readonly HashSet<(object Function, int Successor, int Field)> _childrenReleasedBySuccessorCopy = [];

    // The owner whose cell retains a back edge is releasing.
    private (PendingTcoReset Info, OwnershipInfo Owned)? _backEdgeCellOwner;

    private void EmitWithBackEdgeCellOwner(PendingTcoReset info, OwnershipInfo owned, Action emit)
    {
        (PendingTcoReset Info, OwnershipInfo Owned)? outer = _backEdgeCellOwner;
        _backEdgeCellOwner = Environment.GetEnvironmentVariable("GRC_NO_CHOSENLETCELLRETAINS") is null ? (info, owned) : null;
        emit();
        _backEdgeCellOwner = outer;
    }

    private void EmitSuccessorChildRelease(int successorTemp, int field, Action emit)
    {
        int before = _inst.Count;
        emit();
        if (_inst.Count > before)
        {
            _ = _childrenReleasedBySuccessorCopy.Add((TempNoteScopeKey, successorTemp, field));
        }
    }

    // Jumps to the label where a successor's copy released the retain with the cell it was made of.
    private void EmitSkipRetainOfChosenCell(int retainTemp, string skipLabel)
    {
        if (_backEdgeCellOwner is not { } owner)
        {
            return;
        }

        foreach (int successorTemp in owner.Info.ArgTemps.Distinct())
        {
            if (TryCollectSuccessorCells(successorTemp, [.. owner.Info.ParamSlots], out List<int> cells, [], countedCallResults: true)
                && cells.Exists(cell => IsStoredInSlot(cell, owner.Owned.Slot)
                    && _childrenReleasedBySuccessorCopy.Any(child => ReferenceEquals(child.Function, TempNoteScopeKey)
                        && child.Successor == successorTemp
                        && ConstructionFieldSource(cell, child.Field) == retainTemp)))
            {
                int cellTemp = NewTemp();
                Emit(new IrInst.LoadLocal(cellTemp, owner.Owned.Slot));
                int differsTemp = NewTemp();
                Emit(new IrInst.CmpIntNe(differsTemp, cellTemp, successorTemp));
                Emit(new IrInst.JumpIfFalse(differsTemp, skipLabel));
            }
        }
    }

    private bool IsStoredInSlot(int temp, int slot)
        => _inst.Exists(instruction => instruction is IrInst.StoreLocal store && store.Slot == slot && store.Source == temp);
}
