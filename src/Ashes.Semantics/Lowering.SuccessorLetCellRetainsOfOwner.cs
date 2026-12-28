namespace Ashes.Semantics;

/// <summary>
/// A successor <c>let</c>'s arena cell over a part of the state (<c>let a = Run(name = "w", go =
/// st.go) in loop(i + 1)(n)(if i % 2 == 0 then a else st)</c>, <c>go</c> a closure). The constructor
/// retained the part, and two rules release that retain where the cell is not handed on: the owner of
/// the <c>let</c> gives back the retains noted for its cell, and a way out of the <c>let</c> gives
/// back the children of the cell. On the edge that hands on <c>st</c>, and at an exit the
/// <c>let</c> encloses, both did, and the state lost a reference it still needed. A child whose retain
/// the owner released is left out of the cell's children there; the others, which no owner knows of,
/// are released as before. A second name for the cell (<c>let b = a in ..</c>) released it a second
/// time, and is left to the first
/// (<c>GRC_NO_SUCCESSORLETCELLRETAINSOFOWNER</c>).
/// </summary>
public sealed partial class Lowering
{
    private static bool SuccessorLetCellRetainsOfOwnerEnabled
        => RuleSwitches.SUCCESSORLETCELLRETAINSOFOWNER;

    // A `let` binding what another noted `let` bound names the same cell: every way out of it is a
    // way out of the other, which releases the cell.
    private bool RenamesSuccessorLetCell(int slot, List<SuccessorLetCell> cells)
    {
        if (!SuccessorLetCellRetainsOfOwnerEnabled
            || FindLastInstruction(instruction => instruction is IrInst.StoreLocal store && store.Slot == slot) is not (int bound and >= 0))
        {
            return false;
        }

        IrInst? definition = DefinitionOf(((IrInst.StoreLocal)_inst[bound]).Source);
        while (definition is IrInst.Borrow borrow)
        {
            definition = DefinitionOf(borrow.SourceTemp);
        }

        return definition is IrInst.LoadLocal load && cells.Exists(cell => cell.Slot == load.Slot);
    }

    // The retains owners of cells gave back on the back edge being emitted.
    private HashSet<int> _cellRetainsReleasedOnBackEdge = [];

    // The retains owners of cells gave back where their scope ended, by function.
    private readonly Dictionary<object, HashSet<int>> _cellRetainsReleasedAtScopeEnd = NewFunctionTempNotes();

    private HashSet<int> CellRetainsReleasedByOwners(PendingTcoReset info, Func<OwnershipInfo, bool> releasesItsRetains)
        => SuccessorLetCellRetainsOfOwnerEnabled
            ? [.. info.IterationOwnedDrops
                .Where(releasesItsRetains)
                .SelectMany(owned => owned.ArenaCellRetains!)
                .Select(retain => CellRetainOf(retain.Temp))]
            : [];

    private void NoteCellRetainsReleasedAtScopeEnd(OwnershipInfo info)
    {
        if (info.ArenaCellRetains is { } retains && SuccessorLetCellRetainsOfOwnerEnabled)
        {
            foreach ((int temp, TypeRef _) in retains)
            {
                NoteFunctionTemp(_cellRetainsReleasedAtScopeEnd, CellRetainOf(temp));
            }
        }
    }

    // The parked retains of captured cells the back edge being emitted has released, once every
    // closure over the cell was settled (`let q = Run(go = st.go, ..) in let recursive inner j a = ..
    // q .. in loop(i + 1)(n)(inner(0)(st))`). The release of the cell that follows on the same edge
    // leaves those children out as it does the retains of an owner without a closure: released
    // again there, the state lost the references it still holds
    // (GRC_NO_PARKEDRETAINSRELEASEDBEFORECELL).
    private (PendingTcoReset Edge, HashSet<int> Retains)? _parkedCellRetainsReleasedOnBackEdge;

    private void NoteParkedCellRetainsReleased(PendingTcoReset info, List<(int Temp, TypeRef Type)> retains)
    {
        if (!RuleSwitches.PARKEDRETAINSRELEASEDBEFORECELL || !SuccessorLetCellRetainsOfOwnerEnabled)
        {
            return;
        }

        if (_parkedCellRetainsReleasedOnBackEdge is not { } noted || !ReferenceEquals(noted.Edge, info))
        {
            noted = (info, []);
            _parkedCellRetainsReleasedOnBackEdge = noted;
        }

        foreach ((int temp, TypeRef _) in retains)
        {
            noted.Retains.Add(CellRetainOf(temp));
        }
    }

    private HashSet<int> TakeParkedCellRetainsReleased(PendingTcoReset info)
    {
        HashSet<int> retains = _parkedCellRetainsReleasedOnBackEdge is { } noted && ReferenceEquals(noted.Edge, info) ? noted.Retains : [];
        _parkedCellRetainsReleasedOnBackEdge = null;
        return retains;
    }

    // An owner with retains of its own binds the one cell they were noted for.
    private bool IsCellChildReleasedByOwner(int cellTemp, int fieldIndex)
    {
        TcoContext? loop = _emittingSuccessorLetCellRelease?.Tco ?? _resolvingBackEdgeLoop;
        return loop is not null
            && TryCollectSuccessorCells(cellTemp, [.. loop.ParamSlots], out List<int> cells)
            && cells.Exists(cell => ConstructionFieldSource(cell, fieldIndex) is int stored
                && (_emittingSuccessorLetCellRelease is null
                    ? _cellRetainsReleasedOnBackEdge.Contains(stored)
                    : IsNotedFunctionTemp(_cellRetainsReleasedAtScopeEnd, stored)));
    }
}
