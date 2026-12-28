using Ashes.Backend.Llvm.Interop;

namespace Ashes.Backend.Llvm;

internal static partial class LlvmCodegen
{
    private const string WindowsAppendArgumentName = "__ashes_windows_append_argument";

    /// <summary>
    /// The command line of a Windows process in UTF-16. Windows passes one text and the program
    /// splits it, so an argument that is empty or holds a blank or a quote is quoted by the rules
    /// of <c>CommandLineToArgvW</c>, and every program that splits by them gets the list the caller
    /// gave. The other arguments are written as they are: <c>cmd.exe</c> does not take a quoted
    /// <c>/c</c>. The program's name is always quoted; no file name holds a quote.
    /// </summary>
    private static LlvmValueHandle EmitWindowsSpawnProcessBuildCommandLine(LlvmCodegenState state, LlvmValueHandle exeRef, LlvmValueHandle argsRef)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle One(ulong value) => LlvmApi.ConstInt(state.I64, value, 0);

        // Quoted, an argument has at most two bytes for each of its own and the two quotes; one
        // blank goes before it. The name has its quotes and the text its terminator.
        LlvmValueHandle sizeSlot = EmitEntryScratchSlot(state, state.I64, "spawn_w_cmd_size");
        LlvmValueHandle exeLength = LoadStringLength(state, exeRef, "spawn_w_exe_len");
        LlvmApi.BuildStore(builder, LlvmApi.BuildAdd(builder, exeLength, One(3), "spawn_w_cmd_base"), sizeSlot);
        EmitWindowsForEachArgument(state, argsRef, "spawn_w_measure", argument =>
        {
            LlvmValueHandle quoted = LlvmApi.BuildAdd(builder, LlvmApi.BuildMul(builder, LoadStringLength(state, argument, "spawn_w_arg_len"), One(2), "spawn_w_arg_twice"), One(3), "spawn_w_arg_room");
            LlvmApi.BuildStore(builder, LlvmApi.BuildAdd(builder, LlvmApi.BuildLoad2(builder, state.I64, sizeSlot, "spawn_w_cmd_size_before"), quoted, "spawn_w_cmd_size_next"), sizeSlot);
        });

        LlvmValueHandle size = LlvmApi.BuildLoad2(builder, state.I64, sizeSlot, "spawn_w_cmd_size_value");
        LlvmValueHandle line = LlvmApi.BuildIntToPtr(builder, EmitAllocDynamic(state, size), state.I8Ptr, "spawn_w_cmd_ptr");
        LlvmValueHandle quote = LlvmApi.ConstInt(state.I8, (byte)'"', 0);
        LlvmApi.BuildStore(builder, quote, line);
        EmitCopyBytes(state, LlvmApi.BuildGEP2(builder, state.I8, line, [One(1)], "spawn_w_cmd_name"), GetStringBytesPointer(state, exeRef, "spawn_w_exe_bytes"), exeLength, "spawn_w_cmd_name_copy");
        LlvmApi.BuildStore(builder, quote, LlvmApi.BuildGEP2(builder, state.I8, line, [LlvmApi.BuildAdd(builder, exeLength, One(1), "spawn_w_cmd_name_end")], "spawn_w_cmd_name_quote"));

        LlvmValueHandle lengthSlot = EmitEntryScratchSlot(state, state.I64, "spawn_w_cmd_len");
        LlvmApi.BuildStore(builder, LlvmApi.BuildAdd(builder, exeLength, One(2), "spawn_w_cmd_after_name"), lengthSlot);
        (LlvmValueHandle append, LlvmTypeHandle appendType) = EmitOrGetWindowsAppendArgument(state);
        EmitWindowsForEachArgument(state, argsRef, "spawn_w_append", argument =>
        {
            LlvmValueHandle before = LlvmApi.BuildLoad2(builder, state.I64, lengthSlot, "spawn_w_cmd_len_before");
            LlvmValueHandle next = LlvmApi.BuildCall2(builder, appendType, append,
                [line, before, GetStringBytesPointer(state, argument, "spawn_w_arg_bytes"), LoadStringLength(state, argument, "spawn_w_arg_append_len")], "spawn_w_cmd_len_next");
            LlvmApi.BuildStore(builder, next, lengthSlot);
        });

