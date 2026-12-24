using System.Diagnostics;
using Ashes.Backend.Llvm.Interop;
using Ashes.Semantics;

namespace Ashes.Backend.Llvm;

/// <summary>
/// One copy per environment while a closure is copied onto the reference-counted heap. The copy of a
/// closure copies the closures its environment captured, with what those capture; an environment
/// reached twice was copied twice, so a chain of functions, each calling the two before it, doubled
/// with every level.
/// <para>
/// A table from a source environment to the counted copy of the closure over it lives for the length
/// of the outermost copy that can meet an environment twice. It lies in the frame of
/// <see cref="SharingNormalizeName"/>, so it belongs to the thread that copies, and its address goes
/// down through the third argument of every environment normalizer (<c>$env_normalize</c>) and every
/// copying helper of a named type (<c>__rcnorm_</c>), which no other caller uses: 0 says there is no
/// table. An environment found in it gives a reference to the copy already made.
/// </para>
/// <para>
/// The table holds one reference to each copy in it, since a normalizer that declines releases the
/// copies it made, and gives them up when the outermost copy is complete. The first
/// <see cref="ClosureCopyInlineCapacity"/> slots lie in the frame, more in a reference-counted block
/// that doubles, so a deep chain keeps its sharing.
/// </para>
/// <para>
/// A normalizer that copies at most one closure can meet no environment twice by itself: it hands
/// the table on, and starts none. Compiling with GRC_NO_SHAREDCLOSURECOPIES=1 copies every
/// environment as often as it is reached.
/// </para>
/// </summary>
internal static partial class LlvmCodegen
{
    private const string ClosureNormalizerSuffix = "$env_normalize";

    private const string AdtNormalizerPrefix = "__rcnorm_";

    private const string SharingNormalizeName = "__ashes_closure_env_normalize_sharing";

    private const string NestedClosureCopyName = "__ashes_closure_copy_nested";

    private const string ClosureCopyEnterName = "__ashes_closure_copy_enter";

    // The table's words: where its slots are, how many, how many are taken, and a mark that a
    // poisoned build checks. The inline slots follow. A slot is a source environment and a copy.
    private const int ClosureCopyCellsOffset = 0;
    private const int ClosureCopyCapacityOffset = 8;
    private const int ClosureCopyCountOffset = 16;
    private const int ClosureCopyMarkOffset = 24;
    private const int ClosureCopyInlineOffset = 32;
    private const int ClosureCopySlotBytes = 16;
    private const int ClosureCopyInlineCapacity = 16;
    private const ulong ClosureCopyMark = 0x5EC0_7AB1_E5EC_07AB;
    private const ulong ClosureCopyHashFactor = 0x9E37_79B9_7F4A_7C15;

    private static bool SharedClosureCopiesEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_SHAREDCLOSURECOPIES") is null;

    private static bool IsClosureCopierLabel(string label)
        => label.EndsWith(ClosureNormalizerSuffix, StringComparison.Ordinal)
            || label.StartsWith(AdtNormalizerPrefix, StringComparison.Ordinal);

    // The environment normalizers that can copy more than one closure, themselves or through the
    // copying helpers they call. In a program without one no copy meets an environment twice.
    private static HashSet<string> SharingClosureNormalizers(IrProgram program)
    {
        HashSet<string> sharing = new(StringComparer.Ordinal);
        if (!SharedClosureCopiesEnabled)
        {
            return sharing;
        }

        AssertClosureCopiersAreOnlyCalled(program);
        HashSet<string> copyingHelpers = AdtNormalizersCopyingAClosure(program);
        foreach (IrFunction function in program.Functions)
        {
            if (function.Label.EndsWith(ClosureNormalizerSuffix, StringComparison.Ordinal)
                && CopiesSeveralClosures(function, copyingHelpers))
            {
                sharing.Add(function.Label);
            }
        }

        return sharing;
    }

    private static HashSet<string> AdtNormalizersCopyingAClosure(IrProgram program)
    {
        List<IrFunction> helpers = [.. program.Functions.Where(function => function.Label.StartsWith(AdtNormalizerPrefix, StringComparison.Ordinal))];
        HashSet<string> copying = new(StringComparer.Ordinal);
        bool found = true;
        while (found)
        {
            found = false;
            foreach (IrFunction helper in helpers)
            {
                if (!copying.Contains(helper.Label)
                    && helper.Instructions.Exists(instruction => instruction is IrInst.CopyOutClosure { RuntimeManaged: true }
                        || instruction is IrInst.CallKnown call && copying.Contains(call.FuncLabel)))
                {
                    found |= copying.Add(helper.Label);
                }
            }
        }

        return copying;
    }

