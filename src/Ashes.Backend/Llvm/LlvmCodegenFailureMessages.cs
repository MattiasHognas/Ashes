using Ashes.Backend.Llvm.Interop;

namespace Ashes.Backend.Llvm;

/// <summary>
/// The texts of failures that end the program, each written by one function of its own. Built where
/// the failure is found, the text took a buffer in the frame of the function around it, for every call
/// and once per place inlined there: the text of a failed allocation, 64 bytes for each counted
/// allocation, made two thirds of the frame of a recursive <c>f(x) :: self(rest)</c>, and the stack
/// ended at a third of the depth. On Windows a failed allocation writes no text and the failures stay
/// where they are.
/// </summary>
internal static partial class LlvmCodegen
{
    private static void EmitHeapAllocFailedPanic(LlvmCodegenState state)
    {
        if (IsLinuxFlavor(state.Flavor))
        {
            EmitCallOfExitingFunction(state, "__ashes_heap_alloc_failed", EmitHeapAllocFailedMessageAndExit);
        }
        else
        {
            EmitWindowsExitProcess(state, LlvmApi.ConstInt(state.I32, 1, 0));
        }
    }

    private static void EmitHeapAllocFailedMessageAndExit(LlvmCodegenState state)
    {
        LlvmValueHandle message = EmitStackByteArray(state, HeapAllocFailedMessage);
        EmitLinuxSyscall(
            state,
            SyscallWrite,
            LlvmApi.ConstInt(state.I64, 2, 0),
            LlvmApi.BuildPtrToInt(state.Target.Builder, message, state.I64, "oom_msg_i64"),
            LlvmApi.ConstInt(state.I64, (ulong)HeapAllocFailedMessage.Length, 0),
            "sys_write_oom");
        EmitExit(state, LlvmApi.ConstInt(state.I64, 1, 0));
    }

    // Ends the program with a text known when it is compiled.
    private static void EmitPanicWithText(LlvmCodegenState state, string text)
    {
        if (IsLinuxFlavor(state.Flavor))
        {
            EmitCallOfExitingFunction(state, "__ashes_panic_" + FunctionNameOfText(text), function => EmitPanic(function, EmitStackStringObject(function, text)));
        }
        else
        {
            EmitPanic(state, EmitStackStringObject(state, text));
        }
    }

    private static string FunctionNameOfText(string text)
        => string.Concat(text.Select(character => char.IsAsciiLetterOrDigit(character) ? character : '_'));

    private static void EmitCallOfExitingFunction(LlvmCodegenState state, string name, Action<LlvmCodegenState> emitBody)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmTypeHandle type = LlvmApi.FunctionType(LlvmApi.VoidTypeInContext(state.Target.Context), []);
        LlvmValueHandle function = LlvmApi.GetNamedFunction(state.Target.Module, name);
        if (function.Ptr == 0)
        {
            function = AddExitingFunction(state, name, type, emitBody);
        }

        LlvmApi.BuildCall2(builder, type, function, [], "");
        LlvmApi.BuildUnreachable(builder);
    }

    // Not `cold`: LLVM moves such a function to a section the image linker does not map as code.
    private static LlvmValueHandle AddExitingFunction(LlvmCodegenState state, string name, LlvmTypeHandle type, Action<LlvmCodegenState> emitBody)
        => AddRuntimeFunction(state, name, type, ["noinline", "nounwind", "noreturn"], emitBody);

    private static LlvmValueHandle AddRuntimeFunction(LlvmCodegenState state, string name, LlvmTypeHandle type, string[] attributes, Action<LlvmCodegenState> emitBody)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmBasicBlockHandle savedBlock = LlvmApi.GetInsertBlock(builder);
        LlvmValueHandle function = LlvmApi.AddFunction(state.Target.Module, name, type);
        LlvmApi.SetLinkage(function, LlvmLinkage.Internal);
        foreach (string attribute in attributes)
        {
            LlvmApi.AddAttributeAtIndex(
                function,
                LlvmApi.AttributeIndexFunction,
                LlvmApi.CreateEnumAttribute(state.Target.Context, LlvmApi.GetEnumAttributeKindForName(attribute), 0));
        }

        LlvmCodegenState body = state with
        {
            Function = function,
            TempSlots = [],
            LocalSlots = [],
            LabelBlocks = new Dictionary<string, LlvmBasicBlockHandle>(StringComparer.Ordinal),
            FallthroughBlocks = [],
            IsEntry = false,
        };
        // The caller's source position belongs to the caller's function.
        LlvmMetadataHandle savedLocation = LlvmApi.GetCurrentDebugLocation2(builder);
        LlvmApi.SetCurrentDebugLocation2(builder, default);
        LlvmApi.PositionBuilderAtEnd(builder, LlvmApi.AppendBasicBlockInContext(state.Target.Context, function, "entry"));
        emitBody(body);
        LlvmApi.PositionBuilderAtEnd(builder, savedBlock);
        LlvmApi.SetCurrentDebugLocation2(builder, savedLocation);
        return function;
    }
}
