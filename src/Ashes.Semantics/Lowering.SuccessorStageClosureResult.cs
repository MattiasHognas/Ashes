using Ashes.Frontend;

namespace Ashes.Semantics;

// A successor that is the closure a known callee builds around the closure it is given
// (`lambda |> wrap |> loop(i - 1)`) is the callee's arena closure, borrowing the literal and,
// through it, the iteration's let owners: the loop parameter kept the arena placement and those
// owners were never released. The call result is copied onto the reference-counted heap by its
// label's normalizer, so the successor holds references of its own to everything it reaches and the
// position counts its call results; the arena original dies with the iteration
// (GRC_NO_SUCCESSORSTAGECLOSURECOPY).
public sealed partial class Lowering
{
    // The arguments of the calls whose result was copied for a successor: nothing but the copy reads
    // the call's arena result.
    private readonly HashSet<(List<IrInst> Body, int ArgumentTemp)> _successorCopiedStageCallArguments = [];

    private static bool SuccessorStageClosureCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORSTAGECLOSURECOPY") is null;

    private int CountSuccessorStageClosureResult(Expr argument, int temp, TypeRef type)
    {
        if (CountsLetBoundSuccessorStageClosure(argument, temp, type))
        {
            return EmitStageClosureResultCopy(temp, Prune(type));
        }

        if (!GeneralRcEnabled
            || !StageClosureResultOwnsRuleEnabled
            || !SuccessorStageClosureCopyEnabled
            || argument is not Expr.Call
            || Prune(type) is not TypeRef.TFun function
            || IsRuntimeManagedResultTemp(temp)
            || DefinitionOf(temp) is not { } definition
            || !_normalizableStageClosureResults.Contains(definition))
        {
            return temp;
        }

        foreach (IrInst instruction in _inst)
        {
            switch (instruction)
            {
                case IrInst.CallKnown known when known.Target == temp:
                    _successorCopiedStageCallArguments.Add((_inst, known.ArgTemp));
                    break;
                case IrInst.CallClosure call when call.Target == temp:
                    _successorCopiedStageCallArguments.Add((_inst, call.ArgTemp));
                    break;
            }
        }

        return EmitStageClosureResultCopy(temp, function);
    }

    // The same closure named by a `let` of the iteration (`let f = emitAdd("p")(r) in go(n - 1)(f)`):
    // the arena closure reads the iteration's owners the back edge releases, so the successor is
    // the closure's counted copy, holding references of its own. The let may read the arena
    // original elsewhere in the iteration, so the call's argument is not recorded as read by the copy
    // alone (GRC_NO_LETSUCCESSORSTAGECLOSURECOPY).
    private bool CountsLetBoundSuccessorStageClosure(Expr argument, int temp, TypeRef type)
        => GeneralRcEnabled
            && StageClosureResultOwnsRuleEnabled
            && SuccessorStageClosureCopyEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_LETSUCCESSORSTAGECLOSURECOPY") is null
            && argument is Expr.Var { Name: var name }
            && (_tcoCtx is not { } tco || !tco.ParamNames.Contains(name, StringComparer.Ordinal))
            && Prune(type) is TypeRef.TFun
            && !IsRuntimeManagedResultTemp(temp)
            && IsNormalizableStageClosureValue(temp, Prune(type));
}
