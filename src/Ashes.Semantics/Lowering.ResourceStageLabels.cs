namespace Ashes.Semantics;

// The curry stage of a reader (`let read fh n = ..` applied to its file) captures a resource, which no
// counted copy can own, so its label declines every function type it can be. In a returned function
// that calls it at once (`| Ok(fh) -> given (x) -> k(read(fh)(x))`) the stage is only a callee, but
// `read` itself is a word of a closure that is a value, where the callee-only proof stops. The function
// type of the returned closure was declined, it had no owner in its caller, and the keeper of the file
// it holds was never released.
//
// For a program with such a label the proof is made once more, following a capture into the closures
// that are values as well: the captured function's calls are all in the bodies reading its word, so
// the stage they make is known to be only called. Only the labels capturing a resource are taken from
// that second proof. For any other label, admitting more types is no gain on its own: a lowering
// rejected for one of them gives up the owners the admissions before it had
// (GRC_NO_CALLEEHELDBYVALUE).
public sealed partial class Lowering
{
    private static bool CalleeHeldByValueEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CALLEEHELDBYVALUE") is null;

    private static bool CalleeHeldStageEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CALLEEHELDSTAGE") is null;

    // The types a closure label captures, as open as they were where the closure is made.
    private readonly Dictionary<string, List<TypeRef>> _closureLabelCaptureTypes = new(StringComparer.Ordinal);

    private void RecordClosureCaptureTypes(string closureLabel, IReadOnlyList<string> captures)
    {
        List<Binding> bindings = [.. captures.Select(Lookup).OfType<Binding>()];
        _closureLabelCaptureTypes[closureLabel] = [.. bindings.Select(binding => binding.Type)];
        List<string> ownNames = [.. bindings.Select(OwnNameLabel).OfType<string>()];
        _closureLabelOwnNames[closureLabel] = ownNames;
        if (captures.Any(IsResourceKeeperCapture))
        {
            _functionsNamedBesideKeeper.UnionWith(ownNames);
        }
    }

    // A curried function a file-holding literal names (`given (x) -> read(fh)(3) + opened(a)(b)(x - 1)`)
    // has stages that hold its name and its parameters, which can be of an open type. They decline
    // the type of every function of one argument that returns such a literal, and they too are only
    // ever called (GRC_NO_CALLEEHELDSTAGE).
    private readonly Dictionary<string, List<string>> _closureLabelOwnNames = new(StringComparer.Ordinal);
    private readonly HashSet<string> _functionsNamedBesideKeeper = new(StringComparer.Ordinal);

    private string? OwnNameLabel(Binding binding)
        => binding is Binding.Self self ? self.FuncLabel : _selfCaptureLabels.GetValueOrDefault(binding);

    private IEnumerable<string> StagesOfFunctionsNamedBesideKeeper()
        => _functionsNamedBesideKeeper.Count > 0 && CalleeHeldStageEnabled
            ? _closureLabelOwnNames.Where(entry => entry.Value.Exists(_functionsNamedBesideKeeper.Contains)).Select(entry => entry.Key)
            : [];

    private HashSet<string> CollectResourceStageLabels(IrProgram program)
    {
        HashSet<string> labels = CalleeHeldByValueEnabled
            ? new(_closureLabelCaptureTypes.Where(entry => entry.Value.Exists(type => TypeHoldsResource(type, 0))).Select(entry => entry.Key), StringComparer.Ordinal)
            : [];
        labels.UnionWith(StagesOfFunctionsNamedBesideKeeper());
        if (labels.Count > 0)
        {
            labels.IntersectWith(CollectCalleeOnlyClosureLabels(program, followsValueHolders: true));
        }

        return labels;
    }
}
