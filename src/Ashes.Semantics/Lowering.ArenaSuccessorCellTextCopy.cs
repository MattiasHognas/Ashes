namespace Ashes.Semantics;

/// <summary>
/// A matched text a loop hands on to an arena parameter while the parameter it is matched out of is
/// reference-counted: the head of an arena successor cell (<c>name :: more -> go(more)(name ::
/// component)(components)</c>, with the list walked counted and <c>component</c> kept in the arena
/// because another accumulator takes it), or the next value itself (<c>go(more)(name)(label ::
/// component)</c>). The back edge releases the root's cells, so the successor cannot borrow the
/// text, and nothing releases what an arena parameter holds, so a reference taken for it was released
/// by nobody. The successor gets a copy of the text in the arena instead
/// (<c>GRC_NO_ARENASUCCESSORCELLTEXTCOPY</c>).
/// </summary>
public sealed partial class Lowering
{
    // The duplicates taken for a pattern-bound value that is a tail self-call argument as it is,
    // with the parameter slot it becomes.
    private readonly Dictionary<(object Function, int Temp), int> _arenaSuccessorValueDuplicates = [];

    private int DuplicatePatternOwnerForSuccessor(TcoContext tco, int index, Ashes.Frontend.Expr argument, int argumentTemp)
    {
        int duplicateTemp = DuplicatePerceusPatternOwnerForAggregate(argument, argumentTemp);
        if (duplicateTemp != argumentTemp && index < tco.ParamSlots.Count)
        {
            _arenaSuccessorValueDuplicates[(TempNoteScopeKey, duplicateTemp)] = tco.ParamSlots[index];
        }

        return duplicateTemp;
    }

    private bool ArenaSuccessorCopiesDuplicate(TcoContext tco, PatternBindingPlacementSite site, IrInst.RcDup duplicate)
        => Environment.GetEnvironmentVariable("GRC_NO_ARENASUCCESSORCELLTEXTCOPY") is null
            && !duplicate.RuntimeManaged
            && IsFlatCountedType(site.Type)
            && (site.HeldByReferenceCountedTuple || (site.RootParameterSlot >= 0 && tco.IsRuntimeManagedSlot(site.RootParameterSlot)))
            && (ArenaSuccessorCellDuplicates.TryGetValue(duplicate.Target, out int slot)
                || _arenaSuccessorValueDuplicates.TryGetValue((TempNoteScopeKey, duplicate.Target), out slot))
            && !tco.IsRuntimeManagedSlot(slot);

    private IrInst.CopyOutArena ArenaCopyOfDuplicate(IrInst.RcDup duplicate, PatternBindingPlacementSite site)
        => new(
            duplicate.Target,
            duplicate.SourceTemp,
            TcoRuntimeManagedCopySize(Prune(site.Type)),
            RuntimeManaged: false,
            IrInst.CopyOutPurpose.ArenaScopeBoundary)
        { Location = duplicate.Location };
}
