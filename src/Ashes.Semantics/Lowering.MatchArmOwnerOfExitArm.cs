namespace Ashes.Semantics;

// A loop keeps the value an arm matched, when an arena closure of the arm's result may read it, for
// the rest of the program: a later round stores its own value in the same local. An arm in tail
// position that made no back edge is no round of the loop, though: the function returns behind it
// (`match mks(i) with | _ :: x :: _ -> let a = part(x) in st :: loop(i + 1)(n)(a)`, the cons left as a
// call). Every run that stored the value in the arm's local reaches the function's return with it,
// so the local is an owned slot of the function there as well, released behind the result where that
// holds references of its own (GRC_NO_MATCHARMOWNEROFEXITARM).
public sealed partial class Lowering
{
    private static bool MatchArmOwnerOfExitArmEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_MATCHARMOWNEROFEXITARM") is null;

    // Where the body of the arm just lowered starts in the function's instructions, and whether the
    // arm stands in tail position of a loop.
    private (int Start, bool Tail) _matchArmBodyLowered = (-1, false);

    private T NotingMatchArmBody<T>(Func<T> lower)
    {
        int start = _inst.Count;
        bool tail = _tcoCtx is { InTailPosition: true };
        List<IrInst> body = _inst;
        T lowered = lower();
        _matchArmBodyLowered = ReferenceEquals(body, _inst) ? (start, tail) : (-1, false);
        return lowered;
    }

    // Whether the arm whose owners are being kept leaves the loop: no group loop, tail position, and
    // no jump to the loop's head among the arm's instructions.
    private bool MatchArmLeavesLoop()
    {
        if (!MatchArmOwnerOfExitArmEnabled
            || _generalRcBackEdgeLoop is not null
            || _tcoCtx is not { } tco
            || _matchArmBodyLowered is not { Start: >= 0, Tail: true })
        {
            return false;
        }

        for (int index = _matchArmBodyLowered.Start; index < _inst.Count; index++)
        {
            if (_inst[index] is IrInst.Jump jump && string.Equals(jump.Target, tco.BodyLabel, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }
}

// A match outside tail position in a loop (`let v = match mks(i) with | _ :: x :: _ -> part(x) | _ ->
// st in ..`) ends its arm inside the round, with the round's back edges still to come: the value
// it matched is kept for the round as an applied closure is, in an owned slot each back edge
// empties. The edge releases it where no successor left in the arena reaches it, and moves it onto
// a list released when the function returns where one does (GRC_NO_MATCHARMOWNEROFROUND).
public sealed partial class Lowering
{
    // The result of the arm whose owners are being kept.
    private int _matchArmResultTemp = -1;

    private bool MatchArmStaysInItsRound()
        => Environment.GetEnvironmentVariable("GRC_NO_MATCHARMOWNEROFROUND") is null
            && GeneralRcEnabled
            && _generalRcBackEdgeLoop is null
            && _tcoCtx is not null
            && _matchArmBodyLowered is { Start: >= 0, Tail: false };
}
