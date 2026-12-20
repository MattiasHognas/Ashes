using Ashes.Frontend;

namespace Ashes.Semantics;

// One-shot handler posts that own their captures. A post is the closure `given x -> B` an arm leaves
// pending after a non-tail `resume`; it runs at its handle's fold, after the performing function has
// released the operation's arguments and after arena windows of the performer may have been reset.
// Under general reference counting every post of a handle is a reference-counted closure whose
// environment owns its captures, held by a reference-counted cell of the handle's posts list, so
// nothing a pending post needs lives in the arena and the live-posts counter (which suppresses arena
// resets) counts arena posts only. No operation arm can abort, so every post reaches its handle's
// fold, which releases it and its cell.
public sealed partial class Lowering
{
    private const long ClosureEnvironmentOwnedWhenCopiedBit = 1L << 58;

    // Set while the operation arms of a handle whose posts own their captures are lowered.
    private bool _handleOwnsPosts;

    // The program is lowered with general reference counting on under pending posts: every post is
    // reference-counted and owns its captures. Set on the relowering the owned-posts gate asks for.
    private bool _ownedPostsLowering;

    // Post closure labels this lowering copied onto the reference-counted heap at capture time; the
    // gate accepts the lowering only when each carries the environment-owned-when-copied bit.
    private readonly List<string> _ownedPostLabels = [];

    // Reasons a post or a fold of this lowering could not own what it holds.
    private readonly List<string> _unownedPostReasons = [];

    private static bool PostOwnsCapturesEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_POSTOWNSCAPTURES") is null;

    // How the fold releases a post once it has run: the arena-post scheme (an arena post leaves the
    // live-posts counter, a reference-counted one is dropped when the arms make them), or owned posts,
    // dropped with their cell right after the call when the result cannot reach the post's
    // environment and otherwise after the fold has made its value independent of every post.
    private readonly record struct FoldPostRelease(bool Owned, bool ReleasesReferenceCountedPosts, bool DropsAfterCall)
    {
        public static FoldPostRelease Legacy(bool releasesReferenceCountedPosts) => new(false, releasesReferenceCountedPosts, true);

        public static FoldPostRelease OwnedPosts(bool dropsAfterCall) => new(true, true, dropsAfterCall);
    }

    private static bool OwnedPostsGateEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_OWNEDPOSTGATE") is null;

    // Whether some handle of the program can leave a post: such a handle keeps general reference
    // counting off unless the program is lowered with owned posts.
    private bool _programHasPostLeavingHandle;

    // A handle that can leave a post seeds the live-handler-post analysis, which keeps general
    // reference counting off, unless this lowering makes every post own its captures.
    private bool HandleLeavesUnownedPosts(Expr.Handle handle)
    {
        if (!HandleCanLeavePost(handle))
        {
            return false;
        }

        _programHasPostLeavingHandle = true;
        return !_ownedPostsLowering;
    }

    // The first program, or a second one lowered with general reference counting on under pending
    // posts when the first kept it off only because some handle can leave a post. The second is
    // kept only when every post it built owns its captures: each post label carries the
    // environment-owned-when-copied bit in the final program and every fold could release its posts.
    private IrProgram LowerWithOwnedPosts(Program program, IrProgram first, Func<Lowering> createRelowering)
    {
        if (!OwnedPostsGateEnabled
            || !PostOwnsCapturesEnabled
            || _ownedPostsLowering
            || !_programHasPostLeavingHandle
            || _diag.StructuredErrors.Count > 0
            || _collectInferredTraitElaboration
            || _isTraitValidationSubpass)
        {
            return first;
        }

        Lowering relowering = createRelowering();
        relowering._ownedPostsLowering = true;
        IrProgram second = relowering.Lower(program);
        Lowering effective = relowering._closureDataRelowering ?? relowering;
        List<string> reasons = [.. effective._unownedPostReasons];
        reasons.AddRange(effective._ownedPostLabels
            .Where(label => !second.EnvironmentOwnedWhenCopiedLabels.Contains(label))
            .Select(label => $"post label {label} without the environment-owned bit"));
        if (Environment.GetEnvironmentVariable("ASHES_OWNED_POSTS_TRACE") is not null)
        {
            Console.Error.WriteLine(reasons.Count == 0 ? "owned-posts: accepted" : $"owned-posts: declined: {string.Join("; ", reasons)}");
        }

        if (relowering._diag.StructuredErrors.Count > 0 || reasons.Count > 0)
        {
            return first;
        }

        _closureDataRelowering = relowering;
        return second;
    }

    private List<(CapabilitySymbol Capability, int OpIndex, int ClosureTemp)>? LowerHandleArmClosuresOwningPosts(
        Expr.Handle handle,
        List<(CapabilitySymbol Capability, string OpName, HandlerArm Arm)> opArms,
        Dictionary<string, List<TypeRef>> capabilityInstances,
        TypeRef resultType,
        bool ownsPosts)
    {
        bool enclosingOwnsPosts = _handleOwnsPosts;
        _handleOwnsPosts = ownsPosts;
        try
        {
            return LowerHandleLowerArmClosures(handle, opArms, capabilityInstances, resultType);
        }
        finally
        {
            _handleOwnsPosts = enclosingOwnsPosts;
        }
    }

