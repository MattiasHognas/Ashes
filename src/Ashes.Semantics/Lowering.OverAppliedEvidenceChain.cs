namespace Ashes.Semantics;

// A dictionary call applying the closure its function returns (`levels(n)(x)`, where `levels` takes
// its evidence and `n`) holds two kinds of stages: the function's own, released by the
// intermediate-stage release, which frees a later stage's cells alone since it borrowed what it
// captured, and the closure the function made as its result, which owns its captures. Released
// as a stage, that closure left everything it held behind: every closure of the levels below. A
// function that hands its closure over whole is asked for it instead, with its stages, and the
// caller releases them behind the result (GRC_NO_OVERAPPLIEDEVIDENCECHAINASKS).
public sealed partial class Lowering
{
    // The label of the stage an evidence stage returns, by the evidence stage's: the methods it
    // projects out of the evidence stand between the two lambdas.
    private readonly Dictionary<string, string> _stageAfterEvidenceStage = new(StringComparer.Ordinal);

    // Called before the lambda's own stage is entered, so the enclosing stage is on top.
    private void LinkStageAfterEvidenceStage(string label, Ashes.Frontend.Expr.Lambda lambda)
    {
        if (_adoptionStageStack.Count > 0
            && _adoptionStageStack[^1] is { } enclosing
            && _traitDictionaryParameterMetadata.ContainsKey(enclosing.Lambda.ParamName)
            && TryGetTcoLambdaContinuation(enclosing.Lambda.Body, out Ashes.Frontend.Expr.Lambda next)
            && ReferenceEquals(next, lambda))
        {
            _stageAfterEvidenceStage[enclosing.Label] = label;
        }
    }

    // A function whose only parameter is its evidence (the binding an import selector makes for a
    // constrained function, `import Ashes.Collection.List.sort`) forwards the evidence and makes no
    // closure of its own over a parameter: the stage it returns is released as a stage. Asked for
    // instead, a stage whose label has no arena copy was kept and released by nobody, a closure with
    // its environment on every call (GRC_NO_EVIDENCEONLYENTRYSTAGE).
    private static bool IsEvidenceOnlyEntry(int parameterCount)
        => parameterCount == 1 && Environment.GetEnvironmentVariable("GRC_NO_EVIDENCEONLYENTRYSTAGE") is null;

    private bool OverAppliedEvidenceCalleeHandsClosureOver(string entryLabel, int stageCount)
    {
        int parameterCount = _curriedParameterCounts.GetValueOrDefault(entryLabel);
        if (parameterCount == 0
            || IsEvidenceOnlyEntry(parameterCount)
            || stageCount < parameterCount
            || Environment.GetEnvironmentVariable("GRC_NO_OVERAPPLIEDEVIDENCECHAINASKS") is not null)
        {
            return false;
        }

        string label = entryLabel;
        for (int parameter = 1; parameter < parameterCount; parameter++)
        {
            if (!_stageAfterEvidenceStage.TryGetValue(label, out string? returned)
                && !TryGetStageReturnedClosureLabel(label, out returned))
            {
                return false;
            }

            label = returned;
        }

        return _wholeResultHandOverLabels.Contains(label);
    }
}
