namespace Ashes.Semantics;

// A general dropper releasing the last reference of a cell calls the dropper of each field's
// type, whose first step tests the field for uniqueness and, on a shared field, only decrements
// it. Inside a dropper body that test is made before the call: a shared field is decremented in
// place, and only a unique one is walked by a call. The release is the same either way.
public sealed partial class Lowering
{
    private static bool DropperSharedChildFastPathEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_DROPPERSHAREDCHILDFASTPATH") is null;

    // True while a general dropper's body is being emitted.
    private bool _emittingGeneralDropperBody;

    private void EmitGeneralDropperBodyMarked(TypeRef.TNamedType named)
    {
        bool saved = _emittingGeneralDropperBody;
        _emittingGeneralDropperBody = true;
        try
        {
            EmitGeneralRuntimeManagedAdtDropperBody(named);
        }
        finally
        {
            _emittingGeneralDropperBody = saved;
        }
    }

    // The call of a general dropper on a value; inside a dropper body, a shared value is decremented
    // in place instead, as the called dropper would.
    private void EmitGeneralDropperCall(int valueTemp, TypeRef.TNamedType named, string label)
    {
        string doneLabel = NewLabel("rcdrop_general_child_done");
        if (_emittingGeneralDropperBody && DropperSharedChildFastPathEnabled)
        {
            string uniqueLabel = NewLabel("rcdrop_general_child_unique");
            int uniqueTemp = NewTemp();
            Emit(new IrInst.RcIsUnique(uniqueTemp, valueTemp));
            string sharedLabel = NewLabel("rcdrop_general_child_shared");
            Emit(new IrInst.JumpIfFalse(uniqueTemp, sharedLabel));
            Emit(new IrInst.Jump(uniqueLabel));
            Emit(new IrInst.Label(sharedLabel));
            Emit(new IrInst.RcDrop(valueTemp, RuntimeManagedAdtTypeName(named), RuntimeManaged: true));
            Emit(new IrInst.Jump(doneLabel));
            Emit(new IrInst.Label(uniqueLabel));
        }

        int envTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(envTemp, 0));
        Emit(new IrInst.CallKnown(NewTemp(), label, envTemp, valueTemp));
        Emit(new IrInst.Label(doneLabel));
    }
}
