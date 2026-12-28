using Ashes.Backend.Llvm.Interop;
using Ashes.Semantics;

namespace Ashes.Backend.Llvm;

/// <summary>
/// The check for a reference taken or released on a freed cell (compiling with ASHES_RC_POISON=1).
/// A freed block's count word holds its free-list link, so a second release of the cell read the
/// link as a count above 1, stored it less one and went on: nothing crashed, the live-cell count
/// did not change, and the poisoned payload was never read. No count comes near a region address,
/// so a count word of 0, or above any real count, names a freed cell; the program then writes
/// <c>freed cell used</c> to standard error and ends with exit code 134. A block already handed to a
/// new owner looks live again; with ASHES_RC_POISON=2 freed blocks are never handed out again, which
/// shows those too at the cost of memory growing with every release.
/// </summary>
internal static partial class LlvmCodegen
{
    private const ulong RuntimeRcLargestRealCount = 1UL << 32;

    private static bool RcPoisonEnabled
        => Environment.GetEnvironmentVariable("ASHES_RC_POISON") is "1" or "2";

    private static bool RcQuarantineEnabled
        => string.Equals(Environment.GetEnvironmentVariable("ASHES_RC_POISON"), "2", StringComparison.Ordinal);

    // `count` is a cell's count word, known not to be the immortal sentinel.
    private static void EmitFreedCellCheck(LlvmCodegenState state, LlvmValueHandle count, string name)
    {
        if (!RcPoisonEnabled)
        {
            return;
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        // One less than a real count is below the bound, and 0 wraps to the largest word.
        LlvmValueHandle isFreed = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ugt,
            LlvmApi.BuildSub(builder, count, LlvmApi.ConstInt(state.I64, 1, 0), name + "_freed_probe"),
            LlvmApi.ConstInt(state.I64, RuntimeRcLargestRealCount, 0), name + "_freed");
        LlvmBasicBlockHandle freedBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, name + "_freed_cell");
        LlvmBasicBlockHandle liveBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, name + "_live_cell");
        LlvmApi.BuildCondBr(builder, isFreed, freedBlock, liveBlock);

        LlvmApi.PositionBuilderAtEnd(builder, freedBlock);
        EmitPoisonedBuildAbort(state, "freed cell used\n");
        LlvmApi.PositionBuilderAtEnd(builder, liveBlock);
    }

    // Ends the program at the use, in a function of its own, so a site costs a call.
    private static void EmitPoisonedBuildAbort(LlvmCodegenState state, string message)
    {
        if (IsLinuxFlavor(state.Flavor))
        {
            EmitCallOfExitingFunction(state, "__ashes_abort_" + FunctionNameOfText(message), function => EmitPoisonedBuildAbortBody(function, message));
        }
        else
        {
            EmitPanic(state, EmitStackStringObject(state, message));
        }
    }

    private static void EmitPoisonedBuildAbortBody(LlvmCodegenState state, string message)
    {
        byte[] text = new byte[(message.Length + sizeof(ulong) - 1) / sizeof(ulong) * sizeof(ulong)];
        System.Text.Encoding.ASCII.GetBytes(message, text);
        LlvmValueHandle messageTemp = EmitStackAlloc(state, text.Length, "freed_cell_message");
        for (int offset = 0; offset < text.Length; offset += sizeof(ulong))
        {
            ulong word = System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(text.AsSpan(offset));
            StoreMemory(state, messageTemp, offset, LlvmApi.ConstInt(state.I64, word, 0), "freed_cell_text");
        }

        EmitLinuxSyscall(state, SyscallWrite, LlvmApi.ConstInt(state.I64, 2, 0), messageTemp,
            LlvmApi.ConstInt(state.I64, (ulong)message.Length, 0), "freed_cell_write");
        EmitExit(state, LlvmApi.ConstInt(state.I64, 134, 0));
    }
}
