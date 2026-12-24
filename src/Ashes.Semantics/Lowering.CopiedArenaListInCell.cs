namespace Ashes.Semantics;

// `loop(i + 1)(n)(match x with | Name(s) -> Jobs([s]) | o -> o)`: the arm's constructor lies in the
// arena with the list it holds, and the list's cell took a reference to `s`. The join copies the
// constructor onto the reference-counted heap with the list, the copy taking a reference of its own,
// and only the references of the constructor's own fields were released behind it
// (Lowering.CopiedArenaCellRetains.cs): the one the inner cell took was left to nobody. The cells of
// a list only the constructor holds give theirs up as well (GRC_NO_COPIEDARENALISTINCELL).
public sealed partial class Lowering
{
    private void KeepRetainsOfListsInArenaCell(int cell, HashSet<int> parameterSlots, List<(int Slot, TypeRef Type)> kept)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_COPIEDARENALISTINCELL") is not null)
        {
            return;
        }

        List<(int Temp, TypeRef Type)> retains = [];
        foreach (IrInst.SetAdtField field in _inst.OfType<IrInst.SetAdtField>().Where(field => field.Ptr == cell))
        {
            CollectRetainsOfArenaListCells(field.Source, parameterSlots, retains);
        }

        foreach ((int retained, TypeRef type) in retains)
        {
            _arenaListHeadRetains.Remove((_inst, retained));
            kept.Add((KeepRetainInSlot(retained), type));
        }
    }

    // The references heads of arena list literals took, by the function's instructions and the temp.
    private readonly Dictionary<(List<IrInst> Function, int Temp), TypeRef> _arenaListHeadRetains = [];

    private void NoteArenaListHeadRetain(int borrowedTemp, int retainedTemp, TypeRef type)
    {
        if (retainedTemp != borrowedTemp && DefinitionOf(retainedTemp) is IrInst.RcDup { RuntimeManaged: true })
        {
            _arenaListHeadRetains[(_inst, retainedTemp)] = Prune(type);
        }
    }

    private void CollectRetainsOfArenaListCells(int listTemp, HashSet<int> parameterSlots, List<(int Temp, TypeRef Type)> retains)
    {
        int link = listTemp;
        while (IsArenaListCellHeldOnce(link))
        {
            int tail = -1;
            foreach (IrInst.StoreMemOffset store in _inst.OfType<IrInst.StoreMemOffset>().Where(store => store.BasePtr == link))
            {
                if (store.OffsetBytes == HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex))
                {
                    tail = store.Source;
                }
                else if (_arenaListHeadRetains.TryGetValue((_inst, store.Source), out TypeRef? type)
                    && DefinitionOf(store.Source) is IrInst.RcDup { RuntimeManaged: true } retain
                    && !ReadsLoopParameter(retain.SourceTemp, parameterSlots)
                    && !CollectsCallArgumentRetain(store.Source)
                    && !StoredIntoOwnedSlot(store.Source))
                {
                    retains.Add((store.Source, type));
                }
            }

            link = tail;
        }
    }

    // An arena list cell whose only use, beside the stores filling it, is the store into its holder.
    private bool IsArenaListCellHeldOnce(int temp)
        => temp >= 0
            && DefinitionOf(temp) is IrInst.Alloc { RuntimeManaged: false } cell
            && cell.SizeBytes == HeapLayouts.List.FixedAllocationSizeBytes
            && _inst.Count(instruction => StateMachineTransform.GetUsedTemps(instruction).Contains(temp)
                && !(instruction is IrInst.StoreMemOffset store && store.BasePtr == temp && store.Source != temp)) == 1;
}
