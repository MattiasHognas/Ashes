using Ashes.Frontend;

namespace Ashes.Semantics;

// `match make(i) with | x :: _ -> let r = loop(i + 1)(n)(x) in if c then r else st`: the arm hands
// on the result of a call a `let` inside it named, and a callee may answer with its argument or a
// part of it. The call is no aggregate, so the walk of the arm's result positions read none of its
// arguments, nothing told that the result may be the matched value's part, and the arm's exit
// released the matched value under it. The arguments the callee's result may reach, by its
// ownership summary, are read as parts of the value the `let` bound; a callee without a summary
// may answer with any of them (GRC_NO_LETBOUNDCALLRESULTOWNER).
public sealed partial class Lowering
{
    private List<Expr>? ArgumentsLetBoundCallResultMayHold(Expr call)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_LETBOUNDCALLRESULTOWNER") is not null
            || TryDescribeConstructorExpression(call, out _, out _, out _))
        {
            return null;
        }

        List<Expr> arguments = [];
        Expr root = CollectCallArgs(call, arguments);
        FunctionOwnershipSummary? summary = GetOwnershipSummaryForCallRoot(root);
        List<Expr> held = [];
        for (int index = 0; index < arguments.Count; index++)
        {
            if (summary is null
                || index >= summary.Parameters.Count
                || summary.ResultReaches(summary.Parameters[index]))
            {
                held.Add(arguments[index]);
            }
        }

        return held;
    }
}
