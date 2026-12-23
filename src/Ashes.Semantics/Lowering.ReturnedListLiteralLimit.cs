namespace Ashes.Semantics;

// How many cells of a returned list the independent copy may copy. It is held to the number of
// owners the function has, so that a function adding one cell to a list per call does not copy a
// longer list every time. A list the function writes out (`let tag = tagOf(n) in let two = .. in
// [two, two]`) is as long as its source on every call, so its length is allowed too: with one owner
// and two cells the copy was declined, and the string the closures capture was kept. The copy is
// written out cell by cell, so the length stays under the bound on the owners
// (GRC_NO_RETURNEDLISTLITERALLIMIT).
public sealed partial class Lowering
{
    private int ReturnedListLimit(int owners)
        => Environment.GetEnvironmentVariable("GRC_NO_RETURNEDLISTLITERALLIMIT") is null
            ? Math.Max(owners, Math.Min(LongestListLiteral(), MaxReturnedAggregateOwnedClosures))
            : owners;

    // The longest chain of arena cells the function links onto an empty list. A cell on any other
    // tail extends a list of unknown length and starts none.
    private int LongestListLiteral()
    {
        HashSet<int> cells = [];
        Dictionary<int, int> lengths = [];
        int longest = 0;
        foreach (IrInst instruction in _inst)
        {
            switch (instruction)
            {
                case IrInst.LoadConstInt { Value: 0 } empty:
                    lengths[empty.Target] = 0;
                    break;
                case IrInst.Alloc { SizeBytes: 16, RuntimeManaged: false } cell:
                    cells.Add(cell.Target);
                    break;
                case IrInst.StoreMemOffset { OffsetBytes: 8 } store when cells.Contains(store.BasePtr) && lengths.TryGetValue(store.Source, out int tail):
                    lengths[store.BasePtr] = tail + 1;
                    longest = Math.Max(longest, tail + 1);
                    break;
            }
        }

        return longest;
    }
}
