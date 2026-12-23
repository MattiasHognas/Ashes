namespace Ashes.Semantics;

// A let whose result is an arena constructor cell that took a reference to the let's owned value
// (`let tag = tagOf(n) in Held(tag)((v, 1))`, the type of more than one constructor) copies the
// cell onto the reference-counted heap on the way out, and the copy takes a reference of its own to
// each counted field. The reference the arena cell took stayed with a cell nothing releases: one
// leaked value for each call. Once the copy is made, the references the cell took for the transfer
// are released, as they are behind the copy of a constructor stored into a counted parent
// (GRC_NO_COPIEDARENACELLRETAINS).
public sealed partial class Lowering
{
    private void ReleaseRetainsOfCopiedArenaCell(int cellValueTemp, int copiedTemp)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_COPIEDARENACELLRETAINS") is not null
            || copiedTemp == cellValueTemp)
        {
            return;
        }

        int cell = SoleArenaCellOf(cellValueTemp, allowRecord: true);
        if (cell >= 0 && !HoldsFieldAnOwnedSlotReleases(cell))
        {
            ReleaseNormalizedHeadConstructorDuplicates(cell);
        }
    }

    // A reference the cell took that an owned slot holds as well (a type of one constructor) is
    // released with that slot.
    private bool HoldsFieldAnOwnedSlotReleases(int cell)
        => _inst.Exists(instruction => instruction is IrInst.SetAdtField field
            && field.Ptr == cell
            && StoredIntoOwnedSlot(field.Source));
}
