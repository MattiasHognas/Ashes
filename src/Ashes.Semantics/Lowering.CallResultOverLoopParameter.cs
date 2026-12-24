namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A loop answering, out of a matched call result, a cell a local function built over the loop's
    // counted parameters (`match check(namespace)(path) with | Error(error) -> Error(error) | Ok(Unit)
    // -> all(namespace)(rest)`, `check` answering `Error(Outside(name)(namespace))`). The matched
    // part is copied into the arena when it is counted; a cell of the callee's arena stays as it is,
    // with the counted texts it borrows. The result was taken for one that reaches nothing the
    // loop releases, and the exit released the parameters under it. It is copied as a result read
    // out of an owned slot is (GRC_NO_CALLRESULTOVERLOOPPARAMETER).
    private bool CallResultBorrowsCountedLoopParameter(int bodyTemp, TypeRef resultType, TcoContext? tco)
    {
        if (tco is null
            || Environment.GetEnvironmentVariable("GRC_NO_CALLRESULTOVERLOOPPARAMETER") is not null
            || _inCoroutineBody
            || IsRuntimeManagedResultTemp(bodyTemp))
        {
            return false;
        }

        HashSet<int> counted = [.. Enumerable.Range(0, tco.ParamSlots.Count)
            .Where(ordinal => tco.TryGetRuntimeManagedActiveSlot(tco.ParamSlots[ordinal], out _)
                && (!tco.ParamTypes.TryGetValue(ordinal, out TypeRef? type) || ResultTypeMayHoldPartOf(resultType, Prune(type))))
            .Select(ordinal => tco.ParamSlots[ordinal])];
        if (counted.Count == 0)
        {
            return false;
        }

        HashSet<int> reached = [];
        _ = LocalSlotsReachingTemps([bodyTemp], IndependentOwnedSlots(_generalRcOwnedSlots), visitedTemps: reached, throughDemotedSlots: true);
        List<int> given = [.. _inst.SelectMany(instruction => instruction switch
        {
            IrInst.CallClosure call when reached.Contains(call.Target) && !_resultIndependentArgumentCalls.Contains(call) => [call.ClosureTemp, call.ArgTemp],
            IrInst.CallKnown call when reached.Contains(call.Target) && !_resultIndependentArgumentCalls.Contains(call) => [call.EnvTemp, call.ArgTemp],
            _ => Array.Empty<int>(),
        })];
        return given.Count > 0 && LocalSlotsReachingTemps(given, throughDemotedSlots: true).Overlaps(counted);
    }
}
