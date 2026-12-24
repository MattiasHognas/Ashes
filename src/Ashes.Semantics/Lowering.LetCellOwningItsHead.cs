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

        return CollectBorrowedOwnersOfBranches(let.Value, valueTemp);
    }

    // What is left of the written cells of a list behind those that own their head.
    private Expr BehindCellsOwningTheirHead(Expr value, int cell)
    {
        while (value is Expr.Cons cons
            && DefinitionOf(cell) is IrInst.Alloc { RuntimeManaged: false }
            && ConstructionWordSource(cell, HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListHeadIndex)) is int head
            && (IsParkedHeadOfSuccessorLetCell(head) || DefinitionOf(head) is IrInst.CopyOutArena { RuntimeManaged: false })
            && ConstructionWordSource(cell, HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex)) is int tail)
        {
            value = cons.Tail;
            cell = tail;
        }

        return value;
    }

    // The value a slot stored once was given (the body of a `let` in a branch passes through one).
    private int ValueBehindSlots(int temp)
        => ValuesOfJoinedBranches(temp, 1) is [int stored] && stored != temp ? ValueBehindSlots(stored) : temp;

    // The value of each of `count` branches a join reads its result from, in the order they are written,
    // or none where the join's slot was stored otherwise. A match stores zero behind its last arm.
    private List<int> ValuesOfJoinedBranches(int joinTemp, int count)
    {
        while (DefinitionOf(joinTemp) is IrInst.LoadLocal join)
        {
            List<int> stored = [];
            for (int index = _inst.Count - 1; index >= 0 && stored.Count < count + 2; index--)
            {
                if (_inst[index] is IrInst.StoreLocal store && store.Slot == join.Slot)
                {
                    stored.Insert(0, store.Source);
                }
            }

            if (stored.Count == count + 1 && DefinitionOf(stored[^1]) is IrInst.LoadConstInt { Value: 0 })
            {
                stored.RemoveAt(count);
            }

            if (stored.Count == count)
            {
                return stored;
            }

            if (stored.Count != 1)
            {
                break;
            }

            joinTemp = stored[0];
        }

        return [];
    }

    // `let f = mk(i) in let b = if c then No else Bx(f) in Ok(b)`: `b` borrows what the cell of either
    // branch does. Taken for a value that borrows nothing, it was stored into the result without a
    // reference to `f`, whose let released the closure under the result (use after free,
    // GRC_NO_LETBRANCHBORROWS). A name bound inside the value that hides an owner counts as the
    // owner: the reference taken for it has a slot that releases it.
    //
    // In a loop the cells of a branch that own their head are read past as those of the value itself:
    // `valueTemp` is the temp of the value there, and -1 elsewhere. Counted as borrowers they kept the
    // value the head was matched out of for every round (`let b = match x with | _ :: h :: _ -> h :: t
    // :: st | _ -> st`), a loop copying a state somebody else holds as well at each of them
    // (GRC_NO_LETBRANCHCELLOWNSHEAD).
    private List<OwnershipInfo>? CollectBorrowedOwnersOfBranches(Expr value, int valueTemp = -1)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_LETBRANCHBORROWS") is not null)
        {
            return CollectBorrowedRuntimeOwners(valueTemp >= 0 ? BehindCellsOwningTheirHead(value, valueTemp) : value);
        }

        bool readsPastHeads = Environment.GetEnvironmentVariable("GRC_NO_LETBRANCHCELLOWNSHEAD") is null;
        List<OwnershipInfo>? owners = null;
        Stack<(Expr Value, int Temp)> pending = new([(value, valueTemp)]);
        while (pending.TryPop(out (Expr Value, int Temp) branch))
        {
            Expr expression = branch.Value;
            Expr[] branches = expression switch
            {
                Expr.If conditional => [conditional.Then, conditional.Else],
                Expr.Match match => [.. match.Cases.Select(matchCase => matchCase.Body)],
                _ => [],
            };
            if (branches.Length > 0)
            {
                List<int> temps = readsPastHeads && branch.Temp >= 0 ? ValuesOfJoinedBranches(branch.Temp, branches.Length) : [];
                for (int index = 0; index < branches.Length; index++)
                {
                    pending.Push((branches[index], temps.Count > 0 ? temps[index] : -1));
                }

                continue;
            }

            switch (expression)
            {
                case Expr.Let let:
                    pending.Push((let.Body, branch.Temp));
                    break;
                default:
                    if (branch.Temp >= 0)
                    {
                        expression = BehindCellsOwningTheirHead(expression, ValueBehindSlots(branch.Temp));
                    }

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
