using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A call of a callee this lowering cannot name (a function parameter, `store f = (f(0), 1)`) whose
/// result is a closure or holds one: a callee making the closure on the reference-counted heap hands
/// it over only when asked, and such a call was never asked, so the closure's reference was released
/// by nobody. Any callee may be asked: the mask it answers in starts clear, and one that hands
/// nothing over leaves it so. A closure handed over is kept in an owned slot, as a known callee's is
/// (GRC_NO_UNKNOWNCALLEECLOSURERESULT).
/// </summary>
public sealed partial class Lowering
{
    private static bool UnknownCalleeClosureResultRequestEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_UNKNOWNCALLEECLOSURERESULT") is null;

#pragma warning disable MA0005, CA1825 // A distinct instance: the request is recognised by this array.
    private static readonly int[] UnknownCalleeClosureResultParts = new int[0];
#pragma warning restore MA0005, CA1825

    // A local function's own stage labels are known: one that neither makes a fresh closure to hand
    // over nor forwards the request answers nothing. Asked all the same, a function returning the
    // call's result as it is (`let mk (k) (y) = .. in mk(1)`) kept an owned slot for it, so it
    // settled the arena closure onto the reference-counted heap at its return, and a caller applying
    // the stage further (`pair(xs)(2)`) released it nowhere (GRC_NO_SILENTLOCALCALLEEUNASKED).
    private bool IsLocalCalleeHandingNoClosureOver(Expr rootExpr, int argumentCount)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_SILENTLOCALCALLEEUNASKED") is not null
            || !TryResolveLocalStageEntryLabel(rootExpr, out string label))
        {
            return false;
        }

        for (int applied = 1; applied < argumentCount; applied++)
        {
            if (!TryGetStageReturnedClosureLabel(label, out string next))
            {
                return false;
            }

            label = next;
        }

        return !_freshClosureHandOverLabels.Contains(label)
            && !AnswersCallerWithClosureCopy(label)
            && !_tupleResultPartLabels.ContainsKey(label)
            && !_wholeResultHandOverLabels.Contains(label);
    }

    private int[]? UnknownCalleeClosureResultRequest(Expr rootExpr, int argumentCount, TypeRef resultType)
        => UnknownCalleeClosureResultRequestEnabled
            && !IsLocalCalleeHandingNoClosureOver(rootExpr, argumentCount)
            && TupleResultPartsSignalEnabled
            && (!ContainsUnresolvedLayoutType(Prune(resultType), []) || (AppliedUnknownCallResultEnabled && Prune(resultType) is TypeRef.TFun))
            && (RequestsWholeClosureResult(resultType) || RequestsClosureHolderResult(resultType))
            ? UnknownCalleeClosureResultParts
            : null;

    // The whole-result request of a finished call. A result the caller already owns, known counted
    // from the callee's type or summary, is moved into the cell storing it or released as that owned
    // value; an owned slot for the same reference released it a second time, so the request of an
    // unknown callee is withdrawn there.
    private TupleResultPartsRequest? TakeFinishedCallClosureRequest(int resultTemp, TypeRef resultType, bool resultOwned)
    {
        TupleResultPartsRequest? request = TakeWholeClosureResultRequest(resultTemp, resultType);
        if (request is null || !resultOwned || !(ReferenceEquals(request.Parts, UnknownCalleeClosureResultParts) || ReferenceEquals(request.Parts, FreshClosureTupleParts)))
        {
            return request;
        }

        WithdrawTakenTupleResultPartsRequest(request);
        return null;
    }
}
