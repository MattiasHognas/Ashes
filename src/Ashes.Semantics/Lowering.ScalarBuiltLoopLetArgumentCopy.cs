using Ashes.Frontend;

namespace Ashes.Semantics;

// The scalar-built let argument of a declined closure call inside a loop body (`let cases =
// makeCases(n) in loop(n - 1)(renderer(cases)(env) :: acc)`). The let is a new value every
// iteration, built from scalars, so its arena copy is made once per value as outside a loop
// (Lowering.ScalarBuiltLetArgumentArenaCopy.cs). The copy alone left the let's slot unreleased: the
// back edge keeps a predecessor a successor argument names (SuccessorsNamingNoPartOf), and the flow
// walk saw `cases` in the call's argument. The call's result holds only the copy, so the loop's flow
// policy records the argument as copied and the walk does not follow it
// (GRC_NO_SCALARBUILTLOOPLETARGUMENTCOPY).
//
// Only for a call whose closure is the head of a cell a self call hands on: such a list of declined
// closures stays an arena list across the back edge, and the let was kept for the program. A
// closure handed on some other way (`loop(n - 1)(Some(renderer(cases)(env)))`) is copied at the back
// edge with references of its own and the let is released already; a copy there only grew the arena
// (1M iterations: 655 MB -> 1,241 MB).
public sealed partial class Lowering
{
    private static bool ScalarBuiltLoopLetArgumentCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_SCALARBUILTLOOPLETARGUMENTCOPY") is null;

    // The call whose argument the declined-closure copy rules are deciding.
    private Expr.Call? _declinedCopyCall;

    private bool IsScalarBuiltLoopLetArgument(string name, TypeRef type)
        => ScalarBuiltLoopLetArgumentCopyEnabled
            && LetOwnedClosureArgumentArenaCopyEnabled
            && _tcoCtx is { Body: { } body } tco
            && _declinedCopyCall is { } call
            && IsSelfCallCellHead(tco, body, call)
            && IsMarkerReleasedLetOwner(name, type);

    private static bool IsSelfCallCellHead(TcoContext tco, Expr body, Expr.Call call)
    {
        foreach (Expr? node in EnumerateFlowNodes(body))
        {
            if (node is not null
                && TryUnwindSelfCall(node, tco.SelfName, tco.ParamNames.Count, out List<Expr> arguments)
                && arguments.Exists(argument => argument is Expr.Cons cons && ReferenceEquals(cons.Head, call)))
            {
                return true;
            }
        }

        return false;
    }

    private void NoteLoopArgumentCopied(Expr argument)
    {
        if (_tcoCtx is { } tco && ScalarBuiltLoopLetArgumentCopyEnabled)
        {
            tco.FlowPolicy = tco.FlowPolicy.WithCopiedArgument(argument);
        }
    }
}
