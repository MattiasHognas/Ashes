using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// An element of a tuple successor that a match, an if or a let answers with a cell of its own
/// (<c>loop(i + 1)(((match st with | (s, js) -> (s, [s])), given (j) -> show(st)))</c>). The arm's
/// cell took a reference to the text it stores, for the scope of the match it leaves. The copy of the
/// successor holds references of its own, and released the ones of cells written straight into the
/// tuple only, so the text was left behind on every round. Where every value reaching the element is an
/// arena cell this function built, on its way read by nothing else, each part the cells own
/// is released behind the copy (<c>GRC_NO_JOINEDTUPLESUCCESSORELEMENT</c>).
/// </summary>
public sealed partial class Lowering
{
    private void ReleaseJoinedElementsOfCopiedTuple(int sourceTemp, TypeRef.TTuple tuple, Expr.TupleLit literal)
    {
        if (!RuleSwitches.JOINEDTUPLESUCCESSORELEMENT
            || !CanTestRepresentation
            || _resolvingBackEdgeLoop is not { } loop)
        {
            return;
        }

        for (int index = 0; index < tuple.Elements.Count; index++)
        {
            TypeRef type = Prune(tuple.Elements[index]);
            if (literal.Elements[index] is Expr.Match or Expr.If or Expr.Let
                && IsSuccessorLetCellType(type)
                && ConstructionWordSource(sourceTemp, index * 8) is int stored
                && ReachedOnlyByCellsOfOneHolder(stored, loop))
            {
                ReleaseCellsStoredAsElement(sourceTemp, index, type, [stored], loop);
            }
        }
    }

