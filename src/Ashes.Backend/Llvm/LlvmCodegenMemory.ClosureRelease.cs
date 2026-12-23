using Ashes.Backend.Llvm.Interop;
using Ashes.Semantics;

namespace Ashes.Backend.Llvm;

/// <summary>
/// The release of closures that own closures. A closure's dropper releases what its environment
/// owns, other closures among it, and each of those was released from within the dropper: a chain of
/// 100,000 closures, each capturing the one before, took as many stack frames and overflowed the
/// default stack. A dropper that can reach another closure's release therefore hands the closure it
/// is called for to one function per module (<see cref="ClosureReleaseHelperName"/>), which runs
/// such droppers in a loop: a closure losing its last reference while the loop runs, however deep in
/// the lists, tuples and constructors a dropper walks, is only queued. It is linked through its code
/// word, which nothing reads any more, with its count set to 0, so a poisoned build still catches a
/// second release of it.
/// <para>
/// The release of a closure passes the closure as the dropper's first argument, and the dropper
/// answers 1 when it took it over. A dropper called with 0 there does its own work: that is how the
/// loop, and the cleanup of an arena closure, run it. A dropper that reaches no closure
/// (<see cref="DroppersReachingAClosure"/>) ignores the argument, and its closure is released in
/// place.
/// </para>
/// <para>
/// The closures one dropper queues go, in the order it reached them, in front of those still
/// waiting. The droppers that queue, and every dropper that closes a file or a socket is one, so run
/// in the order the recursion ran them.
/// </para>
/// <para>
/// Whether a loop is running, and where it takes the next closure, is one word per thread: the
/// first word of the thread's free-list table, the bin of blocks of size 0, which do not exist. It
/// holds the address the next queued closure is written to, 0 when no loop is running. Compiling
/// with GRC_NO_CLOSURERELEASEQUEUE=1 releases closures recursively.
/// </para>
/// </summary>
internal static partial class LlvmCodegen
{
    private const string ClosureReleaseHelperName = "__ashes_rc_closure_release";

    private const string RuntimeManagedClosureDropperPrefix = "__rc_cdrop_";

    private const string ClosureResourceDropperPrefix = "__cdrop_";

    private static bool ClosureReleaseQueueEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CLOSURERELEASEQUEUE") is null;

    // The closure droppers that can release another closure, themselves or through the droppers they
    // call, and those that close resources.
    private static HashSet<string> DroppersReachingAClosure(IrProgram program)
    {
        HashSet<string> reaching = new(StringComparer.Ordinal);
        if (!ClosureReleaseQueueEnabled)
        {
            return reaching;
        }

        // Every function that releases a closure itself, then its callers, and theirs: each
        // instruction is looked at once however many droppers the program has.
        Dictionary<string, List<string>> callers = new(StringComparer.Ordinal);
        Stack<string> pending = new();
        foreach (IrFunction function in program.Functions)
        {
            if (ReleasesAClosureItself(function, callers) && reaching.Add(function.Label))
            {
                pending.Push(function.Label);
            }
        }

        while (pending.TryPop(out string? label))
        {
            foreach (string caller in callers.GetValueOrDefault(label, []))
            {
                if (reaching.Add(caller))
                {
                    pending.Push(caller);
                }
            }
        }

        reaching.RemoveWhere(label => !label.StartsWith(RuntimeManagedClosureDropperPrefix, StringComparison.Ordinal)
            && !label.StartsWith(ClosureResourceDropperPrefix, StringComparison.Ordinal));
        return reaching;
    }

