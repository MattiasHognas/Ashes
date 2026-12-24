namespace Ashes.Semantics;

// `opened(n - 1)(Some(mk(n)))(b)`, `mk` a local function whose closure captures a counted closure
// beside its list: the closure has no arena copy, so the successor's arena cell stores the counted
// closure as it is and its reference goes onto the loop's list of kept owners
// (KeepUncopiedClosureBehindArenaHolder). The back edge copies the cell with a reference of its own
// and released the one it took for the cell's, which the list holds: the next round and the
// function's caller called a freed closure. Which closure was parked is known only at run time (the
// call may hand nothing over, the copy may succeed, another arm of a join may have run), so the
// slot beside the stored value holds the parked closure or nothing, and the release behind the
// copy passes that closure by (GRC_NO_PARKEDCLOSUREINSUCCESSORCELL).
public sealed partial class Lowering
{
    private static bool ParkedClosureInSuccessorCellEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_PARKEDCLOSUREINSUCCESSORCELL") is null;

    // The slot naming the closure parked behind the value a cell stores, by function and that value.
    private readonly Dictionary<(object Function, int StoredTemp), int> _parkedClosureSlots = [];

    // An empty slot for the closure the arena copy of an element may park; -1 where none parks one.
    private int NewParkedClosureSlot()
    {
        if (!ParkedClosureInSuccessorCellEnabled || !UnifiedKeptOwnersEnabled)
        {
            return -1;
        }

        int parkedSlot = NewLocal();
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreLocal(parkedSlot, zeroTemp));
        return parkedSlot;
    }

    private void NoteParkedClosureSlot(int storedTemp, int parkedSlot)
    {
        if (parkedSlot >= 0)
        {
            _parkedClosureSlots[(TempNoteScopeKey, storedTemp)] = parkedSlot;
        }
    }

    // Jumps to the label when the child the cell stored is an arena value, or the closure the kept
    // owners' list holds.
    private void EmitSkipUnlessCellHoldsReference(int childTemp, int? storedTemp, string skipLabel)
    {
        int referenceCountedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(referenceCountedTemp, childTemp));
        Emit(new IrInst.JumpIfFalse(referenceCountedTemp, skipLabel));
        if (storedTemp is not int stored || !_parkedClosureSlots.TryGetValue((TempNoteScopeKey, stored), out int parkedSlot))
        {
            return;
        }

        int parkedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(parkedTemp, parkedSlot));
        int otherTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(otherTemp, childTemp, parkedTemp));
        Emit(new IrInst.JumpIfFalse(otherTemp, skipLabel));
    }
}
