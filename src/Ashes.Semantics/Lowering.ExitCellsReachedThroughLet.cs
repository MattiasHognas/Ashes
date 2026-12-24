namespace Ashes.Semantics;

/// <summary>
/// A loop answering, at its exit, something it takes out of a tuple a let built over its state
/// (<c>if i == n then (let w = ("n" :: st, i) in match w with | (a, _) -> a) else ..</c>): the cons
/// cell stays in the arena and stores the loop's counted parameter itself, or a part of it, and the
/// exit releases that parameter while the caller still has to read the cell. No arena cell ever
/// gives up a reference either, so one taken for a part (`match st with | (s, js) -> (s, "q" ::
/// js)` in the tuple) stayed behind. Whether the part stands in the cell as a borrow, as a plain
/// read or with a reference of its own, the result is copied ahead of the parameters' release: the
/// copy holds the references, and those of the cells are withdrawn
/// (<c>GRC_NO_EXITCELLSREACHEDTHROUGHLET</c>).
/// </summary>
public sealed partial class Lowering
{
    private static bool ExitCellsReachedThroughLetEnabled =>
        System.Environment.GetEnvironmentVariable("GRC_NO_EXITCELLSREACHEDTHROUGHLET") is null;

    // Whether the exit's result needs a copy although its type has a fixed copy-out: that one is
    // made by the caller, after the exit released what the cells read.
    private bool CopiesFixedResultOverLoopParameters(TypeRef resultType)
        => ExitCellsReachedThroughLetEnabled && HasFixedArenaCopyOut(resultType);

    // Whether the cell stores a value of the reference-counted heap that is one of the counted
    // parameters or is read out of one.
    private bool StoresPartOfCountedParameter(ResultCellReach reach, int cell, HashSet<int> counted)
        => reach.PartsOf(cell).Any(part => reach.ReadsHeapPartOf(part, counted, InlineType));

    // True for a value whose type is known to be inline, false for one known to be a heap value,
    // null for one no type was recorded of.
    private bool? InlineType(int temp)
    {
        TypeRef? type = _recordFieldReadTypes.GetValueOrDefault((_inst, temp))
            ?? _tempOwnershipFacts.GetValueOrDefault(temp)?.Type;
        return type is null || Prune(type) is TypeRef.TVar ? null : CanArenaReset(Prune(type));
    }

    // The types of the record fields read by name (`st.jobs`), by function body: such a read is no
    // borrow a pattern's binder takes, and carries no type of its own.
    private readonly Dictionary<(List<IrInst> Body, int Temp), TypeRef> _recordFieldReadTypes = [];

    // Withdraws the retains of the copied result's cells that a let's tuple or a pattern stands in
    // front of, beside those WithdrawLoopParameterRetainsOfCopiedCells finds by following slots. A
    // cell a back edge copies as well keeps its own.
    private void WithdrawRetainsOfCellsReachedThroughLet(int bodyTemp, TcoContext? tco)
    {
        if (tco is null || !ExitCellsReachedThroughLetEnabled)
        {
            return;
        }

        HashSet<int> parameterSlots = [.. tco.ParamSlots];
        HashSet<int> heldSlots = ParametersHeldToTheEnd(LoopParametersOf(tco), tco.BodyLabel);
        ResultCellReach reach = new(_inst, parameterSlots);
        foreach (int cell in CellsOnlyTheResultHolds(reach, bodyTemp, parameterSlots).ToList())
        {
            foreach (int part in reach.PartsOf(cell).ToList())
            {
                _ = WithdrawLoopParameterRetain(part, heldSlots);
                WithdrawRetainBehindJoins(reach, part, heldSlots);
            }

            NameCellOverKeptParts(reach, cell, heldSlots);
        }
    }

    // A constructor cell borrowing nothing but parts the parameters keep alive needs no reference to
    // a binder's owner: lifetime placement would take one for it that the copy does not release. A
    // binder of another value is released ahead of the copy, and its cell keeps the retain.
    private void NameCellOverKeptParts(ResultCellReach reach, int cell, HashSet<int> heldSlots)
    {
        List<int> borrowed = [.. reach.PartsOf(cell).Where(IsDefinedBy<IrInst.Borrow>)];
        if (borrowed.Count > 0 && borrowed.TrueForAll(part => reach.IsKeptBy(part, heldSlots)))
        {
            NameCellCopiedWithoutRelease(cell);
        }
    }

    // The same result holding a closure (`Plain(s)` of a variant that also holds functions) has a
    // copy of its own kind, made where the closure's type is admitted to counted data.
    private bool HolderResultStoresCountedParameters(int bodyTemp, TypeRef resultType, TcoContext tco)
    {
        if (!ExitCellsReachedThroughLetEnabled || Prune(resultType) is TypeRef.TFun)
        {
            return false;
        }

        HashSet<int> counted = [.. tco.RuntimeManagedSlotsInOrder.Where(slot => tco.TryGetRuntimeManagedActiveSlot(slot, out _))];
        return counted.Count > 0 && ResultBorrowsMatchedParts(bodyTemp, tco, counted);
    }

    // The part's own reference, or the ones the arms of a match or an if standing in the cell took
    // (`[st, match st with | _ :: r -> r | [] -> []]`), of a value the held parameters keep alive
    // until the copy is made. Only where the cell is the sole reader.
    private void WithdrawRetainBehindJoins(ResultCellReach reach, int part, HashSet<int> heldSlots, int depth = 0)
    {
        int index = FindLastInstruction(instruction => instruction switch
        {
            IrInst.RcDup duplicate => duplicate.Target == part,
            IrInst.LoadLocal load => load.Target == part,
            _ => false,
        });
        if (index < 0 || depth > 16 || TempUseCount(part, index) != 1)
        {
            return;
        }

        switch (_inst[index])
        {
            case IrInst.RcDup { RuntimeManaged: true } duplicate when reach.IsKeptBy(duplicate.SourceTemp, heldSlots):
                _inst[index] = duplicate with { RuntimeManaged = false, MayBeEmpty = false };
                break;
            case IrInst.LoadLocal load when !heldSlots.Contains(load.Slot) && _inst.Count(instruction => instruction is IrInst.LoadLocal read && read.Slot == load.Slot) == 1:
                reach.StoredInto(load.Slot).ForEach(source => WithdrawRetainBehindJoins(reach, source, heldSlots, depth + 1));
                break;
        }
    }

    // The arena cells the result holds that no successor a back edge copies holds as well.
    private IEnumerable<int> CellsOnlyTheResultHolds(ResultCellReach reach, int bodyTemp, HashSet<int> parameterSlots)
    {
        HashSet<int> copiedByBackEdge = [.. ResultCopyCarrierSlots(parameterSlots)];
        copiedByBackEdge.ExceptWith(parameterSlots);
        HashSet<int> handedOn = reach.CellsHeldBy(copiedByBackEdge.SelectMany(reach.StoredInto));
        return reach.CellsHeldBy([bodyTemp]).Except(handedOn);
    }
}
