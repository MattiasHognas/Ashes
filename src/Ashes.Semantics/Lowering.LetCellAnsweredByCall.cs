using Ashes.Frontend;

namespace Ashes.Semantics;

// A loop's successor that is a call's result may be the very tuple a `let` of the round built: `let q =
// match st with | (k, s, _) -> (k, s, []) in let recursive inner j a = .. q .. in loop(i +
// 1)(n)(inner(0)(st))`, where `inner` is generic in the element of the list, so it knows no layout to
// copy its answer by and hands `q` on as it is. The release of a `let`'s cell passed by a cell that is
// a successor, since the copy of a successor releases the parts of the cells it can follow to where
// they were built. It cannot follow a call's result, so the text of `q` kept a reference each round.
// Such a successor is not counted among those the copy releases, and the `let`'s release behind the
// copy gives the parts back.
public sealed partial class Lowering
{
    private bool IsTupleAnsweredByCall(int argumentTemp, TypeRef type)
        => Environment.GetEnvironmentVariable("GRC_NO_LETCELLANSWEREDBYCALL") is null
            && Prune(type) is TypeRef.TTuple
            && SoleCallThroughLocals(argumentTemp) is not null;
}
