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
/// (<c>GRC_NO_SUCCESSORLETUNDERBRANCH</c>), for a value that may hold a part of something the round
/// owns: one that reads only the loop's parameters and names bound outside the function
/// (<c>let next = mk(show(i) :: xs) in if c then loop(i - 1)(next)(xs) else loop(i - 1)(f)(xs)</c>)
/// borrows nothing the back edge releases and is lowered as before
/// (<c>GRC_NO_SUCCESSORLETOVERROUNDVALUE</c>).
/// </summary>
public sealed partial class Lowering
{
    private int? SuccessorLetOrdinalPassing(Expr.Let let, string selfName)
        => SelfCallOrdinalPassing(let.Body, let.Name, selfName)
            ?? (Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORLETUNDERBRANCH") is null && MayHoldPartOfRoundValue(let.Value)
                ? TailSelfCallOrdinalPassing(let.Body, let.Name, selfName)
                : null);

    // The same for a later binding that keeps the name (`let a = match x with | h :: _ -> h :: st
    // | [] -> st in let b = "b" :: a in if c then loop(i + 1)(n)(b) else loop(i + 1)(n)(st)`): the
    // self call passing that binding was looked for in its body and operands only, so behind the
    // `if` the first binding was no successor `let` either and its cell borrowed the matched head
    // (<c>GRC_NO_KEPTLETSUCCESSORUNDERBRANCH</c>).
    private int? KeepingLetSelfCallOrdinalPassing(Expr.Let let, string selfName)
        => Environment.GetEnvironmentVariable("GRC_NO_KEPTLETSUCCESSORUNDERBRANCH") is null
            ? SuccessorLetOrdinalPassing(let, selfName)
            : SelfCallOrdinalPassing(let.Body, let.Name, selfName);

    // Whether the value may hold a part of a value this round of the loop owns: it matches, or
    // reads a name that is neither a parameter of the loop nor bound outside the function. A name
    // not in scope yet (bound inside the value, or by a binding between the loop's and this one)
    // counts as the round's.
    private bool MayHoldPartOfRoundValue(Expr value)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORLETOVERROUNDVALUE") is not null || _tcoCtx is not { } loop)
        {
            return true;
        }

        foreach (Expr node in AllNodesOf(value))
        {
            switch (node)
            {
                case Expr.Match or Expr.Lambda or Expr.Handle or Expr.Perform or Expr.Await:
                    return true;
                case Expr.Var variable when !string.Equals(variable.Name, loop.SelfName, StringComparison.Ordinal):
                    if (!_scopes.Peek().TryGetValue(variable.Name, out Binding? binding)
                        || binding is Binding.Scheme
                        || (binding is Binding.Local local && !loop.ParamSlots.Contains(local.Slot)))
                    {
                        return true;
                    }

                    break;
            }
        }

        return false;
    }
}
