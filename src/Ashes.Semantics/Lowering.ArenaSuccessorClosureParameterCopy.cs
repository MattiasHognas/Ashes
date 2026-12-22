using Ashes.Frontend;

namespace Ashes.Semantics;

// A closure literal handed to the next iteration that stays in the arena (its function type is
// declined: `go2(i - 1)(next)(given (u) -> a(u) + ".")` beside a stored declining thunk) stored the
// loop's closure parameter it captures bare. The loop could then never release the closure an
// earlier iteration parked while the wrapper might still call it, so every parked closure was kept
// to the end. The wrapper now stores an arena copy of the captured parameter, running the twin of
// its label (Lowering.ArenaClosureTwin.cs), or the counted closure with a reference of its own
// where no copy exists, so it names no counted closure bare, and the parked closure an earlier
// iteration left is released at the back edge as it is beside a counted wrapper. The copy is
// demoted through a slot as an arena aggregate's element is, so the slot parking the last closure
// is out of the reach of a result that is the wrapper, and is released at the return
// (GRC_NO_ARENASUCCESSORCLOSUREPARAMETERCOPY).
public sealed partial class Lowering
{
    private static bool ArenaSuccessorClosureParameterCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ARENASUCCESSORCLOSUREPARAMETERCOPY") is null;

    // The captures of each successor closure literal stored as arena copies, by capture name.
    private readonly Dictionary<Expr.Lambda, HashSet<string>> _arenaCopiedClosureParameterCaptures = new(ReferenceEqualityComparer.Instance);

    private bool TryCopyArenaSuccessorClosureParameterCapture(Expr.Lambda lambda, string capture, int captureTemp, LoweredValueRequest request, out int copyTemp)
    {
        copyTemp = captureTemp;
        if (!ArenaSuccessorClosureParameterCopyEnabled
            || !ArenaClosureTwinEnabled
            || !GeneralRcEnabled
            || _inCoroutineBody
            || _collectInferredTraitElaboration
            || request.EmitsRuntime(LoweredValueRuntimeRepresentation.Closure)
            || _tcoCtx is not { } tco
            || _tcoArgumentDestination is null
            || LookupOwnedValue(capture) is not null
            || Lookup(capture) is not Binding.Local { Slot: int slot, Type: var type }
            || !tco.ParamSlots.Contains(slot)
            || Prune(type) is not TypeRef.TFun function
            || ContainsUnresolvedLayoutType(function, [])
            || HasFreeTypeVariables(function))
        {
            return false;
        }

        copyTemp = EmitDemotedClosureArenaCopy(captureTemp, function);
        if (!_arenaCopiedClosureParameterCaptures.TryGetValue(lambda, out HashSet<string>? copied))
        {
            copied = new HashSet<string>(StringComparer.Ordinal);
            _arenaCopiedClosureParameterCaptures[lambda] = copied;
        }

        copied.Add(capture);
        return true;
    }

    // A successor closure literal that names no closure bare: every capture that may hold a closure
    // was stored as an arena copy or with a reference of its own.
    private bool SuccessorClosureNamesNoClosureBare(PendingTcoReset info, int index)
        => ArenaSuccessorClosureParameterCopyEnabled
            && index < info.ArgExpressions.Length
            && info.ArgExpressions[index] is Expr.Lambda lambda
            && _arenaCopiedClosureParameterCaptures.TryGetValue(lambda, out HashSet<string>? copied)
            && FreeVars(lambda.Body, new HashSet<string>(StringComparer.Ordinal) { lambda.ParamName })
                .All(name => copied.Contains(name)
                    || Lookup(name) is { Type: var captureType } && !TypeMayHoldClosure(Prune(captureType)));
}
