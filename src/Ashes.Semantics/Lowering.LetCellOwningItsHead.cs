using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A let-bound arena cell whose head is a reference of the cell's own (`| h :: _ -> let b = h ::
    // st in if c then loop(i + 1)(n)(b) else loop(i + 1)(n)(st)`: the head matched out of the round's
    // counted value is parked for the hand-over, or copied into the arena) borrows nothing from the
    // value the head was matched out of. Counted as a borrower of it, the binding made the tail self
    // call keep a reference to that whole value in a slot with a predecessor, which a successor
    // holding earlier rounds never released: one value a round handed on was lost. The owners such
    // a binding borrows are those of its tail (GRC_NO_LETCELLOWNSHEAD).
    private List<OwnershipInfo>? CollectBorrowedRuntimeOwnersOfLetValue(Expr.Let let, int valueTemp)
    {
        if (GeneralRcEnabled && _tcoCtx is null)
        {
            return CollectBorrowedOwnersOfBranches(let.Value);
        }

        if (Environment.GetEnvironmentVariable("GRC_NO_LETCELLOWNSHEAD") is not null || !GeneralRcEnabled)
        {
            return CollectBorrowedRuntimeOwners(let.Value);
        }

        Expr value = let.Value;
        int cell = valueTemp;
        while (value is Expr.Cons cons
            && DefinitionOf(cell) is IrInst.Alloc { RuntimeManaged: false }
            && ConstructionWordSource(cell, HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListHeadIndex)) is int head
            && (IsParkedHeadOfSuccessorLetCell(head) || DefinitionOf(head) is IrInst.CopyOutArena { RuntimeManaged: false })
            && ConstructionWordSource(cell, HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex)) is int tail)
        {
            value = cons.Tail;
            cell = tail;
        }

        return CollectBorrowedOwnersOfBranches(value);
    }

    // `let f = mk(i) in let b = if c then No else Bx(f) in Ok(b)`: `b` borrows what the cell of either
    // branch does. Taken for a value that borrows nothing, it was stored into the result without a
    // reference to `f`, whose let released the closure under the result (use after free,
    // GRC_NO_LETBRANCHBORROWS). A name bound inside the value that hides an owner counts as the
    // owner: the reference taken for it has a slot that releases it.
    private List<OwnershipInfo>? CollectBorrowedOwnersOfBranches(Expr value)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_LETBRANCHBORROWS") is not null)
        {
            return CollectBorrowedRuntimeOwners(value);
        }

        List<OwnershipInfo>? owners = null;
        Stack<Expr> pending = new([value]);
        while (pending.TryPop(out Expr? expression))
        {
            switch (expression)
            {
                case Expr.If conditional:
                    pending.Push(conditional.Then);
                    pending.Push(conditional.Else);
                    break;
                case Expr.Match match:
                    foreach (MatchCase matchCase in match.Cases)
                    {
                        pending.Push(matchCase.Body);
                    }

                    break;
                case Expr.Let let:
                    pending.Push(let.Body);
                    break;
                default:
                    foreach (OwnershipInfo owner in CollectBorrowedRuntimeOwners(expression) ?? [])
                    {
                        if (owners?.Contains(owner) != true)
                        {
                            (owners ??= []).Add(owner);
                        }
                    }

                    break;
            }
        }

        return owners;
    }
}
