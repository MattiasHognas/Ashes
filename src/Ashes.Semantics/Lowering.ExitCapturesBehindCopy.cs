namespace Ashes.Semantics;

// A closure a loop's exit builds over a part of the counted parameter (`Fn(s, given (u) -> f(u) +
// "!")`) stores the part as it is when the value holding the closure is copied onto the counted
// heap, as the result or as an element of a counted tuple: the closure's type is admitted to counted
// data, so the copy takes a reference of its own to every capture ahead of the parameters' release.
// Settled at the exit all the same (SettleLoopExitClosureCaptures), a captured closure whose label
// has no arena copy was retained for the arena closure, which gives nothing up
// (GRC_NO_EXITCAPTUREBEHINDCOPY).
public sealed partial class Lowering
{
    // The environments of the arena closures such copies were made of, by function body.
    private readonly HashSet<(List<IrInst> Body, int Env)> _copiedClosureEnvironments = [];

    private void NoteCopiedClosureEnvironments(int valueTemp, TypeRef type, TcoContext? tco)
    {
        if (tco is null
            || Environment.GetEnvironmentVariable("GRC_NO_EXITCAPTUREBEHINDCOPY") is not null
            || ContainsUnresolvedLayoutType(type, []))
        {
            return;
        }

        List<TypeRef> functions = [];
        AddFunctionPartTypes(type, functions, new HashSet<string>(StringComparer.Ordinal));
        if (functions.Count == 0 || !functions.TrueForAll(IsClosureTypeAdmitted))
        {
            return;
        }

        ResultCellReach reach = new(_inst, [.. tco.ParamSlots]);
        foreach (int environment in reach.EnvironmentsOf(reach.CellsHeldBy([valueTemp])))
        {
            _ = _copiedClosureEnvironments.Add((_inst, environment));
        }
    }

    // Whether every closure storing the capture was copied so.
    private bool IsRetainedByCopiedClosure(LoopExitClosureCapture capture)
    {
        List<int> environments = [.. _inst.OfType<IrInst.StoreMemOffset>().Where(store => store.Source == capture.CaptureTemp).Select(store => store.BasePtr)];
        return environments.Count > 0 && environments.TrueForAll(environment => _copiedClosureEnvironments.Contains((_inst, environment)));
    }
}
