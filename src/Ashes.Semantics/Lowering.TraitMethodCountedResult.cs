namespace Ashes.Semantics;

// A trait method that answers with its argument on one path and a new value on another
// (`match x with | Some(s) -> Some(s + ".") | None -> o`) returns a counted value of its own, and
// its closure's header says so. A result whose copy is not a fixed one (`Maybe(Str)`, a data type
// over texts and lists) was neither asked for in the arena nor taken over: the call read it as an
// arena value and every such call left it behind. The call keeps the result in an owned slot when
// the header reports it counted, and reads it from there; nothing is copied, so a loop handing a
// long value on through its method stays as cheap as it was (GRC_NO_TRAITMETHODCOUNTEDRESULT).
public sealed partial class Lowering
{
    private bool TakesCountedTraitMethodResult(TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_TRAITMETHODCOUNTEDRESULT") is null
            && GeneralRcEnabled
            && !_inCoroutineBody
            && Prune(resultType) is TypeRef.TList or TypeRef.TTuple or TypeRef.TNamedType
            && !CanArenaReset(Prune(resultType))
            && !ContainsUnresolvedLayoutType(Prune(resultType), [])
            && !IsGeneralRcValueType(resultType)
            && !IsResourceBearing(Prune(resultType))
            && CanNormalizeRuntimeManagedResultIntoArena(Prune(resultType));

    private void KeepCountedTraitMethodResult(int resultTemp, int closureTemp, TypeRef resultType)
    {
        int ownedSlot = NewLocal();
        int predecessorSlot = SaveGeneralRcOwnedPredecessor(ownedSlot, parkedArgumentType: resultType);
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreLocal(ownedSlot, zeroTemp));
        string arenaLabel = NewLabel("trait_method_result_in_arena");
        Emit(new IrInst.JumpIfFalse(EmitClosureReturnsRuntimeManagedFlag(closureTemp), arenaLabel));
        Emit(new IrInst.StoreLocal(ownedSlot, resultTemp));
        Emit(new IrInst.Label(arenaLabel));
        GeneralRcOwnedSlot owned = RegisterGeneralRcOwnedSlot(ownedSlot, resultType);
        RegisterGeneralRcOwnedPredecessor(predecessorSlot, resultType, owned.Binders, ownedSlot);
        NoteParkedStageArgumentPredecessor(predecessorSlot, resultTemp);
    }
}
