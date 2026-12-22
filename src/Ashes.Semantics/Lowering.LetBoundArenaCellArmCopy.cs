namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // An arm value read back out of a slot that only ever holds cells this function allocated in
    // the arena (`let call = Record(...) in call :: acc`: the cons cell reaches the arm's store
    // through the `let`'s slot) is never reference-counted either, so it is copied outright like a
    // constructor cell stored directly. Through the result slot's dead already-owned path the cell
    // reached past the arm, and lifetime placement made the arena record retain the pattern-bound
    // string stored into it, a retain no copy released: one leaked string per arm taken
    // (`GRC_NO_LETBOUNDARENACELLARMCOPY`).
    private static bool IsLetBoundFreshArenaCell(List<IrInst> body, int sourceTemp)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_LETBOUNDARENACELLARMCOPY") is not null
            || body.FindLast(instruction => instruction is IrInst.LoadLocal load && load.Target == sourceTemp) is not IrInst.LoadLocal source)
        {
            return false;
        }

        bool stored = false;
        foreach (IrInst instruction in body)
        {
            if (instruction is not IrInst.StoreLocal store || store.Slot != source.Slot)
            {
                continue;
            }

            if (!IsArenaCellAllocation(body, store.Source))
            {
                return false;
            }

            stored = true;
        }

        return stored;
    }

    private static bool IsArenaCellAllocation(List<IrInst> body, int temp)
        => body.Exists(instruction => instruction is IrInst.AllocAdt { RuntimeManaged: false } cell && cell.Target == temp
            || instruction is IrInst.Alloc { RuntimeManaged: false } allocation && allocation.Target == temp);
}
