namespace Ashes.Semantics;

// The owners a callee handed over beside a closure holder (`let b = made(v) in Action(given (x) ->
// run(b)(x))`, `made` keeping what an unknown closure it applied handed it) are held until the
// capturing function returns, or handed on to a caller accepting them. Handed over as a counted
// copy, the function's result reads none of them: the copy is made only when every captured holder
// is counted, and a callee hands such a holder over only with every capture its own. The copy's
// mask replaces the word by which the caller accepts owners, so nobody took them; they are released
// behind the copy, as the captured holder itself is (`GRC_NO_OWNERSBEHINDHOLDERCOPY`).
public sealed partial class Lowering
{
    private static bool OwnersBehindHolderCopyEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_OWNERSBEHINDHOLDERCOPY") is null;

    // The calls that returned a closure holder beside handed-over owners.
    private readonly Dictionary<object, HashSet<int>> _holderCallsWithOwners = NewFunctionTempNotes();

    private void NoteOwnersBesideHolder(KeptOwnerRequest request)
    {
        if (OwnersBehindHolderCopyEnabled && request.CallTemp >= 0 && RequestsClosureHolderResult(request.ResultType))
        {
            NoteFunctionTemp(_holderCallsWithOwners, request.CallTemp);
        }
    }

    // Whether a counted copy of the result leaves the slot's value to nobody else.
    private bool IsReleasedBehindHolderCopy(GeneralRcOwnedSlot owned)
        => IsKeptCallResultSlot(owned)
            || (owned is { Predecessor: false, Loop: null, HandedOwnersOf: >= 0 }
                && IsNotedFunctionTemp(_holderCallsWithOwners, owned.HandedOwnersOf));
}
