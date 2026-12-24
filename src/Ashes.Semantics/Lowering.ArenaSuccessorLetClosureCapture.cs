using Ashes.Frontend;

namespace Ashes.Semantics;

// A closure literal handed to the next iteration that stays in the arena and captures a counted
// closure a let of the iteration owns (`let next = mk(3) in go(i - 1)(given (x) -> next(x) + i)`)
// stored the let's closure bare. The let ends at the back edge while the wrapper lives on, so the
// let's reference could be released by no one, and a closure the same position parked earlier was
// kept to the end because the wrapper named a counted closure bare. The wrapper stores what it
// stores the counted closure with a reference of its own, which a list beside the loop owns until
// the loop returns or hands on with a result that reaches the closure, as for a captured closure
// parameter that has no arena copy (Lowering.ArenaSuccessorClosureParameterCopy.cs). The let then
// releases its own reference as any let does (GRC_NO_ARENASUCCESSORLETCLOSURECAPTURE).
public sealed partial class Lowering
{
    private bool TryCopyArenaSuccessorLetClosureCapture(Expr.Lambda lambda, string capture, int captureTemp, LoweredValueRequest request, out int copyTemp)
    {
        copyTemp = captureTemp;
        if (LetOwnerCapturedByArenaSuccessor(capture, request) is not { } owner
            || Prune(owner.Type!) is not TypeRef.TFun function)
        {
            return false;
        }

        KeepLetCaptureBesideLoop(lambda, capture, captureTemp, owner, function);
        return true;
    }

    // The same for a tuple, a list, a record or a constructor holding a closure (`let p = pair(f)(mk(1))
    // in go(i - 1)(given (x) -> both(p)(x))`), which has no arena copy that is whole: the back edge kept
    // the let's reference for the wrapper, and copied the wrapper with a reference of its own, so the
    // value was left behind every round (GRC_NO_ARENASUCCESSORLETHOLDERCAPTURE). A name for a part of the
    // let's value (`match mk(i) with | f :: _ -> go(i - 1)(given (x) -> f(x))`) resolves to the same owner,
    // whose type is not the captured value's.
    private bool TryKeepArenaSuccessorLetHolderCapture(Expr.Lambda lambda, string capture, int captureTemp, LoweredValueRequest request, out int keptTemp)
    {
        keptTemp = captureTemp;
        if (Environment.GetEnvironmentVariable("GRC_NO_ARENASUCCESSORLETHOLDERCAPTURE") is not null
            || !_arenaSuccessorClosureLambdas.Contains(lambda)
            || _ownershipAliases.ContainsKey(capture)
            || LetOwnerCapturedByArenaSuccessor(capture, request) is not { PerceusPatternOwner: false } owner
            || Prune(owner.Type!) is TypeRef.TFun
            || !TypeMayHoldClosure(Prune(owner.Type!))
            || !IsKeptOwnerReleasableType(owner.Type!))
        {
            return false;
        }

        KeepLetCaptureBesideLoop(lambda, capture, captureTemp, owner, Prune(owner.Type!));
        return true;
    }

    private OwnershipInfo? LetOwnerCapturedByArenaSuccessor(string capture, LoweredValueRequest request)
        => Environment.GetEnvironmentVariable("GRC_NO_ARENASUCCESSORLETCLOSURECAPTURE") is null
            && ArenaSuccessorClosureParameterCopyEnabled
            && ArenaClosureTwinEnabled
            && GeneralRcEnabled
            && !_inCoroutineBody
            && !_collectInferredTraitElaboration
            && !request.EmitsRuntime(LoweredValueRuntimeRepresentation.Closure)
            && _tcoCtx is not null
            && !FillsCapturesOfUnenteredLoop
            && _tcoArgumentDestination is not null
            && LookupOwnedValue(capture) is
            {
                RuntimeManaged: true,
                IsResource: false,
                IsResourceBearing: false,
                IsDropped: false,
                Type: { } ownedType,
            } owner
            && owner.FrameDepth == _lambdaDepth
            && !ContainsUnresolvedLayoutType(Prune(ownedType), [])
            && !HasFreeTypeVariables(Prune(ownedType))
                ? owner
                : null;

    private void KeepLetCaptureBesideLoop(Expr.Lambda lambda, string capture, int captureTemp, OwnershipInfo owner, TypeRef type)
    {
        _arenaSuccessorCopiedOwners.Add(owner);
        EmitReferenceKeptBesideLoop(captureTemp, type);
        NoteSuccessorClosureCaptureNotBare(lambda, capture);
    }

    // A local recursive function's loop context is set before the function's own closure is built, so
    // while that closure's captures are read the current context is a loop whose body has not begun,
    // and the code goes into the enclosing function. A slot noted for the loop there (`let round v =
    // let g = hold(v) in let recursive go n acc = .. g(1) ..`, spliced into a loop's successor)
    // was released at the local function's back edge, out of a frame that has no such slot
    // (GRC_NO_UNENTEREDLOOPCAPTURE).
    private bool FillsCapturesOfUnenteredLoop
        => _tcoCtx is { BodyLabel.Length: 0 }
            && Environment.GetEnvironmentVariable("GRC_NO_UNENTEREDLOOPCAPTURE") is null;

    // The loop whose body the code being emitted belongs to.
    private TcoContext? LoopOfCurrentFrame()
        => _tcoCtx is { BodyLabel.Length: 0 } unentered
            ? unentered.EnclosingDepth == _lambdaDepth ? unentered.EnclosingLoop : null
            : _tcoCtx;

    // No arena copy is taken: the let's closure may be built over the loop's closure parameters
    // (`let next = both(f)(g)`), and copying such a chain on every iteration copies all of it again.
    private void EmitReferenceKeptBesideLoop(int captureTemp, TypeRef type)
    {
        string doneLabel = NewLabel("let_closure_capture_not_counted");
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, captureTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, doneLabel));
        Emit(new IrInst.RcDup(NewTemp(), captureTemp, RuntimeManaged: true));
        KeepOwnerBehindArenaValue(captureTemp, type, captureTemp);
        Emit(new IrInst.Label(doneLabel));
    }

    private void NoteSuccessorClosureCaptureNotBare(Expr.Lambda lambda, string capture)
    {
        if (!_arenaCopiedClosureParameterCaptures.TryGetValue(lambda, out HashSet<string>? copied))
        {
            copied = new HashSet<string>(StringComparer.Ordinal);
            _arenaCopiedClosureParameterCaptures[lambda] = copied;
        }

        copied.Add(capture);
    }
}
