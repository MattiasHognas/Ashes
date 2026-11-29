using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// Whether a self-recursive function builds its result on the reference-counted heap on every
/// path, as a field of one of its own cells needs to know of its self call
/// (<c>Node(grow(n - 1))(n)(mk(n))</c>). The decision is the one the function's escaping result
/// makes for its own body: while that decision is being evaluated, a saturated self call is
/// assumed to return a fresh reference-counted tree (the induction over the function's own
/// terminals), and once it is made, the self calls the body lowers read it. The assumption is kept
/// only when some cell also holds a reference-counted call result, which an arena tree would leak:
/// a tree built from its own self calls and literals alone stays in the arena, decided again
/// without it. A body lowered without that decision (its placement forbids reference-counted
/// results) answers no.
/// </summary>
public sealed partial class Lowering
{
    private sealed class SelfProducerFrame(string selfName, Expr body, int parameterCount)
    {
        public string SelfName { get; } = selfName;
        public Expr Body { get; } = body;
        public int ParameterCount { get; } = parameterCount;
        public bool Evaluating { get; set; }
        public bool Decided { get; set; }
        public bool Fresh { get; set; }
        public bool AcceptsSelfCalls { get; set; } = true;
        public bool AssumedSelfCall { get; set; }
        public bool SawCountedChild { get; set; }
    }

    private SelfProducerFrame? _selfProducer;

    // Opens the frame of a recursive function's outermost lambda; any other lambda keeps the
    // enclosing one. Returns the frame to restore once the body is lowered.
    private SelfProducerFrame? EnterSelfProducerFrame(Expr.Lambda lambda, string? selfName)
    {
        SelfProducerFrame? saved = _selfProducer;
        if (selfName is not null && RecursiveCellFreshChildRuleEnabled)
        {
            int parameterCount = 1;
            Expr body = lambda.Body;
            while (body is Expr.Lambda inner)
            {
                parameterCount++;
                body = inner.Body;
            }

            _selfProducer = new SelfProducerFrame(selfName, body, parameterCount);
        }

        return saved;
    }

    // The escaping result's decision for a body: recorded on the frame when the body is the
    // recursive function's own, with self calls assumed fresh while it is evaluated.
    private bool DecideSelfProducerFreshness(Expr body, Func<bool> decide)
    {
        if (_selfProducer is not { } frame || frame.Evaluating || frame.Decided || !ReferenceEquals(frame.Body, body))
        {
            return decide();
        }

        frame.Evaluating = true;
        bool fresh = decide();
        if (frame.AssumedSelfCall && !(fresh && frame.SawCountedChild))
        {
            frame.AcceptsSelfCalls = false;
            fresh = decide();
        }

        frame.Evaluating = false;
        frame.Decided = true;
        frame.Fresh = fresh;
        return fresh;
    }

    // A saturated call of the function whose body is being lowered, when that body builds its
    // result on the reference-counted heap on every path.
    private bool IsFreshSelfProducerCall(Expr.Call call)
    {
        if (_selfProducer is not { AcceptsSelfCalls: true } frame || !(frame.Evaluating || frame.Fresh))
        {
            return false;
        }

        List<Expr> arguments = [];
        bool selfCall = CollectCallArgs(call, arguments) is Expr.Var root
            && string.Equals(root.Name, frame.SelfName, StringComparison.Ordinal)
            && arguments.Count == frame.ParameterCount
            && Lookup(root.Name) is Binding.Self;
        frame.AssumedSelfCall |= selfCall && frame.Evaluating;
        return selfCall;
    }

    // Notes a reference-counted call result taken as a child of a fresh cell.
    private void NoteCountedRecursiveChild()
    {
        if (_selfProducer is { Evaluating: true } frame)
        {
            frame.SawCountedChild = true;
        }
    }
}
