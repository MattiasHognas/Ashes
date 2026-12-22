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

    private int[]? UnknownCalleeClosureResultRequest(TypeRef resultType)
        => UnknownCalleeClosureResultRequestEnabled
            && TupleResultPartsSignalEnabled
            && !ContainsUnresolvedLayoutType(Prune(resultType), [])
            && (RequestsWholeClosureResult(resultType) || RequestsClosureHolderResult(resultType))
            ? []
            : null;
}
