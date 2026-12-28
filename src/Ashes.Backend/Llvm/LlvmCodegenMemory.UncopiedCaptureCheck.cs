using Ashes.Backend.Llvm.Interop;
using Ashes.Semantics;

namespace Ashes.Backend.Llvm;

/// <summary>
/// The check for a closure copied onto the reference-counted heap without its captures (compiling with
/// ASHES_RC_POISON=1). A closure whose label has no environment normalizer is copied word for word: a
/// capture that points into a region goes with that region while the copy lives on, and the program
/// crashes, if at all, wherever the closure is next applied. Each capture the lowering names as a
/// pointer (<see cref="IrProgram.UncopiedClosurePointerCaptures"/>) must therefore be absent, a
/// reference-counted cell, or part of the program image; otherwise the program writes
/// <c>closure copied without its captures</c> to standard error and ends with exit code 134. A copy
/// whose source's region is kept for as long as the copy (<see cref="IrInst.CopyOutClosure.SourceRegionKept"/>)
/// is not checked.
/// </summary>
internal static partial class LlvmCodegen
{
    // Every target's image is loaded below this address and its regions are mapped above it.
    private const ulong ProgramImageAddressBound = 1UL << 33;

    private const string UncopiedCaptureCheckName = "__ashes_closure_uncopied_capture_check";

    // How many copies of a closure whose region is kept are being made: their normalizers copy the
    // closures captured in the same region, which the check must leave out too.
    private const string RegionKeptCopiesName = "__ashes_region_kept_closure_copies";

    private static void AddUncopiedCaptureCheckGlobal(LlvmTargetContext target, LlvmTypeHandle i64)
    {
        if (RcPoisonEnabled)
        {
            AddZeroInitializedI64Global(target, i64, RegionKeptCopiesName);
        }
    }

    private static LlvmValueHandle EmitCopyOutClosureOfRegion(LlvmCodegenState state, IrInst.CopyOutClosure copy)
    {
        bool counts = copy.SourceRegionKept && RcPoisonEnabled;
        LlvmValueHandle counter = counts ? LlvmApi.GetNamedGlobal(state.Target.Module, RegionKeptCopiesName) : default;
        if (counts)
        {
            EmitLeakCheckAdd(state, LlvmApi.ConstInt(state.I64, 1, 0), counter, "region_kept_copy_begin");
        }

        LlvmValueHandle copied = EmitCopyOutClosure(state, copy.SrcTemp, copy.RuntimeManaged, copy.DeclinedWhenShared);
        if (counts)
        {
            EmitLeakCheckAdd(state, LlvmApi.ConstInt(state.I64, ulong.MaxValue, 0), counter, "region_kept_copy_end");
        }

        return copied;
    }

    private static void EmitUncopiedCaptureCheck(
        LlvmCodegenState state, LlvmValueHandle closure, bool declinedWhenShared)
    {
        if (!RcPoisonEnabled || state.Target.UncopiedClosurePointerCaptures.Count == 0)
        {
            return;
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle code = LoadMemory(state, closure, 0, "uncopied_capture_closure_code");
        LlvmValueHandle environment = LoadMemory(state, closure, 8, "uncopied_capture_closure_env");
        LlvmValueHandle dropper = LoadMemory(state, closure, 24, "uncopied_capture_closure_dropper");
        LlvmTypeHandle checkType = LlvmApi.FunctionType(state.I64, [state.I64, state.I64]);
        LlvmValueHandle zero = LlvmApi.ConstInt(state.I64, 0, 0);
        // A copy without a dropper is dropped again by the lowering where it says so.
        LlvmValueHandle checkedEnvironment = declinedWhenShared
            ? LlvmApi.BuildSelect(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, dropper, zero, "uncopied_capture_declined"),
                zero, environment, "uncopied_capture_environment")
            : environment;
        _ = LlvmApi.BuildCall2(builder, checkType, GetOrEmitUncopiedCaptureCheck(state, checkType), [code, checkedEnvironment], "uncopied_capture_check");
    }

