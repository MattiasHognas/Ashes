namespace Ashes.Semantics;

/// <summary>
/// A constructor cell written as an element of an arena tuple a loop's let binds (<c>let w =
/// (Name(r), r) in if i == n then w else loop(i + 1)(w)</c>). The release of the tuple's elements
/// tests whether each is reference counted and passed an arena cell by, but the cell took a reference
/// of its own to every heap child it stores: the copy of the tuple holds references of its own, so
/// the text <c>r</c> was left behind on every round and at the exit. Where every value reaching the
/// tuple stores such a cell at the element's place, read by nothing but the tuple, the cell's children are
/// released with it, as those of a let's own constructor cell are
/// (<c>GRC_NO_ARENATUPLECONSTRUCTORELEMENT</c>).
/// </summary>
public sealed partial class Lowering
{
    private void EmitArenaConstructorElementRelease(int tupleTemp, int index, int elementTemp, TypeRef elementType)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_ARENATUPLECONSTRUCTORELEMENT") is not null
            || !IsSuccessorLetNamedType(elementType)
            || (_emittingSuccessorLetCellRelease?.Tco ?? _resolvingBackEdgeLoop) is not { } loop
            || !TryCollectSuccessorCells(tupleTemp, [.. loop.ParamSlots], out List<int> tuples))
        {
            return;
        }

        List<int> cells = [];
        foreach (int tuple in tuples)
        {
            if (ConstructionWordSource(tuple, index * 8) is not int stored || !IsConstructorCellOfOneHolder(stored))
            {
                return;
            }

            cells.Add(stored);
        }

        TypeRef.TNamedType named = (TypeRef.TNamedType)Prune(elementType);
        string doneLabel = NewLabel("rc_tuple_constructor_element_done");
        PendingSuccessorLetCellRelease? outer = _emittingSuccessorLetCellRelease;
        if (outer is null)
        {
            if (!cells.TrueForAll(cell => SuccessorLetCellsOwnTheirChildren(cell, named, loop)))
            {
                return;
            }
        }
        else
        {
            int flagTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(flagTemp, 1));
            Emit(new IrInst.JumpIfFalse(flagTemp, doneLabel));
            _emittingSuccessorLetCellRelease = new PendingSuccessorLetCellRelease(loop, flagTemp, cells[0], named, [], []) { OtherCells = [.. cells.Skip(1)] };
            _pendingSuccessorLetCellReleases.Add(_emittingSuccessorLetCellRelease);
        }

        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, elementTemp));
        string arenaLabel = NewLabel("rc_tuple_constructor_element_in_arena");
        Emit(new IrInst.JumpIfFalse(countedTemp, arenaLabel));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(arenaLabel));
        EmitSuccessorLetNamedCellRelease(elementTemp, named, doneLabel);
        Emit(new IrInst.Label(doneLabel));
        _emittingSuccessorLetCellRelease = outer;
    }

    // An arena constructor cell this function built, which nothing reads but the one holder it is
    // stored into: a cell a let names is released for the let.
    private bool IsConstructorCellOfOneHolder(int temp)
        => DefinitionOf(temp) is IrInst.AllocAdt { RuntimeManaged: false }
            && IsCellOfOneHolder(temp);

    private bool IsCellOfOneHolder(int cellTemp)
        => _inst.Count(instruction => StateMachineTransform.GetUsedTemps(instruction).Contains(cellTemp)
            && !(instruction is IrInst.SetAdtField field && field.Ptr == cellTemp)
            && !(instruction is IrInst.StoreMemOffset store && store.BasePtr == cellTemp)) == 1;
}
