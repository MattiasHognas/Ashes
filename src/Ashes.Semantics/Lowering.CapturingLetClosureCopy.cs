using Ashes.Frontend;

namespace Ashes.Semantics;

// A `let` owning a counted string whose scope returns what a call builds
// (`let tag = ... in let h = given (y) -> tag + y in let mk (k) (y) = ... h ... in mk(1)`) kept the
// string for the rest of the program: `h` is an arena closure borrowing the owner, the call's result
// may hold `h`, so the owner was kept for it (Lowering.ArenaClosureOwnerKept.cs). When every
// occurrence of the name in the scope is inside lambda literals bound by the scope's own lets, those
// closures are the only readers of the owner beyond the scope: each stores an arena copy of it in its
// environment, as a closure an escaping arena aggregate stores does, borrows nothing, and the owner is
// released at the scope's end (GRC_NO_CAPTURINGLETCLOSURECOPY).
public sealed partial class Lowering
{
    private static bool CapturingLetClosureCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CAPTURINGLETCLOSURECOPY") is null;

    private readonly HashSet<Expr.Lambda> _capturingLetClosures = new(ReferenceEqualityComparer.Instance);

    private bool CopiesCountedCapturesIntoArena(Expr.Lambda lambda)
        => _arenaElementClosures.Contains(lambda) || _capturingLetClosures.Contains(lambda);

    private void NoteCapturingLetClosures(Expr.Let let, TypeRef valueType, bool runtimeManaged)
    {
        NoteClosureScopeBody(let.Name, let.Body);
        NoteClosureBoundThroughCall(let);
        List<Expr.Lambda> closures = [];
        if (!runtimeManaged
            || !CapturingLetClosureCopyEnabled
            || Prune(valueType) is not (TypeRef.TStr or TypeRef.TBytes)
            || !CollectCapturingLetClosures(let.Body, let.Name, closures))
        {
            return;
        }

        foreach (Expr.Lambda closure in closures)
        {
            _capturingLetClosures.Add(closure);
        }
    }

    // The lambda literals the scope's lets bind that mention the name, when no other part of the
    // scope does and the scope ends in a call.
    private bool CollectCapturingLetClosures(Expr body, string name, List<Expr.Lambda> closures)
    {
        Expr current = body;
        for (int depth = 0; depth < 64; depth++)
        {
            if (current is not Expr.Let let)
            {
                return closures.Count > 0 && current is Expr.Call && !MentionsVar(current, name);
            }

            if (let.Value is Expr.Lambda lambda && MentionsVar(lambda, name))
            {
                closures.Add(lambda);
            }
            else if (MentionsVar(let.Value, name))
            {
                return false;
            }

            if (string.Equals(let.Name, name, StringComparison.Ordinal))
            {
                return false;
            }

            current = let.Body;
        }

        return false;
    }
}
