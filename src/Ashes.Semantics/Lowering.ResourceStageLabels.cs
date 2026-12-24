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

    // The types a closure label captures, as open as they were where the closure is made.
    private readonly Dictionary<string, List<TypeRef>> _closureLabelCaptureTypes = new(StringComparer.Ordinal);

    private void RecordClosureCaptureTypes(string closureLabel, IReadOnlyList<string> captures)
        => _closureLabelCaptureTypes[closureLabel] = [.. captures.Select(Lookup).OfType<Binding>().Select(binding => binding.Type)];

    private HashSet<string> CollectResourceStageLabels(IrProgram program)
    {
        HashSet<string> labels = CalleeHeldByValueEnabled
            ? new(_closureLabelCaptureTypes.Where(entry => entry.Value.Exists(type => TypeHoldsResource(type, 0))).Select(entry => entry.Key), StringComparer.Ordinal)
            : [];
        if (labels.Count > 0)
        {
            labels.IntersectWith(CollectCalleeOnlyClosureLabels(program, followsValueHolders: true));
        }

        return labels;
    }
}
