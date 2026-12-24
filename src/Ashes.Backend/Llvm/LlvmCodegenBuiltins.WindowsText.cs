using Ashes.Backend.Llvm.Interop;

namespace Ashes.Backend.Llvm;

internal static partial class LlvmCodegen
{
    // MB_ERR_INVALID_CHARS and WC_ERR_INVALID_CHARS: text that is not well formed is refused, not
    // replaced by U+FFFD, which would name another file.
    private const uint WindowsRefuseInvalidUtf8 = 0x8;
    private const uint WindowsRefuseInvalidUtf16 = 0x80;

    // Room behind a converted path for what the directory listing appends: a separator and `*`.
    private const ulong WindowsPathSuffixChars = 2;

    /// <summary>
    /// The path in UTF-16, terminated, and the number of its code units with the terminator (an
    /// i32), zero when the text is not UTF-8. The buffer lies in the arena, like the C string of
    /// <see cref="EmitStringToCString"/>: it is as long as the text needs, and the frame of a
    /// recursive function that opens files does not hold a buffer for the longest path.
    /// </summary>
    private static (LlvmValueHandle Pointer, LlvmValueHandle Count) EmitWindowsWidePath(
        LlvmCodegenState state,
        LlvmValueHandle pathRef,
        string prefix)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle cstr = EmitStringToCString(state, pathRef, prefix + "_utf8");
        LlvmValueHandle capacity = LlvmApi.BuildAdd(builder, LoadStringLength(state, pathRef, prefix + "_wide_len"), LlvmApi.ConstInt(state.I64, 1, 0), prefix + "_wide_capacity");
        return EmitWindowsWideCString(state, cstr, capacity, prefix);
    }

    /// <summary>
    /// A UTF-8 text as the argument of a wide Windows function. A text that is not UTF-8 becomes
    /// the empty string, which names no file and no variable, so the call reports its own error.
    /// </summary>
    private static LlvmValueHandle EmitStringToWindowsWideCString(LlvmCodegenState state, LlvmValueHandle stringRef, string prefix)
        => EmitWindowsWidePath(state, stringRef, prefix).Pointer;

    // capacity: the bytes of the C string with its terminator. A UTF-8 text never has more UTF-16
    // code units than bytes, so as many units always hold the result.
    private static (LlvmValueHandle Pointer, LlvmValueHandle Count) EmitWindowsWideCString(
        LlvmCodegenState state,
        LlvmValueHandle cstr,
        LlvmValueHandle capacity,
        string prefix)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmTypeHandle i16 = LlvmApi.Int16TypeInContext(state.Target.Context);
        LlvmValueHandle units = LlvmApi.BuildAdd(builder, capacity, LlvmApi.ConstInt(state.I64, WindowsPathSuffixChars, 0), prefix + "_wide_units");
        LlvmValueHandle buffer = EmitAllocDynamic(state, LlvmApi.BuildMul(builder, units, LlvmApi.ConstInt(state.I64, 2, 0), prefix + "_wide_size"));
        LlvmValueHandle pointer = LlvmApi.BuildIntToPtr(builder, buffer, state.I8Ptr, prefix + "_wide_ptr");
        LlvmTypeHandle convertType = LlvmApi.FunctionType(state.I32, [state.I32, state.I32, state.I8Ptr, state.I32, state.I8Ptr, state.I32]);
        LlvmValueHandle convert = EmitOrDeclareExternalFunction(state, "MultiByteToWideChar", convertType);
        LlvmValueHandle count = LlvmApi.BuildCall2(builder, convertType, convert,
            [
                LlvmApi.ConstInt(state.I32, Utf8CodePage, 0),
                LlvmApi.ConstInt(state.I32, WindowsRefuseInvalidUtf8, 0),
                cstr,
                LlvmApi.ConstInt(state.I32, unchecked((ulong)(-1L)), 1),
                pointer,
                LlvmApi.BuildTrunc(builder, capacity, state.I32, prefix + "_wide_capacity_i32")
            ],
            prefix + "_convert");

        // A refused conversion leaves the buffer in an unknown state.
        LlvmValueHandle refused = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, count, LlvmApi.ConstInt(state.I32, 0, 0), prefix + "_refused");
        LlvmValueHandle first = LlvmApi.BuildLoad2(builder, i16, pointer, prefix + "_wide_first");
        LlvmApi.BuildStore(builder, LlvmApi.BuildSelect(builder, refused, LlvmApi.ConstInt(i16, 0, 0), first, prefix + "_wide_first_kept"), pointer);
        return (pointer, count);
    }

    /// <summary>
    /// A terminated UTF-16 text as a UTF-8 C string in the arena; units counts the terminator. A
    /// text with a lone surrogate has no UTF-8 form and becomes the byte 0xFF, which no UTF-8 text
    /// holds, so the caller's check of the bytes reports it.
    /// </summary>
    private static LlvmValueHandle EmitWindowsWideToUtf8CString(
        LlvmCodegenState state,
        LlvmValueHandle wide,
        LlvmValueHandle units,
        string prefix)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmTypeHandle i16 = LlvmApi.Int16TypeInContext(state.Target.Context);

        // At most three bytes a code unit: a surrogate pair is two units and four bytes.
        LlvmValueHandle capacity = LlvmApi.BuildMul(builder, units, LlvmApi.ConstInt(state.I64, 3, 0), prefix + "_utf8_capacity");
        LlvmValueHandle bytes = LlvmApi.BuildIntToPtr(builder, EmitAllocDynamic(state, capacity), state.I8Ptr, prefix + "_utf8_bytes");
        LlvmTypeHandle convertType = LlvmApi.FunctionType(state.I32, [state.I32, state.I32, state.I8Ptr, state.I32, state.I8Ptr, state.I32, state.I8Ptr, state.I8Ptr]);
        LlvmValueHandle convert = EmitOrDeclareExternalFunction(state, "WideCharToMultiByte", convertType);
        LlvmValueHandle count = LlvmApi.BuildCall2(builder, convertType, convert,
            [
                LlvmApi.ConstInt(state.I32, Utf8CodePage, 0),
                LlvmApi.ConstInt(state.I32, WindowsRefuseInvalidUtf16, 0),
                wide,
                LlvmApi.ConstInt(state.I32, unchecked((ulong)(-1L)), 1),
                bytes,
                LlvmApi.BuildTrunc(builder, capacity, state.I32, prefix + "_utf8_capacity_i32"),
                NullPointer(state),
                NullPointer(state)
            ],
            prefix + "_to_utf8");
        LlvmValueHandle refused = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, count, LlvmApi.ConstInt(state.I32, 0, 0), prefix + "_utf8_refused");
        LlvmValueHandle first = LlvmApi.BuildLoad2(builder, i16, bytes, prefix + "_utf8_first");
        LlvmApi.BuildStore(builder, LlvmApi.BuildSelect(builder, refused, LlvmApi.ConstInt(i16, 0x00FF, 0), first, prefix + "_utf8_first_kept"), bytes);
        return bytes;
    }
}