    // One copy inside a loop, and one call of a helper, which may copy any number, count as several.
    private static bool CopiesSeveralClosures(IrFunction normalizer, HashSet<string> copyingHelpers)
    {
        int copies = 0;
        bool loops = false;
        HashSet<string> passedLabels = new(StringComparer.Ordinal);
        foreach (IrInst instruction in normalizer.Instructions)
        {
            switch (instruction)
            {
                case IrInst.CopyOutClosure { RuntimeManaged: true }:
                    copies++;
                    break;
                case IrInst.CallKnown call when copyingHelpers.Contains(call.FuncLabel):
                    return true;
                case IrInst.Label label:
                    passedLabels.Add(label.Name);
                    break;
                case IrInst.Jump jump:
                    loops |= passedLabels.Contains(jump.Target);
                    break;
            }
        }

        return copies > 1 || copies == 1 && loops;
    }

    // The third argument of a copier is a table: its address must never be taken, or an ordinary
    // closure call would pass its ownership word there.
    [Conditional("DEBUG")]
    private static void AssertClosureCopiersAreOnlyCalled(IrProgram program)
    {
        foreach (IrFunction function in program.Functions.Append(program.EntryFunction))
        {
            foreach (IrInst instruction in function.Instructions)
            {
                string? misused = instruction switch
                {
                    IrInst.MakeClosure make => make.FuncLabel,
                    IrInst.MakeClosureStack make => make.FuncLabel,
                    IrInst.LoadFuncAddr address => address.FuncLabel,
                    IrInst.CallKnown { RuntimeManagedArgumentFlagTemp: >= 0 } call => call.FuncLabel,
                    IrInst.LoadArgumentOwnership => function.Label,
                    _ => null,
                };
                Debug.Assert(misused is null || !IsClosureCopierLabel(misused),
                    $"'{function.Label}' uses the copying helper '{misused}' as an ordinary function.");
            }
        }
    }

    // The word an ordinary call passes when it has no ownership to tell: a copier calling another
    // hands its table on.
    private static LlvmValueHandle ClosureCopyTableFor(LlvmCodegenState state, string calledLabel)
        => state.ClosureCopyTable.Ptr != 0 && IsClosureCopierLabel(calledLabel)
            ? state.ClosureCopyTable
            : LlvmApi.ConstInt(state.I64, 0, 0);

    private static LlvmValueHandle GetOrEmitClosureCopyHelper(
        LlvmCodegenState state,
        string name,
        LlvmTypeHandle type,
        Action<LlvmCodegenState> emitBody)
    {
        LlvmValueHandle existing = LlvmApi.GetNamedFunction(state.Target.Module, name);
        if (existing.Ptr != 0)
        {
            return existing;
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmBasicBlockHandle savedBlock = LlvmApi.GetInsertBlock(builder);
        LlvmMetadataHandle savedLocation = LlvmApi.GetCurrentDebugLocation2(builder);
        LlvmApi.SetCurrentDebugLocation2(builder, default);
        LlvmValueHandle function = LlvmApi.AddFunction(state.Target.Module, name, type);
        LlvmApi.SetLinkage(function, LlvmLinkage.Internal);
        LlvmApi.AddAttributeAtIndex(function, LlvmApi.AttributeIndexFunction,
            LlvmApi.CreateEnumAttribute(state.Target.Context, LlvmApi.GetEnumAttributeKindForName("noinline"), 0));
        LlvmApi.PositionBuilderAtEnd(builder, LlvmApi.AppendBasicBlockInContext(state.Target.Context, function, "entry"));
        emitBody(WithLinuxThreadArena(state with
        {
            Function = function,
            TempSlots = [],
            LocalSlots = [],
            LabelBlocks = new Dictionary<string, LlvmBasicBlockHandle>(StringComparer.Ordinal),
            FallthroughBlocks = [],
            IsEntry = false,
            ClosureCopyTable = default,
        }));
        LlvmApi.PositionBuilderAtEnd(builder, savedBlock);
        LlvmApi.SetCurrentDebugLocation2(builder, savedLocation);
        return function;
    }

    private static LlvmBasicBlockHandle ClosureCopyBlock(LlvmCodegenState state, string name)
        => LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "closure_copy_" + name);

    private static LlvmValueHandle ClosureCopyIsZero(LlvmCodegenState state, LlvmValueHandle word, string name)
        => LlvmApi.BuildICmp(state.Target.Builder, LlvmIntPredicate.Eq, word, LlvmApi.ConstInt(state.I64, 0, 0), name);

