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

    // On the path of a result the header does not announce as owned: one the mask says was handed
    // over whole is the owned result already.
    private void EmitJumpIfNormalizedResultHandedOver(string ownedLabel)
    {
        if (_normalizedResultHandOverRequest is not { } request)
        {
            return;
        }

        _normalizedResultHandOverRequest = null;
        EmitJumpIfWholeResultHandedOver(EmitHandOverMaskLoad(request.MaskCellTemp), ownedLabel);
    }
}
