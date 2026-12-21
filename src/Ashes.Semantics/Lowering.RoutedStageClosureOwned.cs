using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A call applied past a closure its callee returns (`counter(cases)(1)`) is lowered as the `let`
    // it stands for when the callee's compiled closure result is reference-counted, so the binding
    // owns the closure (TryLowerAppliedClosureAsLet). That decision reads the generic body's result,
    // made before the call routes to a type copy; a copy lowered at concrete types can return a
    // reference-counted closure the generic body did not (a returned closure literal copied with
    // its captures, an admitted closure), and the intermediate stage was applied and left behind.
    // Such a stage of a routed call is kept in an owned slot released at the function's exit, as a
    // stage handed over whole is; the call's own result is settled (no closure, no task), so it
    // reads nothing of the stage's environment (`GRC_NO_ROUTEDSTAGECLOSUREOWNED`).
    private static bool RoutedStageClosureOwnedEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ROUTEDSTAGECLOSUREOWNED") is null;

    private bool RoutedStageClosureIsOwned(Expr rootExpr, List<Expr> arguments, int index)
        => RoutedStageClosureOwnedEnabled
            && GeneralRcEnabled
            && !_inCoroutineBody
            && index < arguments.Count - 1
            && rootExpr is Expr.Var { Name: string name }
            && name.StartsWith("__element_specialization_", StringComparison.Ordinal)
            && AppliedClosureResultIsSettled(rootExpr, arguments.Count)
            && TryResolveKnownFunctionLabel(rootExpr, out string label)
            && TryGetCompiledFunctionResultRuntimeManaged(label, index + 1, out bool runtimeManaged)
            && runtimeManaged;

    // The stage in an owned slot of its own, whatever the callee's hand-over mask says: a callee
    // whose compiled result is reference-counted gives its caller the closure either way.
    private int KeepRoutedStageClosure(int stageTemp, TypeRef stageType)
    {
        int ownedSlot = NewLocal();
        int predecessorSlot = SaveGeneralRcOwnedPredecessor(ownedSlot);
        Emit(new IrInst.StoreLocal(ownedSlot, stageTemp));
        HandedOverClosureResults().Temps.Add(stageTemp);
        GeneralRcOwnedSlot owned = RegisterGeneralRcOwnedSlot(ownedSlot, Prune(stageType));
        RegisterGeneralRcOwnedPredecessor(predecessorSlot, Prune(stageType), owned.Binders, ownedSlot);
        return stageTemp;
    }
}
