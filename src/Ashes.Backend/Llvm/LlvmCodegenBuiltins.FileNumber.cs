using Ashes.Backend.Llvm.Interop;

namespace Ashes.Backend.Llvm;

// A file handle is the number the operating system gave the file, with the count of closes that number
// had seen when the file was opened in the upper half. The system hands the number of a closed file to
// the next one opened, so a second close of the bare number (a file whose second owner no compile-time
// rule saw) closed somebody else's file. Every operation compares the count in the handle with the one
// of the number: they differ behind the close, the handle stands for no file then, a close does nothing
// and answers an `Error`, and a read answers an error.
//
// The counts are a table mapped with the first file opened; it takes memory page by page as numbers are
// used. A file whose number is beyond its end, and every file where the mapping failed, is closed by its
// number alone (GRC_NO_FILENUMBERCOUNT does so for all of them).
internal static partial class LlvmCodegen
{
    private const ulong FileNumberCountMask = 0x7FFFFFFF;

    // What Linux allows a process at most unless told otherwise. Windows charges the whole table.
    private static ulong CountedFileNumbers(LlvmCodegenState state)
        => IsWindowsFlavor(state.Flavor) ? 65536UL : 1048576UL;

    // The word with the address of the counts, zero in front of the first file.
    private static LlvmValueHandle FileNumberCountsGlobal(LlvmCodegenState state)
        => ReadLineScratchGlobal(state, "__ashes_file_number_counts", state.I64);

