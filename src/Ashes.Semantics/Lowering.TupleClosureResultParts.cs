namespace Ashes.Semantics;

// A generic function returning a tuple of a closure over its own owned values and a value of
// unresolved type (`let f = given (k) -> lengths(xs)(k) in (f, x)`) returned the closure as an arena
// cell borrowing the owned values, so it could release none of them, and the caller that copied
// the tuple out took references of its own beside the ones never released. A closure element whose
// function type is admitted to reference-counted data is a part of the tuple-parts protocol: a
// caller that copies the tuple out asks for it, the callee replaces an arena closure of a label
// whose copy owns every capture by its counted copy, releases the owned values behind it and hands
// the copy's reference over, and the caller releases that reference once its own copy holds one.
// A caller that does not ask gets today's arena tuple (GRC_NO_TUPLECLOSUREPARTS).
public sealed partial class Lowering
{
    private static bool TupleClosurePartsEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_TUPLECLOSUREPARTS") is null;

    private bool IsAdmittedClosureElement(TypeRef element)
        => TupleClosurePartsEnabled
            && GeneralRcEnabled
            && Prune(element) is TypeRef.TFun function
            && !ContainsUnresolvedLayoutType(function, [])
            && IsClosureDataAdmissible(function);

    // The closure parts every store of which is an arena closure of a label whose normalizer
    // copies every capture into a value the copy owns: placed on the reference-counted heap when
    // the caller asks, they reach nothing of the function's.
    private List<int> ArenaClosureParts(TypeRef.TTuple tuple, List<(IrInst.StoreMemOffset Store, int Source, bool Fresh, bool ReadOut)> partStores)
    {
        List<int> parts = [];
        foreach (IGrouping<int, (IrInst.StoreMemOffset Store, int Source, bool Fresh, bool ReadOut)> part in partStores.GroupBy(entry => entry.Store.OffsetBytes / 8))
        {
            if (IsAdmittedClosureElement(tuple.Elements[part.Key])
                && part.All(entry => !entry.Fresh
                    && ((ArenaClosureLabelOf(entry.Source) is { } label && IsEnvironmentOwnedWhenCopiedLabel(label)) || IsCopyableArenaClosureOfKnownCall(entry.Source))))
            {
                parts.Add(part.Key);
            }
        }

        return parts;
    }

    // The label of the arena closure a temp is, through borrows and locals stored once.
    private string? ArenaClosureLabelOf(int temp)
    {
        for (int depth = 0; depth < 16; depth++)
        {
            switch (DefinitionOf(temp))
            {
                case IrInst.MakeClosure { RuntimeManaged: false } closure:
                    return closure.FuncLabel;
                case IrInst.Borrow borrow:
                    temp = borrow.SourceTemp;
                    break;
                case IrInst.LoadLocal load:
                    List<int> sources = [.. _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == load.Slot).Select(store => store.Source)];
                    if (sources.Count != 1)
                    {
                        return null;
                    }

                    temp = sources[0];
                    break;
                default:
                    return null;
            }
        }

