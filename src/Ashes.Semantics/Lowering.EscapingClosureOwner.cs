using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A closure escaping the scope of a `let` bound to a reference-counted closure it captures
    // (`let f = mk(n) in given (u) -> f(u)`) was left in the arena, borrowing the owner the scope
    // exit then released, so the returned closure called freed memory. When the captured closure's
    // type is admitted to reference-counted data, the escaping closure is reference-counted and its
    // environment takes the owner over, released by its dropper, as it does a captured string. A
    // declined type keeps the escaping closure in the arena, and the owner is left unreleased, since
    // the arena closure holds it to the end (`GRC_NO_ESCAPINGCLOSURETAKESCLOSURE`).
    private static bool EscapingClosureTakesClosureOwnerEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ESCAPINGCLOSURETAKESCLOSURE") is null;

    private bool EscapingClosureTakesClosureOwner(OwnershipInfo owned)
        => IsCapturedCountedClosureOwner(owned)
            && IsClosureDataAdmissible(Prune(owned.Type!));

    private bool IsCapturedCountedClosureOwner(OwnershipInfo owned)
        => EscapingClosureTakesClosureOwnerEnabled
            && EscapingClosureOwnsCapturesEnabled
            && GeneralRcEnabled
            && owned is { RuntimeManaged: true, IsResource: false, IsResourceBearing: false, IsDropped: false, Type: { } type }
            && Prune(type) is TypeRef.TFun
            && !ContainsUnresolvedLayoutType(type, []);

    // A `let` bound to an arena closure that is the scope's result escapes with it, as a closure in
    // result position does.
    private (int Temp, TypeRef Type) LowerArenaLetValue(Expr.Let let, LoweredValueRequest request)
    {
        List<Expr.Call> calls = EnterEscapingLetValueCalls(let);
        List<Expr.Call> loopKeptCalls = EnterLoopKeptLetCalls(let);
        try
        {
            return LowerArenaLetValueCore(let, request);
        }
        finally
        {
            _loopKeptClosureCalls.ExceptWith(loopKeptCalls);
            LeaveEscapingLetValueCalls(let, calls);
        }
    }

    private (int Temp, TypeRef Type) LowerArenaLetValueCore(Expr.Let let, LoweredValueRequest request)
    {
        if (!IsDirectBindingResult(let.Body, let.Name))
        {
            return LowerEscapingLetAggregate(let, request);
        }

        (int Temp, TypeRef Type) value = WithEscapingArenaClosureCopies(let.Value, () => LowerExpr(let.Value, request).AsPair());
        KeepClosureOwnersOfArenaEscapingClosure(let.Value);
        return value;
    }

    // An arena closure stored into an escaping arena aggregate copies each counted owner it captures
    // into the arena. A counted closure is copied with its environment, running the twin of its label
    // (Lowering.ArenaClosureTwin.cs); with that rule off, the arena copy of a closure is the closure
    // cell only, its environment still the counted closure's, freed by the owner's release, so the
    // owner is moved into the arena closure instead.
    private int CopyArenaElementCapture(string capture, int captureTemp, TypeRef ownedType)
    {
        if (ownedType is TypeRef.TFun
            && LookupOwnedValue(capture) is { } owned
            && IsCapturedCountedClosureOwner(owned))
        {
            if (CanArenaCopyCapturedClosure(owned))
            {
                return EmitArenaClosureCaptureCopy(captureTemp, ownedType);
            }

            owned.ReleaseKind = ResourceReleaseKind.Moved;
            return captureTemp;
        }

        // A value the deep copy would share (a list of a recursive type) is copied by the copier that
        // shares nothing with it where there is one (a list of a self-recursive type, element by
        // element through the type's own copier; GRC_NO_ARENAELEMENTCAPTURESHARESNOTHING), and is
        // moved in the same way otherwise.
        if (Environment.GetEnvironmentVariable("GRC_NO_ARENAELEMENTCAPTURECOMPLETE") is null
            && !EmitDeepCopyIsComplete(ownedType))
        {
            if (Environment.GetEnvironmentVariable("GRC_NO_ARENAELEMENTCAPTURESHARESNOTHING") is null
                && ArenaCopySharesNothingValue(ownedType))
            {
                return EmitSharesNothingArenaCopy(captureTemp, ownedType);
            }

            // A second closure over a value the first took over reads it as the first does: the
            // value lives until the function's result is settled, and a copy made for it shared the
            // value's parts all the same.
            if (LookupOwnedValue(capture) is { } shared)
            {
                MoveOwnerIntoArenaClosure(shared);
                return captureTemp;
            }
        }

        return EmitDeepCopyBehindRelease(captureTemp, ownedType);
    }

    // The type of a captured name that is bound to a part of its owner (`y` of `y :: rest`, owned by
    // the list), null for the owner itself or a value of its type. The arena closure copied such a
    // part as a value of the owner's type, a string as the list holding it, and read past it
    // (GRC_NO_ARENAELEMENTPARTCAPTURE).
    private TypeRef? CapturedPartOfOwnerType(string capture)
        => Environment.GetEnvironmentVariable("GRC_NO_ARENAELEMENTPARTCAPTURE") is null
            && LookupOwnedValue(capture) is { Type: { } ownerType } owner
            && SlotBindingOf(capture) is { } binding
            && binding.Slot != owner.Slot
            && !string.Equals(Pretty(Prune(binding.Type)), Pretty(Prune(ownerType)), StringComparison.Ordinal)
                ? Prune(binding.Type)
                : null;

    // The part's arena copy; a part no copy covers is stored as it is and its owner is kept.
    private int CopyArenaElementPartCapture(string capture, int captureTemp, TypeRef partType)
    {
        if (CanArenaReset(partType))
        {
            return captureTemp;
        }

        if (!ContainsUnresolvedLayoutType(partType, []))
        {
            if (partType is TypeRef.TFun && ArenaClosureTwinEnabled && !HasFreeTypeVariables(partType))
            {
                return EmitArenaClosureCaptureCopy(captureTemp, partType);
            }

            if (ArgumentArenaCopySharesNothing(partType))
            {
                return EmitSharesNothingArenaCopy(captureTemp, partType);
            }
        }

        if (LookupOwnedValue(capture) is { IsDropped: false } owner)
        {
            MoveOwnerIntoArenaClosure(owner);
        }

        return captureTemp;
    }

    // An arena closure releases nothing, so a let's owner moved into one (`let rest = kept(n - 1) in
    // (given (u) -> len(rest)(u)) :: rest`, a list of closures, which has no arena copy of its own) was
    // released by nobody. The closure only borrows it, as one that captures any other value as it is
    // does: the end of the let settles the owner, waiting for a counted copy of the function's result
    // where the let's value may hold the closure (KeepOwnerBorrowedByEscapingArenaClosure). The body
    // reads the owner as before, so a part of the result that is the owner itself takes a reference of
    // its own. A name a pattern binds has no such end and is moved
    // (GRC_NO_MOVEDCAPTUREAWAITSRESULTCOPY).
    private void MoveOwnerIntoArenaClosure(OwnershipInfo owner)
    {
        if (owner.ReleaseKind == ResourceReleaseKind.None
            && !owner.PerceusPatternOwner
            && ArenaClosureOwnerKeptEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_MOVEDCAPTUREAWAITSRESULTCOPY") is null)
        {
            NoteUnlistedArenaClosureBorrow(owner);
            return;
        }

        owner.ReleaseKind = ResourceReleaseKind.Moved;
    }

    private (int Temp, TypeRef Type) LowerArenaEscapingResult(Expr body, LoweredValueRequest request)
    {
        (int Temp, TypeRef Type) escaping = WithEscapingArenaClosureCopies(body, () => LowerExpr(body, request).AsPair());
        KeepClosureOwnersOfArenaEscapingClosure(body);
        return escaping;
    }

    // Whether a closure stored into an escaping arena aggregate captures a reference-counted closure
    // owner: such a closure stays in the arena even when the owner's type is declined, and takes the
    // owner over (CopyArenaElementCapture).
    private bool CapturesCountedClosureOwner(Expr element)
    {
        List<Expr.Lambda> lambdas = [];
        CollectTerminalLambdas(element, lambdas);
        foreach (Expr.Lambda lambda in lambdas)
        {
            HashSet<string> bound = new(StringComparer.Ordinal) { lambda.ParamName };
            foreach (string name in FreeVars(lambda.Body, bound))
            {
                if (LookupOwnedValue(name) is { } owned && IsCapturedCountedClosureOwner(owned))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // A function's result closure (the later stage of a curried function) capturing a closure owner
    // of an enclosing function reads it through the function's own environment, once per call: it
    // cannot take that owner over, and marking it moved left the enclosing function never releasing
    // it. The enclosing function's own escape rules answer for a closure leaving the owner's scope
    // (GRC_NO_OUTERFRAMEESCAPINGCLOSUREOWNER).
    private bool IsOuterFrameClosureOwner(OwnershipInfo owned)
        => Environment.GetEnvironmentVariable("GRC_NO_OUTERFRAMEESCAPINGCLOSUREOWNER") is null
            && owned.FrameDepth < _lambdaDepth;

    // The arena closure escaping with a reference-counted closure owner of a declined type: the
    // owner is moved into the closure, which never releases it.
    private void KeepClosureOwnersOfArenaEscapingClosure(Expr body)
    {
        if (body is Expr.If conditional)
        {
            KeepClosureOwnersOfArenaEscapingClosure(conditional.Then);
            KeepClosureOwnersOfArenaEscapingClosure(conditional.Else);
            return;
        }

        if (body is not Expr.Lambda lambda)
        {
            return;
        }

        HashSet<string> bound = new(StringComparer.Ordinal) { lambda.ParamName };
        foreach (string name in FreeVars(lambda.Body, bound))
        {
            if (LookupOwnedValue(name) is { } owned
                && IsCapturedCountedClosureOwner(owned)
                && !IsArenaCopiedClosureOwner(lambda, owned)
                && !IsOuterFrameClosureOwner(owned))
            {
                owned.ReleaseKind = ResourceReleaseKind.Moved;
            }
        }
    }
}
