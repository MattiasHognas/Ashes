namespace Ashes.Semantics;

/// <summary>
/// A function returning a join one arm of which made the counted closure it returns, beside an
/// arm returning an arena closure or a parameter (<c>let step i st = if i % 4 == 3 then st else
/// let x = tx(i) in given (u) -> x</c>), answers a caller that asks for the closure
/// (AnswerForClosureMadeInOneArm). Only a caller that could not name the function asked: one
/// naming it read from the function's own closure that the result is no owned one and took it as
/// an arena value, so the made arm's closure and all it holds were left behind at every call.
/// The function is recorded as one that may hand its whole result over, and a caller naming it
/// asks as it asks any such callee (<c>GRC_NO_MADEARMANSWERASKEDBYNAME</c>).
/// </summary>
public sealed partial class Lowering
{
    // The function body the last answer for a made arm was emitted into, or null.
    private List<IrInst>? _madeArmAnswerBody;

    private void NoteMadeArmAnswerLabel(string label)
    {
        if (ReferenceEquals(_madeArmAnswerBody, _inst)
            && Environment.GetEnvironmentVariable("GRC_NO_MADEARMANSWERASKEDBYNAME") is null)
        {
            _wholeResultHandOverLabels.Add(label);
            _tupleResultPartLabels.TryAdd(label, []);
        }

        _madeArmAnswerBody = null;
    }
}
