using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A helper call inlined where it is made whose body leaves a let scope holding a counted owner
/// (`let junk = churn(50) in L([[fromInt(len(junk))]])`): the scope's exit copies the result out
/// into an owned reference-counted value, which the inlined call hands to its caller as a fresh
/// value. Passed on borrowed as an argument, as a value of the general contract is, nothing in the
/// caller owned it: a call that is not inlined keeps its result in an owned slot, the inlined one
/// kept nothing. The caller releases it once the call's result is settled, as a fresh borrowed
/// literal argument is (GRC_NO_INLINEDRESULTBORROWEDARG).
/// </summary>
public sealed partial class Lowering
{
    private static bool InlinedResultBorrowedArgumentReleaseEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_INLINEDRESULTBORROWEDARG") is null;

    // The result temps of inlined helper calls.
    private readonly Dictionary<object, HashSet<int>> _inlinedCallResultTemps = NewFunctionTempNotes();

    private void NoteInlinedCallResult(int resultTemp)
    {
        if (InlinedResultBorrowedArgumentReleaseEnabled)
        {
            NoteFunctionTemp(_inlinedCallResultTemps, resultTemp);
        }
    }

    // Whether a borrowed argument is an inlined call's owned reference-counted result.
    private bool IsOwnedInlinedCallResultArgument(Expr argument, int argumentTemp)
        => InlinedResultBorrowedArgumentReleaseEnabled
            && StripOrSelf(argument) is Expr.Call
            && IsNotedFunctionTemp(_inlinedCallResultTemps, argumentTemp)
            && IsRuntimeManagedResultTemp(argumentTemp);
}
