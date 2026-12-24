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

    private void HandMatchedLetTupleMarkersToOwnedSlots(Expr.TupleLit tuple, List<LoweredValue> elements, int[] elementTemps, bool runtimeManaged)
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

            HandMarkerOfMatchedLetTupleToOwnedSlot(tco, let, tuple, i, markerTemp, type);
        }

        HandCellsOfMatchedLetTupleToOwnedSlots(tco, let, tuple, elements, elementTemps);
    }

    private void HandMarkerOfMatchedLetTupleToOwnedSlot(TcoContext tco, Expr.Let let, Expr.TupleLit tuple, int element, int markerTemp, TypeRef type)
    {
        int ownedSlot = NewLocal();
        ReplacedCellEntry entry = new(tco, let.Name, -1, tuple, [element]);
        int predecessorSlot = SaveReplacedCellField(entry, ownedSlot, type);
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreLocal(ownedSlot, zeroTemp));
        _handedOverMarkerSlots.Add(new HandedOverMarkerSlot(_inst, markerTemp, ownedSlot, zeroTemp));
        _ = _slotHeldLetTupleElements.Add((tco, markerTemp));
        RegisterGeneralRcOwnedSlot(ownedSlot, type);
        NoteReplacedCellPredecessor(entry, predecessorSlot, ownedSlot, type);
    }

    // An element written as a constructor (`let w = (Name(h), i) in match w with | (_, b) -> ..`)
    // is an arena cell inside the arena tuple, and `h` its field. The cell stores a borrow of the
    // owner, and no copy of the cell gives back what the store would retain: the cell is named to
    // placement as one that borrows, and a duplicate of the owner goes to an owned slot as that of
    // a direct element does, so the field outlives every read of the cell in the turn. The same
    // holds for a constructor inside a constructor, a list or a tuple written there, and for a part
    // of such an inner tuple. Whatever stands beside the constructor plays no part. An element
    // handed to a self call is left to the copy made there, which releases the fields of the cell
    // (GRC_NO_MATCHEDLETTUPLECELL).
    private static bool MatchedLetTupleCellEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_MATCHEDLETTUPLECELL") is null;

    // The parts of one element of the tuple: pattern owners stored by a borrow, duplicates of
    // owners stored in an inner tuple, and the constructor cells storing the borrows.
    private sealed class LetTupleElementParts
    {
        public List<(Expr Argument, int Stored, TypeRef Type)> Borrowed { get; } = [];

        public List<(int Marker, TypeRef Type)> Duplicates { get; } = [];

        public List<int> Cells { get; } = [];
    }

    private void HandCellsOfMatchedLetTupleToOwnedSlots(TcoContext tco, Expr.Let let, Expr.TupleLit tuple, List<LoweredValue> elements, int[] elementTemps)
    {
        if (!MatchedLetTupleCellEnabled || tco.Body is not { } body)
        {
            return;
        }

        for (int i = 0; i < elements.Count; i++)
        {
            LetTupleElementParts parts = new();
            if (!CollectPartsOfLetTupleElement(tuple.Elements[i], elementTemps[i], elements[i].Type, parts)
                || parts.Borrowed.Count + parts.Duplicates.Count == 0
                || IsElementHandedToSelfCall(tco, body, let.Name, i))
            {
                continue;
            }

            foreach ((int marker, TypeRef type) in parts.Duplicates)
            {
                HandMarkerOfMatchedLetTupleToOwnedSlot(tco, let, tuple, i, marker, type);
            }

            foreach ((Expr argument, int stored, TypeRef type) in parts.Borrowed)
            {
                int markerTemp = DuplicatePerceusPatternOwnerForAggregate(argument, stored);
                HandMarkerOfMatchedLetTupleToOwnedSlot(tco, let, tuple, i, markerTemp, type);
            }

            parts.Cells.ForEach(NameCellCopiedWithoutRelease);
        }
    }

    // False when a constructor's field borrows anything but a pattern owner.
    private bool CollectPartsOfLetTupleElement(Expr element, int temp, TypeRef type, LetTupleElementParts parts)
    {
        switch (StripOrSelf(element), Prune(type), DefinitionOf(temp))
        {
            case (Expr.TupleLit tuple, TypeRef.TTuple tupleType, IrInst.Alloc { RuntimeManaged: false }):
                return CollectPartsOfInnerTuple(tuple, temp, tupleType, parts);
            case (Expr.ListLit list, TypeRef.TList listType, IrInst.Alloc { RuntimeManaged: false }):
                int cell = temp;
                foreach (Expr item in list.Elements)
                {
                    if (ConstructionWordSource(cell, 0) is not int head
                        || !CollectPartsOfLetTupleElement(item, head, listType.Element, parts)
                        || ConstructionWordSource(cell, 8) is not int tail)
                    {
                        return false;
                    }

                    cell = tail;
                }

                return true;
            case (var written, TypeRef.TNamedType named, IrInst.AllocAdt { RuntimeManaged: false }):
                return CollectPartsOfConstructorCell(written, temp, named, parts);
            default:
                return true;
        }
    }

    private bool CollectPartsOfInnerTuple(Expr.TupleLit tuple, int temp, TypeRef.TTuple type, LetTupleElementParts parts)
    {
        for (int index = 0; index < tuple.Elements.Count; index++)
        {
            if (ConstructionWordSource(temp, index * 8) is not int stored)
            {
                return false;
            }

            TypeRef partType = Prune(type.Elements[index]);
            if (PatternOwnerAggregateDuplicates.Contains(stored)
                && IsArenaCellPatternOwnerMarker(stored)
                && IsBorrowedRetainableParameterType(partType)
                && !_handedOverMarkerSlots.Exists(marker => marker.MarkerTemp == stored && ReferenceEquals(marker.Body, _inst)))
            {
                parts.Duplicates.Add((stored, partType));
            }
            else if (!CollectPartsOfLetTupleElement(tuple.Elements[index], stored, partType, parts))
            {
                return false;
            }
        }

        return true;
    }

    private bool CollectPartsOfConstructorCell(Expr written, int temp, TypeRef.TNamedType named, LetTupleElementParts parts)
    {
        if (!TryDescribeConstructorExpression(written, out ConstructorSymbol? found, out List<Expr>? arguments, out _)
            || found is null
            || arguments is null
            || named.Symbol.Constructors.FirstOrDefault(candidate => string.Equals(candidate.Name, found.Name, StringComparison.Ordinal)) is not { } constructor
            || arguments.Count != constructor.Arity)
        {
            return false;
        }

        parts.Cells.Add(temp);
        foreach (OrdinaryHeapLayoutChild child in GetOwnedOrdinaryHeapChildren(named, constructor))
        {
            if (ConstructionFieldSource(temp, child.Index) is not int stored)
            {
                return false;
            }

            TypeRef type = Prune(child.Type);
            Expr argument = arguments[child.Index];
            if (!IsDefinedBy<IrInst.Borrow>(stored))
            {
                if (!CollectPartsOfLetTupleElement(argument, stored, type, parts))
                {
                    return false;
                }
            }
            else if (argument is Expr.Var variable
                && LookupOwnedValue(variable.Name) is { PerceusPatternOwner: true, IsDropped: false }
                && !_patternOwnerNormalizedTemps.Contains(stored)
                && IsBorrowedRetainableParameterType(type))
            {
                parts.Borrowed.Add((argument, stored, type));
            }
            else
            {
                return false;
            }
        }

        return true;
    }

    // Whether a self call's argument other than a scalar one may hold the element or a part of it.
    private bool IsElementHandedToSelfCall(TcoContext tco, Expr body, string letName, int element)
    {
        HashSet<string> names = NamesHoldingElement(body, [letName], [element], tco.ParamNames, tco.FlowPolicy);
        _ = names.Remove(letName);
        return names.Count > 0
            && CollectSelfCallPositionsMentioning(tco.SelfName, tco.ParamNames, body, names, tco.FlowPolicy)
                .Any(position => !(tco.ParamTypes.TryGetValue(position, out TypeRef? type) && CanArenaReset(Prune(type))));
    }
}