    private static LlvmValueHandle GetOrEmitUncopiedCaptureCheck(LlvmCodegenState state, LlvmTypeHandle checkType)
    {
        LlvmValueHandle existing = LlvmApi.GetNamedFunction(state.Target.Module, UncopiedCaptureCheckName);
        if (existing.Ptr != 0)
        {
            return existing;
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmBasicBlockHandle savedBlock = LlvmApi.GetInsertBlock(builder);
        LlvmValueHandle check = LlvmApi.AddFunction(state.Target.Module, UncopiedCaptureCheckName, checkType);
        LlvmApi.SetLinkage(check, LlvmLinkage.Internal);
        LlvmApi.AddAttributeAtIndex(check, LlvmApi.AttributeIndexFunction,
            LlvmApi.CreateEnumAttribute(state.Target.Context, LlvmApi.GetEnumAttributeKindForName("noinline"), 0));
        LlvmCodegenState checkState = state with
        {
            Function = check,
            TempSlots = [],
            LocalSlots = [],
            LabelBlocks = new Dictionary<string, LlvmBasicBlockHandle>(StringComparer.Ordinal),
            FallthroughBlocks = [],
            IsEntry = false,
        };
        LlvmApi.PositionBuilderAtEnd(builder, LlvmApi.AppendBasicBlockInContext(state.Target.Context, check, "entry"));
        EmitUncopiedCaptureCheckBody(checkState, LlvmApi.GetParam(check, 0), LlvmApi.GetParam(check, 1));
        LlvmApi.PositionBuilderAtEnd(builder, savedBlock);
        return check;
    }

    private static void EmitUncopiedCaptureCheckBody(LlvmCodegenState state, LlvmValueHandle code, LlvmValueHandle environment)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle zero = LlvmApi.ConstInt(state.I64, 0, 0);
        LlvmBasicBlockHandle doneBlock = NewCheckBlock(state, "uncopied_capture_done");
        LlvmBasicBlockHandle lostBlock = NewCheckBlock(state, "uncopied_capture_lost");
        LlvmBasicBlockHandle firstBlock = NewCheckBlock(state, "uncopied_capture_first");
        LlvmValueHandle regionKept = LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ne,
            LlvmApi.BuildLoad2(builder, state.I64, LlvmApi.GetNamedGlobal(state.Target.Module, RegionKeptCopiesName), "uncopied_capture_kept_copies"),
            zero, "uncopied_capture_region_kept");
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildOr(builder, regionKept,
            LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, environment, zero, "uncopied_capture_no_environment"), "uncopied_capture_not_checked"), doneBlock, firstBlock);
        LlvmApi.PositionBuilderAtEnd(builder, firstBlock);
        foreach ((string label, IReadOnlyList<int> offsets) in state.Target.UncopiedClosurePointerCaptures.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            if (!state.LiftedFunctions.TryGetValue(label, out LlvmValueHandle closureFunction))
            {
                continue;
            }

            LlvmBasicBlockHandle capturesBlock = NewCheckBlock(state, "uncopied_capture_label");
            LlvmBasicBlockHandle nextBlock = NewCheckBlock(state, "uncopied_capture_next");
            LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Eq, code,
                LlvmApi.BuildPtrToInt(builder, closureFunction, state.I64, "uncopied_capture_code"), "uncopied_capture_is_label"), capturesBlock, nextBlock);
            LlvmApi.PositionBuilderAtEnd(builder, capturesBlock);
            foreach (int offset in offsets)
            {
                EmitUncopiedCaptureCheckOf(state, LoadMemory(state, environment, offset, "uncopied_capture"), lostBlock);
            }

            LlvmApi.BuildBr(builder, doneBlock);
            LlvmApi.PositionBuilderAtEnd(builder, nextBlock);
        }

        LlvmApi.BuildBr(builder, doneBlock);
        LlvmApi.PositionBuilderAtEnd(builder, lostBlock);
        EmitPoisonedBuildAbort(state, "closure copied without its captures\n");
        LlvmApi.PositionBuilderAtEnd(builder, doneBlock);
        LlvmApi.BuildRet(builder, zero);
    }

    private static void EmitUncopiedCaptureCheckOf(LlvmCodegenState state, LlvmValueHandle capture, LlvmBasicBlockHandle lostBlock)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmBasicBlockHandle regionBlock = NewCheckBlock(state, "uncopied_capture_mapped");
        LlvmBasicBlockHandle keptBlock = NewCheckBlock(state, "uncopied_capture_kept");
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ult, capture,
            LlvmApi.ConstInt(state.I64, ProgramImageAddressBound, 0), "uncopied_capture_static"), keptBlock, regionBlock);
        LlvmApi.PositionBuilderAtEnd(builder, regionBlock);
        LlvmApi.BuildCondBr(builder, LlvmApi.BuildICmp(builder, LlvmIntPredicate.Ne,
            EmitIsReferenceCounted(state, capture, "uncopied_capture_counted"), LlvmApi.ConstInt(state.I64, 0, 0), "uncopied_capture_is_counted"),
            keptBlock, lostBlock);
        LlvmApi.PositionBuilderAtEnd(builder, keptBlock);
    }

    private static LlvmBasicBlockHandle NewCheckBlock(LlvmCodegenState state, string name)
        => LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, name);
}
