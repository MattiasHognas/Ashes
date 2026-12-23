using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A `let` a loop hands to itself from a branch of its body (<c>let a = match x with | h :: _ -> h ::
/// st | [] -> st in if i % 2 == 0 then loop(i + 1)(n)(a) else loop(i + 1)(n)(st)</c>, which is also
/// what a choice written in the argument, <c>loop(i + 1)(n)(if .. then a else st)</c>, becomes once
/// the call is distributed over it) is the next round's parameter on the rounds that take that
/// branch. The self call was looked for as the body itself and inside its operands only, never
/// behind an `if`, a `match` or a further `let`, so the binding was taken for a value the round
/// keeps to itself: its cell borrowed the text matched out of a counted owner, the back edge
/// released that owner, and a parameter left in the arena read the freed text on a later round.
/// The self calls in tail position of the body are asked as well
/// (<c>GRC_NO_SUCCESSORLETUNDERBRANCH</c>).
/// </summary>
public sealed partial class Lowering
{
    private static int? SuccessorLetOrdinalPassing(Expr body, string name, string selfName)
        => SelfCallOrdinalPassing(body, name, selfName)
            ?? (Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORLETUNDERBRANCH") is null
                ? TailSelfCallOrdinalPassing(body, name, selfName)
                : null);

    // The same for a later binding that keeps the name (`let a = match x with | h :: _ -> h :: st
    // | [] -> st in let b = "b" :: a in if c then loop(i + 1)(n)(b) else loop(i + 1)(n)(st)`): the
    // self call passing that binding was looked for in its body and operands only, so behind the
    // `if` the first binding was no successor `let` either and its cell borrowed the matched head
    // (<c>GRC_NO_KEPTLETSUCCESSORUNDERBRANCH</c>).
    private static int? KeepingLetSelfCallOrdinalPassing(Expr body, string name, string selfName)
        => Environment.GetEnvironmentVariable("GRC_NO_KEPTLETSUCCESSORUNDERBRANCH") is null
            ? SuccessorLetOrdinalPassing(body, name, selfName)
            : SelfCallOrdinalPassing(body, name, selfName);
}
