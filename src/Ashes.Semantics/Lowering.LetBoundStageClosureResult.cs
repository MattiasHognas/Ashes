using Ashes.Frontend;

namespace Ashes.Semantics;

// A `let` naming the stage a call of a known function returns (`let g = pair(xs)`, `let stage =
// renderer(cases)`) holds a closure whose code label the chain of returned stage labels gives. A
// call through that name whose result is the closure the stage builds (`g(2)`) was a bare closure
// call: the result had no owner, so it stayed live with every owner it retained, once per
// application. The let records the label by its binding (definition and slot); when the stage that
// builds the result returns a counted value, builds the result's label only counted, and that label
// retained or copied every capture and shares none, each application hands the caller a counted
// closure it owns. The named stage itself stays with its let (GRC_NO_LETBOUNDSTAGECLOSURERESULT).
public sealed partial class Lowering
{
    private readonly Dictionary<(TextSpan Definition, int Slot), string> _letBoundCallStageLabels = [];

    private static bool LetBoundStageClosureResultEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_LETBOUNDSTAGECLOSURERESULT") is null;

    private void RegisterLetBoundCallStageLabel(Expr.Let let, int slot)
    {
        if (!LetBoundStageClosureResultEnabled || !GeneralRcEnabled || let.Value is not Expr.Call)
        {
            return;
        }

        List<Expr> arguments = [];
        Expr root = CollectCallArgs(let.Value, arguments);
        if (StageClosureLabels(root, arguments.Count, dictionaryEntry: false) is { } labels)
        {
            _letBoundCallStageLabels[(AstSpans.GetLetNameOrDefault(let), slot)] = labels[^1];
        }
    }

    private bool LetBoundStageCallReturnsOwnedClosure(Expr rootExpr, int argumentCount, TypeRef callResultType)
    {
        if (!LetBoundStageClosureResultEnabled
            || !GeneralRcEnabled
            || argumentCount == 0
            || Prune(callResultType) is not TypeRef.TFun
            || rootExpr is not Expr.Var variable
            || Lookup(variable.Name) is not { } binding
            || binding.DefinitionSpan is not { } definition
            || BindingSlot(binding) is not { } slot
            || !_letBoundCallStageLabels.TryGetValue((definition, slot), out string? stage))
        {
            return false;
        }

        string result = stage;
        for (int applied = 0; applied < argumentCount; applied++)
        {
            stage = result;
            if (!TryGetStageReturnedClosureLabel(stage, out result))
            {
                return false;
            }
        }

        return _bodyRuntimeManagedByLabel.TryGetValue(stage, out bool stageReturnsCounted)
            && stageReturnsCounted
            && BuildsOnlyCountedClosuresOf(stage, result)
            && _ownsEveryCaptureLabels.Contains(result)
            && !_borrowsSomeCaptureLabels.Contains(result)
            && !AppliedResultMayBorrowEnvironment(result);
    }
}

public sealed partial class Lowering
{
    private static int? BindingSlot(Binding binding)
        => binding switch
        {
            Binding.Local local => local.Slot,
            Binding.Scheme scheme => scheme.Slot,
            _ => null,
        };
}
