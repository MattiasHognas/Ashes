namespace Ashes.Semantics;

/// <summary>
/// A loop answering, at its exit, an arena value a let or a tuple bound earlier in the round
/// (<c>| (r, _) -> let w = (Name(r), i) in if i == n then (match w with | (a, _) -> a) else ..</c>):
/// the cell stores a borrow of <c>r</c>, a part of the loop's counted parameter, and the exit
/// releases that parameter while the caller still has to read the cell. Written as the result
/// itself the constructor is built counted; reached by a name it was returned as it was. The result
/// is copied beside the parameter's release like one whose cells took references of their own
/// (Lowering.ExitCellsOverLoopParameters.cs), and the copy retains what the cells borrow
/// (<c>GRC_NO_EXITCELLSOVERMATCHEDPARTS</c>).
/// </summary>
public sealed partial class Lowering
{
    private static bool ExitCellsOverMatchedPartsEnabled =>
        System.Environment.GetEnvironmentVariable("GRC_NO_EXITCELLSOVERMATCHEDPARTS") is null;

    // Whether an arena cell the result is, or holds at any depth, stores a part of one of the
    // counted parameters without a reference of its own. The constructor cells found are named to
    // placement as copied without a release, unless a back edge copies them too.
    private bool ResultBorrowsMatchedParts(int bodyTemp, TcoContext tco, HashSet<int> counted, bool ownDuplicates = false)
    {
        if (!ExitCellsOverMatchedPartsEnabled)
        {
            return false;
        }

        HashSet<int> parameterSlots = [.. tco.ParamSlots];
        HashSet<int> copiedByBackEdge = [.. ResultCopyCarrierSlots(parameterSlots)];
        copiedByBackEdge.ExceptWith(parameterSlots);
        HashSet<int> cells = ArenaCellsHeldBy(bodyTemp, parameterSlots, []);
        bool borrows = cells.Any(cell => PartsStoredInCell(cell).Any(part => (IsDefinedBy<IrInst.Borrow>(part) || (ownDuplicates && PatternOwnerAggregateDuplicates.Contains(part))) && ReadsPartOfParameter(part, counted, parameterSlots)));
        if (borrows)
        {
            HashSet<int> handedOn = [];
            foreach (IrInst.StoreLocal store in _inst.OfType<IrInst.StoreLocal>().Where(store => copiedByBackEdge.Contains(store.Slot)).ToList())
            {
                handedOn.UnionWith(ArenaCellsHeldBy(store.Source, parameterSlots, []));
            }

            foreach (int cell in cells.Except(handedOn))
            {
                NameCellCopiedWithoutRelease(cell);
            }
        }

        return borrows;
    }

    // The same of a tuple answered whole (`then w`): it has no copy of its own kind among the
    // results copied beside a parameter's release, and moves into a counted tuple as one holding
    // parts of an owned slot does. A part the tuple stores directly is a duplicate of the pattern
    // owner, which the arena tuple never gives up; it is withdrawn with the copy.
    private bool MovesExitTupleOverMatchedParts(int bodyTemp, TypeRef resultType, TcoContext? tco)
    {
        if (tco is null
            || _inCoroutineBody
            || resultType is not TypeRef.TTuple tuple
            || IsRuntimeManagedResultTemp(bodyTemp)
            || ContainsUnresolvedLayoutType(tuple, [])
            || !CanRuntimeManageOwnedTupleType(tuple))
        {
            return false;
        }

        HashSet<int> counted = [.. tco.RuntimeManagedSlotsInOrder.Where(slot => tco.TryGetRuntimeManagedActiveSlot(slot, out _))];
        return counted.Count > 0 && ResultBorrowsMatchedParts(bodyTemp, tco, counted, ownDuplicates: true);
    }

    // The arena cells a value is or holds: through borrows, local slots, the parts stored in each
    // cell, and a part read back out of one.
    private HashSet<int> ArenaCellsHeldBy(int valueTemp, HashSet<int> parameterSlots, HashSet<int> visited)
    {
        HashSet<int> cells = [];
        Stack<int> pending = new([valueTemp]);
        while (pending.TryPop(out int temp))
        {
            if (!visited.Add(temp))
            {
                continue;
            }

            if (IsArenaCell(temp))
            {
                cells.Add(temp);
                PartsStoredInCell(temp).ForEach(pending.Push);
                continue;
            }

            switch (DefinitionOf(temp))
            {
                case IrInst.Borrow borrow:
                    pending.Push(borrow.SourceTemp);
                    break;
                case IrInst.LoadLocal load when !parameterSlots.Contains(load.Slot):
                    _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == load.Slot).ToList().ForEach(store => pending.Push(store.Source));
                    break;
                case IrInst.LoadMemOffset read:
                    foreach (int cell in ArenaCellsHeldBy(read.BasePtr, parameterSlots, []))
                    {
                        if (ConstructionWordSource(cell, read.OffsetBytes) is int word)
                        {
                            pending.Push(word);
                        }
                    }

                    break;
                case IrInst.GetAdtField read:
                    foreach (int cell in ArenaCellsHeldBy(read.Ptr, parameterSlots, []))
                    {
                        if (ConstructionFieldSource(cell, read.FieldIndex) is int field)
                        {
                            pending.Push(field);
                        }
                    }

                    break;
            }
        }

        return cells;
    }

    // Whether the temp reads a part, at any depth, of one of the counted parameters, through the
    // slots of pattern binders.
    private bool ReadsPartOfParameter(int temp, HashSet<int> counted, HashSet<int> parameterSlots)
    {
        HashSet<int> visited = [];
        Stack<int> pending = new([temp]);
        while (pending.TryPop(out int current))
        {
            if (!visited.Add(current))
            {
                continue;
            }

            switch (DefinitionOf(current))
            {
                case IrInst.Borrow borrow:
                    pending.Push(borrow.SourceTemp);
                    break;
                case IrInst.RcDup duplicate:
                    pending.Push(duplicate.SourceTemp);
                    break;
                case IrInst.LoadMemOffset read:
                    pending.Push(read.BasePtr);
                    break;
                case IrInst.GetAdtField read:
                    pending.Push(read.Ptr);
                    break;
                case IrInst.LoadLocal load when counted.Contains(load.Slot):
                    return true;
                case IrInst.LoadLocal load when !parameterSlots.Contains(load.Slot):
                    _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == load.Slot).ToList().ForEach(store => pending.Push(store.Source));
                    break;
            }
        }

        return false;
    }
}
