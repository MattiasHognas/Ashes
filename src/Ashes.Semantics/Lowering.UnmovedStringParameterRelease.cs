using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A constructor naming the entry-normalized string parameter moves the owned string into the
    // cell only when that cell is reference-counted as it is built. An arena cell (`EVar(name)` in a
    // tuple, a match arm joined with another) holds the read borrowed, and the result's
    // normalization retains the string of its own, so the parameter's reference was released by
    // nothing: one string per call. The syntactic scan (StringParameterMovedIntoAggregate) is
    // replaced by what the lowering did: a parameter no reference-counted aggregate took over is
    // released behind the result like one only copied by literals.
    private readonly HashSet<string> _normalizedStringParameterTakenOverLabels = new(StringComparer.Ordinal);

    private bool _normalizedStringParameterTakenOver;

    private static bool UnmovedStringParameterReleaseEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_UNMOVEDSTRINGPARAMRELEASE") is null;

    private void NoteNormalizedStringParameterTakenOver()
        => _normalizedStringParameterTakenOver = true;

    private bool BeginNormalizedStringParameterTakeOverScope()
    {
        bool outer = _normalizedStringParameterTakenOver;
        _normalizedStringParameterTakenOver = false;
        return outer;
    }

    private void EndNormalizedStringParameterTakeOverScope(string label, bool outer)
    {
        if (_normalizedStringParameterTakenOver)
        {
            _normalizedStringParameterTakenOverLabels.Add(label);
        }

        _normalizedStringParameterTakenOver = outer;
    }

    // The scan for a move of the string parameter: the lowering's record when the rule is on.
    private bool StringParameterMayBeTakenOver(Expr.Lambda lambda, string label)
        => !UnmovedStringParameterReleaseEnabled
            ? !StringParameterOnlyCopiedByLiterals(lambda)
            : _normalizedStringParameterTakenOverLabels.Contains(label)
                || !ParameterReadOnlyThroughFieldsOrCalls(lambda.Body, lambda.ParamName, 0, returned: false, aggregatesRetain: true);
}
