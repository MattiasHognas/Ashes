namespace Ashes.Semantics;

/// <summary>
/// A function whose result of a type with a function field is, on one branch, a call's result
/// returned as it is (<c>if even then viaField(n) else Name(..)</c>) forwarded nothing: only a
/// result that is one call's on every path was forwarded. The call then went unasked, its callee
/// left the cell it owned unreleased, and this function's caller, which asked, was answered by
/// nobody. Each call whose result reaches the returned value only through the join is handed this
/// function's own caller's request and mask address, so the callee answers that caller on the
/// path that runs it; on any other path the mask stays clear and the caller takes the value as
/// the arena value it is (<c>GRC_NO_JOINEDCLOSUREHOLDERREQUEST</c>). A join every path of which
/// is such a call is returned as an owned result already, which its caller adopts; asking those
/// calls as well released the cell twice.
/// </summary>
public sealed partial class Lowering
{
    private static bool JoinedClosureHolderRequestEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_JOINEDCLOSUREHOLDERREQUEST") is null;

    private void ForwardClosureHolderRequestIntoJoinedCalls(string label, int resultTemp, TypeRef resultType)
    {
        if (!JoinedClosureHolderRequestEnabled
            || !TupleResultPartsEnabled
            || !TupleResultPartsSignalEnabled
            || !WholeResultHandOverEnabled
            || _inCoroutineBody
            || !ForwardsClosureHolderRequest(resultType)
            || IsRuntimeManagedResultTemp(resultTemp)
            || (SoleCallThroughLocals(resultTemp) ?? CallThroughScratchAggregate(resultTemp)) is not null)
        {
            return;
        }

        List<IrInst.CallClosure> calls = [];
        CollectCallsReturnedThroughJoins(resultTemp, calls, 0);
        foreach (IrInst.CallClosure call in calls)
        {
            if (_tupleResultPartsRequests.ContainsKey(call) || _withdrawnTupleResultPartsRequests.ContainsKey(call))
            {
                continue;
            }

            WithdrawWrappedOwnFieldRequestOfForwardedCall(call);
            if (!_withdrawnTupleResultPartsRequests.ContainsKey(call) && ForwardCallerRequestIntoCall(call))
            {
                NoteResultRequestForwarder(label);
            }
        }
    }
}
