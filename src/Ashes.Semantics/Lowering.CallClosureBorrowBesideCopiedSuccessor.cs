using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A closure a call built over a `let` owner of the iteration (`let made = mk(xs) in let next =
    // both(g)(made)`) borrows the owner through an environment this function never wrote, and a
    // counted copy of that closure copies the environment's words as they are: the copy borrows the
    // owner as the original did. A back edge whose successor is copied onto the counted heap
    // (`loop(i - 1)(given (k) -> next(k) + ".")`, the wrapper's normalizer copying `next`) therefore
    // still reads the owner in the next round, and released it all the same. Such a back edge keeps
    // every owner a call's closure borrowed, whatever the placement of the position the closure is
    // handed to: a leak instead of a use after free (GRC_NO_CALLCLOSUREBORROWKEPT).
    private static bool CallClosureBorrowKeptEnabled
        => LoopHandedStageClosureOwnerEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_CALLCLOSUREBORROWKEPT") is null;

    // The owners of the iteration a call's closure borrowed, at a self call handing a closure value
    // of the iteration on: true for one parked here, false for one the back edge keeps.
    private Dictionary<OwnershipInfo, bool> OwnersBorrowedByCallClosureHandedOn(TcoContext tco, List<Expr> arguments, TypeRef[] types, IReadOnlyList<OwnershipInfo> iterationOwnedDrops)
    {
        Dictionary<OwnershipInfo, bool> borrowed = new(ReferenceEqualityComparer.Instance);
        if (!CallClosureBorrowKeptEnabled || !HandsOnIterationClosureValue(tco, arguments, types))
        {
            return borrowed;
        }

        foreach (OwnershipInfo owned in iterationOwnedDrops)
        {
            if (owned.BorrowedByArenaClosure
                && _arenaClosureBorrowers.TryGetValue(owned, out List<Expr.Lambda>? borrowers)
                && borrowers is null)
            {
                borrowed[owned] = TryParkOwnerBorrowedByCallClosure(owned);
            }
        }

        return borrowed;
    }

    // Under the general contract the owner is not left to nobody: at the self call a second
    // reference goes onto a list the function releases when the loop returns, or hands to its
    // caller with a closure it returns, and the back edge releases the iteration's own reference
    // as it does any other. One list cell for each round (GRC_NO_CALLCLOSUREBORROWPARKED).
    private bool TryParkOwnerBorrowedByCallClosure(OwnershipInfo owned)
    {
        if (!GeneralRcEnabled
            || owned is not { RuntimeManaged: true, IsResource: false, IsResourceBearing: false, Type: { } type }
            || owned.FrameDepth != _lambdaDepth
            || Environment.GetEnvironmentVariable("GRC_NO_CALLCLOSUREBORROWPARKED") is not null)
        {
            return false;
        }

        string doneLabel = NewLabel("call_closure_borrow_not_counted");
        int ownerTemp = NewTemp();
        Emit(new IrInst.LoadLocal(ownerTemp, owned.Slot));
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, ownerTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, doneLabel));
        Emit(new IrInst.RcDup(NewTemp(), ownerTemp, RuntimeManaged: true));
        KeepOwnerBehindArenaValue(ownerTemp, Prune(type), ownerTemp);
        Emit(new IrInst.Label(doneLabel));
        return true;
    }

    private bool HandsOnIterationClosureValue(TcoContext tco, List<Expr> arguments, TypeRef[] types)
    {
        for (int i = 0; i < arguments.Count && i < types.Length; i++)
        {
            if (!HoldsNoArenaClosure(types[i], new HashSet<string>(StringComparer.Ordinal))
                && NamesIterationArenaClosureValue(tco, arguments[i]))
            {
                return true;
            }
        }

        return false;
    }
}
