namespace Ashes.Semantics;

/// <summary>
/// A call whose result is owned on every path (<see cref="LowerCallConditionalNormalizeResult"/>: a
/// counted result the closure header announces is taken as it is, any other is copied onto the
/// reference-counted heap) and that also asked for the result's hand-over
/// (<c>show(pick(0)(r)(n))</c>, whose callee returns its own argument on one branch and forwards
/// the request to a call on the other). A callee answering in the mask returns a cell the caller
/// now owns although the header announces nothing. The copy was made all the same, the slot for
/// handed-over results kept the copy the consumer owned already, so the copy was released twice and
/// the cell handed over by nobody. The handed-over cell is taken as the owned result instead of
/// being copied, and no slot keeps it a second time (<c>GRC_NO_NORMALIZEDRESULTHANDOVER</c>).
/// </summary>
public sealed partial class Lowering
{
    private static bool NormalizedResultHandOverEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_NORMALIZEDRESULTHANDOVER") is null;

    // The hand-over request of the call result being normalized, until the normalization takes it.
    private TupleResultPartsRequest? _normalizedResultHandOverRequest;

    // Returns the request it was given.
    private TupleResultPartsRequest? OfferHandOverRequestToNormalization(TupleResultPartsRequest? request)
    {
        _normalizedResultHandOverRequest = NormalizedResultHandOverEnabled
            && request is not null
            && !ReferenceEquals(request.Parts, ProvisionalWrappedOwnFieldParts)
            ? request
            : null;
        return request;
    }

    // The request a slot is still to be filled by: none when the normalization answered it.
    private TupleResultPartsRequest? RequestLeftByNormalization(TupleResultPartsRequest? request)
    {
        bool answered = NormalizedResultHandOverEnabled
            && request is not null
            && !ReferenceEquals(request.Parts, ProvisionalWrappedOwnFieldParts)
            && _normalizedResultHandOverRequest is null;
        _normalizedResultHandOverRequest = null;
        return answered ? null : request;
    }

    private static bool StaticOwnedResultUnkeptEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_STATICOWNEDRESULTUNKEPT") is null;

    // The same for a closure result (`chain(n)(mk(1))`, `mk` returning a counted copy it reports as
    // handed over): the call's consumer releases the closure it owns, and a slot holding it released
    // it a second time. A result owned only on some paths keeps its slot, left empty on those the
    // header announces (EmitSkipIfAdoptedByHeader). The request stands, since its cell also asks for
    // the owners behind the closure; only the slot is left out (GRC_NO_STATICOWNEDCLOSUREUNKEPT).
    private static bool StaticOwnedClosureUnkeptEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_STATICOWNEDCLOSUREUNKEPT") is null;

