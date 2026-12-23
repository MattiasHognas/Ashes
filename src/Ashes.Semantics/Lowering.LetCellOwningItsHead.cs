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
        if (Environment.GetEnvironmentVariable("GRC_NO_LETCELLOWNSHEAD") is not null
            || !GeneralRcEnabled
            || _tcoCtx is null)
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

        return CollectBorrowedRuntimeOwners(value);
    }
}
