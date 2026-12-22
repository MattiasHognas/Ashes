namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool KeptOwnerPlainSlotsEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_KEPTOWNERPLAINSLOTS") is null;

    // An owned slot holding one call result (and the slot holding its predecessor's) that the
    // arena result still reaches at the return: the last iteration's value of a successor that
    // replaces its parameter (`loop(rest)([made])`), or the value a function that is no loop holds
    // (`match fresh(state.supply) with | (_, next) -> (state with supply = next)`). It is handed
    // over with the kept lists, as a list of the one value.
    private static bool IsPlainSlotBehindArenaResult(GeneralRcOwnedSlot owned)
        => KeptOwnerPlainSlotsEnabled
            && owned is { KeptOf: < 0, HandedOwnersOf: < 0, AliasTemp: < 0, HandedOverParts: false, PartDuplicate: false }
            && (owned.Loop is not null || KeptOwnerWrapperSlotsEnabled);

    private static bool KeptOwnerWrapperSlotsEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_KEPTOWNERWRAPPERSLOTS") is null;

    private static TypeRef HandedOwnerType(GeneralRcOwnedSlot owned)
        => IsPlainSlotBehindArenaResult(owned) ? new TypeRef.TList(owned.Type) : owned.Type;

    // The value handed over for a slot: a kept list as it is, a plain slot's value in a cell of
    // its own, or the empty list when the slot holds no counted value.
    private int EmitHandedOwnerValue(GeneralRcOwnedSlot owned)
    {
        int valueTemp = NewTemp();
        Emit(new IrInst.LoadLocal(valueTemp, owned.Slot));
        if (!IsPlainSlotBehindArenaResult(owned))
        {
            return valueTemp;
        }

        int listSlot = NewLocal();
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreLocal(listSlot, zeroTemp));
        string doneLabel = NewLabel("kept_owner_slot_empty");
        EmitSkipUnlessReferenceCounted(valueTemp, doneLabel);
        int cellTemp = NewTemp();
        Emit(new IrInst.Alloc(cellTemp, 16, RuntimeManaged: true));
        Emit(new IrInst.StoreMemOffset(cellTemp, 0, valueTemp));
        Emit(new IrInst.StoreMemOffset(cellTemp, 8, zeroTemp));
        Emit(new IrInst.StoreLocal(listSlot, cellTemp));
        Emit(new IrInst.Label(doneLabel));
        int listTemp = NewTemp();
        Emit(new IrInst.LoadLocal(listTemp, listSlot));
        return listTemp;
    }
}
