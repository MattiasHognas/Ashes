namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool AdoptedClosureLoopArgumentEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ADOPTEDCLOSURELOOPARG") is null;

    // A loop's reference-counted closure slot starts inactive: the first iteration's closure is the
    // caller's. The lambda's own argument slot is recorded as one the function adopts
    // (RecordRuntimeNormalizedTcoParamLabel), so a caller handing over a counted closure leaves it
    // to the callee; the slot starts active exactly when the hidden ownership flag says so, and the
    // back edge or the exit releases it.
    private int EmitClosureSlotEntryActive(int slot)
    {
        int activeTemp = NewTemp();
        if (slot != 1 || !AdoptedClosureLoopArgumentEnabled)
        {
            Emit(new IrInst.LoadConstInt(activeTemp, 0));
            return activeTemp;
        }

        int ownershipWordTemp = NewTemp();
        Emit(new IrInst.LoadArgumentOwnership(ownershipWordTemp));
        int maskTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(maskTemp, 1));
        Emit(new IrInst.AndInt(activeTemp, ownershipWordTemp, maskTemp));
        return activeTemp;
    }
}
