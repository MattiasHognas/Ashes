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
        if (Environment.GetEnvironmentVariable("GRC_NO_ARENASUCCESSORLETCLOSURECAPTURE") is not null
            || !ArenaSuccessorClosureParameterCopyEnabled
            || !ArenaClosureTwinEnabled
            || !GeneralRcEnabled
            || _inCoroutineBody
            || _collectInferredTraitElaboration
            || request.EmitsRuntime(LoweredValueRuntimeRepresentation.Closure)
            || _tcoCtx is null
            || FillsCapturesOfUnenteredLoop
            || _tcoArgumentDestination is null
            || LookupOwnedValue(capture) is not
            {
                RuntimeManaged: true,
                IsResource: false,
                IsResourceBearing: false,
                IsDropped: false,
                Type: { } ownedType,
            } owner
            || owner.FrameDepth != _lambdaDepth
            || Prune(ownedType) is not TypeRef.TFun function
            || ContainsUnresolvedLayoutType(function, [])
            || HasFreeTypeVariables(function))
        {
            return false;
        }

        _arenaSuccessorCopiedOwners.Add(owner);
        EmitClosureReferenceKeptBesideLoop(captureTemp, function);
        NoteSuccessorClosureCaptureNotBare(lambda, capture);
        return true;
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
    private void EmitClosureReferenceKeptBesideLoop(int closureTemp, TypeRef.TFun function)
    {
        string doneLabel = NewLabel("let_closure_capture_not_counted");
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, closureTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, doneLabel));
        Emit(new IrInst.RcDup(NewTemp(), closureTemp, RuntimeManaged: true));
        KeepOwnerBehindArenaValue(closureTemp, function, closureTemp);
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