        LlvmValueHandle length = LlvmApi.BuildLoad2(builder, state.I64, lengthSlot, "spawn_w_cmd_len_value");
        LlvmApi.BuildStore(builder, LlvmApi.ConstInt(state.I8, 0, 0), LlvmApi.BuildGEP2(builder, state.I8, line, [length], "spawn_w_cmd_end"));
        return EmitWindowsWideCString(state, line, LlvmApi.BuildAdd(builder, length, One(1), "spawn_w_cmd_capacity"), "spawn_w_cmd").Pointer;
    }

    private static void EmitWindowsForEachArgument(LlvmCodegenState state, LlvmValueHandle argsRef, string prefix, Action<LlvmValueHandle> emitBody)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle cursorSlot = EmitEntryScratchSlot(state, state.I64, prefix + "_cursor");
        LlvmApi.BuildStore(builder, argsRef, cursorSlot);
        LlvmBasicBlockHandle checkBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_check");
        LlvmBasicBlockHandle bodyBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_body");
        LlvmBasicBlockHandle doneBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, prefix + "_done");
        LlvmApi.BuildBr(builder, checkBlock);

        LlvmApi.PositionBuilderAtEnd(builder, checkBlock);
        LlvmValueHandle cursor = LlvmApi.BuildLoad2(builder, state.I64, cursorSlot, prefix + "_cell");
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, cursor, LlvmApi.ConstInt(state.I64, 0, 0), prefix + "_is_nil"), doneBlock, bodyBlock);

        LlvmApi.PositionBuilderAtEnd(builder, bodyBlock);
        emitBody(LoadListHead(state, cursor, prefix + "_head"));
        LlvmApi.BuildStore(builder, LoadListTail(state, cursor, prefix + "_tail"), cursorSlot);
        LlvmApi.BuildBr(builder, checkBlock);

        LlvmApi.PositionBuilderAtEnd(builder, doneBlock);
    }

    /// <summary>
    /// <c>append(line, length, bytes, count)</c> writes a blank and the argument at the length and
    /// returns the new length. Within quotes a run of backslashes is doubled where a quote follows
    /// it, the closing one included, and a quote of the argument gets one backslash more; other
    /// backslashes stand for themselves.
    /// </summary>
    private static (LlvmValueHandle Function, LlvmTypeHandle Type) EmitOrGetWindowsAppendArgument(LlvmCodegenState state)
    {
        LlvmTypeHandle type = LlvmApi.FunctionType(state.I64, [state.I8Ptr, state.I64, state.I8Ptr, state.I64]);
        LlvmValueHandle existing = LlvmApi.GetNamedFunction(state.Target.Module, WindowsAppendArgumentName);
        if (existing.Ptr != 0)
        {
            return (existing, type);
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmBasicBlockHandle saved = LlvmApi.GetInsertBlock(builder);
        LlvmValueHandle function = LlvmApi.AddFunction(state.Target.Module, WindowsAppendArgumentName, type);
        LlvmApi.SetLinkage(function, LlvmLinkage.Internal);
        LlvmApi.PositionBuilderAtEnd(builder, LlvmApi.AppendBasicBlockInContext(state.Target.Context, function, "entry"));
        var writer = new WindowsArgumentWriter(
            state,
            function,
            LlvmApi.BuildAlloca(builder, state.I64, "append_length"),
            LlvmApi.BuildAlloca(builder, state.I64, "append_index"),
            LlvmApi.BuildAlloca(builder, state.I64, "append_slashes"),
            LlvmApi.BuildAlloca(builder, state.I64, "append_slashes_left"));
        LlvmApi.BuildStore(builder, LlvmApi.GetParam(function, 1), writer.LengthSlot);
        writer.Write(LlvmApi.ConstInt(state.I8, (byte)' ', 0));

        LlvmBasicBlockHandle plainBlock = writer.Block("append_plain");
        LlvmBasicBlockHandle quotedBlock = writer.Block("append_quoted");
        EmitWindowsArgumentNeedsQuotes(writer, plainBlock, quotedBlock);

        LlvmApi.PositionBuilderAtEnd(builder, plainBlock);
        LlvmValueHandle count = LlvmApi.GetParam(function, 3);
        LlvmValueHandle start = writer.Load(writer.LengthSlot);
        writer.ForEachByte("append_plain", (value, next) =>
        {
            writer.Write(value);
            LlvmApi.BuildBr(builder, next);
        });
        LlvmApi.BuildRet(builder, LlvmApi.BuildAdd(builder, start, count, "append_plain_length"));

        LlvmApi.PositionBuilderAtEnd(builder, quotedBlock);
        EmitWindowsQuotedArgument(writer);
        LlvmApi.PositionBuilderAtEnd(builder, saved);
        return (function, type);
    }

    // Goes to quotedBlock for an empty argument and at the first blank, tab, line end or quote.
    private static void EmitWindowsArgumentNeedsQuotes(WindowsArgumentWriter writer, LlvmBasicBlockHandle plainBlock, LlvmBasicBlockHandle quotedBlock)
    {
        LlvmBuilderHandle builder = writer.State.Target.Builder;
        LlvmBasicBlockHandle scanBlock = writer.Block("append_scan");
        LlvmApi.BuildCondBr(builder,
            LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, LlvmApi.GetParam(writer.Function, 3), LlvmApi.ConstInt(writer.State.I64, 0, 0), "append_empty"),
            quotedBlock, scanBlock);

        LlvmApi.PositionBuilderAtEnd(builder, scanBlock);
        writer.ForEachByte("append_scan", (value, next) =>
        {
            LlvmValueHandle special = writer.Is(value, ' ');
            foreach (char separator in "\t\n\v\"")
            {
                special = LlvmApi.BuildOr(builder, special, writer.Is(value, separator), "append_special");
            }

            LlvmApi.BuildCondBr(builder, special, quotedBlock, next);
        });
        LlvmApi.BuildBr(builder, plainBlock);
    }

    private static void EmitWindowsQuotedArgument(WindowsArgumentWriter writer)
    {
        LlvmCodegenState state = writer.State;
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle zero = LlvmApi.ConstInt(state.I64, 0, 0);
        LlvmValueHandle one = LlvmApi.ConstInt(state.I64, 1, 0);
        LlvmValueHandle quote = LlvmApi.ConstInt(state.I8, (byte)'"', 0);
        writer.Write(quote);
        LlvmApi.BuildStore(builder, zero, writer.SlashesSlot);
        writer.ForEachByte("append_quoted", (value, next) =>
        {
            LlvmBasicBlockHandle slashBlock = writer.Block("append_slash");
            LlvmBasicBlockHandle otherBlock = writer.Block("append_other");
            LlvmBasicBlockHandle quoteBlock = writer.Block("append_quote");
            LlvmBasicBlockHandle endRunBlock = writer.Block("append_end_run");
            LlvmApi.BuildCondBr(builder, writer.Is(value, '\\'), slashBlock, otherBlock);

            LlvmApi.PositionBuilderAtEnd(builder, slashBlock);
            LlvmApi.BuildStore(builder, LlvmApi.BuildAdd(builder, writer.Load(writer.SlashesSlot), one, "append_slashes_next"), writer.SlashesSlot);
            writer.Write(value);
            LlvmApi.BuildBr(builder, next);

            LlvmApi.PositionBuilderAtEnd(builder, otherBlock);
            LlvmApi.BuildCondBr(builder, writer.Is(value, '"'), quoteBlock, endRunBlock);

            LlvmApi.PositionBuilderAtEnd(builder, quoteBlock);
            writer.WriteSlashes(LlvmApi.BuildAdd(builder, writer.Load(writer.SlashesSlot), one, "append_quote_slashes"));
            LlvmApi.BuildBr(builder, endRunBlock);

            LlvmApi.PositionBuilderAtEnd(builder, endRunBlock);
            LlvmApi.BuildStore(builder, zero, writer.SlashesSlot);
            writer.Write(value);
            LlvmApi.BuildBr(builder, next);
        });
        writer.WriteSlashes(writer.Load(writer.SlashesSlot));
        writer.Write(quote);
        LlvmApi.BuildRet(builder, writer.Load(writer.LengthSlot));
    }

    // The slots and the small steps of the append function's body.
    private sealed record WindowsArgumentWriter(
        LlvmCodegenState State,
        LlvmValueHandle Function,
        LlvmValueHandle LengthSlot,
        LlvmValueHandle IndexSlot,
        LlvmValueHandle SlashesSlot,
        LlvmValueHandle SlashesLeftSlot)
    {
        private LlvmBuilderHandle Builder => State.Target.Builder;

        public LlvmBasicBlockHandle Block(string name) => LlvmApi.AppendBasicBlockInContext(State.Target.Context, Function, name);

        public LlvmValueHandle Load(LlvmValueHandle slot) => LlvmApi.BuildLoad2(Builder, State.I64, slot, "append_value");

        public LlvmValueHandle Is(LlvmValueHandle value, char character)
            => LlvmApi.BuildICmp(Builder, LlvmIntPredicate.Eq, value, LlvmApi.ConstInt(State.I8, character, 0), "append_is");

        public void Write(LlvmValueHandle value)
        {
            LlvmValueHandle length = Load(LengthSlot);
            LlvmApi.BuildStore(Builder, value, LlvmApi.BuildGEP2(Builder, State.I8, LlvmApi.GetParam(Function, 0), [length], "append_at"));
            LlvmApi.BuildStore(Builder, LlvmApi.BuildAdd(Builder, length, LlvmApi.ConstInt(State.I64, 1, 0), "append_length_next"), LengthSlot);
        }

        public void WriteSlashes(LlvmValueHandle count)
        {
            LlvmBasicBlockHandle checkBlock = Block("append_slashes_check");
            LlvmBasicBlockHandle bodyBlock = Block("append_slashes_body");
            LlvmBasicBlockHandle doneBlock = Block("append_slashes_done");
            LlvmApi.BuildStore(Builder, count, SlashesLeftSlot);
            LlvmApi.BuildBr(Builder, checkBlock);

            LlvmApi.PositionBuilderAtEnd(Builder, checkBlock);
            LlvmValueHandle left = Load(SlashesLeftSlot);
            LlvmApi.BuildCondBr(Builder, LlvmApi.BuildICmp(Builder, LlvmIntPredicate.Eq, left, LlvmApi.ConstInt(State.I64, 0, 0), "append_slashes_written"), doneBlock, bodyBlock);

            LlvmApi.PositionBuilderAtEnd(Builder, bodyBlock);
            Write(LlvmApi.ConstInt(State.I8, '\\', 0));
            LlvmApi.BuildStore(Builder, LlvmApi.BuildSub(Builder, left, LlvmApi.ConstInt(State.I64, 1, 0), "append_slashes_less"), SlashesLeftSlot);
            LlvmApi.BuildBr(Builder, checkBlock);

            LlvmApi.PositionBuilderAtEnd(Builder, doneBlock);
        }

        // emitBody gets a byte of the argument and the block of the next one, and ends its block.
        public void ForEachByte(string prefix, Action<LlvmValueHandle, LlvmBasicBlockHandle> emitBody)
        {
            LlvmBasicBlockHandle checkBlock = Block(prefix + "_check");
            LlvmBasicBlockHandle bodyBlock = Block(prefix + "_body");
            LlvmBasicBlockHandle nextBlock = Block(prefix + "_next");
            LlvmBasicBlockHandle doneBlock = Block(prefix + "_done");
            LlvmApi.BuildStore(Builder, LlvmApi.ConstInt(State.I64, 0, 0), IndexSlot);
            LlvmApi.BuildBr(Builder, checkBlock);

            LlvmApi.PositionBuilderAtEnd(Builder, checkBlock);
            LlvmValueHandle index = Load(IndexSlot);
            LlvmApi.BuildCondBr(Builder, LlvmApi.BuildICmp(Builder, LlvmIntPredicate.Ult, index, LlvmApi.GetParam(Function, 3), prefix + "_more"), bodyBlock, doneBlock);

            LlvmApi.PositionBuilderAtEnd(Builder, nextBlock);
            LlvmApi.BuildStore(Builder, LlvmApi.BuildAdd(Builder, Load(IndexSlot), LlvmApi.ConstInt(State.I64, 1, 0), prefix + "_index_next"), IndexSlot);
            LlvmApi.BuildBr(Builder, checkBlock);

            LlvmApi.PositionBuilderAtEnd(Builder, bodyBlock);
            LlvmValueHandle value = LlvmApi.BuildLoad2(Builder, State.I8, LlvmApi.BuildGEP2(Builder, State.I8, LlvmApi.GetParam(Function, 2), [index], prefix + "_at"), prefix + "_byte");
            emitBody(value, nextBlock);
            LlvmApi.PositionBuilderAtEnd(Builder, doneBlock);
        }
    }
}
