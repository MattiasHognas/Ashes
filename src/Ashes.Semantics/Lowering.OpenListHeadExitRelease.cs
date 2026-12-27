namespace Ashes.Semantics;

// A function lowered at its caller's types owns a parameter holding a list of an element still open
// (`let q = (i, s, []) in let recursive inner j a = .. q .. in inner(0)(st)`). The entry copy of
// the parameter gives every cell of the copy a reference to its head: a reference-counted head is
// retained, any other is copied as a text cell. The exit's release of the parameter took the open
// element for one that holds nothing and released the cells without their heads: one head a call
// left behind whenever the loop answered another value. Where the loop passes the parameter on
// unchanged, so its cells are the entry copy's or the caller's own, the exit releases each head of
// a unique cell by the same representation test (GRC_NO_OPENLISTHEADEXITRELEASE).
public sealed partial class Lowering
{
    // Set while the exit release of a parameter the loop passes on unchanged is emitted.
    private bool _releasesOpenListHeads;

    private void EmitWithOpenListHeadsReleased(TcoContext tco, int slot, Action emit)
    {
        bool outer = _releasesOpenListHeads;
        _releasesOpenListHeads = RuleSwitches.OPENLISTHEADEXITRELEASE
            && CanTestRepresentation
            && _elementSpecializationDepth > 0
            && tco.ParamFacts.GetValueOrDefault(slot)?.LoopInvariant == true;
        emit();
        _releasesOpenListHeads = outer;
    }

    // The release of a head of open type: a reference-counted word gives its reference back, any
    // other word is passed by.
    private bool TryEmitOpenListHeadRelease(int cellTemp, TypeRef elementType)
    {
        if (!_releasesOpenListHeads || elementType is not (TypeRef.TVar or TypeRef.TTypeParam))
        {
            return false;
        }

        int headTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(
            headTemp,
            cellTemp,
            HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListHeadIndex)));
        string passedLabel = NewLabel("rcdrop_open_head_passed");
        EmitSkipUnlessReferenceCounted(headTemp, passedLabel);
        Emit(new IrInst.RcDrop(headTemp, "String", RuntimeManaged: true));
        Emit(new IrInst.Label(passedLabel));
        return true;
    }
}