        return null;
    }

    // The let owners an escaping arena closure borrowed, kept for the rest of the program, by the
    // function body they belong to.
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<List<IrInst>, List<OwnershipInfo>> _escapingArenaClosureKeptOwners = new();

    private void NoteEscapingArenaClosureKeptOwner(OwnershipInfo owner)
    {
        if (TupleClosurePartsEnabled)
        {
            _escapingArenaClosureKeptOwners.GetOrCreateValue(_inst).Add(owner);
        }
    }

    // On the hand-over path the arena closure parts are replaced by counted copies, and a kept owner
    // a copied closure captured, which nothing else of the result reaches, is held by the copy's own
    // reference, so the function's is released. The closures are looked up before the copies are
    // stored: a result that is the cell itself then holds a second store of each part.
    private void HandOverCopiedParts(int resultTemp, List<int>? cells, TypeRef.TTuple tuple, List<int> normalizedParts, HashSet<int> reachedSlots)
    {
        List<int>? closureSources = CopiedClosurePartSources(cells, tuple, normalizedParts);
        EmitReferenceCountedPartsOfArenaResult(resultTemp, tuple, normalizedParts);
        if (closureSources is not null)
        {
            ReleaseOwnersKeptByCopiedClosureParts(closureSources, reachedSlots);
        }
    }

    // Only for a result that is one cell whose closure part is stored once: the closure, and the let
    // it captures, were then made on the path reaching the return.
    private List<int>? CopiedClosurePartSources(List<int>? cells, TypeRef.TTuple tuple, List<int> normalizedParts)
    {
        if (cells is not [int cell])
        {
            return null;
        }

        List<int> closureSources = [];
        foreach (int part in normalizedParts.Where(part => IsAdmittedClosureElement(tuple.Elements[part])))
        {
            List<IrInst.StoreMemOffset> stores = [.. _inst.OfType<IrInst.StoreMemOffset>().Where(store => store.BasePtr == cell && store.OffsetBytes == part * 8)];
            if (stores.Count != 1)
            {
                return null;
            }

            closureSources.Add(stores[0].Source);
        }

        return closureSources;
    }

    private void ReleaseOwnersKeptByCopiedClosureParts(List<int> closureSources, HashSet<int> reachedSlots)
    {
        if (!_escapingArenaClosureKeptOwners.TryGetValue(_inst, out List<OwnershipInfo>? owners))
        {
            return;
        }

        HashSet<int> captured = LocalSlotsReachingTemps(closureSources);
        foreach (OwnershipInfo owner in owners.Where(owner => owner.Type is { } type && captured.Contains(owner.Slot) && !reachedSlots.Contains(owner.Slot) && !ContainsUnresolvedLayoutType(type, [])))
        {
            int valueTemp = NewTemp();
            Emit(new IrInst.LoadLocal(valueTemp, owner.Slot));
            string skipLabel = NewLabel("tuple_closure_part_owner_absent");
            EmitSkipUnlessReferenceCounted(valueTemp, skipLabel);
            EmitRuntimeManagedChildDrop(valueTemp, owner.Type!);
            Emit(new IrInst.Label(skipLabel));
        }
    }

    // The request of a call whose concrete tuple result is copied out and whose requested parts are
    // all closure elements: kept for the copy, which releases what the callee handed over.
    private TupleResultPartsRequest? _closurePartsCopyRequest;

    private TupleResultPartsRequest? TakeClosurePartsCopyRequest(int resultTemp, TypeRef resultType)
        => AsksForClosureParts(resultTemp, resultType) ? TakeTupleResultPartsRequest(resultTemp, withdraw: false) : null;

    private bool AsksForClosureParts(int resultTemp, TypeRef resultType)
        => TupleClosurePartsEnabled
            && Prune(resultType) is TypeRef.TTuple tuple
            && !ContainsUnresolvedLayoutType(tuple, [])
            && _inst.Exists(instruction => instruction is IrInst.CallClosure call && call.Target == resultTemp && _tupleResultPartsRequests.TryGetValue(call, out TupleResultPartsRequest? pending)
                && IsClosurePartsRequest(pending.Parts, tuple));

    // A kept request no copy took: the callee keeps its references, as for any withdrawn request.
    private void WithdrawUnusedClosurePartsCopyRequest()
    {
        if (_closurePartsCopyRequest is not { } request)
        {
            return;
        }

        _closurePartsCopyRequest = null;
        int index = _inst.FindLastIndex(instruction => instruction is IrInst.LoadConstInt constant && constant.Target == request.ConstantTemp);
        if (index >= 0)
        {
            _inst[index] = ((IrInst.LoadConstInt)_inst[index]) with { Value = 0 };
        }
    }

    // The copy of an arena result taking the kept request: the handed-over parts are read before it
    // and released after it.
    private int CopyReleasingHandedOverClosureParts(int sourceTemp, TypeRef resultType, Func<int> copy)
    {
        TupleResultPartsRequest? request = _closurePartsCopyRequest;
        _closurePartsCopyRequest = null;
        (int MaskTemp, int[] PartTemps) loaded = LoadHandedOverTupleParts(sourceTemp, request);
        int copiedTemp = copy();
        ReleaseHandedOverTupleParts(resultType, request, loaded);
        return copiedTemp;
    }
}