    private void ReleaseCellsStoredAsElement(int sourceTemp, int index, TypeRef type, List<int> stored, TcoContext loop)
    {
        foreach (TypeRef part in TuplePartsApart(type))
        {
            int elementTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(elementTemp, sourceTemp, index * 8));
            _releasedElementRead = (elementTemp, stored);
            ReleaseOwnedPartsOfCell(elementTemp, elementTemp, part, loop, []);
            _releasedElementRead = null;
        }
    }

    // The same for a pair that a `let` or an arm of the successor answers (`loop(i + 1)(let p = match q
    // with | (s, js) -> (s, tx(i) :: js) in (p, given (j) -> show(q)))`): the pair's own elements are
    // released as those of a named tuple are, a pair in it kept what it took. Every tuple the
    // successor may be is found first, and what each stores there. A cell of a `let` this very back
    // edge releases is left to it (GRC_NO_ANSWEREDTUPLESUCCESSORELEMENT).
    private void ReleaseCellsInAnsweredTuple(int sourceTemp, TypeRef.TTuple tuple)
    {
        if (!RuleSwitches.ANSWEREDTUPLESUCCESSORELEMENT
            || !CanTestRepresentation
            || _resolvingBackEdgeLoop is not { } loop
            || !tuple.Elements.Any(IsTupleOfReleasableParts)
            || !ReachedOnlyByCellsOfOneHolder(sourceTemp, loop, OtherEdgesLetCell)
            || !TryCollectSuccessorCells(sourceTemp, [.. loop.ParamSlots], out List<int> tuples))
        {
            return;
        }

        string doneLabel = NewLabel("rc_answered_tuple_kept");
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, sourceTemp));
        string arenaLabel = NewLabel("rc_answered_tuple_in_arena");
        Emit(new IrInst.JumpIfFalse(countedTemp, arenaLabel));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(arenaLabel));
        for (int index = 0; index < tuple.Elements.Count; index++)
        {
            int offset = index * 8;
            List<int> stored = [.. tuples.Select(cell => ConstructionWordSource(cell, offset)).OfType<int>()];
            if (!IsTupleOfReleasableParts(tuple.Elements[index]) || stored.Count != tuples.Count)
            {
                continue;
            }

            List<int> references = stored.FindAll(value => !ReachedOnlyByCellsOfOneHolder(value, loop, OtherEdgesLetCell));
            if (!references.TrueForAll(value => IsDefinedByRealizedRetain(value) && !IsHeldByOwnedSlot(value, loop)))
            {
                continue;
            }

            if (references.Count < stored.Count)
            {
                ReleaseCellsStoredAsElement(sourceTemp, index, Prune(tuple.Elements[index]), [.. stored.Except(references)], loop);
            }

            if (references.Count > 0)
            {
                ReleaseCountedPairStoredAsElement(sourceTemp, index, Prune(tuple.Elements[index]));
            }
        }

        Emit(new IrInst.Label(doneLabel));
    }

    // An arm that stores the state's own pair (`if c then (q, f) else ((tx(i), []), f)`) took a
    // reference to it, which is released where the element is the counted pair.
    private void ReleaseCountedPairStoredAsElement(int sourceTemp, int index, TypeRef type)
    {
        int elementTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(elementTemp, sourceTemp, index * 8));
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, elementTemp));
        string skipLabel = NewLabel("rc_answered_pair_in_arena");
        Emit(new IrInst.JumpIfFalse(countedTemp, skipLabel));
        EmitRuntimeManagedTcoSourceChildDrop(elementTemp, type);
        Emit(new IrInst.Label(skipLabel));
    }

    private bool IsTupleOfReleasableParts(TypeRef type)
        => Prune(type) is TypeRef.TTuple && IsSuccessorLetTupleType(type);

    // The `let`s whose cells the back edge being emitted releases itself.
    private SuccessorLetCell[] _letCellsOfBackEdge = [];

    // The successor cells whose dying tuple elements the back edge's copy already released, so the
    // let-cell release of the same back edge does not release them a second time.
    private readonly HashSet<int> _tupleSuccessorElementsReleasedByCopy = new();

    private bool OtherEdgesLetCell(SuccessorLetCell cell)
        => !_letCellsOfBackEdge.Contains(cell);

    // The read of the element being released, and the values its holders store there: the cells it may
    // be are found from the stored values.
    private (int Element, List<int> Stored)? _releasedElementRead;

    private List<int> StoredValuesOfReleasedElement(int temp)
        => _releasedElementRead is { } read && read.Element == temp ? read.Stored : [temp];

    // Follows the value back through the slots of the joins and lets it left, each read once, to
    // arena cells each stored once. A let's cell with a release of its own is not one of them, unless
    // the caller passes it.
    private bool ReachedOnlyByCellsOfOneHolder(int valueTemp, TcoContext loop, Func<SuccessorLetCell, bool>? passes = null)
    {
        HashSet<int> visited = [];
        Stack<int> pending = new([valueTemp]);
        while (pending.TryPop(out int temp))
        {
            if (!visited.Add(temp))
            {
                continue;
            }

            switch (DefinitionOf(temp))
            {
                case IrInst.Borrow borrow:
                    pending.Push(borrow.SourceTemp);
                    break;
                // The reference an element demoted to the arena takes where its value is counted.
                case IrInst.RcDup duplicate:
                    pending.Push(duplicate.SourceTemp);
                    break;
                case IrInst.LoadLocal load when !loop.ParamSlots.Contains(load.Slot)
                    && CountSlotReadsBesidesOwnerDrop(load.Slot) == 1
                    && !(_successorLetCellsByLoop.TryGetValue(loop, out List<SuccessorLetCell>? cells) && cells.Exists(cell => cell.Slot == load.Slot && passes?.Invoke(cell) != true)):
                    foreach (IrInst.StoreLocal store in _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == load.Slot))
                    {
                        pending.Push(store.Source);
                    }

                    break;
                case IrInst.LoadConstInt { Value: 0 }:
                    break;
                default:
                    if (!IsArenaCell(temp) || !IsCellOfOneHolder(temp))
                    {
                        return false;
                    }

                    break;
            }
        }

        return true;
    }
}
