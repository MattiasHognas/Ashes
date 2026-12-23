namespace Ashes.Semantics;

// A closure answers a closure it captured without handing it over: the caller gets a pointer into
// the applied closure's environment. Where the applied closure is one the function owns in a slot
// (an element of a list, an Option or a record it built and matched: `match [deep(n)] with
// | f :: _ -> f(1)`), the slot's release at the return freed the environment, and with it the
// closure the function returned. Such a result takes a reference of its own into the slot kept for
// the call's handed-over result, so it is the function's own either way: moved to the function's
// result when it is that result, released with the slot when it is not
// (GRC_NO_CLOSURERESULTOFOWNEDCLOSURE).
public sealed partial class Lowering
{
    private static bool ClosureResultOfOwnedClosureEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CLOSURERESULTOFOWNEDCLOSURE") is null;

    // Whether the call that produced this closure applied a closure read out of an owned slot of
    // the function.
    private bool AppliesClosureOfOwnedSlot(int resultTemp, TypeRef resultType)
    {
        if (!ClosureResultOfOwnedClosureEnabled
            || !GeneralRcEnabled
            || Prune(resultType) is not TypeRef.TFun
            || DefinitionOf(resultTemp) is not IrInst.CallClosure call)
        {
            return false;
        }

        HashSet<int> reached = OwnedSlotsHoldingClosure(call.ClosureTemp);
        return _generalRcOwnedSlots.Exists(owned => !owned.Predecessor && reached.Contains(owned.Slot))
            || (OwnedTupleFieldClosureEnabled
                && _ownershipScopes.Any(scope => scope.Values.Any(owner => IsPlainRuntimeManagedData(owner) && reached.Contains(owner.Slot))));
    }

    private static bool OwnedTupleFieldClosureEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CLOSURERESULTOFOWNEDTUPLEFIELD") is null;

    // The slots the applied closure is read out of, and the slots that hold a counted cell it is
    // a field of: a tuple the function built and matched (`match (deep(n), i) with | (f, _) ->
    // f(1)`) is a counted cell its scope owns, and its field is read from the cell's temp, not
    // from the slot (GRC_NO_CLOSURERESULTOFOWNEDTUPLEFIELD).
    private HashSet<int> OwnedSlotsHoldingClosure(int closureTemp)
    {
        HashSet<int> reached = LocalSlotsReachingTemp(closureTemp);
        if (!OwnedTupleFieldClosureEnabled)
        {
            return reached;
        }

        int temp = closureTemp;
        for (int depth = 0; depth < 8; depth++)
        {
            switch (DefinitionOf(temp))
            {
                case IrInst.Borrow borrow:
                    temp = borrow.SourceTemp;
                    continue;
                case IrInst.LoadLocal read when _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == read.Slot).ToList() is [IrInst.StoreLocal only]:
                    temp = only.Source;
                    continue;
                case IrInst.LoadMemOffset field when DefinitionOf(field.BasePtr) is IrInst.Alloc { RuntimeManaged: true }:
                    reached.UnionWith(_inst.OfType<IrInst.StoreLocal>().Where(store => store.Source == field.BasePtr).Select(store => store.Slot));
                    return reached;
                default:
                    return reached;
            }
        }

        return reached;
    }

    // On the path where the callee did not hand its closure result over: a counted one is retained
    // and kept in the slot a handed-over one is kept in.
    private void KeepBorrowedClosureResultOfOwnedClosure(int resultTemp, int ownedSlot)
    {
        string arenaLabel = NewLabel("closure_result_of_owned_closure_not_counted");
        EmitSkipUnlessReferenceCounted(resultTemp, arenaLabel);
        Emit(new IrInst.RcDup(NewTemp(), resultTemp, RuntimeManaged: true));
        Emit(new IrInst.StoreLocal(ownedSlot, resultTemp));
        Emit(new IrInst.Label(arenaLabel));
        NoteClosureAnswerOwnedWhenCounted(resultTemp);
    }
}
