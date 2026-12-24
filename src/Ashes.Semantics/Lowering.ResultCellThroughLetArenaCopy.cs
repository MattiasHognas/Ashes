namespace Ashes.Semantics;

/// <summary>
/// A loop whose state stays in the arena answers at its exit a cell it reaches through a let
/// (<c>let w = (match st with | (s, _) :: _ -> [(s, [s])] | [] -> [], i) in match w with | (a, _) ->
/// a</c>). The cell took a reference of its own to the text a pattern read out of the state, and the
/// arena result goes to the caller, who copies it and releases nothing of it. Written as the result
/// itself the cell takes an arena copy of the text (Lowering.LoopResultPatternPart.cs); the let's
/// value is not in the loop's tail position, so its cells are found once the result is known, and
/// each reference still standing in one becomes such a copy
/// (<c>GRC_NO_RESULTCELLTHROUGHLETCOPY</c>). The parts of a tuple answered itself are left alone:
/// the caller may be told that it takes them over.
/// </summary>
public sealed partial class Lowering
{
    private void DeferArenaCopiesOfCellsReachedThroughLet(int bodyTemp, int resultTemp, TypeRef bodyType, TcoContext? tco)
    {
        if (tco is null
            || resultTemp != bodyTemp
            || _inCoroutineBody
            || !GeneralRcEnabled
            || IsRuntimeManagedResultTemp(bodyTemp)
            || Environment.GetEnvironmentVariable("GRC_NO_RESULTCELLTHROUGHLETCOPY") is not null)
        {
            return;
        }

        HashSet<int> parameterSlots = [.. tco.ParamSlots];
        ResultCellReach reach = new(_inst, parameterSlots);
        HashSet<int> cells = [.. CellsOnlyTheResultHolds(reach, bodyTemp, parameterSlots)];
        if (Prune(bodyType) is TypeRef.TTuple)
        {
            cells.ExceptWith(ArenaCellsCarrying(bodyTemp, parameterSlots));
        }

        foreach (int part in cells.SelectMany(reach.PartsOf).Distinct())
        {
            int index = _inst.FindLastIndex(instruction => instruction is IrInst.RcDup { RuntimeManaged: true } duplicate && duplicate.Target == part);
            if (index >= 0
                && TempUseCount(part, index) == 1
                && _tempOwnershipFacts.GetValueOrDefault(part)?.Type is { } type
                && !_pendingArenaParameterCopies.Exists(pending => pending.DupTemp == part))
            {
                _pendingArenaParameterCopies.Add(new PendingArenaParameterCopy(tco, part, ((IrInst.RcDup)_inst[index]).SourceTemp, type, NeedsCompleteCopy: true));
            }
        }
    }
}
