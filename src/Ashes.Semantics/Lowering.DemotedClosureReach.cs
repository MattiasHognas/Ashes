namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // `let r = make(n) in let f = given (v) -> r in app(f)`, with `app` calling its argument: the
    // argument goes through a slot that holds an arena copy where the value was counted and the value
    // itself where it was not. The search for what a result can reach stops at such a slot
    // (ArenaDemotedSlots), which is right for data: an arena value of it holds references of its own.
    // An arena closure borrows what it captured, so the result of the call can be `r`. It was judged
    // out of reach and released before the function returned it. For a value that is or holds a
    // closure the slot is an ordinary one, and the search goes on through it
    // (GRC_NO_DEMOTEDCLOSUREREACH).
    private bool MayKeepArenaClosure(TypeRef type)
        => Environment.GetEnvironmentVariable("GRC_NO_DEMOTEDCLOSUREREACH") is null
            && !HoldsNoArenaClosure(type, new HashSet<string>(StringComparer.Ordinal));
}
