using Ashes.Semantics;

namespace Ashes.Backend.Llvm;

internal static partial class LlvmCodegen
{
    /// <summary>
    /// With <c>ASHES_HANDOVER_MASK_STACK_TRACE=1</c>, prints one stderr line per function holding a
    /// hand-over mask cell in its frame (<see cref="IrInst.AllocStack.HandOverMaskCell"/>):
    /// <c>ashes-mask-stack &lt;label&gt; cells=N other-stack=M tail-self=S tail-other=O lost=L</c>, where the tail
    /// counts are the direct calls in return position, and <c>lost</c> counts those that would be
    /// guaranteed tail calls without the mask cells and are now only advisory. Generated code is unchanged.
    /// </summary>
    private static void TraceHandOverMaskStackCells(IrFunction function, bool isEntry)
    {
        if (Environment.GetEnvironmentVariable("ASHES_HANDOVER_MASK_STACK_TRACE") is null)
        {
            return;
        }

        List<IrInst> instructions = function.Instructions;
        int maskCells = 0;
        int otherStack = 0;
        foreach (IrInst instruction in instructions)
        {
            if (instruction is IrInst.AllocStack allocStack)
            {
                if (allocStack.HandOverMaskCell)
                {
                    maskCells++;
                }
                else
                {
                    otherStack++;
                }
            }
        }

        if (maskCells == 0)
        {
            return;
        }

        int tailSelf = 0;
        int tailOther = 0;
        for (int index = 0; index < instructions.Count; index++)
        {
            if (!isEntry && instructions[index] is IrInst.CallKnown call && CanEmitNativeTailCall(call, index, instructions))
            {
                if (string.Equals(call.FuncLabel, function.Label, StringComparison.Ordinal))
                {
                    tailSelf++;
                }
                else
                {
                    tailOther++;
                }
            }
        }

        int lost = otherStack == 0 ? tailSelf + tailOther : 0;
        Console.Error.WriteLine($"ashes-mask-stack {function.Label} cells={maskCells} other-stack={otherStack} tail-self={tailSelf} tail-other={tailOther} lost={lost}");
    }
}
