using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A lambda applied where it is written (`image |> (given (x) -> f(x) |> Ok)`) whose result type
/// keeps a variable nothing in its body or scope names (the error type of an `Ok` it builds): the
/// result was laid out as an unresolved type, which neither the reference-counted heap nor the arena
/// copies, so the function returned its arena `Ok` cell around the owned call result and released
/// nothing behind it. The caller copied the cell's field out of the arena with a retain of its own,
/// and the call result's reference stayed behind: once per linked program, the executable image.
///
/// Such a variable is read as `Never` there, as a let-bound function's is: no value of that type
/// can reach the result, since nothing the body reads could have produced one, whatever the
/// context unifies the variable with afterwards. The result is then normalized as a let-bound
/// function's and its owned slots released behind it.
/// </summary>
public sealed partial class Lowering
{
    private readonly HashSet<string> _appliedInPlaceLambdaLabels = new(StringComparer.Ordinal);

    private static bool AppliedLambdaPhantomResultEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_APPLIEDLAMBDAPHANTOM") is null;

    private void NoteAppliedInPlaceLambda(string label, Expr.Lambda lambda)
    {
        if (_maAppliedLambdaKeys.ContainsKey(lambda))
        {
            _appliedInPlaceLambdaLabels.Add(label);
        }
    }

    private bool ResultPhantomsAreUnreachable(string label)
        => _letBoundFunctionLabels.Contains(label)
            || (AppliedLambdaPhantomResultEnabled && _appliedInPlaceLambdaLabels.Contains(label));

    // The label of a lambda applied where it is written, whose call reads the result's phantoms
    // as the lambda's return did.
    private string? AppliedInPlaceLambdaLabel(Expr rootExpr)
        => AppliedLambdaPhantomResultEnabled
            && rootExpr is Expr.Lambda lambda
            && _appliedLambdaLabels.TryGetValue(lambda, out string? label)
            && _appliedInPlaceLambdaLabels.Contains(label)
                ? label
                : null;
}
