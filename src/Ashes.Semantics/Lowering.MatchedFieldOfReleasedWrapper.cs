namespace Ashes.Semantics;

// `match other(n) with | Full(x :: rest, f) -> x`: the arm returns a part of a field, so the matched
// value is released as a whole, its fields with it (EmitRuntimeManagedParentFieldTransfer). A field
// bound to a plain name (`f`) had gone to its binding where the matched value was unique, and the
// binding released it a second time. In such an arm the bindings take references of their own, as they
// do where the matched value is shared, and it keeps its fields until its release
// (GRC_NO_MATCHEDFIELDSOFRELEASEDWRAPPER).
public sealed partial class Lowering
{
    private void KeepMatchedFieldsWithTheirWrapper(OwnershipInfo wrapper)
    {
        if (wrapper.ExcludedDropFieldIndices is not { Count: > 0 }
            || wrapper.ExcludedDropFieldsTransferFlagSlot < 0
            || Environment.GetEnvironmentVariable("GRC_NO_MATCHEDFIELDSOFRELEASEDWRAPPER") is not null)
        {
            return;
        }

        int store = _inst.FindLastIndex(instruction => instruction is IrInst.StoreLocal flag && flag.Slot == wrapper.ExcludedDropFieldsTransferFlagSlot);
        if (store > 0 && _inst[store - 1] is IrInst.RcIsUnique unique && unique.Target == ((IrInst.StoreLocal)_inst[store]).Source)
        {
            _inst[store - 1] = new IrInst.LoadConstInt(unique.Target, 0) { Location = unique.Location };
        }
    }
}