    // Notes the function as a caller of every function it names, and answers whether it releases a
    // closure, or may, without them.
    private static bool ReleasesAClosureItself(IrFunction function, Dictionary<string, List<string>> callers)
    {
        bool releases = function.Label.StartsWith(ClosureResourceDropperPrefix, StringComparison.Ordinal);
        foreach (IrInst instruction in function.Instructions)
        {
            string? called = instruction switch
            {
                IrInst.RcDrop drop => drop.StructuralDropperLabel,
                IrInst.CallKnown call => call.FuncLabel,
                _ => null,
            };
            if (called is null)
            {
                releases |= instruction is IrInst.CallClosure or IrInst.CleanupResource
                    || (instruction is IrInst.RcDrop drop && string.Equals(drop.TypeName, "Function", StringComparison.Ordinal));
                continue;
            }

            if (!callers.TryGetValue(called, out List<string>? known))
            {
                known = [];
                callers[called] = known;
            }

            known.Add(function.Label);
        }

        return releases;
    }

    // At the entry of a dropper that reaches a closure: called for a closure being released, it hands
    // the closure over and answers 1.
    private static void EmitHandOverToClosureRelease(LlvmCodegenState state, IrFunction function)
    {
        if (!state.Target.DroppersReachingAClosure.Contains(function.Label))
        {
            return;
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle closure = LlvmApi.GetParam(state.Function, 0);
        LlvmBasicBlockHandle handOverBlock = ClosureReleaseBlock(state, "hand_over");
        LlvmBasicBlockHandle ownWorkBlock = ClosureReleaseBlock(state, "own_work");
        LlvmApi.BuildCondBr(builder, ClosureReleaseIs(state, closure, 0, "closure_release_own_work"), ownWorkBlock, handOverBlock);

        LlvmApi.PositionBuilderAtEnd(builder, handOverBlock);
        LlvmTypeHandle helperType = LlvmApi.FunctionType(LlvmApi.VoidTypeInContext(state.Target.Context), [state.I64]);
        _ = LlvmApi.BuildCall2(builder, helperType, GetOrEmitClosureReleaseHelper(state, helperType), [closure], "");
        LlvmApi.BuildRet(builder, LlvmApi.ConstInt(state.I64, 1, 0));

        LlvmApi.PositionBuilderAtEnd(builder, ownWorkBlock);
    }

    private static LlvmValueHandle GetOrEmitClosureReleaseHelper(LlvmCodegenState state, LlvmTypeHandle helperType)
    {
        LlvmValueHandle existing = LlvmApi.GetNamedFunction(state.Target.Module, ClosureReleaseHelperName);
        if (existing.Ptr != 0)
        {
            return existing;
        }

        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmBasicBlockHandle savedBlock = LlvmApi.GetInsertBlock(builder);
        LlvmMetadataHandle savedLocation = LlvmApi.GetCurrentDebugLocation2(builder);
        LlvmApi.SetCurrentDebugLocation2(builder, default);
        LlvmValueHandle fn = LlvmApi.AddFunction(state.Target.Module, ClosureReleaseHelperName, helperType);
        LlvmApi.SetLinkage(fn, LlvmLinkage.Internal);
        LlvmApi.AddAttributeAtIndex(fn, LlvmApi.AttributeIndexFunction,
            LlvmApi.CreateEnumAttribute(state.Target.Context, LlvmApi.GetEnumAttributeKindForName("noinline"), 0));
        LlvmApi.PositionBuilderAtEnd(builder, LlvmApi.AppendBasicBlockInContext(state.Target.Context, fn, "entry"));
        LlvmCodegenState helperState = WithLinuxThreadArena(state with
        {
            Function = fn,
            TempSlots = [],
            LocalSlots = [],
            LabelBlocks = new Dictionary<string, LlvmBasicBlockHandle>(StringComparer.Ordinal),
            FallthroughBlocks = [],
            IsEntry = false,
        });
        EmitClosureReleaseBody(helperState, LlvmApi.GetParam(fn, 0));
        LlvmApi.PositionBuilderAtEnd(builder, savedBlock);
        LlvmApi.SetCurrentDebugLocation2(builder, savedLocation);
        return fn;
    }

    private static LlvmBasicBlockHandle ClosureReleaseBlock(LlvmCodegenState state, string name)
        => LlvmApi.AppendBasicBlockInContext(state.Target.Context, state.Function, "closure_release_" + name);

    private static LlvmValueHandle ClosureReleaseIs(LlvmCodegenState state, LlvmValueHandle word, ulong value, string name)
        => LlvmApi.BuildICmp(state.Target.Builder, LlvmIntPredicate.Eq, word, LlvmApi.ConstInt(state.I64, value, 0), name);

    // The closure lost its last reference. It is queued when a loop is running on this thread, and
    // starts one otherwise.
    private static void EmitClosureReleaseBody(LlvmCodegenState state, LlvmValueHandle closure)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle zero = LlvmApi.ConstInt(state.I64, 0, 0);
        LlvmBasicBlockHandle queueBlock = ClosureReleaseBlock(state, "queue");
        LlvmBasicBlockHandle startBlock = ClosureReleaseBlock(state, "start");
        LlvmBasicBlockHandle doneBlock = ClosureReleaseBlock(state, "done");
        LlvmValueHandle allocationBase = LlvmApi.BuildSub(builder, closure,
            LlvmApi.ConstInt(state.I64, (ulong)HeapLayouts.RcHeader.SizeBytes, 0), "closure_release_base");
        StoreMemory(state, allocationBase, HeapLayouts.RcHeader.ReferenceCountOffsetBytes, zero, "closure_release_gone");
        LlvmValueHandle queueWord = EmitRuntimeRcFreeListBinSlot(state, zero, "closure_release");
        LlvmValueHandle end = LlvmApi.BuildLoad2(builder, state.I64, queueWord, "closure_release_end");
        LlvmApi.BuildCondBr(builder, ClosureReleaseIs(state, end, 0, "closure_release_outermost"), startBlock, queueBlock);

        LlvmApi.PositionBuilderAtEnd(builder, queueBlock);
        StoreMemory(state, closure, 0, zero, "closure_release_last_link");
        StoreMemory(state, end, 0, closure, "closure_release_link");
        LlvmApi.BuildStore(builder, closure, queueWord);
        LlvmApi.BuildBr(builder, doneBlock);

        LlvmApi.PositionBuilderAtEnd(builder, startBlock);
        EmitDrainClosures(state, closure, queueWord, doneBlock);

        LlvmApi.PositionBuilderAtEnd(builder, doneBlock);
        LlvmApi.BuildRetVoid(builder);
    }

