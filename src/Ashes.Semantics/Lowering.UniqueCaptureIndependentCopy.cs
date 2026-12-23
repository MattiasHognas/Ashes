namespace Ashes.Semantics;

// A closure copied into the arena is copied with its environment, and a captured list has no bound
// on its size: a closure over one new cell on a list its caller keeps (`let ys = push("q")(big) in
// given (k) -> ..`), copied once per iteration, copied the whole list every time, memory quadratic in
// the loop's length. Such a capture is copied only when the closure alone owns every cell of it
// (Lowering.SoleOwnerCopy.cs), when the copy costs no more than building it did, or when it is small
// (Lowering.SmallValueCopy.cs), when it costs a constant. A long one sharing a cell has no copy, and
// the closure is kept as one whose label has none is (GRC_NO_SOLEOWNERCAPTURECOPY).
//
// An independent copy of a returned closure (Lowering.IndependentResultCopy.cs) took no such capture
// at all, and so kept the whole result of a call whose parts the closure captures (`match
// store(maker(i)) with | (box, n) -> given (k) -> lengths(box.items)(k + n)`). It takes one under the
// same test (GRC_NO_UNIQUECAPTURECOPY). A value in the arena may be anyone's, so nothing shows the
// closure owns it alone, and it is copied only when it is small: the record a loop's returned closure
// stores as an arena copy (Lowering.LoopExitClosureCapture.cs) made the caller keep everything it had
// built the loop's argument from (GRC_NO_SMALLARENACAPTURECOPY).
public sealed partial class Lowering
{
    private static bool SmallArenaCaptureCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_SMALLARENACAPTURECOPY") is null;

    private static bool UniqueCaptureCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_UNIQUECAPTURECOPY") is null;

    private static bool SoleOwnerCaptureCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_SOLEOWNERCAPTURECOPY") is null;

    private bool HasIndependentCaptureCopy(TypeRef capture)
        => HasReturnedAggregateCopy(capture, 1) || IsUnboundedCapture(capture) && UniqueCaptureCopyEnabled && ArenaCopySharesNothingValue(capture);

    // A capture whose size its type does not bound.
    private bool IsUnboundedCapture(TypeRef type)
        => type is not (TypeRef.TBytes or TypeRef.TBigInt) && !HasReturnedAggregateCopy(type, 1);

    private void EmitJumpUnlessCaptureSolelyOwned(int captureTemp, TypeRef type, string noCopyLabel)
    {
        if (!IsUnboundedCapture(type) || !_independentCopierActive && !SoleOwnerCaptureCopyEnabled)
        {
            return;
        }

        string ownedLabel = NewLabel("capture_solely_owned");
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int presentTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(presentTemp, captureTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, ownedLabel));
        string sharedLabel = NewLabel("capture_shared");
        if (_independentCopierActive)
        {
            EmitSkipUnlessReferenceCounted(captureTemp, SmallArenaCaptureCopyEnabled ? sharedLabel : noCopyLabel);
        }

        EmitSkipUnlessSoleOwner(captureTemp, type, sharedLabel);
        Emit(new IrInst.Jump(ownedLabel));
        Emit(new IrInst.Label(sharedLabel));
        EmitSkipUnlessSmall(captureTemp, type, noCopyLabel);
        Emit(new IrInst.Label(ownedLabel));
    }
}
