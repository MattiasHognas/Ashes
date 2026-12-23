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
            || HasFreeTypeVariables(function)
            || !IsChainFreeClosurePosition(tco, tco.ParamSlots.IndexOf(slot)))
        {
            return false;
        }

        copyTemp = EmitDemotedClosureArenaCopy(captureTemp, function, KeptParameterCaptureHolder);
        NoteSuccessorClosureCaptureNotBare(lambda, capture);
        return true;
    }

    // The reference a wrapper takes of a captured parameter that has no arena copy is owned by a
    // list beside the loop: the arena wrapper releases nothing, and a later wrapper may hold it, so
    // the list is released when the loop returns, or handed on with a result that reaches the
    // value the wrapper stores (GRC_NO_SUCCESSORCLOSUREPARAMETERKEPTOWNER).
    private static int KeptParameterCaptureHolder
        => Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORCLOSUREPARAMETERKEPTOWNER") is null ? DemotedClosureIsItsOwnHolder : -1;

    // A position whose every successor is the parameter itself or a value built without a closure
    // literal and without the loop's closure parameters (`next = mk(i) |> same`): the closure it
    // holds is never a link of a chain the loop builds, so its arena copy copies one closure. A
    // position some successor rebuilds from the loop's closures (`given (u) -> acc(u) + next(u)`)
    // holds a chain, and a copy of each link would copy the whole chain again every iteration.
    private readonly Dictionary<(TcoContext Loop, int Ordinal), bool> _chainFreeClosurePositions = [];

    private bool IsChainFreeClosurePosition(TcoContext tco, int ordinal)
    {
        if (ordinal < 0 || ordinal >= tco.ParamNames.Count || tco.Body is not { } body)
        {
            return false;
        }

        if (!_chainFreeClosurePositions.TryGetValue((tco, ordinal), out bool chainFree))
        {
            // Asked again while it is being computed (two parameters swapped at every step), a
            // position is taken as holding a chain.
            _chainFreeClosurePositions[(tco, ordinal)] = false;
            chainFree = ComputeChainFreeClosurePosition(tco, body, ordinal);
            _chainFreeClosurePositions[(tco, ordinal)] = chainFree;
        }

        return chainFree;
    }

    private bool ComputeChainFreeClosurePosition(TcoContext tco, Expr body, int ordinal)
    {
        List<Expr?> nodes = [.. EnumerateFlowNodes(body)];
        if (nodes.Contains(null))
        {
            return false;
        }

        HashSet<string> closureParameters = [.. tco.ParamNames.Where((_, index) => tco.ParamTypes.TryGetValue(index, out TypeRef? type) && TypeMayHoldClosure(Prune(type)))];
        foreach (Expr? node in nodes)
        {
            if (node is null
                || !TryUnwindSelfCall(node, tco.SelfName, tco.ParamNames.Count, out List<Expr> arguments)
                || IsNamed(arguments[ordinal], tco.ParamNames[ordinal]))
            {
                continue;
            }

            if (IsChainFreeParameterMovedInto(tco, nodes, arguments[ordinal]))
            {
                continue;
            }

            Expr? value = arguments[ordinal] is Expr.Var { Name: var name }
                ? nodes.OfType<Expr.Let>().FirstOrDefault(let => string.Equals(let.Name, name, StringComparison.Ordinal))?.Value
                : arguments[ordinal];
            if (value is null
                || EnumerateFlowNodes(value).Any(part => part is null or Expr.Lambda)
                || FreeVars(value, new HashSet<string>(StringComparer.Ordinal)).Overlaps(closureParameters))
            {
                return false;
            }
        }

        return true;
    }

    // A position whose successor is another closure parameter of the loop (`turn(i - 1)(b)(c)(next)(..)`
    // moves `b` into `a`) holds what that parameter held: a chain only when that one does. Taken as a
    // chain, a wrapper stored the parameter bare, the exit's reach found a counted parameter through
    // the moves, and kept a closure the function alone held (GRC_NO_MOVEDCLOSUREPARAMETERCHAINFREE).
    private bool IsChainFreeParameterMovedInto(TcoContext tco, List<Expr?> nodes, Expr successor)
        => Environment.GetEnvironmentVariable("GRC_NO_MOVEDCLOSUREPARAMETERCHAINFREE") is null
            && successor is Expr.Var { Name: var name }
            && tco.ParamNames.IndexOf(name) is int moved and >= 0
            && !nodes.OfType<Expr.Let>().Any(let => string.Equals(let.Name, name, StringComparison.Ordinal))
            && IsChainFreeClosurePosition(tco, moved);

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
