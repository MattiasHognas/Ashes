using Ashes.Backend.Llvm.Interop;

namespace Ashes.Backend.Llvm;

internal static partial class LlvmCodegen
{
    private const string WindowsRemoveTreeVisitName = "__ashes_remove_tree_visit";
    private const uint WindowsAttributeReadOnly = 0x1;
    private const uint WindowsAttributeDirectory = 0x10;
    private const uint WindowsAttributeNormal = 0x80;
    private const uint WindowsAttributeReparsePoint = 0x400;
    private const uint WindowsInvalidFileAttributes = 0xFFFFFFFF;
    private const uint WindowsErrorNoMoreFiles = 18;

    // WIN32_FIND_DATAW: 592 bytes, cFileName at 44 with at most 260 characters, terminator included.
    private const ulong WindowsFindDataWords = 74;
    private const ulong WindowsFindDataNameOffset = 44;
    private const ulong WindowsFindDataNameChars = 260;

    // BY_HANDLE_FILE_INFORMATION: 52 bytes, dwFileAttributes first.
    private const ulong WindowsFileInformationWords = 7;

    // FILE_LIST_DIRECTORY | FILE_READ_ATTRIBUTES. An open for attributes alone takes no part in the
    // sharing check, so listing is asked for as well.
    private const uint WindowsListDirectoryAccess = 0x1 | 0x80;

    // FILE_SHARE_READ | FILE_SHARE_WRITE, without FILE_SHARE_DELETE.
    private const uint WindowsShareWithoutDelete = 0x1 | 0x2;
    private const uint WindowsOpenExisting = 3;

    // FILE_FLAG_BACKUP_SEMANTICS (needed to open a directory) | FILE_FLAG_OPEN_REPARSE_POINT.
    private const uint WindowsOpenDirectoryItself = 0x02000000 | 0x00200000;

