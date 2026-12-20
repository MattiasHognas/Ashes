using Ashes.Frontend;

namespace Ashes.Semantics;

// A closure literal that is a result of a let chain (the chain's terminal, through nested lets,
// conditionals and match arms) outlives every owner the chain binds. When it stays an arena closure
// (its environment is not reference-counted), a reference-counted value it captures is copied into
// the arena at the capture, beside the environment, and the closure's body reads that copy; the
// counted owner is then released at the end of its scope as if nothing had captured it, instead of
// being kept for the rest of the program (GRC_NO_ESCAPINGCLOSUREARENACOPY). A closure that becomes
// reference-counted takes its captures over or holds references of its own and is left alone.
public sealed partial class Lowering
{
    private static bool EscapingClosureArenaCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ESCAPINGCLOSUREARENACOPY") is null;

    private readonly Dictionary<Expr.Lambda, int> _escapingArenaCopyClosures = new(ReferenceEqualityComparer.Instance);

    private (int Temp, TypeRef Type) LowerSequentialBindingChainResult(Expr terminal, SequentialBindingKind lastKind, LoweredValueRequest request)
    {
        List<Expr.Lambda>? escapingClosures = RegisterEscapingArenaCopyClosures(terminal);
        try
        {
            return lastKind != SequentialBindingKind.Recursive
                ? LowerEscapingResult(terminal, request: request)
                : LowerExpr(terminal, request).AsPair();
        }
        finally
        {
            UnregisterEscapingArenaCopyClosures(escapingClosures);
        }
    }

    private List<Expr.Lambda>? RegisterEscapingArenaCopyClosures(Expr terminal)
    {
        if (!EscapingClosureArenaCopyEnabled || !GeneralRcEnabled)
        {
            return null;
        }

        List<Expr.Lambda> closures = [];
        CollectEscapingTerminalLambdas(terminal, closures, 0);
        foreach (Expr.Lambda closure in closures)
        {
            _escapingArenaCopyClosures[closure] = _escapingArenaCopyClosures.GetValueOrDefault(closure) + 1;
        }

        return closures;
    }

    private void UnregisterEscapingArenaCopyClosures(List<Expr.Lambda>? closures)
    {
        if (closures is null)
        {
            return;
        }

        foreach (Expr.Lambda closure in closures)
        {
            int remaining = _escapingArenaCopyClosures[closure] - 1;
            if (remaining == 0)
            {
                _escapingArenaCopyClosures.Remove(closure);
            }
            else
            {
                _escapingArenaCopyClosures[closure] = remaining;
            }
        }
    }

    private static void CollectEscapingTerminalLambdas(Expr expression, List<Expr.Lambda> closures, int depth)
    {
        if (depth > 16)
        {
            return;
        }

        switch (expression)
        {
            case Expr.Lambda lambda:
                closures.Add(lambda);
                break;
            case Expr.Let let:
                CollectEscapingTerminalLambdas(let.Body, closures, depth + 1);
                break;
            case Expr.LetRecursive recursive:
                CollectEscapingTerminalLambdas(recursive.Body, closures, depth + 1);
                break;
            case Expr.If conditional:
                CollectEscapingTerminalLambdas(conditional.Then, closures, depth + 1);
                CollectEscapingTerminalLambdas(conditional.Else, closures, depth + 1);
                break;
            case Expr.Match match:
                foreach (MatchCase matchCase in match.Cases)
                {
                    CollectEscapingTerminalLambdas(matchCase.Body, closures, depth + 1);
                }

                break;
        }
    }

    // The arena copy of a counted capture of a registered closure that stays in the arena.
    private bool TryCopyEscapingCaptureIntoArena(Expr.Lambda lambda, string capture, int captureTemp, LoweredValueRequest request, out int copyTemp)
    {
        copyTemp = captureTemp;
        if (_escapingArenaCopyClosures.Count == 0
            || !_escapingArenaCopyClosures.ContainsKey(lambda)
            || request.EmitsRuntime(LoweredValueRuntimeRepresentation.Closure)
            || LookupOwnedValue(capture) is not
            {
                RuntimeManaged: true,
                IsResource: false,
                IsResourceBearing: false,
                IsDropped: false,
                Type: { } ownedType,
            } owner
            || owner.FrameDepth != _lambdaDepth
            || !ArenaDeepCopyCoversValue(Prune(ownedType)))
        {
            return false;
        }

        HideArenaCopiedCapture(lambda, owner);
        copyTemp = EmitDeepCopyBehindRelease(captureTemp, Prune(ownedType));
        return true;
    }
}
