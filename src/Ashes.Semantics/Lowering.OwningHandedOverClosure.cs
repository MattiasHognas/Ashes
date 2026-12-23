namespace Ashes.Semantics;

// A function whose result is a counted closure one of its owned slots holds hands that slot's
// reference to the caller. Two things stayed behind when a branch reached the result through a call
// given the closure (`match c with | 0 -> same(k) | _ -> k`, `same f = f`):
//
// Another owned slot holding the very same closure (the let's own reference beside the reference
// the call's argument or the branch took) was left alone as "the value handed over", though each
// owned slot holds a reference of its own: one is handed over, the others are released.
//
// A value only the function holds was kept because the closure might borrow it. A closure that owns
// its captures (it has a dropper, or captures nothing) holds a reference of its own to whatever it
// captured, as the release of the other owned closures already relies on, so the value is released
// behind it; a closure sharing its captures keeps the value, as before
// (GRC_NO_OWNINGHANDEDOVERCLOSURE).
public sealed partial class Lowering
{
    private static bool OwningHandedOverClosureEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_OWNINGHANDEDOVERCLOSURE") is null;

    private void ReleaseOtherSlotsHoldingHandedClosure(int resultTemp, List<GeneralRcOwnedSlot> others)
    {
        if (!OwningHandedOverClosureEnabled)
        {
            return;
        }

        foreach (GeneralRcOwnedSlot other in others)
        {
            string differsLabel = NewLabel("handed_closure_not_in_slot");
            int valueTemp = NewTemp();
            Emit(new IrInst.LoadLocal(valueTemp, other.Slot));
            int sameTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(sameTemp, valueTemp, resultTemp));
            Emit(new IrInst.JumpIfFalse(sameTemp, differsLabel));
            EmitGeneralRcOwnedSlotDrops([other]);
            Emit(new IrInst.Label(differsLabel));
        }
    }

    // The release of a value behind the handed-over closure `closureTemp`: always when the closure
    // owns its captures, otherwise only when the function's reference is not the last one.
    private void EmitReleaseBehindHandedOverClosure(int closureTemp, int slot, Action release)
    {
        if (!OwningHandedOverClosureEnabled)
        {
            EmitUnlessLastReference(slot, release);
            return;
        }

        string keptLabel = NewLabel("last_reference_kept");
        string releaseLabel = NewLabel("value_behind_owning_closure");
        int valueTemp = NewTemp();
        Emit(new IrInst.LoadLocal(valueTemp, slot));
        EmitSkipUnlessReferenceCounted(valueTemp, keptLabel);
        EmitJumpIfClosureOwnsCaptures(closureTemp, releaseLabel);
        int lastTemp = NewTemp();
        Emit(new IrInst.RcIsUnique(lastTemp, valueTemp));
        Emit(new IrInst.JumpIfFalse(lastTemp, releaseLabel));
        Emit(new IrInst.Jump(keptLabel));
        Emit(new IrInst.Label(releaseLabel));
        release();
        Emit(new IrInst.Label(keptLabel));
    }

    private void EmitJumpIfClosureOwnsCaptures(int closureTemp, string ownsLabel)
    {
        string sharesLabel = NewLabel("handed_closure_shares_captures");
        string noDropperLabel = NewLabel("handed_closure_without_dropper");
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int dropperTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(dropperTemp, closureTemp, 24));
        int hasDropperTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(hasDropperTemp, dropperTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(hasDropperTemp, noDropperLabel));
        Emit(new IrInst.Jump(ownsLabel));
        Emit(new IrInst.Label(noDropperLabel));
        int packedTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(packedTemp, closureTemp, 16));
        int maskTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(maskTemp, ClosureEnvironmentSizeMask));
        int sizeTemp = NewTemp();
        Emit(new IrInst.AndInt(sizeTemp, packedTemp, maskTemp));
        int emptyTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(emptyTemp, sizeTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(emptyTemp, sharesLabel));
        Emit(new IrInst.Jump(ownsLabel));
        Emit(new IrInst.Label(sharesLabel));
    }
}
