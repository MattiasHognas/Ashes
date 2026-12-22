namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool ToSpaceStageArgumentReleaseEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_TOSPACESTAGEARGUMENTRELEASE") is null;

    // A fresh argument a curry stage of a generic function was handed only as its persistent copy
    // (`k2(fresh(n))`, the parameter left quantified): the stage's closure keeps the copy, never the
    // source, so the caller's reference to the source is released after the call, as a saturated
    // call releases it. Parked in an owned slot instead, it waited for a function result holding
    // references of its own, and a stage returned as an arena closure never was one.
    private bool ReleaseToSpaceCopiedStageArgument(ConsumedRuntimeArgument argument, TypeRef valueType)
    {
        if (!ToSpaceStageArgumentReleaseEnabled || !argument.ToSpaceCopied || argument.AdoptionFlagTemp >= 0)
        {
            return false;
        }

        int slot = NewLocal();
        Emit(new IrInst.StoreLocal(slot, argument.Temp));
        EmitGeneralRcOwnedSlotDrops([new GeneralRcOwnedSlot(slot, valueType, Loop: null)]);
        return true;
    }
}
