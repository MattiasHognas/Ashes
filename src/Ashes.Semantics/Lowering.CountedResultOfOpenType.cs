namespace Ashes.Semantics;

/// <summary>
/// A call whose result type is open where it stands (<c>walk(1)</c>, a list of
/// <c>(Int, Str, List(a))</c> whose last part is an <c>[]</c> nothing names) asks for an arena
/// result, since a caller without a layout owns none. Where the callee's compiled body is known to
/// build the result on the reference-counted heap the caller owns it all the same, and a callee that
/// answered the request (a copy of a generic function made for the call's types) had already
/// released its counted result: the call's window took the arena copy back and the caller kept,
/// retained and released a reclaimed cell. The request is withdrawn for a result the caller takes
/// as counted (<c>GRC_NO_COUNTEDRESULTOFOPENTYPE</c>).
/// </summary>
public sealed partial class Lowering
{
    private bool WithdrawArenaRequestOfCountedResult(int resultTemp, bool runtimeManagedResult)
    {
        if (runtimeManagedResult && System.Environment.GetEnvironmentVariable("GRC_NO_COUNTEDRESULTOFOPENTYPE") is null)
        {
            CancelArenaResultRequest(resultTemp);
        }

        return runtimeManagedResult;
    }
}
