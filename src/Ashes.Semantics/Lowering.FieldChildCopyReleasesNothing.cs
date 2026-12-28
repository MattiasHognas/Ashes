namespace Ashes.Semantics;

// The constructor-by-constructor copy the constructed-field-child rule adds for a cell releases a
// child only where the construction moved a freshly owned scalar in. A cell every child of which
// passes (`ScanState(temps = next, seen = state.seen + 1)`, the map settled by its own copy) is
// copied with references of the copy's own and nothing of the cell is released, as by the
// normalizer the copy replaced. Lifetime placement reads a counted copy of an arena cell as one
// that releases the children of the cells it reaches, and made every arena cell the round built
// over an owner retain it (`CtClosure(label)(CtUnit)` handed to the call answering `next`): a
// reference the back edge then forgot for a copy that takes nothing over, one a round. Such a
// copy is named to placement among the copies that retain their children and release none
// (GRC_NO_FIELDCHILDCOPYRELEASESNOTHING).
public sealed partial class Lowering
{
    // The children the guard chain passed because the copy's caller releases their realized retain
    // behind the copy: a release of the cell's child the copy itself does not emit.
    private int _childReleasesLeftToCopyCaller;

    private void NoteFieldChildCopyReleasingNothing(int copyStart, bool releasesChild)
    {
        if (!RuleSwitches.FIELDCHILDCOPYRELEASESNOTHING
            || releasesChild)
        {
            return;
        }

        for (int index = copyStart; index < _inst.Count; index++)
        {
            if (_inst[index] is IrInst.RcDrop
                || (_inst[index] is IrInst.CallKnown call && !call.FuncLabel.StartsWith("__rcnorm_", StringComparison.Ordinal))
                || _inst[index] is IrInst.CallClosure)
            {
                return;
            }
        }

        NoteChildRetainingCopies(copyStart);
    }
}
