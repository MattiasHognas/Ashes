namespace Ashes.Semantics;

/// <summary>
/// A loop with a back edge handing its closure on beside one wrapping it over a call's closure
/// (<c>let p = pair(f)(mk(i)) in if i % 3 == 0 then go(i - 1)(f) else go(i - 1)(given (x) ->
/// both(p)(x))</c>). The round that hands <c>f</c> on released the closure the round before had
/// asked for, though <c>f</c> reads it: the successor names nothing of this round, and what the other
/// back edge stored into the parameter was not looked at. The value flow is read over the loop's
/// whole body, where a parameter holds what any back edge stores into it, whichever stands first
/// (<c>GRC_NO_CLOSUREOFANOTHERBACKEDGE</c>).
/// </summary>
public sealed partial class Lowering
{
    // The slots each successor is reached from, for the body being spliced.
    private readonly Dictionary<int, HashSet<int>> _bodySlotsReachingSuccessor = [];
    private IReadOnlyList<IrInst>? _bodyOfSlotsReachingSuccessor;

    private bool SuccessorHoldsClosureOfAnotherBackEdge(PendingTcoReset info, int index, int originSlot)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_CLOSUREOFANOTHERBACKEDGE") is not null
            || _splicedBody is not List<IrInst> body
            || SuccessorPredatesTheLoop(info, index))
        {
            return false;
        }

        if (!ReferenceEquals(_bodyOfSlotsReachingSuccessor, body))
        {
            _bodySlotsReachingSuccessor.Clear();
            _bodyOfSlotsReachingSuccessor = body;
        }

        int temp = info.ArgTemps[index];
        if (!_bodySlotsReachingSuccessor.TryGetValue(temp, out HashSet<int>? slots))
        {
            List<IrInst> spliced = _inst;
            _inst = body;
            try
            {
                slots = LocalSlotsReachingTemp(temp);
            }
            finally
            {
                _inst = spliced;
            }

            _bodySlotsReachingSuccessor[temp] = slots;
        }

        return slots.Contains(originSlot);
    }
}
