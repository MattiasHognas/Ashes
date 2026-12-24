using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A tuple a loop binds with a let and only takes apart again
/// (<c>| (_, h :: t) -> let w = (h, t) in match w with | (_, b) -> loop(i + 1)(last)(b)</c>). The
/// tuple is an arena tuple; the duplicate it takes of the matched <c>h</c> becomes a retain once
/// <c>h</c>'s owner is placed, and no value outside the arm ever holds the tuple, so nothing gave
/// the reference back. It goes to an owned slot, and the one the earlier turn left there is
/// released at the back edge once no successor names the part, as the part of a tuple that replaces
/// a loop parameter is (<see cref="ReplacedTupleEntryOf"/>). A let the body also names whole (handed
/// on, captured, passed to a call) is left to the rules of that place
/// (<c>GRC_NO_MATCHEDLETTUPLEMARKER</c>).
/// </summary>
public sealed partial class Lowering
{
    private static bool MatchedLetTupleMarkerEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_MATCHEDLETTUPLEMARKER") is null;

    // The let whose value is being lowered, when that value is a tuple the let's body only matches.
    private Expr.Let? _matchedTupleLet;

    private Expr.Let? EnterMatchedTupleLet(Expr.Let let)
    {
        Expr.Let? outer = _matchedTupleLet;
        _matchedTupleLet = MatchedLetTupleMarkerEnabled
            && GeneralRcEnabled
            && !_inCoroutineBody
            && _tcoCtx is { TmcShapePresent: false, Body: not null }
            && let.Value is Expr.TupleLit
            && IsOnlyMatchedByTuplePatterns(let.Name, let.Body)
            ? let
            : null;
        return outer;
    }

    // The parts such a slot holds: the release of a let's cell on the ways out of the let
    // (Lowering.SuccessorLetCellRelease.cs) passes them by.
    private readonly HashSet<(TcoContext Loop, int Temp)> _slotHeldLetTupleElements = [];

    private bool IsSlotHeldLetTupleElement(int storedTemp)
        => _slotHeldLetTupleElements.Count > 0
            && (_resolvingBackEdgeLoop ?? _tcoCtx) is { } loop
            && _slotHeldLetTupleElements.Contains((loop, storedTemp));

    private static bool IsOnlyMatchedByTuplePatterns(string name, Expr body)
    {
        int reads = 0;
        int matches = 0;
        foreach (Expr? node in EnumerateFlowNodes(body))
        {
            switch (node)
            {
                case null:
                    return false;
                case Expr.Var variable when string.Equals(variable.Name, name, StringComparison.Ordinal):
                    reads++;
                    break;
                case Expr.Match { Value: Expr.Var scrutinee } match when string.Equals(scrutinee.Name, name, StringComparison.Ordinal):
                    if (!match.Cases.All(matchCase => matchCase.Pattern is Pattern.Tuple or Pattern.Wildcard))
                    {
                        return false;
                    }

                    matches++;
                    break;
            }
        }

        return matches > 0 && reads == matches;
    }

    private void HandMatchedLetTupleMarkersToOwnedSlots(Expr.TupleLit tuple, List<LoweredValue> elements, bool runtimeManaged)
    {
        if (runtimeManaged
            || _tcoCtx is not { } tco
            || _matchedTupleLet is not { } let
            || !ReferenceEquals(let.Value, tuple))
        {
            return;
        }

        for (int i = 0; i < elements.Count; i++)
        {
            int markerTemp = elements[i].Temp;
            TypeRef type = Prune(elements[i].Type);
            if (!PatternOwnerAggregateDuplicates.Contains(markerTemp)
                || !IsArenaCellPatternOwnerMarker(markerTemp)
                || !IsBorrowedRetainableParameterType(type)
                || _handedOverMarkerSlots.Exists(marker => marker.MarkerTemp == markerTemp && ReferenceEquals(marker.Body, _inst)))
            {
                continue;
            }

            int ownedSlot = NewLocal();
            ReplacedCellEntry entry = new(tco, let.Name, -1, tuple, [i]);
            int predecessorSlot = SaveReplacedCellField(entry, ownedSlot, type);
            int zeroTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(zeroTemp, 0));
            Emit(new IrInst.StoreLocal(ownedSlot, zeroTemp));
            _handedOverMarkerSlots.Add(new HandedOverMarkerSlot(_inst, markerTemp, ownedSlot, zeroTemp));
            _ = _slotHeldLetTupleElements.Add((tco, markerTemp));
            RegisterGeneralRcOwnedSlot(ownedSlot, type);
            NoteReplacedCellPredecessor(entry, predecessorSlot, ownedSlot, type);
        }
    }
}