    private static void EmitMapFileNumberCounts(LlvmCodegenState state)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmBasicBlockHandle mapBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "file_counts_map");
        LlvmBasicBlockHandle mappedBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "file_counts_mapped");
        LlvmValueHandle zero = LlvmApi.ConstInt(state.I64, 0, 0);
        LlvmValueHandle current = LlvmApi.BuildLoad2(builder, state.I64, FileNumberCountsGlobal(state), "file_counts_current");
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, current, zero, "file_counts_missing"), mapBlock, mappedBlock);

        LlvmApi.PositionBuilderAtEnd(builder, mapBlock);
        LlvmValueHandle table = EmitAllocateOsMemory(state, LlvmApi.ConstInt(state.I64, CountedFileNumbers(state) * 8, 0), "file_counts");

        // Linux answers a small negative number for a mapping it refused, Windows zero.
        LlvmValueHandle isTable = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Sgt, table, zero, "file_counts_got");
        LlvmApi.BuildStore(builder, LlvmApi.BuildSelect(builder, isTable, table, zero, "file_counts_kept"), FileNumberCountsGlobal(state));
        LlvmApi.BuildBr(builder, mappedBlock);

        LlvmApi.PositionBuilderAtEnd(builder, mappedBlock);
    }

    private static bool FileNumberCountEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_FILENUMBERCOUNT") is null;

    // The address of a number's count, and whether the number has one. A number without one answers the
    // address of the word with the table's address, which may be read.
    private static (LlvmValueHandle Address, LlvmValueHandle IsCounted) EmitFileNumberCountAddress(
        LlvmCodegenState state,
        LlvmValueHandle number)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle word = FileNumberCountsGlobal(state);
        LlvmValueHandle table = LlvmApi.BuildLoad2(builder, state.I64, word, "file_counts");

        // Windows handles are multiples of four.
        LlvmValueHandle index = IsWindowsFlavor(state.Flavor)
            ? LlvmApi.BuildLShr(builder, number, LlvmApi.ConstInt(state.I64, 2, 0), "file_number_index")
            : number;
        LlvmValueHandle isCounted = LlvmApi.BuildAnd(
            builder,
            LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ult, index, LlvmApi.ConstInt(state.I64, CountedFileNumbers(state), 0), "file_number_in_table"),
            LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ne, table, LlvmApi.ConstInt(state.I64, 0, 0), "file_counts_are_mapped"),
            "file_number_is_counted");
        LlvmValueHandle offset = LlvmApi.BuildShl(builder, index, LlvmApi.ConstInt(state.I64, 3, 0), "file_number_count_offset");
        LlvmValueHandle address = LlvmApi.BuildSelect(
            builder,
            isCounted,
            LlvmApi.BuildAdd(builder, table, offset, "file_number_count_address"),
            LlvmApi.BuildPtrToInt(builder, word, state.I64, "file_counts_word"),
            "file_number_count_or_word");
        return (address, isCounted);
    }

    // How often the number was closed, or zero when nobody counts that.
    private static LlvmValueHandle EmitFileNumberCount(LlvmCodegenState state, LlvmValueHandle number)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        (LlvmValueHandle address, LlvmValueHandle isCounted) = EmitFileNumberCountAddress(state, number);
        LlvmValueHandle closes = LlvmApi.BuildAnd(
            builder,
            LlvmApi.BuildLoad2(builder, state.I64, LlvmApi.BuildIntToPtr(builder, address, state.I64Ptr, "file_number_count_ptr"), "file_number_closes"),
            LlvmApi.ConstInt(state.I64, FileNumberCountMask, 0),
            "file_number_closes_kept");
        return LlvmApi.BuildSelect(builder, isCounted, closes, LlvmApi.ConstInt(state.I64, 0, 0), "file_number_count");
    }

    // The handle of a file that was just opened under the number.
    private static LlvmValueHandle EmitFileHandleOfNumber(LlvmCodegenState state, LlvmValueHandle number)
    {
        if (!FileNumberCountEnabled)
        {
            return number;
        }

        EmitMapFileNumberCounts(state);
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle upper = LlvmApi.BuildShl(builder, EmitFileNumberCount(state, number), LlvmApi.ConstInt(state.I64, 32, 0), "file_handle_count");
        return LlvmApi.BuildOr(builder, upper, number, "file_handle");
    }

    // The number of the file a handle stands for, or -1 for a file that is closed and for the handle
    // that never stood for one.
    private static LlvmValueHandle EmitOpenFileNumber(LlvmCodegenState state, LlvmValueHandle handle)
    {
        if (!FileNumberCountEnabled)
        {
            return handle;
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle number = LlvmApi.BuildAnd(builder, handle, LlvmApi.ConstInt(state.I64, uint.MaxValue, 0), "file_number");
        LlvmValueHandle countWhenOpened = LlvmApi.BuildLShr(builder, handle, LlvmApi.ConstInt(state.I64, 32, 0), "file_handle_opened_count");
        LlvmValueHandle isOpen = LlvmApi.BuildAnd(
            builder,
            LlvmApi.BuildICmp(builder, LlvmIntPredicate.Sge, handle, LlvmApi.ConstInt(state.I64, 0, 0), "file_handle_is_valid"),
            LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, countWhenOpened, EmitFileNumberCount(state, number), "file_handle_same_count"),
            "file_handle_is_open");
        return LlvmApi.BuildSelect(builder, isOpen, number, LlvmApi.ConstInt(state.I64, ulong.MaxValue, 1), "file_open_number");
    }

    // Closes the file a handle stands for, if it is still open, and answers the number it had, or a
    // negative one. The count goes up in front of the close: behind it the number may be somebody else's.
    private static LlvmValueHandle EmitFileHandleClose(LlvmCodegenState state, LlvmValueHandle handle)
    {
        LlvmValueHandle number = EmitOpenFileNumber(state, handle);
        if (!FileNumberCountEnabled)
        {
            EmitFileNumberClose(state, number);
            return number;
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmBasicBlockHandle closeBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "file_close_open");
        LlvmBasicBlockHandle doneBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "file_close_done");
        LlvmValueHandle isOpen = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Sge, number, LlvmApi.ConstInt(state.I64, 0, 0), "file_close_is_open");
        LlvmApi.BuildCondBr(builder, isOpen, closeBlock, doneBlock);

        LlvmApi.PositionBuilderAtEnd(builder, closeBlock);
        (LlvmValueHandle address, LlvmValueHandle isCounted) = EmitFileNumberCountAddress(state, number);
        _ = EmitAtomicFetchAdd(
            state,
            address,
            LlvmApi.BuildZExt(builder, isCounted, state.I64, "file_close_counts"),
            "file_close_count");
        EmitFileNumberClose(state, number);
        LlvmApi.BuildBr(builder, doneBlock);

        LlvmApi.PositionBuilderAtEnd(builder, doneBlock);
        return number;
    }
}
