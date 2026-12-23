namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A function whose body is a match whose one arm makes the closure it returns and whose other
    // arm stores no closure at all (a constrained function's entry matches its evidence record:
    // the arm that cannot match stores 0) returns that fresh closure from the one arm, and hands
    // it over when asked like a closure stored once (HandOverFreshClosureResult). Before, the
    // second store hid it: the caller asking for the closure whole copied it and left the original,
    // its environment and the references it holds, behind (`ap(pairUp)`, pairUp constrained and
    // capturing a counted value). The hand-over is skipped at run time for the null arm.
    private static bool FreshClosureBesideNullArmEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_FRESHCLOSUREBESIDENULLARM") is null;

    private bool IsFreshClosureBesideNullArm(int temp, out bool besideNullArm)
    {
        besideNullArm = false;
        if (!FreshClosureBesideNullArmEnabled || DefinitionOf(temp) is not IrInst.LoadLocal { Slot: int slot })
        {
            return false;
        }

        List<IrInst.StoreLocal> stores = [.. _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == slot)];
        int fresh = stores.Count(store => IsFreshRuntimeManagedClosure(store.Source, 1));
        int nulls = stores.Count(store => DefinitionOf(store.Source) is IrInst.LoadConstInt { Value: 0 });
        besideNullArm = (fresh == 1 || (fresh > 1 && SeveralFreshClosureArmsEnabled)) && nulls >= 1 && fresh + nulls == stores.Count;
        return besideNullArm;
    }

    private void EmitJumpIfNullClosureResult(int resultTemp, string keepLabel)
    {
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int presentTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(presentTemp, resultTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, keepLabel));
    }
}