    private static LlvmValueHandle ClosureCopySlotAddress(LlvmCodegenState state, LlvmValueHandle cells, LlvmValueHandle index)
        => LlvmApi.BuildAdd(state.Target.Builder, cells, LlvmApi.BuildMul(state.Target.Builder, index,
            LlvmApi.ConstInt(state.I64, ClosureCopySlotBytes, 0), "closure_copy_slot_offset"), "closure_copy_slot");

    /// <summary>
    /// Normalizes an environment with a new table, for a normalizer that copies several closures and
    /// was handed none; answers the dropper the normalizer answers.
    /// </summary>
    private static LlvmValueHandle EmitSharingNormalize(LlvmCodegenState state, LlvmTypeHandle normalizeType, ReadOnlySpan<LlvmValueHandle> arguments)
    {
        LlvmTypeHandle type = LlvmApi.FunctionType(state.I64, [state.I64, state.I64, state.I64, state.I64, state.I64]);
        LlvmValueHandle normalizeHelper = GetOrEmitClosureEnvironmentNormalizeHelper(state, normalizeType);
        LlvmValueHandle helper = GetOrEmitClosureCopyHelper(state, SharingNormalizeName, type, body =>
        {
            LlvmBuilderHandle builder = body.Target.Builder;
            LlvmValueHandle table = LlvmApi.BuildPtrToInt(builder, LlvmApi.BuildAlloca(builder,
                LlvmApi.ArrayType2(body.I64, (ClosureCopyInlineOffset + (ClosureCopyInlineCapacity + 1) * ClosureCopySlotBytes) / sizeof(ulong)),
                "closure_copy_table"), body.I64, "closure_copy_table_address");
            LlvmValueHandle zero = LlvmApi.ConstInt(body.I64, 0, 0);
            LlvmValueHandle inlineCells = LlvmApi.BuildAdd(builder, table,
                LlvmApi.ConstInt(body.I64, ClosureCopyInlineOffset, 0), "closure_copy_inline_cells");
            StoreMemory(body, table, ClosureCopyCellsOffset, inlineCells, "closure_copy_cells");
            StoreMemory(body, table, ClosureCopyCapacityOffset, LlvmApi.ConstInt(body.I64, ClosureCopyInlineCapacity, 0), "closure_copy_capacity");
            StoreMemory(body, table, ClosureCopyCountOffset, zero, "closure_copy_count");
            StoreMemory(body, table, ClosureCopyMarkOffset, LlvmApi.ConstInt(body.I64, ClosureCopyMark, 0), "closure_copy_mark");
            StoreMemory(body, inlineCells, 0, zero, "closure_copy_first_free_slot");

            LlvmValueHandle dropper = LlvmApi.BuildCall2(builder, normalizeType, normalizeHelper,
                [
                    LlvmApi.GetParam(body.Function, 0), LlvmApi.GetParam(body.Function, 1), LlvmApi.GetParam(body.Function, 2),
                    LlvmApi.GetParam(body.Function, 3), LlvmApi.GetParam(body.Function, 4), table,
                ], "closure_copy_dropper");
            LlvmBasicBlockHandle releaseBlock = ClosureCopyBlock(body, "release");
            LlvmBasicBlockHandle doneBlock = ClosureCopyBlock(body, "done");
            LlvmValueHandle entered = LoadMemory(body, table, ClosureCopyCountOffset, "closure_copy_entered");
            LlvmApi.BuildCondBr(builder, ClosureCopyIsZero(body, entered, "closure_copy_none_entered"), doneBlock, releaseBlock);

            LlvmApi.PositionBuilderAtEnd(builder, releaseBlock);
            LlvmValueHandle cells = LoadMemory(body, table, ClosureCopyCellsOffset, "closure_copy_held_cells");
            LlvmValueHandle capacity = LoadMemory(body, table, ClosureCopyCapacityOffset, "closure_copy_held_capacity");
            LlvmValueHandle used = LlvmApi.BuildSelect(builder, ClosureCopyIsInline(body, capacity), entered, capacity, "closure_copy_used_slots");
            EmitForEachEnteredClosureCopy(body, cells, used, (_, copy) => EmitRuntimeRcClosureDrop(body, copy));
            EmitReleaseClosureCopyBlock(body, cells, capacity);
            LlvmApi.BuildBr(builder, doneBlock);

            LlvmApi.PositionBuilderAtEnd(builder, doneBlock);
            LlvmApi.BuildRet(builder, dropper);
        });
        return LlvmApi.BuildCall2(state.Target.Builder, type, helper, arguments, "closure_copy_shared_dropper");
    }

