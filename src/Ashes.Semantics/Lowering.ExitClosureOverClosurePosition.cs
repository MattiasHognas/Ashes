using Ashes.Frontend;

namespace Ashes.Semantics;

// A loop's exit that is a closure literal over one of the loop's closure positions and something
// else (`then let xs = build(n)([]) in given (u) -> joinAll(f(Unit))(xs)`, f rebuilt by the self-call)
// is built in the arena and stored the position's closure bare. Where the self-calls hand counted
// closures on, the loop holds the position counted and releases it at the exit, so once an iteration
// had replaced the caller's closure the literal pointed into a freed one. The literal now stores
// an arena copy of the closure when it is counted, running the twin of its label, or takes a
// reference of its own where there is no copy. The position is found counted only once the
// self-calls are lowered, which may be after the exit, so the literal asks at run time; a position
// every self-call hands on unchanged is never counted (GRC_NO_EXITCLOSUREOVERCLOSUREPOSITION).
public sealed partial class Lowering
{
    private bool TryCopyClosurePositionCapture(Expr.Lambda lambda, string capture, int captureTemp, LoweredValueRequest request, out int copyTemp)
    {
        copyTemp = -1;
        if (Environment.GetEnvironmentVariable("GRC_NO_EXITCLOSUREOVERCLOSUREPOSITION") is not null
            || !ArenaClosureTwinEnabled
            || !GeneralRcEnabled
            || _inCoroutineBody
            || request.EmitsRuntime(LoweredValueRuntimeRepresentation.Closure)
            || _tcoCtx is not { } tco
            || Lookup(capture) is not Binding.Local { Slot: int slot, Type: { } captureType }
            || LookupOwnedValue(capture) is not null
            || !tco.ParamSlots.Contains(slot)
            || Prune(captureType) is not TypeRef.TFun function
            || ContainsUnresolvedLayoutType(function, [])
            || !IsLoopExitLeaf(tco, lambda)
            || !SelfCallReplacesPosition(tco, tco.ParamSlots.IndexOf(slot)))
        {
            return false;
        }

        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, captureTemp));
        string doneLabel = NewLabel("closure_position_capture_done");
        EmitSkipUnlessReferenceCounted(captureTemp, doneLabel);
        Emit(new IrInst.StoreLocal(resultSlot, EmitArenaClosureCaptureCopy(captureTemp, function)));
        Emit(new IrInst.Label(doneLabel));
        copyTemp = NewTemp();
        Emit(new IrInst.LoadLocal(copyTemp, resultSlot));
        return true;
    }

    private static bool SelfCallReplacesPosition(TcoContext tco, int position)
        => tco.Body is { } body
            && position < tco.ParamNames.Count
            && SelfCallArguments(body, tco)?.All(arguments => arguments.Count > position && IsNamed(arguments[position], tco.ParamNames[position])) != true;
}