    // A callee known by name to return a closure of its own is asked by its contract when it hands
    // owners on. Asked without one it has none to answer with, so that request is taken back: a
    // function returning the closure as it is (`let strcap xs = strcap2("ab")(xs)`) then tells its
    // own caller of it, as behind a call that asked nothing. The answer to a request that stands went
    // to this function alone, and the caller was not told (GRC_NO_UNANSWEREDOWNERSREQUEST). So is a
    // request whose cell has no word for owners: a group member's wrapper asks the group's loop with
    // one (GRC_NO_UNANSWEREDCLOSUREREQUEST).
    private void WithdrawUnansweredOwnersRequest(int resultTemp, TupleResultPartsRequest request)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_UNANSWEREDOWNERSREQUEST") is not null
            || (_keptOwnerRequest is { } owners
                ? !ReferenceEquals(owners.Contract, ErasedKeptOwnerContract)
                : Environment.GetEnvironmentVariable("GRC_NO_UNANSWEREDCLOSUREREQUEST") is not null))
        {
            return;
        }

        _keptOwnerRequest = null;
        ZeroWrappedOwnFieldRequest(request);
        if (SoleCallThroughLocals(resultTemp) is { } call)
        {
            _ = _callsAskingNothing.Add(call);
        }
    }

    // The calls whose own request was taken back.
    private readonly HashSet<IrInst> _callsAskingNothing = new(ReferenceEqualityComparer.Instance);

    // The same for a constructor the callee answers for (AnswersForOwnedCell), as in
    // `raw |> (given (image) -> n |> appendTail(image) |> Ok)`: the lambda's result is owned on every
    // path, and the function returning it released the cell out of the slot and handed it to its own
    // caller as well (GRC_NO_STATICOWNEDCELLUNKEPT).
    private static bool StaticOwnedCellUnkeptEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_STATICOWNEDCELLUNKEPT") is null;

    // The request a slot is still to be filled by when the caller knows the callee returns its
    // result owned: none, for the one reference the callee hands over is the one the caller owns
    // already (`let own n = viaCapture(n)`, which forwards the request, in `let x = own(i) in ..`).
    // Kept in a slot as well, it was released by the let and by the slot
    // (GRC_NO_STATICOWNEDRESULTUNKEPT). The request is withdrawn from the call, not only left
    // unread: a function returning the call's result as it is passes its own caller's request on
    // in its place, and one left standing would join two mask addresses into one no cell has.
    private TupleResultPartsRequest? RequestLeftByStaticOwner(int resultTemp, TupleResultPartsRequest? request, TypeRef resultType, bool runtimeManagedResult)
    {
        if (request is not null && StaticOwnedClosureUnkeptEnabled && runtimeManagedResult && Prune(resultType) is TypeRef.TFun)
        {
            WithdrawUnansweredOwnersRequest(resultTemp, request);
            return null;
        }

        if (request is null || !StaticOwnedResultUnkeptEnabled || !runtimeManagedResult
            || !(RequestsClosureHolderResult(resultType)
                || (StaticOwnedCellUnkeptEnabled && TakesWrappedOwnFieldResult(resultType))
                || ReferenceEquals(request.Parts, FreshClosureTupleParts)))
        {
            return request;
        }

        ZeroWrappedOwnFieldRequest(request);
        if (SoleCallThroughLocals(resultTemp) is { } call)
        {
            _withdrawnTupleResultPartsRequests[call] = request;
        }

        return null;
    }

    private static bool HandedOverArgumentResultReleaseEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_HANDEDOVERARGUMENTRESULTRELEASE") is null;

    // An argument that is the normalized result itself keeps the reference it was passed with, so
    // it is not released behind the call. That holds only for a result the header announces and the
    // mask does not: a cell handed over whole carries a reference of its own beside the argument's,
    // even when it is that argument (a parameter returned on one arm of a join whose other arm owns
    // its cell), and a copy is never the argument. The value arguments are compared with is held in
    // a slot, cleared in both cases (GRC_NO_HANDEDOVERARGUMENTRESULTRELEASE); -1 when the result
    // itself is compared.
    private int SaveResultComparedWithArguments(int resultTemp)
    {
        if (!HandedOverArgumentResultReleaseEnabled || _normalizedResultHandOverRequest is not { } request)
        {
            return -1;
        }

        int comparedSlot = NewLocal();
        int noneTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(noneTemp, 0));
        Emit(new IrInst.StoreLocal(comparedSlot, noneTemp));
        string handedLabel = NewLabel("normalized_result_owns_reference");
        EmitJumpIfWholeResultHandedOver(EmitHandOverMaskLoad(request.MaskCellTemp), handedLabel);
        Emit(new IrInst.StoreLocal(comparedSlot, resultTemp));
        Emit(new IrInst.Label(handedLabel));
        return comparedSlot;
    }

    // The value the arguments of the last normalized call are compared with.
    private int _normalizedResultComparedWithArguments = -1;

    private void NoteResultComparedWithArguments(int comparedSlot, int resultTemp)
    {
        _normalizedResultComparedWithArguments = resultTemp;
        if (comparedSlot >= 0)
        {
            _normalizedResultComparedWithArguments = NewTemp();
            Emit(new IrInst.LoadLocal(_normalizedResultComparedWithArguments, comparedSlot));
        }
    }

    // On the path of a result the header does not announce as owned: one the mask says was handed
    // over whole is the owned result already.
    // Returns the request it read the mask of.
    private TupleResultPartsRequest? EmitJumpIfNormalizedResultHandedOver(string ownedLabel, int comparedSlot)
    {
        if (_normalizedResultHandOverRequest is not { } request)
        {
            return null;
        }

        _normalizedResultHandOverRequest = null;
        if (comparedSlot >= 0)
        {
            int noneTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(noneTemp, 0));
            Emit(new IrInst.StoreLocal(comparedSlot, noneTemp));
        }

        EmitJumpIfWholeResultHandedOver(EmitHandOverMaskLoad(request.MaskCellTemp), ownedLabel);
        return request;
    }

    // The callee may answer with parts of its tuple instead of the whole (`let mk i x = .. (f, x)`,
    // generic in `x`, hands the counted copy of `f` over beside a value it does not know). The copy
    // takes a reference to each part of its own, so the one handed over is released behind it: a
    // function generic as well (`let forward x = mk(2)(x)`) asked, copied the tuple, and left the
    // closure with everything it captures behind at every call. Only the closures are released, and
    // only those the mask names (GRC_NO_NORMALIZEDRESULTPARTS).
    private TupleResultPartsRequest? HandedOverPartsBehindNormalization(TupleResultPartsRequest? request, TypeRef resultType)
    {
        if (request is null
            || Environment.GetEnvironmentVariable("GRC_NO_NORMALIZEDRESULTPARTS") is not null
            || Prune(resultType) is not TypeRef.TTuple tuple)
        {
            return null;
        }

        int[] parts = [.. Enumerable.Range(0, tuple.Elements.Count).Where(index => Prune(tuple.Elements[index]) is TypeRef.TFun)];
        return parts.Length == 0 ? null : request with { Parts = parts };
    }
}
