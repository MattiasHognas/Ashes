namespace Ashes.Semantics;

// A call that asks its callee to hand a result over passes the address of a cleared arena word the
// callee writes its mask into, and the caller reads the mask once the call has returned
// (GRC_NO_HANDOVERMASKSTACKCELL). The word is allocated just before the call, inside whatever arena
// windows enclose the call expression; when one of them opened before the word and is restored
// before the read, the restore reclaims the chunks allocated in the window, and a word placed in
// one of them (the first allocation after a large one, say) is read from memory already returned:
// a fault, or a stale word whose hand-over bit makes the caller keep, and later release, a result
// it never owned. Such a word lives in the calling function's frame instead, which no arena
// restore touches.
public sealed partial class Lowering
{
    private static bool HandOverMaskStackCellEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_HANDOVERMASKSTACKCELL") is null;

    // The mask the callee wrote into the request's cell, read at the current position.
    private int EmitHandOverMaskLoad(int maskCellTemp)
    {
        MoveRestoredHandOverMaskCellToStack(maskCellTemp);
        int maskTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(maskTemp, maskCellTemp, 0));
        return maskTemp;
    }

    // Replaces the arena allocation of the mask cell by a frame allocation of the same size when an
    // arena window opened before the cell has been restored since.
    private void MoveRestoredHandOverMaskCellToStack(int maskCellTemp)
    {
        if (!HandOverMaskStackCellEnabled)
        {
            return;
        }

        int allocIndex = _inst.FindLastIndex(instruction => instruction is IrInst.Alloc { RuntimeManaged: false } alloc && alloc.Target == maskCellTemp);
        if (allocIndex < 0 || !RestoresWindowOpenedBefore(allocIndex))
        {
            return;
        }

        IrInst.Alloc arenaCell = (IrInst.Alloc)_inst[allocIndex];
        _inst[allocIndex] = new IrInst.AllocStack(arenaCell.Target, arenaCell.SizeBytes) { Location = arenaCell.Location, HandOverMaskCell = true };
    }

    // Whether an instruction after the index restores the arena to a state saved before it.
    private bool RestoresWindowOpenedBefore(int index)
    {
        HashSet<int> openedBefore = [];
        for (int i = 0; i < index; i++)
        {
            if (_inst[i] is IrInst.SaveArenaState save)
            {
                openedBefore.Add(save.CursorLocalSlot);
            }
        }

        for (int i = index + 1; i < _inst.Count; i++)
        {
            if (_inst[i] is IrInst.RestoreArenaState restore && openedBefore.Contains(restore.CursorLocalSlot))
            {
                return true;
            }
        }

        return false;
    }
}
