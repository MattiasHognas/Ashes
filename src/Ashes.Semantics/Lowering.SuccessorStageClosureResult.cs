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

    // Calls whose stage closure's label captures closures (the callee's closure parameter): its
    // normalizer copies them only once their function types are admitted to reference-counted data,
    // which a first lowering never does. By the call's result definition, the captured types.
    private readonly Dictionary<IrInst, List<TypeRef>> _stageClosureResultsAwaitingAdmission = new(ReferenceEqualityComparer.Instance);

    private static bool SuccessorStageClosureCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORSTAGECLOSURECOPY") is null;

    private static bool SuccessorStageClosureAdmissionEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORSTAGECLOSUREADMISSION") is null;

    private void NoteStageClosureResultAwaitingAdmission(IrInst definition, string label)
    {
        if (_closureLabelCoverage.TryGetValue(label, out List<TypeRef>? dependencies)
            && dependencies is { Count: > 0 }
            && dependencies.All(dependency => Prune(dependency) is TypeRef.TFun))
        {
            _stageClosureResultsAwaitingAdmission[definition] = dependencies;
        }
    }

    // A successor built by such a call asks the closure gate about the captured closures' types:
    // when they are admitted, the program is lowered again, the label gets its normalizer, and the
    // successor is copied as above.
    private void AskAdmissionForSuccessorStageClosure(IrInst definition)
    {
        if (!SuccessorStageClosureAdmissionEnabled
            || !_stageClosureResultsAwaitingAdmission.TryGetValue(definition, out List<TypeRef>? dependencies))
        {
            return;
        }

        foreach (TypeRef dependency in dependencies)
        {
            _ = IsClosureDataAdmissible(dependency);
        }
    }

    private int CountSuccessorStageClosureResult(Expr argument, int temp, TypeRef type)
    {
        if (!GeneralRcEnabled
            || !StageClosureResultOwnsRuleEnabled
            || !SuccessorStageClosureCopyEnabled
            || argument is not Expr.Call
            || Prune(type) is not TypeRef.TFun function
            || IsRuntimeManagedResultTemp(temp)
            || DefinitionOf(temp) is not { } definition)
        {
            return temp;
        }

        if (!_normalizableStageClosureResults.Contains(definition))
        {
            AskAdmissionForSuccessorStageClosure(definition);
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
}
