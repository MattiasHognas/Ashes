namespace Ashes.Semantics;

// A value an arena aggregate stores is replaced by an arena copy when it is counted, so what the slot
// of that step holds was taken to hold no counted part. A cell built in the arena is not copied: it
// holds the counted values it was built over as they are. `(None, "b" :: ts) :: built(n - 1)` keeps
// the reference its cell took of ts in an owned slot, and the return released it as out of the
// result's reach while the result still read the list.
//
// A list cell built here that holds a counted head or tail is therefore copied whole, like a
// counted list: the aggregate holds nothing of them, and the reference the cell took is released
// with the function's other owners (GRC_NO_ARENACELLOVERCOUNTEDCOPY). Any other cell built here
// keeps the slot within the result's reach (GRC_NO_DEMOTEDARENACELLREACH).
public sealed partial class Lowering
{
    private readonly HashSet<(List<IrInst> Body, int Slot)> _copiedArenaCellSlots = [];

    private bool MayHoldArenaCellBuiltHere(int temp)
        => Environment.GetEnvironmentVariable("GRC_NO_DEMOTEDARENACELLREACH") is null && IsArenaCellBuiltHere(temp, 0);

    // The temp is a cell this function built in the arena, read as it is or through its lets.
    private bool IsArenaCellBuiltHere(int temp, int depth)
        => ArenaCellBuiltHere(temp, depth) >= 0;

    private int ArenaCellBuiltHere(int temp, int depth)
        => DefinitionOf(temp) switch
        {
            IrInst.Alloc { RuntimeManaged: false } or IrInst.AllocAdt { RuntimeManaged: false, FieldCount: > 0 } => temp,
            IrInst.Borrow borrow when depth < 8 => ArenaCellBuiltHere(borrow.SourceTemp, depth + 1),
            IrInst.LoadLocal { Slot: int slot } when depth < 8
                => _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == slot).Select(store => ArenaCellBuiltHere(store.Source, depth + 1)).FirstOrDefault(cell => cell >= 0, -1),
            _ => -1,
        };

    // The arena list cell, or an arena cell built with it as its tail, holds a counted head or tail.
    // So does a cell whose head is such a cell (`(None, ("b" :: ts) :: [])`): the copy is deep, and
    // the inner cell's reference was left to nobody (GRC_NO_ARENACELLOVERCOUNTEDHEADCELL).
    private bool IsArenaCellOverCountedTail(int temp, int depth)
    {
        int cell = ArenaCellBuiltHere(temp, 0);
        if (cell < 0 || depth > 32 || DefinitionOf(cell) is not IrInst.Alloc)
        {
            return false;
        }

        int tailOffset = Environment.GetEnvironmentVariable("GRC_NO_ARENACELLOVERCOUNTEDHEADCELL") is null
            ? -1
            : HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex);
        return _inst.OfType<IrInst.StoreMemOffset>().Any(store => store.BasePtr == cell
            && (IsRuntimeManagedResultTemp(store.Source)
                || DefinitionOf(store.Source) is IrInst.RcDup { RuntimeManaged: true }
                || ((tailOffset < 0 || store.OffsetBytes == tailOffset) && IsArenaCellOverCountedTail(store.Source, depth + 1))));
    }

    // The arena copy of such a cell, or -1.
    private int TryCopyArenaCellOverCountedTail(int sourceTemp, TypeRef type, bool keepsSource)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_ARENACELLOVERCOUNTEDCOPY") is not null
            || !keepsSource
            || !GeneralRcEnabled
            || Prune(type) is not TypeRef.TList
            || !EmitDeepCopyIsComplete(type)
            || !IsArenaCellOverCountedTail(sourceTemp, 0))
        {
            return -1;
        }

        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, EmitDeepCopy(sourceTemp, type)));
        _copiedArenaCellSlots.Add((_inst, resultSlot));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        return resultTemp;
    }
}