    /// <summary>
    /// The tree is walked here and not by the shell's file operation, which may enter a directory
    /// link and delete what lies behind it. A trailing separator is dropped first: with it the
    /// name of a link names the link's target. An empty path names nothing and is a missing one.
    /// The walk uses the verbatim form of the full path, in which every name means the entry the
    /// listing gave: in an ordinary path Windows drops dots and spaces at the end of a name, so an
    /// entry called <c>...</c> would name the directory holding it.
    ///
    /// A symbolic link made on the Unix side of Wine is not covered, for no Windows call shows it:
    /// a link to a file has no reparse attribute, and Wine's own DeleteFileW deletes its target; a
    /// link to a directory has the attribute, but Wine refuses to delete it.
    /// </summary>
    private static LlvmValueHandle EmitWindowsDirectoryRemoveTreeCore(LlvmCodegenState state, LlvmValueHandle pathRef)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        (LlvmValueHandle writtenPath, LlvmValueHandle count) = EmitWindowsWidePath(state, pathRef, "dir_remove_path");
        LlvmValueHandle resultSlot = LlvmApi.BuildAlloca(builder, state.I64, "dir_remove_result");
        LlvmValueHandle lengthSlot = LlvmApi.BuildAlloca(builder, state.I64, "dir_remove_length_slot");
        LlvmBasicBlockHandle fullPathBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "dir_remove_full_path");
        LlvmBasicBlockHandle convertedBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "dir_remove_converted");
        LlvmBasicBlockHandle trimBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "dir_remove_trim");
        LlvmBasicBlockHandle probeBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "dir_remove_probe");
        LlvmBasicBlockHandle okBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "dir_remove_missing_ok");
        LlvmBasicBlockHandle removeBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "dir_remove_operation");
        LlvmBasicBlockHandle errorBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "dir_remove_invalid_path");
        LlvmBasicBlockHandle doneBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "dir_remove_done");
        LlvmValueHandle length = LlvmApi.BuildSub(builder, LlvmApi.BuildSExt(builder, count, state.I64, "dir_remove_count"), LlvmApi.ConstInt(state.I64, 1, 0), "dir_remove_length");
        LlvmApi.BuildStore(builder, length, lengthSlot);
        LlvmValueHandle converted = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Sgt, count, LlvmApi.ConstInt(state.I32, 0, 0), "dir_remove_valid");
        LlvmApi.BuildCondBr(builder, converted, convertedBlock, errorBlock);

        LlvmApi.PositionBuilderAtEnd(builder, convertedBlock);
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, length, LlvmApi.ConstInt(state.I64, 0, 0), "dir_remove_empty_path"), okBlock, trimBlock);

        LlvmApi.PositionBuilderAtEnd(builder, trimBlock);
        EmitWindowsTrimTrailingSeparators(state, writtenPath, lengthSlot, fullPathBlock);

        LlvmApi.PositionBuilderAtEnd(builder, fullPathBlock);
        LlvmValueHandle path = EmitWindowsVerbatimPath(state, writtenPath, lengthSlot, probeBlock, errorBlock);

        LlvmApi.PositionBuilderAtEnd(builder, probeBlock);
        EmitWindowsRemoveTreeProbe(state, path, okBlock, removeBlock, errorBlock);

        LlvmApi.PositionBuilderAtEnd(builder, errorBlock);
        LlvmApi.BuildStore(builder, EmitResultError(state, EmitHeapStringLiteral(state, DirectoryRemoveFailedMessage)), resultSlot);
        LlvmApi.BuildBr(builder, doneBlock);

        LlvmApi.PositionBuilderAtEnd(builder, okBlock);
        LlvmApi.BuildStore(builder, EmitResultOk(state, EmitUnitValue(state)), resultSlot);
        LlvmApi.BuildBr(builder, doneBlock);

        LlvmApi.PositionBuilderAtEnd(builder, removeBlock);
        (LlvmValueHandle visit, LlvmTypeHandle visitType) = EmitOrGetWindowsRemoveTreeVisit(state);
        LlvmValueHandle status = LlvmApi.BuildCall2(builder, visitType, visit, [path, LlvmApi.BuildLoad2(builder, state.I64, lengthSlot, "dir_remove_trimmed_length")], "dir_remove_call");
        LlvmApi.BuildStore(builder, EmitFilesystemStatusResult(state, status, DirectoryRemoveFailedMessage, "dir_remove_operation_result"), resultSlot);
        LlvmApi.BuildBr(builder, doneBlock);

        LlvmApi.PositionBuilderAtEnd(builder, doneBlock);
        return LlvmApi.BuildLoad2(builder, state.I64, resultSlot, "dir_remove_result_value");
    }

    // Cuts every separator off the end of the path, except the one that makes a root of it: a sole
    // separator, and the one behind a drive's colon.
    private static void EmitWindowsTrimTrailingSeparators(LlvmCodegenState state, LlvmValueHandle path, LlvmValueHandle lengthSlot, LlvmBasicBlockHandle nextBlock)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmTypeHandle i16 = LlvmApi.Int16TypeInContext(state.Target.Context);
        LlvmBasicBlockHandle checkBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "dir_remove_trim_check");
        LlvmBasicBlockHandle readBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "dir_remove_trim_read");
        LlvmBasicBlockHandle cutBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "dir_remove_trim_cut");
        LlvmApi.BuildBr(builder, checkBlock);

        LlvmApi.PositionBuilderAtEnd(builder, checkBlock);
        LlvmValueHandle length = LlvmApi.BuildLoad2(builder, state.I64, lengthSlot, "dir_remove_trim_length");
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ugt, length, LlvmApi.ConstInt(state.I64, 1, 0), "dir_remove_trim_long"), readBlock, nextBlock);

        LlvmApi.PositionBuilderAtEnd(builder, readBlock);
        LlvmValueHandle last = LlvmApi.BuildSub(builder, length, LlvmApi.ConstInt(state.I64, 1, 0), "dir_remove_trim_last_index");
        LlvmValueHandle lastPtr = LlvmApi.BuildGEP2(builder, i16, path, [last], "dir_remove_trim_last_ptr");
        LlvmValueHandle character = LlvmApi.BuildLoad2(builder, i16, lastPtr, "dir_remove_trim_last");
        LlvmValueHandle previousPtr = LlvmApi.BuildGEP2(builder, i16, path, [LlvmApi.BuildSub(builder, length, LlvmApi.ConstInt(state.I64, 2, 0), "dir_remove_trim_previous_index")], "dir_remove_trim_previous_ptr");
        LlvmValueHandle previous = LlvmApi.BuildLoad2(builder, i16, previousPtr, "dir_remove_trim_previous");
        LlvmValueHandle separator = LlvmApi.BuildOr(builder,
            LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, character, LlvmApi.ConstInt(i16, (byte)'\\', 0), "dir_remove_trim_backslash"),
            LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, character, LlvmApi.ConstInt(i16, (byte)'/', 0), "dir_remove_trim_slash"),
            "dir_remove_trim_separator");
        LlvmValueHandle notRoot = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ne, previous, LlvmApi.ConstInt(i16, (byte)':', 0), "dir_remove_trim_not_root");
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildAnd(builder, separator, notRoot, "dir_remove_trim_cuts"), cutBlock, nextBlock);

        LlvmApi.PositionBuilderAtEnd(builder, cutBlock);
        LlvmApi.BuildStore(builder, LlvmApi.ConstInt(i16, 0, 0), lastPtr);
        LlvmApi.BuildStore(builder, last, lengthSlot);
        LlvmApi.BuildBr(builder, checkBlock);
    }

    // The full path in its verbatim form, `\\?\C:\dir` or `\\?\UNC\server\share`, in a buffer the
    // walk writes the names below into; its length goes to the slot. A path that begins with
    // `\\?\` or `\\.\` already is one.
    private static LlvmValueHandle EmitWindowsVerbatimPath(LlvmCodegenState state, LlvmValueHandle writtenPath, LlvmValueHandle lengthSlot, LlvmBasicBlockHandle nextBlock, LlvmBasicBlockHandle errorBlock)
    {
        const string drivePrefix = @"\\?\";
        const string sharePrefix = @"\\?\UNC";
        const ulong fullOffset = 8;
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmTypeHandle i16 = LlvmApi.Int16TypeInContext(state.Target.Context);
        LlvmValueHandle buffer = EmitEntryScratchSlot(state, LlvmApi.ArrayType2(i16, WindowsMaximumPathChars + fullOffset + 1), "dir_remove_full_buffer");
        LlvmValueHandle startSlot = EmitEntryScratchSlot(state, state.I64, "dir_remove_full_start");
        LlvmValueHandle At(ulong index) => LlvmApi.BuildGEP2(builder, i16, buffer, [LlvmApi.ConstInt(state.I64, index, 0)], "dir_remove_full_ptr");
        LlvmValueHandle Is(ulong index, char character) => LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, LlvmApi.BuildLoad2(builder, i16, At(index), "dir_remove_full_character"), LlvmApi.ConstInt(i16, character, 0), "dir_remove_full_is");
        LlvmBasicBlockHandle Block(string name) => LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, name);
        void Prefix(string prefix, LlvmValueHandle fullLength, ulong replaced)
        {
            // The prefix ends in front of the full path, over its first `replaced` characters.
            ulong start = fullOffset + replaced - (ulong)prefix.Length;
            for (int index = 0; index < prefix.Length; index++)
            {
                LlvmApi.BuildStore(builder, LlvmApi.ConstInt(i16, prefix[index], 0), At(start + (ulong)index));
            }

            LlvmApi.BuildStore(builder, LlvmApi.ConstInt(state.I64, start, 0), startSlot);
            LlvmApi.BuildStore(builder, LlvmApi.BuildAdd(builder, fullLength, LlvmApi.ConstInt(state.I64, fullOffset - start, 0), "dir_remove_verbatim_length"), lengthSlot);
        }

        LlvmTypeHandle fullType = LlvmApi.FunctionType(state.I32, [state.I8Ptr, state.I32, state.I8Ptr, state.I8Ptr]);
        LlvmValueHandle fullCount = LlvmApi.BuildCall2(builder, fullType, EmitOrDeclareExternalFunction(state, "GetFullPathNameW", fullType),
            [writtenPath, LlvmApi.ConstInt(state.I32, WindowsMaximumPathChars, 0), At(fullOffset), NullPointer(state)], "dir_remove_full_count");
        LlvmValueHandle length = LlvmApi.BuildZExt(builder, fullCount, state.I64, "dir_remove_full_length");
        LlvmBasicBlockHandle knownBlock = Block("dir_remove_full_known");
        LlvmBasicBlockHandle driveBlock = Block("dir_remove_drive_path");
        LlvmBasicBlockHandle shareBlock = Block("dir_remove_share_path");
        LlvmBasicBlockHandle namespaceBlock = Block("dir_remove_namespace_path");
        LlvmBasicBlockHandle verbatimBlock = Block("dir_remove_verbatim_path");
        LlvmValueHandle fits = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ult, length, LlvmApi.ConstInt(state.I64, WindowsMaximumPathChars, 0), "dir_remove_full_fits");
        LlvmValueHandle nonEmpty = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ugt, length, LlvmApi.ConstInt(state.I64, 0, 0), "dir_remove_full_non_empty");
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildAnd(builder, fits, nonEmpty, "dir_remove_full_valid"), knownBlock, errorBlock);

        LlvmApi.PositionBuilderAtEnd(builder, knownBlock);
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildAnd(builder, Is(fullOffset, '\\'), Is(fullOffset + 1, '\\'), "dir_remove_full_double"), namespaceBlock, driveBlock);

        LlvmApi.PositionBuilderAtEnd(builder, driveBlock);
        Prefix(drivePrefix, length, replaced: 0);
        LlvmApi.BuildBr(builder, nextBlock);

        LlvmApi.PositionBuilderAtEnd(builder, namespaceBlock);
        LlvmValueHandle device = LlvmApi.BuildOr(builder, Is(fullOffset + 2, '?'), Is(fullOffset + 2, '.'), "dir_remove_full_device");
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildAnd(builder, device, Is(fullOffset + 3, '\\'), "dir_remove_full_verbatim"), verbatimBlock, shareBlock);

        LlvmApi.PositionBuilderAtEnd(builder, shareBlock);
        Prefix(sharePrefix, length, replaced: 1);
        LlvmApi.BuildBr(builder, nextBlock);

        LlvmApi.PositionBuilderAtEnd(builder, verbatimBlock);
        Prefix("", length, replaced: 0);
        LlvmApi.BuildBr(builder, nextBlock);

        LlvmApi.PositionBuilderAtEnd(builder, nextBlock);
        return LlvmApi.BuildGEP2(builder, i16, buffer, [LlvmApi.BuildLoad2(builder, state.I64, startSlot, "dir_remove_verbatim_start")], "dir_remove_verbatim");
    }

    // What one visit works on: the path buffer and the length of its own path in it, and the ways
    // out of it. RemoveDirectory and Failed return; CloseFailed closes the directory handle first.
    private readonly record struct WindowsRemoveTreeVisit(
        LlvmValueHandle Function,
        LlvmTypeHandle FunctionType,
        LlvmTypeHandle Character,
        LlvmValueHandle Path,
        LlvmValueHandle Length,
        LlvmBasicBlockHandle RemoveFile,
        LlvmBasicBlockHandle RemoveDirectory,
        LlvmBasicBlockHandle Failed);

    /// <summary>
    /// <c>visit(path, length)</c> deletes what the path names and answers 0, or -1 at the first
    /// entry that cannot be deleted; nothing further is deleted then. The names of the entries
    /// below are written behind the path in the caller's buffer of
    /// <see cref="WindowsMaximumPathChars"/> characters, one buffer for the whole walk.
    ///
    /// An entry with the reparse attribute (a symbolic link or a junction) is deleted itself, by
    /// the call its directory attribute asks for, and never opened. A directory is opened without
    /// following a link and its attributes are read again from the handle. The handle is held
    /// while its entries are listed and deleted and does not share deletion, so no directory on
    /// the way down can be renamed or replaced by a link meanwhile. What remains is another
    /// process turning an empty directory into a junction in place between that check and the
    /// listing.
    /// </summary>
    private static (LlvmValueHandle Function, LlvmTypeHandle Type) EmitOrGetWindowsRemoveTreeVisit(LlvmCodegenState state)
    {
        LlvmTypeHandle visitType = LlvmApi.FunctionType(state.I32, [state.I8Ptr, state.I64]);
        LlvmValueHandle existing = LlvmApi.GetNamedFunction(state.Target.Module, WindowsRemoveTreeVisitName);
        if (existing.Ptr != 0)
        {
            return (existing, visitType);
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmBasicBlockHandle saved = LlvmApi.GetInsertBlock(builder);
        LlvmValueHandle function = LlvmApi.AddFunction(state.Target.Module, WindowsRemoveTreeVisitName, visitType);
        LlvmApi.SetLinkage(function, LlvmLinkage.Internal);
        LlvmBasicBlockHandle entryBlock = LlvmApi.AppendBasicBlockInContext(state.Target.Context, function, "entry");
        var visit = new WindowsRemoveTreeVisit(
            function,
            visitType,
            LlvmApi.Int16TypeInContext(state.Target.Context),
            LlvmApi.GetParam(function, 0),
            LlvmApi.GetParam(function, 1),
            LlvmApi.AppendBasicBlockInContext(state.Target.Context, function, "remove_tree_file"),
            LlvmApi.AppendBasicBlockInContext(state.Target.Context, function, "remove_tree_empty_directory"),
            LlvmApi.AppendBasicBlockInContext(state.Target.Context, function, "remove_tree_failed"));

        LlvmApi.PositionBuilderAtEnd(builder, entryBlock);
        LlvmValueHandle findData = LlvmApi.BuildAlloca(builder, LlvmApi.ArrayType2(state.I64, WindowsFindDataWords), "remove_tree_find_data");
        LlvmValueHandle information = LlvmApi.BuildAlloca(builder, LlvmApi.ArrayType2(state.I64, WindowsFileInformationWords), "remove_tree_information");
        LlvmValueHandle indexSlot = LlvmApi.BuildAlloca(builder, state.I64, "remove_tree_name_index");
        LlvmBasicBlockHandle openBlock = EmitWindowsRemoveTreeClassify(state, visit);
        LlvmApi.PositionBuilderAtEnd(builder, openBlock);
        EmitWindowsRemoveTreeDirectory(state, visit, findData, information, indexSlot);

        LlvmApi.PositionBuilderAtEnd(builder, visit.RemoveFile);
        EmitWindowsRemoveTreeDelete(state, "DeleteFileW", visit.Path);
        LlvmApi.PositionBuilderAtEnd(builder, visit.RemoveDirectory);
        EmitWindowsRemoveTreeDelete(state, "RemoveDirectoryW", visit.Path);
        LlvmApi.PositionBuilderAtEnd(builder, visit.Failed);
        LlvmApi.BuildRet(builder, LlvmApi.ConstInt(state.I32, unchecked((uint)-1), 1));

        LlvmApi.PositionBuilderAtEnd(builder, saved);
        return (function, visitType);
    }

    private static LlvmBasicBlockHandle AppendRemoveTreeBlock(LlvmCodegenState state, WindowsRemoveTreeVisit visit, string name)
        => LlvmApi.AppendBasicBlockInContext(state.Target.Context, visit.Function, name);

    private static LlvmValueHandle HasWindowsAttribute(LlvmCodegenState state, LlvmValueHandle attributes, uint attribute, string name)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle bits = LlvmApi.BuildAnd(builder, attributes, LlvmApi.ConstInt(state.I32, attribute, 0), name + "_bits");
        return LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ne, bits, LlvmApi.ConstInt(state.I32, 0, 0), name);
    }

    // Reads the attributes of the entry itself and sends links and files to their deletion. Returns
    // the block an ordinary directory continues in. Windows refuses to delete an entry with the
    // read-only attribute, so it is cleared first; a link keeps its attributes, since clearing them
    // could reach its target.
    private static LlvmBasicBlockHandle EmitWindowsRemoveTreeClassify(LlvmCodegenState state, WindowsRemoveTreeVisit visit)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmBasicBlockHandle foundBlock = AppendRemoveTreeBlock(state, visit, "remove_tree_found");
        LlvmBasicBlockHandle linkBlock = AppendRemoveTreeBlock(state, visit, "remove_tree_link");
        LlvmBasicBlockHandle ordinaryBlock = AppendRemoveTreeBlock(state, visit, "remove_tree_ordinary");
        LlvmBasicBlockHandle readOnlyBlock = AppendRemoveTreeBlock(state, visit, "remove_tree_read_only");
        LlvmBasicBlockHandle writableBlock = AppendRemoveTreeBlock(state, visit, "remove_tree_writable");
        LlvmBasicBlockHandle openBlock = AppendRemoveTreeBlock(state, visit, "remove_tree_open");

        LlvmTypeHandle attributesType = LlvmApi.FunctionType(state.I32, [state.I8Ptr]);
        LlvmValueHandle attributes = LlvmApi.BuildCall2(builder, attributesType, EmitOrDeclareExternalFunction(state, "GetFileAttributesW", attributesType), [visit.Path], "remove_tree_attributes");
        LlvmValueHandle unknown = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, attributes, LlvmApi.ConstInt(state.I32, WindowsInvalidFileAttributes, 0), "remove_tree_unknown");
        LlvmApi.BuildCondBr(builder, unknown, visit.Failed, foundBlock);

        LlvmApi.PositionBuilderAtEnd(builder, foundBlock);
        LlvmValueHandle isDirectory = HasWindowsAttribute(state, attributes, WindowsAttributeDirectory, "remove_tree_is_directory");
        LlvmApi.BuildCondBr(builder, HasWindowsAttribute(state, attributes, WindowsAttributeReparsePoint, "remove_tree_is_link"), linkBlock, ordinaryBlock);

        LlvmApi.PositionBuilderAtEnd(builder, linkBlock);
        LlvmApi.BuildCondBr(builder, isDirectory, visit.RemoveDirectory, visit.RemoveFile);

        LlvmApi.PositionBuilderAtEnd(builder, ordinaryBlock);
        LlvmApi.BuildCondBr(builder, HasWindowsAttribute(state, attributes, WindowsAttributeReadOnly, "remove_tree_is_read_only"), readOnlyBlock, writableBlock);

        LlvmApi.PositionBuilderAtEnd(builder, readOnlyBlock);
        LlvmTypeHandle setType = LlvmApi.FunctionType(state.I32, [state.I8Ptr, state.I32]);
        LlvmApi.BuildCall2(builder, setType, EmitOrDeclareExternalFunction(state, "SetFileAttributesW", setType), [visit.Path, LlvmApi.ConstInt(state.I32, WindowsAttributeNormal, 0)], "remove_tree_set_attributes");
        LlvmApi.BuildBr(builder, writableBlock);

        LlvmApi.PositionBuilderAtEnd(builder, writableBlock);
        LlvmApi.BuildCondBr(builder, isDirectory, openBlock, visit.RemoveFile);
        return openBlock;
    }

    // Opens the directory itself, deletes every entry in it, and leaves it to be deleted.
    private static void EmitWindowsRemoveTreeDirectory(LlvmCodegenState state, WindowsRemoveTreeVisit visit, LlvmValueHandle findData, LlvmValueHandle information, LlvmValueHandle indexSlot)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmBasicBlockHandle openedBlock = AppendRemoveTreeBlock(state, visit, "remove_tree_opened");
        LlvmBasicBlockHandle listBlock = AppendRemoveTreeBlock(state, visit, "remove_tree_list");
        LlvmBasicBlockHandle nameBlock = AppendRemoveTreeBlock(state, visit, "remove_tree_name");
        LlvmBasicBlockHandle emptiedBlock = AppendRemoveTreeBlock(state, visit, "remove_tree_emptied");
        LlvmBasicBlockHandle stoppedBlock = AppendRemoveTreeBlock(state, visit, "remove_tree_stopped");
        LlvmBasicBlockHandle closeFailedBlock = AppendRemoveTreeBlock(state, visit, "remove_tree_close_failed");
        LlvmValueHandle invalidHandle = LlvmApi.ConstInt(state.I64, ulong.MaxValue, 1);

        LlvmValueHandle handle = EmitWindowsRemoveTreeOpen(state, visit);
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, handle, invalidHandle, "remove_tree_not_opened"), visit.Failed, openedBlock);

        LlvmApi.PositionBuilderAtEnd(builder, openedBlock);
        LlvmApi.BuildCondBr(builder, EmitWindowsRemoveTreeMayList(state, visit, handle, information), listBlock, closeFailedBlock);

        LlvmApi.PositionBuilderAtEnd(builder, listBlock);
        StoreRemoveTreeCharacter(state, visit, 0, '\\');
        StoreRemoveTreeCharacter(state, visit, 1, '*');
        StoreRemoveTreeCharacter(state, visit, 2, '\0');
        LlvmTypeHandle findFirstType = LlvmApi.FunctionType(state.I64, [state.I8Ptr, state.I8Ptr]);
        LlvmValueHandle find = LlvmApi.BuildCall2(builder, findFirstType, EmitOrDeclareExternalFunction(state, "FindFirstFileW", findFirstType), [visit.Path, findData], "remove_tree_find");
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, find, invalidHandle, "remove_tree_not_listed"), closeFailedBlock, nameBlock);

        EmitWindowsRemoveTreeEntries(state, visit, find, findData, indexSlot, nameBlock, emptiedBlock, stoppedBlock);

        LlvmApi.PositionBuilderAtEnd(builder, emptiedBlock);
        EmitWindowsRemoveTreeClose(state, "FindClose", find);
        EmitWindowsRemoveTreeClose(state, "CloseHandle", handle);
        StoreRemoveTreeCharacter(state, visit, 0, '\0');
        LlvmApi.BuildBr(builder, visit.RemoveDirectory);

        LlvmApi.PositionBuilderAtEnd(builder, stoppedBlock);
        EmitWindowsRemoveTreeClose(state, "FindClose", find);
        LlvmApi.BuildBr(builder, closeFailedBlock);

        LlvmApi.PositionBuilderAtEnd(builder, closeFailedBlock);
        EmitWindowsRemoveTreeClose(state, "CloseHandle", handle);
        LlvmApi.BuildBr(builder, visit.Failed);
    }

    // Visits every entry the open listing names, beginning with the one already read. Ends in the
    // emptied block when the listing is complete, in the stopped block at the first failure.
    private static void EmitWindowsRemoveTreeEntries(
        LlvmCodegenState state,
        WindowsRemoveTreeVisit visit,
        LlvmValueHandle find,
        LlvmValueHandle findData,
        LlvmValueHandle indexSlot,
        LlvmBasicBlockHandle nameBlock,
        LlvmBasicBlockHandle emptiedBlock,
        LlvmBasicBlockHandle stoppedBlock)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmBasicBlockHandle childBlock = AppendRemoveTreeBlock(state, visit, "remove_tree_child");
        LlvmBasicBlockHandle nextBlock = AppendRemoveTreeBlock(state, visit, "remove_tree_next");
        LlvmBasicBlockHandle endBlock = AppendRemoveTreeBlock(state, visit, "remove_tree_end");

        // An empty name would name the directory itself, as `.` does.
        LlvmApi.PositionBuilderAtEnd(builder, nameBlock);
        LlvmValueHandle name = LlvmApi.BuildGEP2(builder, state.I8, findData, [LlvmApi.ConstInt(state.I64, WindowsFindDataNameOffset, 0)], "remove_tree_name_ptr");
        LlvmValueHandle nameless = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, LlvmApi.BuildLoad2(builder, visit.Character, name, "remove_tree_name_first"), LlvmApi.ConstInt(visit.Character, 0, 0), "remove_tree_nameless");
        LlvmValueHandle skipped = LlvmApi.BuildOr(builder, nameless, EmitDirectoryEntryIsDot(state, name, visit.Character, "remove_tree"), "remove_tree_skipped");
        LlvmApi.BuildCondBr(builder, skipped, nextBlock, childBlock);

        LlvmApi.PositionBuilderAtEnd(builder, childBlock);
        EmitWindowsRemoveTreeChild(state, visit, name, indexSlot, nextBlock, stoppedBlock);

        LlvmApi.PositionBuilderAtEnd(builder, nextBlock);
        LlvmTypeHandle findNextType = LlvmApi.FunctionType(state.I32, [state.I64, state.I8Ptr]);
        LlvmValueHandle more = LlvmApi.BuildCall2(builder, findNextType, EmitOrDeclareExternalFunction(state, "FindNextFileW", findNextType), [find, findData], "remove_tree_find_next");
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ne, more, LlvmApi.ConstInt(state.I32, 0, 0), "remove_tree_more"), nameBlock, endBlock);

        LlvmApi.PositionBuilderAtEnd(builder, endBlock);
        LlvmTypeHandle lastErrorType = LlvmApi.FunctionType(state.I32, []);
        LlvmValueHandle lastError = LlvmApi.BuildCall2(builder, lastErrorType, EmitOrDeclareExternalFunction(state, "GetLastError", lastErrorType), [], "remove_tree_last_error");
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, lastError, LlvmApi.ConstInt(state.I32, WindowsErrorNoMoreFiles, 0), "remove_tree_listed"), emptiedBlock, stoppedBlock);
    }

    private static LlvmValueHandle EmitWindowsRemoveTreeOpen(LlvmCodegenState state, WindowsRemoveTreeVisit visit)
    {
        LlvmTypeHandle createType = LlvmApi.FunctionType(state.I64, [state.I8Ptr, state.I32, state.I32, state.I8Ptr, state.I32, state.I32, state.I8Ptr]);
        return LlvmApi.BuildCall2(state.Target.Builder, createType, EmitOrDeclareExternalFunction(state, "CreateFileW", createType),
            [
                visit.Path,
                LlvmApi.ConstInt(state.I32, WindowsListDirectoryAccess, 0),
                LlvmApi.ConstInt(state.I32, WindowsShareWithoutDelete, 0),
                NullPointer(state),
                LlvmApi.ConstInt(state.I32, WindowsOpenExisting, 0),
                LlvmApi.ConstInt(state.I32, WindowsOpenDirectoryItself, 0),
                NullPointer(state)
            ],
            "remove_tree_handle");
    }

    // The open handle is a directory and no link, and the longest name still fits behind the path.
    private static LlvmValueHandle EmitWindowsRemoveTreeMayList(LlvmCodegenState state, WindowsRemoveTreeVisit visit, LlvmValueHandle handle, LlvmValueHandle information)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmApi.BuildStore(builder, LlvmApi.ConstInt(state.I32, WindowsAttributeReparsePoint, 0), information);
        LlvmTypeHandle informationType = LlvmApi.FunctionType(state.I32, [state.I64, state.I8Ptr]);
        LlvmValueHandle read = LlvmApi.BuildCall2(builder, informationType, EmitOrDeclareExternalFunction(state, "GetFileInformationByHandle", informationType), [handle, information], "remove_tree_read_information");
        LlvmValueHandle attributes = LlvmApi.BuildLoad2(builder, state.I32, information, "remove_tree_handle_attributes");
        const uint kindMask = WindowsAttributeDirectory | WindowsAttributeReparsePoint;
        LlvmValueHandle kind = LlvmApi.BuildAnd(builder, attributes, LlvmApi.ConstInt(state.I32, kindMask, 0), "remove_tree_handle_kind");
        LlvmValueHandle ordinary = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, kind, LlvmApi.ConstInt(state.I32, WindowsAttributeDirectory, 0), "remove_tree_handle_ordinary");
        LlvmValueHandle known = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ne, read, LlvmApi.ConstInt(state.I32, 0, 0), "remove_tree_handle_known");
        LlvmValueHandle fits = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ule, visit.Length, LlvmApi.ConstInt(state.I64, WindowsMaximumPathChars - WindowsFindDataNameChars - 1, 0), "remove_tree_name_fits");
        return LlvmApi.BuildAnd(builder, fits, LlvmApi.BuildAnd(builder, known, ordinary, "remove_tree_handle_directory"), "remove_tree_may_list");
    }

    // Writes separator, name and terminator behind the path and visits it.
    private static void EmitWindowsRemoveTreeChild(LlvmCodegenState state, WindowsRemoveTreeVisit visit, LlvmValueHandle name, LlvmValueHandle indexSlot, LlvmBasicBlockHandle nextBlock, LlvmBasicBlockHandle stoppedBlock)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmBasicBlockHandle copyBlock = AppendRemoveTreeBlock(state, visit, "remove_tree_copy");
        LlvmBasicBlockHandle advanceBlock = AppendRemoveTreeBlock(state, visit, "remove_tree_copy_advance");
        LlvmBasicBlockHandle visitBlock = AppendRemoveTreeBlock(state, visit, "remove_tree_visit_child");
        StoreRemoveTreeCharacter(state, visit, 0, '\\');
        LlvmValueHandle childStart = LlvmApi.BuildAdd(builder, visit.Length, LlvmApi.ConstInt(state.I64, 1, 0), "remove_tree_child_start");
        LlvmApi.BuildStore(builder, LlvmApi.ConstInt(state.I64, 0, 0), indexSlot);
        LlvmApi.BuildBr(builder, copyBlock);

        LlvmApi.PositionBuilderAtEnd(builder, copyBlock);
        LlvmValueHandle index = LlvmApi.BuildLoad2(builder, state.I64, indexSlot, "remove_tree_copy_index");
        LlvmValueHandle character = LlvmApi.BuildLoad2(builder, visit.Character, LlvmApi.BuildGEP2(builder, visit.Character, name, [index], "remove_tree_copy_from"), "remove_tree_copy_character");
        LlvmValueHandle childLength = LlvmApi.BuildAdd(builder, childStart, index, "remove_tree_child_length");
        LlvmApi.BuildStore(builder, character, LlvmApi.BuildGEP2(builder, visit.Character, visit.Path, [childLength], "remove_tree_copy_to"));
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, character, LlvmApi.ConstInt(visit.Character, 0, 0), "remove_tree_copied"), visitBlock, advanceBlock);

        // A name without a terminator in its field is not one Windows returns.
        LlvmApi.PositionBuilderAtEnd(builder, advanceBlock);
        LlvmValueHandle advanced = LlvmApi.BuildAdd(builder, index, LlvmApi.ConstInt(state.I64, 1, 0), "remove_tree_copy_next");
        LlvmApi.BuildStore(builder, advanced, indexSlot);
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ult, advanced, LlvmApi.ConstInt(state.I64, WindowsFindDataNameChars, 0), "remove_tree_copy_more"), copyBlock, stoppedBlock);

        LlvmApi.PositionBuilderAtEnd(builder, visitBlock);
        LlvmValueHandle status = LlvmApi.BuildCall2(builder, visit.FunctionType, visit.Function, [visit.Path, childLength], "remove_tree_child_status");
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, status, LlvmApi.ConstInt(state.I32, 0, 0), "remove_tree_child_removed"), nextBlock, stoppedBlock);
    }

    private static void StoreRemoveTreeCharacter(LlvmCodegenState state, WindowsRemoveTreeVisit visit, ulong offset, char character)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle index = LlvmApi.BuildAdd(builder, visit.Length, LlvmApi.ConstInt(state.I64, offset, 0), "remove_tree_path_index");
        LlvmApi.BuildStore(builder, LlvmApi.ConstInt(visit.Character, character, 0), LlvmApi.BuildGEP2(builder, visit.Character, visit.Path, [index], "remove_tree_path_ptr"));
    }

    private static void EmitWindowsRemoveTreeClose(LlvmCodegenState state, string functionName, LlvmValueHandle handle)
    {
        LlvmTypeHandle closeType = LlvmApi.FunctionType(state.I32, [state.I64]);
        LlvmApi.BuildCall2(state.Target.Builder, closeType, EmitOrDeclareExternalFunction(state, functionName, closeType), [handle], "remove_tree_close");
    }

    // Deletes the entry of the path and returns from the visit with its status.
    private static void EmitWindowsRemoveTreeDelete(LlvmCodegenState state, string functionName, LlvmValueHandle path)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmTypeHandle deleteType = LlvmApi.FunctionType(state.I32, [state.I8Ptr]);
        LlvmValueHandle deleted = LlvmApi.BuildCall2(builder, deleteType, EmitOrDeclareExternalFunction(state, functionName, deleteType), [path], "remove_tree_delete");
        LlvmValueHandle succeeded = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ne, deleted, LlvmApi.ConstInt(state.I32, 0, 0), "remove_tree_deleted");
        LlvmApi.BuildRet(builder, LlvmApi.BuildSelect(builder, succeeded, LlvmApi.ConstInt(state.I32, 0, 0), LlvmApi.ConstInt(state.I32, unchecked((uint)-1), 1), "remove_tree_delete_status"));
    }
}
