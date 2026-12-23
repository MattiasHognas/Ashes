namespace Ashes.Semantics;

// A local function that returns the closure another call made answers a caller's request where it
// copies or retains that closure for the caller (`let ap = given (m) -> g(m)`, `g` a curry stage):
// it makes no fresh closure of its own and is no recorded forwarder, so it counted as a callee that
// hands nothing over and was not asked. Unasked, it still returned the closure on the
// reference-counted heap, and `(ap(2), ap(3))` kept both closures and what they captured with no
// owner. The functions whose body emits that answer are recorded by label, and a call of one asks
// (GRC_NO_CLOSURECOPYANSWERINGLOCALCALLEE).
public sealed partial class Lowering
{
    // The instruction lists of the functions being lowered in which an answer was emitted.
    private readonly HashSet<List<IrInst>> _closureCopyAnsweringBodies = new(ReferenceEqualityComparer.Instance);

    private readonly HashSet<string> _closureCopyAnsweringLabels = new(StringComparer.Ordinal);

    private void NoteClosureCopyAnswer()
        => _closureCopyAnsweringBodies.Add(_inst);

    // Called with the function's own instructions still current, after its return is emitted.
    private void RecordClosureCopyAnsweringLabel(string label)
    {
        if (_closureCopyAnsweringBodies.Remove(_inst))
        {
            _closureCopyAnsweringLabels.Add(label);
        }
    }

    private bool AnswersCallerWithClosureCopy(string label)
        => Environment.GetEnvironmentVariable("GRC_NO_CLOSURECOPYANSWERINGLOCALCALLEE") is null
            && _closureCopyAnsweringLabels.Contains(label);
}
