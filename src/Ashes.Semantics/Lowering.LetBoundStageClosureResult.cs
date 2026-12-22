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
            && (BuildsOnlyCountedClosuresOf(stage, result) && _ownsEveryCaptureLabels.Contains(result) && !_borrowsSomeCaptureLabels.Contains(result)
                || ReturnsOwnedLiteralCopyOf(stage, result))
            && !AppliedResultMayBorrowEnvironment(result);
    }

    // A stage that builds its result as an arena closure literal reading the stage's own values
    // (`let expanded = expandCases(cases) in given (prefix) -> render(expanded)`) and returns the
    // copy its normalizer makes (EmitStageClosureResultCopy at the function's return) hands the
    // caller a counted closure holding references of its own, as a stage building it counted does;
    // the caller had retained that fresh copy as a borrowed closure and leaked it, together with
    // everything its environment holds (GRC_NO_LETBOUNDSTAGELITERALCOPY).
    private readonly Dictionary<string, string> _stageOwnedLiteralCopyLabels = new(StringComparer.Ordinal);

    private static bool LetBoundStageLiteralCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_LETBOUNDSTAGELITERALCOPY") is null;

    private void NoteStageOwnedLiteralCopy(string label, int bodyTemp, int copyTemp, int returnedTemp, bool loop)
    {
        if (LetBoundStageLiteralCopyEnabled
            && !loop
            && copyTemp == returnedTemp
            && DefinitionOf(copyTemp) is { } copy
            && _stageClosureResultCopies.Contains(copy)
            && ReturnedArenaClosureLiteral(bodyTemp, 0) is { } make)
        {
            _stageOwnedLiteralCopyLabels[label] = make.FuncLabel;
        }
    }

    private bool ReturnsOwnedLiteralCopyOf(string stage, string result)
        => LetBoundStageLiteralCopyEnabled
            && _stageOwnedLiteralCopyLabels.TryGetValue(stage, out string? copied)
            && string.Equals(copied, result, StringComparison.Ordinal)
            && !BuildsClosureOtherThanByLiteral(stage, result)
            && HasSoundClosureNormalizer(result)
            && IsEnvironmentOwnedWhenCopiedLabel(result);

    // Whether the stage's function makes a closure of the label in any form but one arena literal.
    private bool BuildsClosureOtherThanByLiteral(string stage, string result)
    {
        int literals = 0;
        foreach (IrFunction function in _funcs.Where(function => string.Equals(function.Label, stage, StringComparison.Ordinal)))
        {
            foreach (IrInst instruction in function.Instructions)
            {
                switch (instruction)
                {
                    case IrInst.MakeClosureStack stack when string.Equals(stack.FuncLabel, result, StringComparison.Ordinal):
                        return true;
                    case IrInst.MakeClosure { RuntimeManaged: true } closure when string.Equals(closure.FuncLabel, result, StringComparison.Ordinal):
                        return true;
                    case IrInst.MakeClosure closure when string.Equals(closure.FuncLabel, result, StringComparison.Ordinal):
                        literals++;
                        break;
                }
            }
        }

        return literals != 1;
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