    // Runs the closure's dropper and every one it leads to. `queued` is the head of what the running
    // dropper queues, `waiting` what earlier ones left.
    private static void EmitDrainClosures(LlvmCodegenState state, LlvmValueHandle closure, LlvmValueHandle queueWord, LlvmBasicBlockHandle doneBlock)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmValueHandle zero = LlvmApi.ConstInt(state.I64, 0, 0);
        LlvmBasicBlockHandle loopBlock = ClosureReleaseBlock(state, "loop");
        LlvmBasicBlockHandle joinBlock = ClosureReleaseBlock(state, "join");
        LlvmBasicBlockHandle freeBlock = ClosureReleaseBlock(state, "free");
        LlvmBasicBlockHandle nextBlock = ClosureReleaseBlock(state, "next");
        LlvmBasicBlockHandle takeBlock = ClosureReleaseBlock(state, "take");
        LlvmBasicBlockHandle finishBlock = ClosureReleaseBlock(state, "finish");
        LlvmValueHandle queued = EmitEntryScratchSlot(state, state.I64, "closure_release_queued_head");
        LlvmValueHandle waiting = EmitEntryScratchSlot(state, state.I64, "closure_release_waiting");
        LlvmValueHandle current = EmitEntryScratchSlot(state, state.I64, "closure_release_current");
        LlvmValueHandle queuedAddress = LlvmApi.BuildPtrToInt(builder, queued, state.I64, "closure_release_queued_address");
        LlvmApi.BuildStore(builder, zero, waiting);
        LlvmApi.BuildStore(builder, closure, current);
        LlvmApi.BuildBr(builder, loopBlock);