    // A post owns a captured closure only when its function type is admitted to reference-counted
    // data, so a post capturing one asks for the admission as data holding the closure does.
    private void RequestPostClosureCaptureAdmissions(Expr postLambda)
    {
        if (postLambda is not Expr.Lambda lambda)
        {
            return;
        }

        foreach (string name in FreeVars(lambda.Body, new HashSet<string>(StringComparer.Ordinal) { lambda.ParamName }))
        {
            if (Lookup(name) is { } binding && Prune(binding.Type) is TypeRef.TFun)
            {
                _ = IsClosureDataAdmissible(binding.Type);
            }
        }
    }

    private bool HandleOwnsPosts(Expr.Handle handle)
        => _ownedPostsLowering
            && PostOwnsCapturesEnabled
            && HandleCanLeavePost(handle)
            && RecordOwnedPostCondition(GeneralRcEnabled, "handle lowered without general reference counting");

    private bool RecordOwnedPostCondition(bool holds, string reason)
    {
        if (!holds)
        {
            _unownedPostReasons.Add(reason);
        }

        return holds;
    }

    // Runs right after the arm built its post, while every capture is alive: an arena post whose
    // label copies every capture into a value the copy owns (bit 58 of its packed word) is copied onto
    // the reference-counted heap. A post built reference-counted owns its captures already.
    private int EmitOwnedPost(int postTemp, bool builtReferenceCounted)
    {
        if (builtReferenceCounted)
        {
            return postTemp;
        }

        if (FindMakeClosure(postTemp) is { } make)
        {
            if (make.EnvSizeBytes > 0)
            {
                _ownedPostLabels.Add(make.FuncLabel);
            }
        }
        else
        {
            _unownedPostReasons.Add("post closure without a label");
        }

        return EmitOwnedPostCopy(postTemp);
    }

    private IrInst.MakeClosure? FindMakeClosure(int closureTemp)
    {
        for (int index = _inst.Count - 1; index >= 0; index--)
        {
            if (_inst[index] is IrInst.MakeClosure make && make.Target == closureTemp)
            {
                return make;
            }
        }

        return null;
    }

