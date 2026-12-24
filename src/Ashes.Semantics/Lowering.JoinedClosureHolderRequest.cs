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

    // A generic function choosing between two calls it cannot name (`if c then f(x) else g(x)`) passes
    // on what its caller asks for in the same way: forwarded only for a result that is one call's on
    // every path, the request reached neither, and a constructor or a tuple's part the callee owned
    // was handed over by nobody (GRC_NO_JOINEDGENERICREQUEST).
    private static bool JoinedGenericRequestEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_JOINEDGENERICREQUEST") is null;

    private void ForwardClosureHolderRequestIntoJoinedCalls(string label, int resultTemp, TypeRef resultType)
    {
        if (!JoinedClosureHolderRequestEnabled
            || !TupleResultPartsEnabled
            || !TupleResultPartsSignalEnabled
            || !WholeResultHandOverEnabled
            || _inCoroutineBody
            || !(ForwardsClosureHolderRequest(resultType) || (JoinedGenericRequestEnabled && IsGenericResultForwardedAsIs(resultType)))
            || IsRuntimeManagedResultTemp(resultTemp)
            || (SoleCallThroughLocals(resultTemp) ?? CallThroughScratchAggregate(resultTemp)) is not null)
        {
            return;
        }

        List<IrInst.CallClosure> calls = [];
        CollectCallsReturnedThroughJoins(resultTemp, calls, 0);
        foreach (IrInst.CallClosure call in calls)
        {
            if (_tupleResultPartsRequests.ContainsKey(call)
                || _withdrawnTupleResultPartsRequests.ContainsKey(call)
                || (JoinedOwnerRequestKeptEnabled && AsksKeptOwnersInItsOwnCell(call, resultType))
                || (JoinedCallReturnedOnEveryPathEnabled && !IsReturnedOnEveryPath(call, resultTemp)))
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

    // A call on one branch asks as one on every path does (AsksKeptOwnersInItsOwnCell). With this
    // function's caller's request joined to its word (`if n == 1 then Cell([7]) else mid(n)`), the word
    // held two cell addresses or'ed into one, which is no cell's: the callee answered nobody and
    // left the owners of its loop where they were (GRC_NO_JOINEDOWNERREQUESTKEPT).
    private static bool JoinedOwnerRequestKeptEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_JOINEDOWNERREQUESTKEPT") is null;

    // The targets of the calls of a function that ask for their callee's kept owners in a cell of
    // their own.
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<List<IrInst>, HashSet<int>> _keptOwnerRequestCallTargets = new();

    // A call asking for the kept owners in its own cell (`through f n stop = f(0)(n)(stop)(Wrap(..))`,
    // whose result of a type with a function field may borrow from what the callee owned) keeps
    // its word where the function returns the result as it is: the forwarded word named this
    // function's caller's cell and this function's contract, which the callee does not answer, and
    // the cell the call reads afterwards was passed to nobody, so a loop behind `f` kept the owners
    // of its last turn's parameter for a caller that never took them
    // (GRC_NO_KEPTOWNERREQUESTNOTFORWARDED). A constructor over a closure whose type leaves a
    // parameter open is asked for its owners the same way (IsOpenConstructorOverClosure).
    private bool AsksKeptOwnersInItsOwnCell(IrInst.CallClosure call, TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_KEPTOWNERREQUESTNOTFORWARDED") is null
            && (!IsGenericResultForwardedAsIs(resultType) || IsOpenConstructorOverClosure(resultType))
            && _keptOwnerRequestCallTargets.TryGetValue(_inst, out HashSet<int>? targets)
            && targets.Contains(call.Target);
}
