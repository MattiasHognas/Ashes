using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A closure written into an arena cell that outlives the scope of a counted value stores an arena
    // copy of that value when it captures it. A name a `let` binds to a part of the value (`Some(x) ->
    // let s = x.name in Run(name = "p", go = given (u: Unit) -> s)`) has no reference of its own: the
    // closure stored the part as it was, and the arm released `x`, with the part, before the cell was
    // copied for the next round. Such a view is copied into the arena as the value itself is, by the
    // copy that shares nothing with it; where there is none, the owners it borrows from are moved
    // into the closure as an owner no copy covers is (GRC_NO_ARENAELEMENTVIEWCAPTURE).
    private bool TryCopyArenaElementViewCapture(Expr.Lambda lambda, string capture, int captureTemp, LoweredValueRequest request, out int copyTemp)
    {
        copyTemp = captureTemp;
        if (!CopiesCountedCapturesIntoArena(lambda)
            || request.EmitsRuntime(LoweredValueRuntimeRepresentation.Closure)
            || ViewOfCountedOwners(capture) is not { } view)
        {
            return false;
        }

        TypeRef type = Prune(view.Type!);
        if (type is TypeRef.TFun)
        {
            if (ArenaClosureTwinEnabled && !HasFreeTypeVariables(type))
            {
                copyTemp = EmitArenaClosureCaptureCopy(captureTemp, type);
                return true;
            }
        }
        else if (ArenaCopySharesNothingValue(type))
        {
            copyTemp = EmitSharesNothingArenaCopy(captureTemp, type);
            return true;
        }

        foreach (OwnershipInfo owner in view.BorrowedRuntimeOwners!)
        {
            if (owner is { RuntimeManaged: true, IsDropped: false })
            {
                MoveOwnerIntoArenaClosure(owner);
            }
        }

        return true;
    }

    private bool CapturesViewOfCountedOwners(Expr element)
    {
        List<Expr.Lambda> lambdas = [];
        CollectTerminalLambdas(element, lambdas);
        return lambdas.Exists(lambda => FreeVars(lambda.Body, new HashSet<string>(StringComparer.Ordinal) { lambda.ParamName })
            .Any(name => ViewOfCountedOwners(name) is not null));
    }

    // The binding of a name that reads counted values other names of this function own.
    private OwnershipInfo? ViewOfCountedOwners(string name)
        => Environment.GetEnvironmentVariable("GRC_NO_ARENAELEMENTVIEWCAPTURE") is null
            && LookupOwnedValue(name) is
            {
                RuntimeManaged: false,
                IsResource: false,
                IsResourceBearing: false,
                PerceusPatternOwner: false,
                Type: { } type,
                BorrowedRuntimeOwners: { } owners,
            } view
            && view.FrameDepth == _lambdaDepth
            && owners.Exists(owner => owner.RuntimeManaged && owner.FrameDepth == _lambdaDepth)
            && !CanArenaReset(Prune(type))
            && !ContainsUnresolvedLayoutType(Prune(type), [])
                ? view
                : null;
}
