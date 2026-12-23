namespace Ashes.Semantics;

// A constructor beside a closure of a declined type (`Pack(xs)(given (u) -> ..)`, xs a counted list)
// is built in the arena, and the reference its field took sits in an owned slot of the function.
// Returned, the constructor still points at the value, so the slot was left unreleased, and no caller
// knows of it. At the return, once the scopes that shared the value have released it, a value the
// slot alone owns is copied into the arena, the constructor's field set to the copy and the slot
// released, as a returned tuple's elements are copied. A value anything else still holds is left as
// it was: its copy could cost more than building it did (Lowering.SoleOwnerCopy.cs). The copy is taken
// only where the result is that very cell when the function returns: in a branch that returns
// something else, a name matched out of the cell may be what the result holds
// (GRC_NO_RETURNEDCONSTRUCTORFIELDCOPY).
public sealed partial class Lowering
{
    private void CopyOwnedFieldsOfReturnedConstructor(int resultTemp, TypeRef resultType, List<GeneralRcOwnedSlot> kept, bool inLoop)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_RETURNEDCONSTRUCTORFIELDCOPY") is not null
            || !GeneralRcEnabled
            || !SoleOwnerCopyEnabled
            || inLoop
            || _inCoroutineBody
            || Prune(resultType) is not TypeRef.TNamedType
            || IsRuntimeManagedResultTemp(resultTemp))
        {
            return;
        }

        List<int> results = [];
        int budget = 32;
        if (!CollectJoinSources(resultTemp, results, ref budget))
        {
            return;
        }

        // A constructor of one counted field is handed over whole to a caller that asks.
        HashSet<int> handedWhole = [.. WrappedResultConstructors(resultType).Select(wrapper => wrapper.Tag)];
        foreach (GeneralRcOwnedSlot owned in kept)
        {
            if (owned is { Predecessor: false, Loop: null, HandedOwnersOf: < 0, KeptOf: < 0 }
                && SoleReturnedConstructorField(owned, results, handedWhole) is { } field)
            {
                EmitReturnedConstructorFieldCopy(owned, field, resultTemp);
            }
        }
    }

    // The field of a returned arena cell the slot's value was stored into, its only use.
    private IrInst.SetAdtField? SoleReturnedConstructorField(GeneralRcOwnedSlot owned, List<int> results, HashSet<int> handedWhole)
    {
        TypeRef type = Prune(owned.Type);
        if (type is TypeRef.TFun
            || ContainsUnresolvedLayoutType(type, [])
            || !ArgumentArenaCopySharesNothing(type)
            || _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == owned.Slot).ToList() is not [{ Source: int value }])
        {
            return null;
        }

        return _inst.FindAll(instruction => StateMachineTransform.GetUsedTemps(instruction).Contains(value)
                && instruction is not IrInst.StoreLocal) is [IrInst.SetAdtField { Source: int source } field]
            && source == value
            && results.Contains(field.Ptr)
            && UseCountOfTemp(value) == 2
            && DefinitionOf(field.Ptr) is IrInst.AllocAdt { RuntimeManaged: false } cell
            && !handedWhole.Contains(cell.Tag)
                ? field
                : null;
    }

    // The slot is empty on a path that did not build the cell, so the cell is compared behind it.
    private void EmitReturnedConstructorFieldCopy(GeneralRcOwnedSlot owned, IrInst.SetAdtField field, int resultTemp)
    {
        string doneLabel = NewLabel("returned_constructor_field_kept");
        int valueTemp = NewTemp();
        Emit(new IrInst.LoadLocal(valueTemp, owned.Slot));
        EmitSkipUnlessReferenceCounted(valueTemp, doneLabel);
        int returnedTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(returnedTemp, resultTemp, field.Ptr));
        Emit(new IrInst.JumpIfFalse(returnedTemp, doneLabel));
        EmitSkipUnlessSoleOwner(valueTemp, owned.Type, doneLabel);
        int copyTemp = EmitSharesNothingArenaCopy(valueTemp, owned.Type);
        Emit(new IrInst.SetAdtField(field.Ptr, field.FieldIndex, copyTemp, field.Tagless));
        EmitRuntimeManagedChildDrop(valueTemp, owned.Type);
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreLocal(owned.Slot, zeroTemp));
        Emit(new IrInst.Label(doneLabel));
    }
}
