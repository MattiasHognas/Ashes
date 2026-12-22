using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A curry stage call that is the function's own result (`given (u) -> emitAdd("q")(rtOf(fresh(u)))`)
/// handed its counted call result argument to the stage's arena environment, and no let of the
/// function could own it: the closure leaves with the result, so the function cannot release the
/// argument at its end, and a caller applying an unknown closure (`let nameOf g = g(1)(2)`) has no
/// owner to release either. The stage is handed an arena copy instead, made in the window the
/// stage's environment is built in, and the counted original is released at once: the closure then
/// lives in the arena with everything it reads, as a stage over an arena argument does
/// (GRC_NO_RESULTSTAGEARGUMENTARENACOPY).
/// </summary>
public sealed partial class Lowering
{
    private static bool ResultStageArgumentArenaCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_RESULTSTAGEARGUMENTARENACOPY") is null;

    // The calls in the result position of the lambda body being lowered.
    private HashSet<Expr>? _functionResultCalls;

    private HashSet<Expr>? EnterFunctionResultCalls(Expr.Lambda lambda)
    {
        HashSet<Expr>? outer = _functionResultCalls;
        _functionResultCalls = null;
        if (lambda.Body is Expr.Lambda || !ResultStageArgumentArenaCopyEnabled)
        {
            return outer;
        }

        HashSet<Expr> calls = new(ReferenceEqualityComparer.Instance);
        Stack<Expr> pending = new();
        pending.Push(lambda.Body);
        while (pending.Count > 0)
        {
            switch (pending.Pop())
            {
                case Expr.Call call:
                    calls.Add(call);
                    break;
                case Expr.Let let:
                    pending.Push(let.Body);
                    break;
                case Expr.LetRecursive letRecursive:
                    pending.Push(letRecursive.Body);
                    break;
                case Expr.If conditional:
                    pending.Push(conditional.Then);
                    pending.Push(conditional.Else);
                    break;
                case Expr.Match match:
                    foreach (MatchCase matchCase in match.Cases)
                    {
                        pending.Push(matchCase.Body);
                    }

                    break;
            }
        }

        _functionResultCalls = calls;
        return outer;
    }

    private void LeaveFunctionResultCalls(HashSet<Expr>? outer) => _functionResultCalls = outer;

    // The arena copy of the argument, or -1 when the stage call is not the function's result.
    private int CopyResultStageArgumentIntoArena(int argumentTemp, TypeRef argumentType)
    {
        TypeRef pruned = Prune(argumentType);
        if (!ResultStageArgumentArenaCopyEnabled
            || _functionResultCalls is not { } calls
            || _declinedCopyCall is not { } call
            || !calls.Contains(call)
            || _tcoCtx is not null
            || _inCoroutineBody
            || _inliningInProgress.Count > 0
            || !ArgumentArenaCopySharesNothing(pruned))
        {
            return -1;
        }

        int copyTemp = EmitSharesNothingArenaCopy(argumentTemp, pruned);
        EmitRuntimeManagedChildDrop(argumentTemp, pruned);
        return copyTemp;
    }
}