    private int EmitOwnedPostCopy(int postTemp)
    {
        int postSlot = NewLocal();
        Emit(new IrInst.StoreLocal(postSlot, postTemp));
        string doneLabel = NewLabel("post_owned_copy_done");
        string arenaLabel = NewLabel("post_owned_copy_arena");
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, postTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, arenaLabel));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(arenaLabel));
        int packedTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(packedTemp, postTemp, 16));
        int bitTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(bitTemp, ClosureEnvironmentOwnedWhenCopiedBit));
        int ownedBitTemp = NewTemp();
        Emit(new IrInst.AndInt(ownedBitTemp, packedTemp, bitTemp));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int coveredTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(coveredTemp, ownedBitTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(coveredTemp, doneLabel));
        int copyTemp = NewTemp();
        Emit(new IrInst.CopyOutClosure(copyTemp, postTemp, RuntimeManaged: true, IrInst.CopyOutPurpose.RcNormalization));
        Emit(new IrInst.StoreLocal(postSlot, copyTemp));
        Emit(new IrInst.Label(doneLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, postSlot));
        return resultTemp;
    }

    private void EmitPushPostCell(int postsHeadPtrTemp, int postTemp, bool runtimeManaged)
    {
        int cellTemp = NewTemp();
        Emit(new IrInst.Alloc(cellTemp, 16, RuntimeManaged: runtimeManaged));
        Emit(new IrInst.StoreMemOffset(cellTemp, 0, postTemp));
        int previousHeadTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(previousHeadTemp, postsHeadPtrTemp, 0));
        Emit(new IrInst.StoreMemOffset(cellTemp, 8, previousHeadTemp));
        Emit(new IrInst.StoreMemOffset(postsHeadPtrTemp, 0, cellTemp));
    }

    // A post's result may reach the captures its environment owns, unless the result is a copy
    // value or the fold adopts each result as an owned reference-counted copy. Such a fold keeps its
    // posts until it has run them all, copies its value onto the reference-counted heap, releases
    // the owned value it started from, and only then releases the posts and their cells.
    private int LowerHandleFoldOwnedPosts(int postsHeadPtrTemp, int currentResultTemp, TypeRef resultType)
    {
        int initialHeadSlot = NewLocal();
        int initialHeadTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(initialHeadTemp, postsHeadPtrTemp, 0));
        Emit(new IrInst.StoreLocal(initialHeadSlot, initialHeadTemp));
        bool ownedResult = OwnsRuntimeManagedHandleValue(currentResultTemp) && HasCompleteCopyOut(resultType);
        bool dropsAfterCall = FoldDropsPostsAfterEachCall(resultType, ownedResult);
        int foldedTemp = LowerHandleFoldPosts(postsHeadPtrTemp, currentResultTemp, resultType, FoldPostRelease.OwnedPosts(dropsAfterCall));
        if (dropsAfterCall)
        {
            return foldedTemp;
        }

        int independentTemp = foldedTemp;
        if (RecordOwnedPostCondition(IsCompleteFoldValueCopy(resultType), $"fold value of type {Pretty(Prune(resultType))} has no complete arena copy"))
        {
            independentTemp = EmitDeepCopy(foldedTemp, resultType);
            if (OwnsRuntimeManagedHandleValue(currentResultTemp) && FoldValueCopyReplacesOriginal(resultType))
            {
                EmitRuntimeManagedResultDrop(currentResultTemp, resultType);
            }
        }

        EmitReleaseKeptPosts(initialHeadSlot);
        return independentTemp;
    }

    // Whether the arena deep copy of a fold value shares nothing a post's environment owns. A part
    // of a type variable's type stays shared: a post's code is the same for every instance, so it
    // cannot put a capture of a concrete type there, and a capture of a type variable's type is
    // never owned (its label lacks the environment-owned bit). A closure is copied sharing its
    // captures, so a function-typed part is not complete.
    private bool IsCompleteFoldValueCopy(TypeRef type)
        => Prune(type) switch
        {
            TypeRef.TVar => true,
            TypeRef.TTuple tuple => tuple.Elements.All(IsCompleteFoldValueCopy),
            TypeRef.TFun => false,
            TypeRef.TNamedType named when BuiltinRegistry.IsResourceTypeName(named.Symbol.Name) => false,
            TypeRef pruned => IsDeepCopyOutSafeType(pruned),
        };

    // The posts may be released behind a copy that shares a type variable's part (above), but the
    // owned value the fold started from is released only behind a copy sharing nothing with it: a
    // part of a type variable's type is the very value's part. An owned value is reference-counted,
    // so its type has no type variable and the two agree today; the check keeps them from drifting
    // (GRC_NO_OWNEDPOSTSRESULTDROPCOMPLETE).
    private bool FoldValueCopyReplacesOriginal(TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_OWNEDPOSTSRESULTDROPCOMPLETE") is not null
            || EmitDeepCopyIsComplete(resultType);

    private bool FoldDropsPostsAfterEachCall(TypeRef resultType, bool ownedResult)
        => ownedResult || CanArenaReset(Prune(resultType));

    private void EmitReleaseKeptPosts(int initialHeadSlot)
    {
        string loopLabel = NewLabel("posts_release");
        string doneLabel = NewLabel("posts_release_done");
        string nextLabel = NewLabel("posts_release_next");
        int cursorSlot = NewLocal();
        int initialTemp = NewTemp();
        Emit(new IrInst.LoadLocal(initialTemp, initialHeadSlot));
        Emit(new IrInst.StoreLocal(cursorSlot, initialTemp));
        Emit(new IrInst.Label(loopLabel));
        int cellTemp = NewTemp();
        Emit(new IrInst.LoadLocal(cellTemp, cursorSlot));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int hasCellTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(hasCellTemp, cellTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(hasCellTemp, doneLabel));
        int postTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(postTemp, cellTemp, 0));
        int nextTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(nextTemp, cellTemp, 8));
        Emit(new IrInst.StoreLocal(cursorSlot, nextTemp));
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, postTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, nextLabel));
        Emit(new IrInst.RcDrop(postTemp, "Function", RuntimeManaged: true));
        Emit(new IrInst.RcDrop(cellTemp, "PostCell", RuntimeManaged: true));
        Emit(new IrInst.Label(nextLabel));
        Emit(new IrInst.Jump(loopLabel));
        Emit(new IrInst.Label(doneLabel));
    }

    // Releases one folded post. The fold has already read the cell's successor.
    private void EmitReleaseFoldedPost(int postClosureTemp, int cellTemp, int foldId, FoldPostRelease release)
    {
        if (!release.Owned)
        {
            EmitReleaseReferenceCountedPost(postClosureTemp, foldId, release.ReleasesReferenceCountedPosts);
            EmitLivePostsAdjust(-1);
            return;
        }

        string arenaLabel = $"posts_fold_{foldId}_arena_post";
        string doneLabel = $"posts_fold_{foldId}_released";
        int isCountedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(isCountedTemp, postClosureTemp));
        Emit(new IrInst.JumpIfFalse(isCountedTemp, arenaLabel));
        if (release.DropsAfterCall)
        {
            Emit(new IrInst.RcDrop(postClosureTemp, "Function", RuntimeManaged: true));
            Emit(new IrInst.RcDrop(cellTemp, "PostCell", RuntimeManaged: true));
        }

        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(arenaLabel));
        EmitLivePostsAdjust(-1);
        Emit(new IrInst.Label(doneLabel));
    }
}
