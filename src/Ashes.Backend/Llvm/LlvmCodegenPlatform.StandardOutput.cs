using Ashes.Backend.Llvm.Interop;

namespace Ashes.Backend.Llvm;

// Writes to standard output and standard error on Linux. One `write` may take a part of the bytes: a
// signal a server handles interrupts one that waits for room in a full pipe, and a descriptor another
// process of the terminal made non-blocking takes what fits and refuses the rest. The bytes left over
// are written by the next turn; an interrupted write is repeated, and a refused one waits for room.
// Any other error ends the attempt: nobody reads the text, and the print has no result to say so.
internal static partial class LlvmCodegen
{
    private const long LinuxErrnoInterrupted = 4;
    private const long LinuxErrnoTryAgain = 11;

    private static void EmitLinuxWriteAll(LlvmCodegenState state, long descriptor, LlvmValueHandle bytes, LlvmValueHandle length)
    {
        const string name = "__ashes_write_all";
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmTypeHandle type = LlvmApi.FunctionType(LlvmApi.VoidTypeInContext(state.Target.Context), [state.I64, state.I64, state.I64]);
        LlvmValueHandle function = LlvmApi.GetNamedFunction(state.Target.Module, name);
        if (function.Ptr == 0)
        {
            function = AddRuntimeFunction(state, name, type, ["noinline", "nounwind"], EmitLinuxWriteAllBody);
        }

        LlvmApi.BuildCall2(builder, type, function,
            [
                LlvmApi.ConstInt(state.I64, (ulong)descriptor, 0),
                LlvmApi.BuildPtrToInt(builder, bytes, state.I64, "write_all_bytes"),
                NormalizeToI64(state, length),
            ],
            "");
    }

    private static void EmitLinuxWriteAllBody(LlvmCodegenState state)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle descriptor = LlvmApi.GetParam(state.Function, 0);
        LlvmValueHandle Number(long value) => LlvmApi.ConstInt(state.I64, unchecked((ulong)value), 1);
        LlvmBasicBlockHandle Block(string name) => LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, name);
        LlvmBasicBlockHandle checkBlock = Block("write_all_check");
        LlvmBasicBlockHandle writeBlock = Block("write_all_write");
        LlvmBasicBlockHandle advanceBlock = Block("write_all_advance");
        LlvmBasicBlockHandle errorBlock = Block("write_all_error");
        LlvmBasicBlockHandle refusedBlock = Block("write_all_refused");
        LlvmBasicBlockHandle waitBlock = Block("write_all_wait");
        LlvmBasicBlockHandle doneBlock = Block("write_all_done");

        LlvmValueHandle cursorSlot = EmitEntryScratchSlot(state, state.I64, "write_all_cursor");
        LlvmValueHandle restSlot = EmitEntryScratchSlot(state, state.I64, "write_all_rest");
        LlvmValueHandle pollSlot = EmitEntryScratchSlot(state, state.I64, "write_all_poll");
        LlvmApi.BuildStore(builder, LlvmApi.GetParam(state.Function, 1), cursorSlot);
        LlvmApi.BuildStore(builder, LlvmApi.GetParam(state.Function, 2), restSlot);
        LlvmApi.BuildBr(builder, checkBlock);

        LlvmApi.PositionBuilderAtEnd(builder, checkBlock);
        LlvmValueHandle rest = LlvmApi.BuildLoad2(builder, state.I64, restSlot, "write_all_rest_value");
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Sgt, rest, Number(0), "write_all_has_rest"), writeBlock, doneBlock);

        LlvmApi.PositionBuilderAtEnd(builder, writeBlock);
        LlvmValueHandle cursor = LlvmApi.BuildLoad2(builder, state.I64, cursorSlot, "write_all_cursor_value");
        LlvmValueHandle written = EmitLinuxSyscall(state, SyscallWrite, descriptor, cursor, rest, "write_all_call");
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Sgt, written, Number(0), "write_all_took_bytes"), advanceBlock, errorBlock);

        LlvmApi.PositionBuilderAtEnd(builder, advanceBlock);
        LlvmApi.BuildStore(builder, LlvmApi.BuildAdd(builder, cursor, written, "write_all_next_cursor"), cursorSlot);
        LlvmApi.BuildStore(builder, LlvmApi.BuildSub(builder, rest, written, "write_all_next_rest"), restSlot);
        LlvmApi.BuildBr(builder, checkBlock);

        LlvmApi.PositionBuilderAtEnd(builder, errorBlock);
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, written, Number(-LinuxErrnoInterrupted), "write_all_interrupted"), checkBlock, refusedBlock);

        LlvmApi.PositionBuilderAtEnd(builder, refusedBlock);
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, written, Number(-LinuxErrnoTryAgain), "write_all_is_full"), waitBlock, doneBlock);

        // struct pollfd { int fd; short events = POLLOUT; short revents; }, without a time limit.
        LlvmApi.PositionBuilderAtEnd(builder, waitBlock);
        const long pollForOutput = 4L << 32;
        LlvmApi.BuildStore(builder, LlvmApi.BuildOr(builder, descriptor, Number(pollForOutput), "write_all_poll_entry"), pollSlot);
        EmitLinuxSyscall6(state, SyscallPpoll,
            LlvmApi.BuildPtrToInt(builder, pollSlot, state.I64, "write_all_poll_address"), Number(1), Number(0), Number(0), Number(8), Number(0), "write_all_poll_call");
        LlvmApi.BuildBr(builder, checkBlock);

        LlvmApi.PositionBuilderAtEnd(builder, doneBlock);
        LlvmApi.BuildRetVoid(builder);
    }
}
