namespace Ashes.Semantics;

/// <summary>
/// A function whose entry normalization owns its string parameter moves that one reference into the
/// counted aggregate that stores the parameter. Stored twice (`Box(name = h, run = (given (n) -> n +
/// byteLength(h)))`: the record's field and the closure's environment), both released it, and the
/// second release freed the caller's string under it. Every such store takes a reference of its
/// own instead, and the function releases the one it owns, which balances on every path however
/// many of the stores it runs (GRC_NO_STRINGPARAMETERSTOREDTWICE).
/// </summary>
public sealed partial class Lowering
{
    private static bool StringParameterStoredTwiceEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_STRINGPARAMETERSTOREDTWICE") is null;

    // True when the stores were given references of their own; the caller of this then releases the
    // parameter. One store keeps the move. A parameter whose own reference a call may have taken
    // over is left as it was.
    private bool TryRetainStringParameterStoredTwice(int argumentSlot, TypeRef parameterType)
    {
        if (!StringParameterStoredTwiceEnabled || Prune(parameterType) is not TypeRef.TStr)
        {
            return false;
        }

        HashSet<int> reads = [.. _inst.OfType<IrInst.LoadLocal>().Where(load => load.Slot == argumentSlot).Select(load => load.Target)];
        List<IrInst> stores = [.. _inst.Where(instruction => StoresIntoCountedCell(instruction, reads))];
        if (stores.Count < 2
            || _inst.Any(instruction => instruction is IrInst.CallClosure { RuntimeManagedArgumentFlagTemp: >= 0 } call && reads.Contains(call.ArgTemp)))
        {
            return false;
        }

        foreach (IrInst store in stores)
        {
            int index = _inst.FindIndex(instruction => ReferenceEquals(instruction, store));
            int retainedTemp = NewTemp();
            int readTemp = store is IrInst.SetAdtField field ? field.Source : ((IrInst.StoreMemOffset)store).Source;
            _inst[index] = store is IrInst.SetAdtField set
                ? set with { Source = retainedTemp }
                : ((IrInst.StoreMemOffset)store) with { Source = retainedTemp };
            _inst.Insert(index, new IrInst.RcDup(retainedTemp, readTemp, RuntimeManaged: true) { Location = store.Location });
        }

        return true;
    }

    private bool StoresIntoCountedCell(IrInst instruction, HashSet<int> reads)
        => instruction switch
        {
            IrInst.SetAdtField field => reads.Contains(field.Source) && DefinitionOf(field.Ptr) is IrInst.AllocAdt { RuntimeManaged: true },
            IrInst.StoreMemOffset memory => reads.Contains(memory.Source) && DefinitionOf(memory.BasePtr) is IrInst.Alloc { RuntimeManaged: true },
            _ => false,
        };
}
