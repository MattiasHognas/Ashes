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
        if (Environment.GetEnvironmentVariable("GRC_NO_JOINEDTUPLESUCCESSORELEMENT") is not null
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
                foreach (TypeRef part in TuplePartsApart(type))
                {
                    if (SuccessorLetCellsOwnTheirChildren(stored, part, loop))
                    {
                        int elementTemp = NewTemp();
                        Emit(new IrInst.LoadMemOffset(elementTemp, sourceTemp, index * 8));
                        _releasedElementRead = (elementTemp, [stored]);
                        EmitSuccessorLetCellRelease(elementTemp, Prune(part), loop, [], flagTemp: null);
                        _releasedElementRead = null;
                    }
                }
            }
        }
    }

    // The read of the element being released, and the values its holders store there: the cells it may
    // be are found from the stored values.
    private (int Element, List<int> Stored)? _releasedElementRead;

    private List<int> StoredValuesOfReleasedElement(int temp)
        => _releasedElementRead is { } read && read.Element == temp ? read.Stored : [temp];

    // Follows the value back through the slots of the joins and lets it left, each read once, to
    // arena cells each stored once. A let's cell with a release of its own is not one of them.
    private bool ReachedOnlyByCellsOfOneHolder(int valueTemp, TcoContext loop)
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
                    && !(_successorLetCellsByLoop.TryGetValue(loop, out List<SuccessorLetCell>? cells) && cells.Exists(cell => cell.Slot == load.Slot)):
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