    // The capacity says which kind of table it is: a block has more slots than the frame.
    private static LlvmValueHandle ClosureCopyIsInline(LlvmCodegenState state, LlvmValueHandle capacity)
        => LlvmApi.BuildICmp(state.Target.Builder, LlvmIntPredicate.Eq, capacity,
            LlvmApi.ConstInt(state.I64, ClosureCopyInlineCapacity, 0), "closure_copy_cells_inline");

    // The slots of a table that outgrew its frame are a block of their own.
    private static void EmitReleaseClosureCopyBlock(LlvmCodegenState state, LlvmValueHandle cells, LlvmValueHandle capacity)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmBasicBlockHandle freeBlock = ClosureCopyBlock(state, "free_cells");
        LlvmBasicBlockHandle keptBlock = ClosureCopyBlock(state, "inline_cells");
        LlvmApi.BuildCondBr(builder, ClosureCopyIsInline(state, capacity), keptBlock, freeBlock);
        LlvmApi.PositionBuilderAtEnd(builder, freeBlock);
        _ = EmitRuntimeRcDrop(state, cells);
        LlvmApi.BuildBr(builder, keptBlock);
        LlvmApi.PositionBuilderAtEnd(builder, keptBlock);
    }

    private static void EmitForEachEnteredClosureCopy(
        LlvmCodegenState state,
        LlvmValueHandle cells,
        LlvmValueHandle capacity,
        Action<LlvmValueHandle, LlvmValueHandle> emitVisit)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle indexSlot = EmitEntryScratchSlot(state, state.I64, "closure_copy_index");
        LlvmBasicBlockHandle loopBlock = ClosureCopyBlock(state, "each");
        LlvmBasicBlockHandle readBlock = ClosureCopyBlock(state, "each_read");
        LlvmBasicBlockHandle visitBlock = ClosureCopyBlock(state, "each_visit");
        LlvmBasicBlockHandle nextBlock = ClosureCopyBlock(state, "each_next");
        LlvmBasicBlockHandle endBlock = ClosureCopyBlock(state, "each_end");
        LlvmApi.BuildStore(builder, LlvmApi.ConstInt(state.I64, 0, 0), indexSlot);
        LlvmApi.BuildBr(builder, loopBlock);

        LlvmApi.PositionBuilderAtEnd(builder, loopBlock);
        LlvmValueHandle index = LlvmApi.BuildLoad2(builder, state.I64, indexSlot, "closure_copy_at");
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ult, index, capacity, "closure_copy_more"), readBlock, endBlock);

        LlvmApi.PositionBuilderAtEnd(builder, readBlock);
        LlvmValueHandle slot = ClosureCopySlotAddress(state, cells, index);
        LlvmValueHandle environment = LoadMemory(state, slot, 0, "closure_copy_entry_environment");
        LlvmApi.BuildCondBr(builder, ClosureCopyIsZero(state, environment, "closure_copy_slot_free"), nextBlock, visitBlock);

        LlvmApi.PositionBuilderAtEnd(builder, visitBlock);
        emitVisit(environment, LoadMemory(state, slot, 8, "closure_copy_entry_copy"));
        LlvmApi.BuildBr(builder, nextBlock);

        LlvmApi.PositionBuilderAtEnd(builder, nextBlock);
        LlvmApi.BuildStore(builder, LlvmApi.BuildAdd(builder, index, LlvmApi.ConstInt(state.I64, 1, 0), "closure_copy_next"), indexSlot);
        LlvmApi.BuildBr(builder, loopBlock);
        LlvmApi.PositionBuilderAtEnd(builder, endBlock);
    }

    // Goes from the slot an environment is looked for first until `emitVisit` leaves the loop: it is handed the
    // slot, the environment in it, and the block that goes on to the next slot.
    private static void EmitProbeClosureCopies(
        LlvmCodegenState state,
        LlvmValueHandle cells,
        LlvmValueHandle capacity,
        LlvmValueHandle environment,
        Action<LlvmValueHandle, LlvmValueHandle, LlvmBasicBlockHandle> emitVisit)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle one = LlvmApi.ConstInt(state.I64, 1, 0);
        LlvmValueHandle probeSlot = EmitEntryScratchSlot(state, state.I64, "closure_copy_probe");
        LlvmBasicBlockHandle loopBlock = ClosureCopyBlock(state, "probe");
        LlvmBasicBlockHandle nextBlock = ClosureCopyBlock(state, "probe_next");
        LlvmValueHandle hash = LlvmApi.BuildLShr(builder, LlvmApi.BuildMul(builder, environment,
            LlvmApi.ConstInt(state.I64, ClosureCopyHashFactor, 0), "closure_copy_hash_product"),
            LlvmApi.ConstInt(state.I64, 32, 0), "closure_copy_hash");
        // The slots in the frame are filled from the first on and searched in that order.
        LlvmValueHandle inline = ClosureCopyIsInline(state, capacity);
        hash = LlvmApi.BuildSelect(builder, inline, LlvmApi.ConstInt(state.I64, 0, 0), hash, "closure_copy_start");
        LlvmValueHandle mask = LlvmApi.BuildSelect(builder, inline, LlvmApi.ConstInt(state.I64, ulong.MaxValue, 0),
            LlvmApi.BuildSub(builder, capacity, one, "closure_copy_wrap"), "closure_copy_mask");
        LlvmApi.BuildStore(builder, LlvmApi.BuildAnd(builder, hash, mask, "closure_copy_first"), probeSlot);
        LlvmApi.BuildBr(builder, loopBlock);

        LlvmApi.PositionBuilderAtEnd(builder, loopBlock);
        LlvmValueHandle index = LlvmApi.BuildLoad2(builder, state.I64, probeSlot, "closure_copy_probed");
        LlvmValueHandle slot = ClosureCopySlotAddress(state, cells, index);
        emitVisit(slot, LoadMemory(state, slot, 0, "closure_copy_probed_environment"), nextBlock);

        LlvmApi.PositionBuilderAtEnd(builder, nextBlock);
        LlvmApi.BuildStore(builder, LlvmApi.BuildAnd(builder,
            LlvmApi.BuildAdd(builder, index, one, "closure_copy_following"), mask, "closure_copy_wrapped"), probeSlot);
        LlvmApi.BuildBr(builder, loopBlock);
    }

    // Writes the entry into the first free slot; the table has one.
    private static void EmitPlaceClosureCopy(
        LlvmCodegenState state,
        LlvmValueHandle cells,
        LlvmValueHandle capacity,
        LlvmValueHandle environment,
        LlvmValueHandle copy)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmBasicBlockHandle placedBlock = ClosureCopyBlock(state, "placed");
        EmitProbeClosureCopies(state, cells, capacity, environment, (slot, taken, nextBlock) =>
        {
            LlvmBasicBlockHandle freeBlock = ClosureCopyBlock(state, "place");
            LlvmApi.BuildCondBr(builder, ClosureCopyIsZero(state, taken, "closure_copy_place_here"), freeBlock, nextBlock);
            LlvmApi.PositionBuilderAtEnd(builder, freeBlock);
            StoreMemory(state, slot, 0, environment, "closure_copy_place_environment");
            StoreMemory(state, slot, 8, copy, "closure_copy_place_copy");
            LlvmApi.BuildBr(builder, placedBlock);
        });
        LlvmApi.PositionBuilderAtEnd(builder, placedBlock);
    }

    /// <summary>
    /// The copy of a closure a copier meets, given that copier's table: a reference to the copy the
    /// table has for the same environment, or a new copy, which is entered. The code and the packed
    /// word must agree too, since the functions of a recursive group share one environment.
    /// </summary>
    private static LlvmValueHandle EmitNestedClosureCopy(LlvmCodegenState state, LlvmValueHandle source)
    {
        LlvmTypeHandle type = LlvmApi.FunctionType(state.I64, [state.I64, state.I64]);
        LlvmValueHandle helper = GetOrEmitClosureCopyHelper(state, NestedClosureCopyName, type, EmitNestedClosureCopyBody);
        return LlvmApi.BuildCall2(state.Target.Builder, type, helper, [source, state.ClosureCopyTable], "copy_closure_nested");
    }

    private static void EmitNestedClosureCopyBody(LlvmCodegenState state)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle source = LlvmApi.GetParam(state.Function, 0);
        LlvmValueHandle table = LlvmApi.GetParam(state.Function, 1);
        LlvmValueHandle environment = LoadMemory(state, source, 8, "closure_copy_environment");
        LlvmValueHandle packed = LoadMemory(state, source, 16, "closure_copy_packed");
        LlvmValueHandle size = LlvmApi.BuildAnd(builder, packed, LlvmApi.ConstInt(state.I64, ClosureEnvironmentSizeMask, 0), "closure_copy_size");
        LlvmValueHandle code = LoadMemory(state, source, 0, "closure_copy_code");
        LlvmValueHandle dropper = LoadMemory(state, source, 24, "closure_copy_source_dropper");
        LlvmValueHandle copiedPacked = LlvmApi.BuildOr(builder, packed, LlvmApi.ConstInt(state.I64, ClosureRuntimeManagedBit, 0), "closure_copy_counted_packed");
        EmitVerifyClosureEnvironmentOwnedWhenCopied(state, packed, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq,
            LlvmApi.BuildAnd(builder, packed, LlvmApi.ConstInt(state.I64, ClosureRuntimeManagedBit, 0), "closure_copy_source_counted"),
            LlvmApi.ConstInt(state.I64, 0, 0), "closure_copy_source_is_arena"));
        LlvmBasicBlockHandle emptyBlock = ClosureCopyBlock(state, "empty");
        LlvmBasicBlockHandle capturesBlock = ClosureCopyBlock(state, "captures");
        LlvmBasicBlockHandle sharingBlock = ClosureCopyBlock(state, "sharing");
        LlvmBasicBlockHandle missBlock = ClosureCopyBlock(state, "miss");
        LlvmValueHandle empty = ClosureCopyIsZero(state, environment, "closure_copy_no_environment");
        if (EmptyClosureEnvironmentSkipped)
        {
            empty = LlvmApi.BuildOr(builder, empty, ClosureCopyIsZero(state, size, "closure_copy_empty_environment"), "closure_copy_nothing_captured");
        }

        LlvmApi.BuildCondBr(builder, empty, emptyBlock, capturesBlock);

        LlvmApi.PositionBuilderAtEnd(builder, emptyBlock);
        LlvmValueHandle emptyCopy = EmitNewCountedClosure(state, code, LlvmApi.ConstInt(state.I64, 0, 0), copiedPacked);
        StoreMemory(state, emptyCopy, 24, dropper, "closure_copy_store_dropper");
        LlvmApi.BuildRet(builder, emptyCopy);

        LlvmApi.PositionBuilderAtEnd(builder, capturesBlock);
        LlvmApi.BuildCondBr(builder, ClosureCopyIsZero(state, table, "closure_copy_no_table"), missBlock, sharingBlock);

        ClosureCopySource parts = new(code, environment, size, copiedPacked, dropper);
        LlvmApi.PositionBuilderAtEnd(builder, sharingBlock);
        EmitClosureCopyTableCheck(state, table);
        EmitReturnEnteredClosureCopy(state, table, parts, missBlock);

        LlvmApi.PositionBuilderAtEnd(builder, missBlock);
        EmitReturnNewClosureCopy(state, table, parts);
    }

    private readonly record struct ClosureCopySource(
        LlvmValueHandle Code,
        LlvmValueHandle Environment,
        LlvmValueHandle Size,
        LlvmValueHandle CopiedPacked,
        LlvmValueHandle Dropper);

    private static void EmitReturnEnteredClosureCopy(
        LlvmCodegenState state, LlvmValueHandle table, ClosureCopySource source, LlvmBasicBlockHandle missBlock)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        EmitProbeClosureCopies(
            state,
            LoadMemory(state, table, ClosureCopyCellsOffset, "closure_copy_cells"),
            LoadMemory(state, table, ClosureCopyCapacityOffset, "closure_copy_capacity"),
            source.Environment,
            (slot, taken, nextBlock) =>
            {
                LlvmBasicBlockHandle takenBlock = ClosureCopyBlock(state, "taken");
                LlvmBasicBlockHandle sameBlock = ClosureCopyBlock(state, "same_environment");
                LlvmBasicBlockHandle hitBlock = ClosureCopyBlock(state, "hit");
                LlvmApi.BuildCondBr(builder, ClosureCopyIsZero(state, taken, "closure_copy_absent"), missBlock, takenBlock);
                LlvmApi.PositionBuilderAtEnd(builder, takenBlock);
                LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, taken, source.Environment, "closure_copy_is_environment"), sameBlock, nextBlock);
                LlvmApi.PositionBuilderAtEnd(builder, sameBlock);
                LlvmValueHandle copy = LoadMemory(state, slot, 8, "closure_copy_found");
                LlvmValueHandle sameCode = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, LoadMemory(state, copy, 0, "closure_copy_found_code"), source.Code, "closure_copy_same_code");
                LlvmValueHandle samePacked = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, LoadMemory(state, copy, 16, "closure_copy_found_packed"), source.CopiedPacked, "closure_copy_same_packed");
                LlvmApi.BuildCondBr(builder, LlvmApi.BuildAnd(builder, sameCode, samePacked, "closure_copy_is_same"), hitBlock, nextBlock);
                LlvmApi.PositionBuilderAtEnd(builder, hitBlock);
                LlvmApi.BuildRet(builder, EmitRuntimeRcDup(state, copy));
            });
    }

    // Both cells are allocated in front of the call that copies the captures, so little is held
    // across it: a chain of closures takes one frame of this function per link.
    private static void EmitReturnNewClosureCopy(LlvmCodegenState state, LlvmValueHandle table, ClosureCopySource source)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle madeEnvironment = EmitRuntimeRcAllocDynamic(state, source.Size, "closure_copy_env");
        LlvmValueHandle made = EmitNewCountedClosure(state, source.Code, madeEnvironment, source.CopiedPacked);
        LlvmTypeHandle normalizeType = LlvmApi.FunctionType(state.I64, [state.I64, state.I64, state.I64, state.I64, state.I64, state.I64]);
        StoreMemory(state, made, 24, LlvmApi.BuildCall2(builder, normalizeType, GetOrEmitClosureEnvironmentNormalizeHelper(state, normalizeType),
            [source.Code, source.Environment, madeEnvironment, source.Size, source.Dropper, table], "closure_copy_dropper"), "closure_copy_store_dropper");
        LlvmBasicBlockHandle enterBlock = ClosureCopyBlock(state, "enter_made");
        LlvmBasicBlockHandle madeBlock = ClosureCopyBlock(state, "made");
        LlvmApi.BuildCondBr(builder, ClosureCopyIsZero(state, table, "closure_copy_none_kept"), madeBlock, enterBlock);

        LlvmApi.PositionBuilderAtEnd(builder, enterBlock);
        LlvmTypeHandle enterType = LlvmApi.FunctionType(LlvmApi.VoidTypeInContext(state.Target.Context), [state.I64, state.I64, state.I64]);
        _ = LlvmApi.BuildCall2(builder, enterType, GetOrEmitClosureCopyHelper(state, ClosureCopyEnterName, enterType, EmitEnterClosureCopyBody),
            [table, source.Environment, made], string.Empty);
        LlvmApi.BuildBr(builder, madeBlock);

        LlvmApi.PositionBuilderAtEnd(builder, madeBlock);
        LlvmApi.BuildRet(builder, made);
    }

    // A counted closure cell without its dropper word.
    private static LlvmValueHandle EmitNewCountedClosure(
        LlvmCodegenState state, LlvmValueHandle code, LlvmValueHandle environment, LlvmValueHandle packed)
    {
        LlvmValueHandle closure = EmitRuntimeRcAllocDynamic(state, LlvmApi.ConstInt(state.I64, ClosureSizeBytes, 0), "closure_copy_cell");
        StoreMemory(state, closure, 0, code, "closure_copy_store_code");
        StoreMemory(state, closure, 8, environment, "closure_copy_store_env");
        StoreMemory(state, closure, 16, packed, "closure_copy_store_packed");
        return closure;
    }

    private static void EmitClosureCopyTableCheck(LlvmCodegenState state, LlvmValueHandle table)
    {
        if (!RcPoisonEnabled)
        {
            return;
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmBasicBlockHandle tableBlock = ClosureCopyBlock(state, "is_table");
        LlvmBasicBlockHandle strayBlock = ClosureCopyBlock(state, "is_no_table");
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq,
            LoadMemory(state, table, ClosureCopyMarkOffset, "closure_copy_marked"),
            LlvmApi.ConstInt(state.I64, ClosureCopyMark, 0), "closure_copy_mark_right"), tableBlock, strayBlock);
        LlvmApi.PositionBuilderAtEnd(builder, strayBlock);
        EmitPoisonedBuildAbort(state, "closure copied with a stray table\n");
        LlvmApi.PositionBuilderAtEnd(builder, tableBlock);
    }

    // Enters a copy, with a reference of the table's own: behind the last one in the frame, with a
    // free slot after it to end a search, or in a block, whose slots double when three quarters of
    // them would be taken.
    private static void EmitEnterClosureCopyBody(LlvmCodegenState state)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle table = LlvmApi.GetParam(state.Function, 0);
        LlvmValueHandle copy = LlvmApi.GetParam(state.Function, 2);
        _ = EmitRuntimeRcDup(state, copy);
        LlvmValueHandle taken = LoadMemory(state, table, ClosureCopyCountOffset, "closure_copy_taken");
        LlvmValueHandle count = LlvmApi.BuildAdd(builder, taken, LlvmApi.ConstInt(state.I64, 1, 0), "closure_copy_taken_now");
        StoreMemory(state, table, ClosureCopyCountOffset, count, "closure_copy_count");
        LlvmValueHandle cells = LoadMemory(state, table, ClosureCopyCellsOffset, "closure_copy_old_cells");
        LlvmValueHandle capacity = LoadMemory(state, table, ClosureCopyCapacityOffset, "closure_copy_old_capacity");
        LlvmBasicBlockHandle appendBlock = ClosureCopyBlock(state, "append");
        LlvmBasicBlockHandle hashedBlock = ClosureCopyBlock(state, "hashed");
        LlvmBasicBlockHandle growBlock = ClosureCopyBlock(state, "grow");
        LlvmBasicBlockHandle enterBlock = ClosureCopyBlock(state, "enter");
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildAnd(builder, ClosureCopyIsInline(state, capacity),
            LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ult, taken, capacity, "closure_copy_frame_has_room"), "closure_copy_appends"), appendBlock, hashedBlock);

        LlvmApi.PositionBuilderAtEnd(builder, appendBlock);
        LlvmValueHandle slot = ClosureCopySlotAddress(state, cells, taken);
        StoreMemory(state, slot, 0, LlvmApi.GetParam(state.Function, 1), "closure_copy_append_environment");
        StoreMemory(state, slot, 8, copy, "closure_copy_append_copy");
        StoreMemory(state, slot, ClosureCopySlotBytes, LlvmApi.ConstInt(state.I64, 0, 0), "closure_copy_next_free_slot");
        LlvmApi.BuildRetVoid(builder);

        LlvmApi.PositionBuilderAtEnd(builder, hashedBlock);
        LlvmValueHandle full = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ugt,
            LlvmApi.BuildMul(builder, count, LlvmApi.ConstInt(state.I64, 4, 0), "closure_copy_taken_quarters"),
            LlvmApi.BuildMul(builder, capacity, LlvmApi.ConstInt(state.I64, 3, 0), "closure_copy_limit_quarters"), "closure_copy_full");
        LlvmApi.BuildCondBr(builder, full, growBlock, enterBlock);

        LlvmApi.PositionBuilderAtEnd(builder, growBlock);
        LlvmValueHandle grownCapacity = LlvmApi.BuildMul(builder, capacity, LlvmApi.ConstInt(state.I64, 2, 0), "closure_copy_grown_capacity");
        LlvmValueHandle grown = EmitRuntimeRcAllocDynamic(state, LlvmApi.BuildMul(builder, grownCapacity,
            LlvmApi.ConstInt(state.I64, ClosureCopySlotBytes, 0), "closure_copy_grown_size"), "closure_copy_grown");
        EmitFreeClosureCopySlots(state, grown, grownCapacity);
        EmitForEachEnteredClosureCopy(state, cells, capacity, (environment, entered) => EmitPlaceClosureCopy(state, grown, grownCapacity, environment, entered));
        EmitReleaseClosureCopyBlock(state, cells, capacity);
        StoreMemory(state, table, ClosureCopyCellsOffset, grown, "closure_copy_cells");
        StoreMemory(state, table, ClosureCopyCapacityOffset, grownCapacity, "closure_copy_capacity");
        LlvmApi.BuildBr(builder, enterBlock);

        LlvmApi.PositionBuilderAtEnd(builder, enterBlock);
        EmitPlaceClosureCopy(
            state,
            LoadMemory(state, table, ClosureCopyCellsOffset, "closure_copy_cells"),
            LoadMemory(state, table, ClosureCopyCapacityOffset, "closure_copy_capacity"),
            LlvmApi.GetParam(state.Function, 1),
            copy);
        LlvmApi.BuildRetVoid(builder);
    }

    private static void EmitFreeClosureCopySlots(LlvmCodegenState state, LlvmValueHandle cells, LlvmValueHandle capacity)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle indexSlot = EmitEntryScratchSlot(state, state.I64, "closure_copy_free_index");
        LlvmBasicBlockHandle loopBlock = ClosureCopyBlock(state, "free");
        LlvmBasicBlockHandle endBlock = ClosureCopyBlock(state, "freed");
        LlvmApi.BuildStore(builder, LlvmApi.ConstInt(state.I64, 0, 0), indexSlot);
        LlvmApi.BuildBr(builder, loopBlock);
        LlvmApi.PositionBuilderAtEnd(builder, loopBlock);
        LlvmValueHandle index = LlvmApi.BuildLoad2(builder, state.I64, indexSlot, "closure_copy_free_at");
        StoreMemory(state, ClosureCopySlotAddress(state, cells, index), 0, LlvmApi.ConstInt(state.I64, 0, 0), "closure_copy_free_slot");
        LlvmValueHandle next = LlvmApi.BuildAdd(builder, index, LlvmApi.ConstInt(state.I64, 1, 0), "closure_copy_free_next");
        LlvmApi.BuildStore(builder, next, indexSlot);
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ult, next, capacity, "closure_copy_free_more"), loopBlock, endBlock);
        LlvmApi.PositionBuilderAtEnd(builder, endBlock);
    }
}
