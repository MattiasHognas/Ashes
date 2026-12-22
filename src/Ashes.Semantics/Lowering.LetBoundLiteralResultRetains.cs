namespace Ashes.Semantics;

/// <summary>
/// The call reading a let-bound literal whose result does not own itself
/// (`let entries = [(n, parts)] in let f = reader(entries) in loop(rest)(acc + f(2))`, or
/// `match wrap(entries) with | (held, n) -> ...`): the arena closure or tuple it returns reads the
/// literal, so the retains the literal's tuples hold cannot be released behind the call, and nothing
/// released them later. Each goes to an owned slot instead, as an argument kept by an arena result
/// does: released where the iteration's successors, or the function's result, hold references of
/// their own, and kept where one of them may still name the literal
/// (GRC_NO_LETBOUNDLITERALRESULTRETAIN).
/// </summary>
public sealed partial class Lowering
{
    private static bool LetBoundLiteralResultRetainsEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_LETBOUNDLITERALRESULTRETAIN") is null;

    private void KeepLiteralRetainsBehindUnownedResult(CallArgumentRetainFrame frame, bool resultOwnsItself)
    {
        if (resultOwnsItself || !LetBoundLiteralResultRetainsEnabled || (_tcoCtx ?? _generalRcBackEdgeLoop) is null)
        {
            return;
        }

        foreach ((int temp, TypeRef type) in frame.LiteralRetains)
        {
            KeepLoopResultCellOwnerDuplicateOwned(temp, type);
        }
    }
}
