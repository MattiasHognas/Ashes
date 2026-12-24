using Ashes.Frontend;

namespace Ashes.Semantics;

// A constrained function captured by another let-bound constrained value's dictionary-taking
// closure (`let p = (pairUp, 1)` with `pairUp x = (x + x, tag)`: p's closure captures pairUp's
// dictionary-taking closure to apply it to p's own dictionary) was a raw read, so `tag` was kept for
// the rest of the program. The capture reads it raw only as far as its capturer is read raw: when
// every reference to p applies p's evidence, pairUp's closure never leaves the scope inside p's
// either, and the closures p's evidence builds hold references of their own or arena copies
// (GRC_NO_DICTIONARYTHUNKCAPTUREBORROW).
public sealed partial class Lowering
{
    private static bool DictionaryThunkCaptureBorrowEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_DICTIONARYTHUNKCAPTUREBORROW") is null;

    // The lambda whose environment is being filled.
    private Expr.Lambda? _captureFillLambda;

    // The definitions of the dictionary-taking closures that captured each constrained function.
    private readonly Dictionary<(string Path, int Offset), List<(string Path, int Offset)>> _capturingDictionaryFunctions = [];

    private (int Temp, TypeRef Type) LowerCaptureFillVar(Expr.Lambda lambda, string capture)
    {
        Expr.Lambda? saved = _captureFillLambda;
        _captureFillLambda = lambda;
        try
        {
            Expr.Var read = new(capture);
            (int temp, TypeRef type) = LowerVar(read);
            return (HandleUnlessGivenAwayBeforeCapture(read, temp, type), type);
        }
        finally
        {
            _captureFillLambda = saved;
        }
    }

    private (string Path, int Offset)? CapturedByDictionaryFunctionLetLambda()
        => DictionaryThunkCaptureBorrowEnabled
            && _captureFillLambda is { } lambda
            && (_dictionaryFunctionLetLambdas.TryGetValue(lambda, out (string Path, int Offset) definition)
                || _dictionaryStageLambdas.TryGetValue(lambda, out definition))
                ? definition
                : null;

    // A value constrained over several variables (`let p = (pairUp2, 1)`) takes its dictionaries
    // one closure at a time, and the closure each application but the last builds captures the
    // constrained function too. It is applied to the next dictionary where it was built, so it reads
    // the function no rawer than the value's own closure (GRC_NO_DICTIONARYSTAGETHUNKCAPTURE).
    private readonly Dictionary<Expr.Lambda, (string Path, int Offset)> _dictionaryStageLambdas = new(ReferenceEqualityComparer.Instance);

    private void RegisterDictionaryStageLambdas(Expr.Lambda first, TraitDictionaryFunctionInfo info)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_DICTIONARYSTAGETHUNKCAPTURE") is not null)
        {
            return;
        }

        Expr current = first.Body;
        for (int index = 1; index < info.Dictionaries.Count;)
        {
            switch (current)
            {
                case Expr.Lambda stage when string.Equals(stage.ParamName, TraitEvidenceParameterName(info, index), StringComparison.Ordinal):
                    _dictionaryStageLambdas[stage] = DictionaryFunctionDefinition(info);
                    current = stage.Body;
                    index++;
                    break;
                case Expr.Match { Cases: [MatchCase only] }:
                    current = only.Body;
                    break;
                case Expr.Let method:
                    current = method.Body;
                    break;
                default:
                    return;
            }
        }
    }

    private void AddCapturingDictionaryFunction((string Path, int Offset) captured, (string Path, int Offset) capturer)
    {
        if (!_capturingDictionaryFunctions.TryGetValue(captured, out List<(string Path, int Offset)>? capturers))
        {
            capturers = [];
            _capturingDictionaryFunctions[captured] = capturers;
        }

        if (!capturers.Contains(capturer))
        {
            capturers.Add(capturer);
        }
    }

    private bool IsRawReadThroughCapturers((string Path, int Offset) definition, HashSet<(string Path, int Offset)> visiting)
    {
        if (_rawReadDictionaryFunctions.Contains(definition))
        {
            return true;
        }

        if (!visiting.Add(definition))
        {
            return false;
        }

        return _capturingDictionaryFunctions.TryGetValue(definition, out List<(string Path, int Offset)>? capturers)
            && capturers.Exists(capturer => IsRawReadThroughCapturers(capturer, visiting));
    }
}
