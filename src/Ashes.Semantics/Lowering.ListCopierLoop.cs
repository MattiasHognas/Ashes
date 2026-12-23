namespace Ashes.Semantics;

// The deep copier of a list called itself for the tail and built the cell behind the call, one stack
// frame per cell: a list of 250,000 records copied into the arena overflowed the default stack. It
// walks the list instead and links each fresh cell behind the one before it, which nothing else can
// reach until the copier returns (GRC_NO_LISTCOPIERLOOP).
public sealed partial class Lowering
{
    private static bool ListCopierLoopEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_LISTCOPIERLOOP") is null;

    private void EmitListDeepCopierLoop(string label, TypeRef elementType)
    {
        int headOffset = HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListHeadIndex);
        int tailOffset = HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex);
        NewLocal(); // slot 0: env (implicit)
        int cursorSlot = NewLocal(); // slot 1: the list to copy (implicit), then its next cell
        int firstSlot = NewLocal();
        int lastSlot = NewLocal();
        int nilTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(nilTemp, 0));
        Emit(new IrInst.StoreLocal(firstSlot, nilTemp));
        Emit(new IrInst.StoreLocal(lastSlot, nilTemp));

        Emit(new IrInst.Label($"{label}_next"));
        int cursorTemp = NewTemp();
        Emit(new IrInst.LoadLocal(cursorTemp, cursorSlot));
        EmitJumpIfNil(cursorTemp, $"{label}_done");
        int headTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(headTemp, cursorTemp, headOffset));
        int copiedHead = EmitDeepCopy(headTemp, elementType);
        int cellTemp = NewTemp();
        Emit(new IrInst.Alloc(cellTemp, HeapLayouts.List.FixedAllocationSizeBytes));
        Emit(new IrInst.StoreMemOffset(cellTemp, headOffset, copiedHead));
        int endTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(endTemp, 0));
        Emit(new IrInst.StoreMemOffset(cellTemp, tailOffset, endTemp));

        int lastTemp = NewTemp();
        Emit(new IrInst.LoadLocal(lastTemp, lastSlot));
        EmitJumpIfNil(lastTemp, $"{label}_first");
        Emit(new IrInst.StoreMemOffset(lastTemp, tailOffset, cellTemp));
        Emit(new IrInst.Jump($"{label}_linked"));
        Emit(new IrInst.Label($"{label}_first"));
        Emit(new IrInst.StoreLocal(firstSlot, cellTemp));
        Emit(new IrInst.Label($"{label}_linked"));
        Emit(new IrInst.StoreLocal(lastSlot, cellTemp));
        int tailTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(tailTemp, cursorTemp, tailOffset));
        Emit(new IrInst.StoreLocal(cursorSlot, tailTemp));
        Emit(new IrInst.Jump($"{label}_next"));

        Emit(new IrInst.Label($"{label}_done"));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, firstSlot));
        Emit(new IrInst.Return(resultTemp));
    }

    private void EmitJumpIfNil(int temp, string nilLabel)
    {
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int presentTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(presentTemp, temp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, nilLabel));
    }
}