        LlvmApi.PositionBuilderAtEnd(builder, loopBlock);
        LlvmApi.BuildStore(builder, zero, queued);
        LlvmApi.BuildStore(builder, queuedAddress, queueWord);
        LlvmValueHandle running = LlvmApi.BuildLoad2(builder, state.I64, current, "closure_release_running");
        _ = EmitClosureDropperCall(state, running, zero, "closure_release");
        LlvmValueHandle firstQueued = LlvmApi.BuildLoad2(builder, state.I64, queued, "closure_release_first_queued");
        LlvmApi.BuildCondBr(builder, ClosureReleaseIs(state, firstQueued, 0, "closure_release_none_queued"), freeBlock, joinBlock);

        LlvmApi.PositionBuilderAtEnd(builder, joinBlock);
        LlvmValueHandle lastQueued = LlvmApi.BuildLoad2(builder, state.I64, queueWord, "closure_release_last_queued");
        StoreMemory(state, lastQueued, 0, LlvmApi.BuildLoad2(builder, state.I64, waiting, "closure_release_still_waiting"), "closure_release_join");
        LlvmApi.BuildStore(builder, firstQueued, waiting);
        LlvmApi.BuildBr(builder, freeBlock);

        LlvmApi.PositionBuilderAtEnd(builder, freeBlock);
        EmitFreeReleasedClosure(state, running, nextBlock);

        LlvmApi.PositionBuilderAtEnd(builder, nextBlock);
        LlvmValueHandle next = LlvmApi.BuildLoad2(builder, state.I64, waiting, "closure_release_next");
        LlvmApi.BuildCondBr(builder, ClosureReleaseIs(state, next, 0, "closure_release_none_waiting"), finishBlock, takeBlock);

        LlvmApi.PositionBuilderAtEnd(builder, takeBlock);
        LlvmApi.BuildStore(builder, LoadMemory(state, next, 0, "closure_release_rest"), waiting);
        LlvmApi.BuildStore(builder, next, current);
        LlvmApi.BuildBr(builder, loopBlock);

        LlvmApi.PositionBuilderAtEnd(builder, finishBlock);
        LlvmApi.BuildStore(builder, zero, queueWord);
        LlvmApi.BuildBr(builder, doneBlock);
    }

    // The environment, when it has one, gives up the closure's reference; the closure's own block is
    // freed although its count is 0 already.
    private static void EmitFreeReleasedClosure(LlvmCodegenState state, LlvmValueHandle closure, LlvmBasicBlockHandle continueBlock)
    {
        LlvmBuilderHandle builder = state.Target.Builder;
        LlvmBasicBlockHandle environmentBlock = ClosureReleaseBlock(state, "environment");
        LlvmBasicBlockHandle closureBlock = ClosureReleaseBlock(state, "closure");
        LlvmValueHandle size = LlvmApi.BuildAnd(builder, LoadMemory(state, closure, 16, "closure_release_size"),
            LlvmApi.ConstInt(state.I64, ClosureEnvironmentSizeMask, 0), "closure_release_env_size");
        LlvmApi.BuildCondBr(builder, ClosureReleaseIs(state, size, 0, "closure_release_no_env"), closureBlock, environmentBlock);

        LlvmApi.PositionBuilderAtEnd(builder, environmentBlock);
        _ = EmitRuntimeRcDrop(state, LoadMemory(state, closure, 8, "closure_release_env"));
        LlvmApi.BuildBr(builder, closureBlock);

        LlvmApi.PositionBuilderAtEnd(builder, closureBlock);
        EmitRuntimeRcRelease(state, LlvmApi.BuildSub(builder, closure,
            LlvmApi.ConstInt(state.I64, (ulong)HeapLayouts.RcHeader.SizeBytes, 0), "closure_release_block"), continueBlock);
    }
}
