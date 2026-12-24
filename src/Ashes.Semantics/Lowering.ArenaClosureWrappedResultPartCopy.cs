using Ashes.Frontend;

namespace Ashes.Semantics;

// A function matching a call's result that it asked to be handed over (the result cell kept in an
// owned slot of the wrapped-result hand-over) and building its own arena result from the parts
// stored them bare: `Ok(jobs) -> Ok(given (start) -> sumJobs(jobs)(start))` in an arena closure's
// environment, `Error(message) -> Error(message)` in an arena cell. Its result could then reach the
// slot, so it withdrew its request at the return and the callee's fresh list was left to an owned
// slot nothing released. The arena closure and the arena cell now store an arena copy of such a
// part, demoted through a slot as an arena aggregate's element is: what they hold is either that
// copy or a value outside the reference-counted heap, the result no longer reaches the slot, and
// the slot is released behind the result (GRC_NO_ARENAHOLDERREQUESTEDPARTCOPY).
public sealed partial class Lowering
{
    private static bool ArenaHolderRequestedPartCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ARENAHOLDERREQUESTEDPARTCOPY") is null;

    // The arena copy an arena closure stores for a loop's closure parameter it hands on
    // (Lowering.ArenaSuccessorClosureParameterCopy.cs) or for a part of a requested call result.
    private bool TryCopyArenaParameterOrResultPartCapture(Expr.Lambda lambda, string capture, int captureTemp, LoweredValueRequest request, out int copyTemp)
        => TryCopyArenaSuccessorClosureParameterCapture(lambda, capture, captureTemp, request, out copyTemp)
            || TryCopyArenaSuccessorLetClosureCapture(lambda, capture, captureTemp, request, out copyTemp)
            || TryCopyRequestedPartCapture(capture, captureTemp, request, out copyTemp)
            || TryCopyArenaElementViewCapture(lambda, capture, captureTemp, request, out copyTemp);

    private bool TryCopyRequestedPartCapture(string capture, int captureTemp, LoweredValueRequest request, out int copyTemp)
    {
        copyTemp = captureTemp;
        if (request.EmitsRuntime(LoweredValueRuntimeRepresentation.Closure)
            || LookupOwnedValue(capture) is not null and not { RuntimeManaged: false, IsResource: false, IsResourceBearing: false }
            || Lookup(capture) is not { Type: var captureType }
            || RequestedPartCopyType(captureTemp, captureType) is not { } type)
        {
            return false;
        }

        copyTemp = EmitRequestedPartArenaCopy(captureTemp, type);
        return true;
    }

    // An arena cell's fields that are parts of a requested call result take arena copies.
    private void CopyRequestedResultPartsIntoArenaCell(List<int> argTemps, List<TypeRef> argTypes, bool countedOrStackCell)
    {
        if (countedOrStackCell)
        {
            return;
        }

        for (int index = 0; index < argTemps.Count && index < argTypes.Count; index++)
        {
            if (RequestedPartCopyType(argTemps[index], argTypes[index]) is { } type)
            {
                argTemps[index] = EmitRequestedPartArenaCopy(argTemps[index], type);
            }
        }
    }

    // The type of a value read out of a requested call result that an arena holder may store an
    // arena copy of: resolved, holding no reference its type does not show, copied completely.
    private TypeRef? RequestedPartCopyType(int temp, TypeRef valueType)
    {
        TypeRef type = Prune(valueType);
        return ArenaHolderRequestedPartCopyEnabled
            && GeneralRcEnabled
            && !_inCoroutineBody
            && type is TypeRef.TStr or TypeRef.TList or TypeRef.TNamedType or TypeRef.TTuple
            && _wrappedOwnFieldSlotRequests.TryGetValue(_inst, out Dictionary<int, TupleResultPartsRequest>? requests)
            && !ContainsUnresolvedLayoutType(type, [])
            && !HasFreeTypeVariables(type)
            && !MayHoldHiddenReference(type, new HashSet<string>(StringComparer.Ordinal))
            && EmitDeepCopyIsComplete(type)
            && IsPartOfRequestedResultSlot(temp, requests, 0)
                ? type
                : null;
    }

    private int EmitRequestedPartArenaCopy(int temp, TypeRef type)
    {
        int start = _inst.Count;
        int copyTemp = EmitArenaCopyOfReferenceCounted(temp, type, releasesSource: false);
        NoteCopierCallsResultIndependent(start, temp);
        return copyTemp;
    }

    // Whether the value was read out of the result a requested slot holds: through borrows, slot
    // loads whose every store is such a read, and fields of the cell.
    private bool IsPartOfRequestedResultSlot(int temp, Dictionary<int, TupleResultPartsRequest> requests, int depth)
    {
        if (depth > 8)
        {
            return false;
        }

        switch (DefinitionOf(temp))
        {
            case IrInst.Borrow borrow:
                return IsPartOfRequestedResultSlot(borrow.SourceTemp, requests, depth + 1);
            case IrInst.GetAdtField field:
                return IsRequestedResultSlotValue(field.Ptr, requests)
                    || IsPartOfRequestedResultSlot(field.Ptr, requests, depth + 1);
            case IrInst.LoadLocal load:
                List<IrInst.StoreLocal> stores = [.. _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == load.Slot)];
                return stores.Count > 0
                    && stores.TrueForAll(store => IsPartOfRequestedResultSlot(store.Source, requests, depth + 1));
            default:
                return false;
        }
    }

    // Whether the value is stored into a slot a wrapped-result request filled.
    private bool IsRequestedResultSlotValue(int temp, Dictionary<int, TupleResultPartsRequest> requests)
        => _inst.Exists(instruction => instruction is IrInst.StoreLocal store
            && store.Source == temp
            && requests.ContainsKey(store.Slot));
}
