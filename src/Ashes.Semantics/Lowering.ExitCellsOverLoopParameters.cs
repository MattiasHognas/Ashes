namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A loop returning an arena list or constructor built over its counted parameters (`then [older,
    // last]`, lists of a variant holding text) left it in the arena: each part took a reference of
    // its own, the loop released the parameters', and nothing owned those of an arena cell. The
    // result is copied as it is beside an owned value of the function: the copy takes the references
    // and the cells' own are withdrawn (GRC_NO_EXITCELLSOVERPARAMETERS).
    private bool CopiesExitCellsOverLoopParameters(int bodyTemp, TcoContext? tco)
    {
        if (tco is null
            || Environment.GetEnvironmentVariable("GRC_NO_EXITCELLSOVERPARAMETERS") is not null
            || Environment.GetEnvironmentVariable("GRC_NO_OWNEDSLOTCOPYRETAINS") is not null
            || _inCoroutineBody
            || IsRuntimeManagedResultTemp(bodyTemp))
        {
            return false;
        }

        HashSet<int> counted = [.. tco.RuntimeManagedSlotsInOrder.Where(slot => tco.TryGetRuntimeManagedActiveSlot(slot, out _))];
        if (counted.Count == 0)
        {
            return false;
        }

        if (ResultBorrowsMatchedParts(bodyTemp, tco, counted))
        {
            return true;
        }

        HashSet<int> visited = [];
        Stack<int> pending = new(ArenaCellsCarrying(bodyTemp, ResultCopyCarrierSlots([.. tco.ParamSlots])));
        while (pending.TryPop(out int cell))
        {
            if (!visited.Add(cell))
            {
                continue;
            }

            foreach (int part in PartsStoredInCell(cell))
            {
                if (DefinitionOf(part) is IrInst.RcDup { RuntimeManaged: true } retain && ReadsLoopParameter(retain.SourceTemp, counted))
                {
                    return true;
                }

                if (IsArenaCell(part))
                {
                    pending.Push(part);
                }
            }
        }

        return false;
    }

    private List<int> PartsStoredInCell(int cell)
        => [.. _inst.Select(instruction => instruction switch
        {
            IrInst.SetAdtField field when field.Ptr == cell => field.Source,
            IrInst.StoreMemOffset store when store.BasePtr == cell => store.Source,
            _ => -1,
        }).Where(part => part >= 0)];
}
