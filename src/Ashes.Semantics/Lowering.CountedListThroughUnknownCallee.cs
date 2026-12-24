namespace Ashes.Semantics;

// A generic function returning what a closure parameter's call made (`let through f n acc =
// f(n)(acc)`) hands its caller's word to that call and returns its result as it is. Its caller knows
// the function but not the closure: nothing told it that a list came back counted, so it took the
// list for an arena value and never released it. A tuple's parts are asked for through such a
// function already; a list of values a counted list can hold is asked for whole in the same way. The
// closure's function says in the mask that it handed over a counted list of its own, and the caller
// takes that as it is; one that leaves the mask clear has its result copied, down to the first
// counted cell (GRC_NO_COUNTEDLISTTHROUGHUNKNOWN).
public sealed partial class Lowering
{
    private static bool CountedListThroughUnknownEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_COUNTEDLISTTHROUGHUNKNOWN") is null;

    private int[]? CountedListThroughUnknownStageRequest(string label, TypeRef resultType)
        => UnknownStageOwnerEnabled
            && _unknownStageFunctionLabels.Contains(label)
            && TupleResultPartsSignalEnabled
            && IsCountedListHandOverType(resultType)
                ? []
                : ClosureListThroughUnknownStageRequest(label, resultType);

    // A list of closures likewise (`let answered run = let a = run(1)(4)([]) in a`): the closure's
    // function answers the request a call that applies it itself makes, and `answered` hands that
    // request on with its caller's word. Its caller offered a list of owners alone, which a function
    // returning a counted list pushes nothing onto for a caller that knows the type
    // (GRC_NO_CLOSURELISTTHROUGHUNKNOWN).
    private int[]? ClosureListThroughUnknownStageRequest(string label, TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_CLOSURELISTTHROUGHUNKNOWN") is null
            && UnknownStageOwnerEnabled
            && _unknownStageFunctionLabels.Contains(label)
                ? UnknownCalleeClosureListRequest(resultType)
                : null;

    // The function body whose return answered such a request.
    private List<IrInst>? _answeredCountedListBody;

    private void NoteAnsweredCountedListRequest(TypeRef resultType)
    {
        if (IsCountedListHandOverType(resultType))
        {
            _answeredCountedListBody = _inst;
        }
    }

    // A caller taking a result as an arena value and collecting owners is given the owner of a counted
    // list of closures, which has no arena copy. Any other list is copied into the arena for it and
    // released right away: given to the caller as an owner too, it would be released twice.
    private bool ReleasesResultBehindArenaCopy(TypeRef resultType)
        => IsCountedListHandOverType(resultType) && CanNormalizeRuntimeManagedResultIntoArena(resultType);

    // A generic function hands its own arena request on beside its caller's request, since a tuple's
    // parts are handed over on an arena result. A counted list handed over whole stays counted: the
    // caller releases what the mask names, and copied into the arena behind the answer, it would
    // release an arena list.
    private int WithoutAnsweredCountedListRequest(int requestedTemp, int ownershipWordTemp)
    {
        if (!ReferenceEquals(_answeredCountedListBody, _inst))
        {
            return requestedTemp;
        }

        int bitTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(bitTemp, TupleResultPartsRequestBit));
        int partsTemp = NewTemp();
        Emit(new IrInst.AndInt(partsTemp, ownershipWordTemp, bitTemp));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int unaskedTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(unaskedTemp, partsTemp, zeroTemp));
        int arenaTemp = NewTemp();
        Emit(new IrInst.AndInt(arenaTemp, requestedTemp, unaskedTemp));
        return arenaTemp;
    }

    private bool IsCountedListHandOverType(TypeRef type)
        => CountedListThroughUnknownEnabled
            && GeneralRcEnabled
            && WholeResultHandOverEnabled
            && TupleResultPartsEnabled
            && !_inCoroutineBody
            && Prune(type) is TypeRef.TList list
            && Prune(list.Element) is not TypeRef.TFun
            && !CanArenaReset(Prune(list.Element))
            && !ContainsUnresolvedLayoutType(list, [])
            && GetCallCopyOutKind(list, out _, out _) == CopyOutKind.None
            && !IsGeneralRcValueType(list)
            && CanEmitRuntimeManagedListElementDeepCopy(list.Element);
}
