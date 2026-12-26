using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private readonly List<CoroutineRepresentationRecord> _coroutineRepresentationRecords = [];

    /// <summary>
    /// Coroutine value representation decisions retained for the compiler-report handoff, in
    /// generation order. Observational only.
    /// </summary>
    internal IReadOnlyList<CoroutineRepresentationRecord> CoroutineRepresentationDecisions =>
        _coroutineRepresentationRecords;

    /// <summary>
    /// The scheme of a captured binding that stays generalized inside the coroutine body: a let-bound
    /// polymorphic value is instantiated at each use there, with its own trait evidence, exactly as it
    /// is outside. Null for a monomorphic binding, which the frame carries as an ordinary local.
    /// </summary>
    private static TypeScheme? GeneralizedCaptureScheme(Binding binding) => binding switch
    {
        Binding.Scheme { S.Quantified.Count: > 0 } scheme => scheme.S,
        Binding.EnvScheme { S.Quantified.Count: > 0 } scheme => scheme.S,
        _ => null,
    };

    /// <summary>
    /// The value a coroutine frame captures for a free name. A generalized binding is captured as the
    /// stored value itself, uninstantiated: instantiating it here would fix one type for every use in
    /// the body and demand its trait evidence at the capture, where nothing determines the type.
    /// </summary>
    private (int Temp, TypeRef Type) LowerCoroutineCaptureValue(string name, Binding binding)
    {
        if (GeneralizedCaptureScheme(binding) is not { } scheme)
        {
            return LowerVar(new Expr.Var(name));
        }

        int temp = NewTemp();
        Emit(binding is Binding.Scheme local
            ? new IrInst.LoadLocal(temp, local.Slot)
            : new IrInst.LoadEnv(temp, ((Binding.EnvScheme)binding).Index));
        return (temp, scheme.Body);
    }

    // The binding a captured name has inside the coroutine body: its frame slot, generalized when the
    // captured binding was.
    private static Binding CoroutineCaptureBinding(int slot, TypeRef type, CoroutineHelperShape helper, TypeScheme? scheme)
        => scheme is null
            ? new Binding.Local(slot, type) { CoroutineHelper = helper }
            : new Binding.Scheme(slot, scheme) { CoroutineHelper = helper };

    /// <summary>
    /// Takes the task frame's own reference to a captured runtime-managed value. The frame outlives
    /// the expression that created the task, so it cannot borrow: the creator releases its reference
    /// at its own last use while the frame keeps this one until teardown.
    /// </summary>
    private int RetainCoroutineCapture(string name, int captureTemp, TypeRef captureType)
    {
        OwnershipInfo? owner = LookupOwnedValue(name);
        if (owner is { IsDropped: false }
            && (owner.IsResource || owner.IsResourceBearing))
        {
            owner.ReleaseKind = ResourceReleaseKind.Moved;
            MarkFrameOwnedResourceTemp(captureTemp, Prune(captureType));
            return captureTemp;
        }

        NoteLaterRelease(owner);
        if (owner is not { RuntimeManaged: true, IsDropped: false })
        {
            // A capture the call protocol hands over — a parameter, or any free name without an
            // ownership record — is placed on the counted heap when its type admits reference-counted
            // data (the placement rule normalizes it into a counted cell the cell's owner releases).
            // A function type is always such data: EmitReferenceOrCopy retains a counted closure and
            // copies an arena one through its own normalizer. The frame outlives that owner, so it
            // takes a reference of its own, released by the frame dropper at teardown
            // (GRC_NO_UNOWNEDCAPTURERETAIN).
            TypeRef unowned = Prune(captureType);
            if (RuleSwitches.UNOWNEDCAPTURERETAIN
                && !ContainsUnresolvedLayoutType(unowned, [])
                && (unowned is TypeRef.TFun || IsClosureDataAdmissible(unowned) || CanRuntimeNormalizeClosureCapture(unowned)))
            {
                int unownedRetainedTemp = EmitReferenceOrCopy(
                    captureTemp,
                    () => EmitRuntimeManagedTcoDeepCopyByCopy(captureTemp, unowned, releaseAdtSourceChildren: false, sourceExpression: null));
                MarkRuntimeManagedTemp(unownedRetainedTemp, LoweredTempOwnershipReason.OwnershipTransfer, type: unowned);
                return unownedRetainedTemp;
            }

            return captureTemp;
        }

        TypeRef resolved = Prune(captureType);
        if (CoroutineFrameDropKind(resolved) == OrdinaryHeapChildDropKind.None)
        {
            return captureTemp;
        }

        int retainedTemp = NewTemp();
        Emit(new IrInst.RcDup(
            retainedTemp,
            captureTemp,
            RuntimeManaged: true,
            MayBeEmpty: MayUseEmptyListRepresentation(resolved)));
        MarkRuntimeManagedTemp(
            retainedTemp,
            LoweredTempOwnershipReason.OwnershipTransfer,
            type: resolved);
        return retainedTemp;
    }

    /// <summary>
    /// Describes every task-frame word a coroutine owns or borrows: its captures, and the temps and
    /// locals the state-machine transform saves across a suspend. The frame dropper releases exactly
    /// the frame-owned words, so this is the one place the async teardown obligation is decided.
    /// </summary>
    private List<CoroutineFrameSlot> BuildCoroutineFrameSlots(
        StateMachineResult transformResult,
        IReadOnlyList<int> captureTemps,
        IReadOnlyDictionary<int, LoweredTempOwnershipFact> enclosingTempFacts,
        List<IrInst> bodyInstructions,
        TypeRef resultType,
        HashSet<int> capturesSharedWithResult)
    {
        var slots = new List<CoroutineFrameSlot>();
        for (int i = 0; i < captureTemps.Count; i++)
        {
            CoroutineFrameSlot described = DescribeCoroutineFrameSlot(
                TaskStructLayout.HeaderSize + i * 8,
                CoroutineFrameSlotKind.Capture,
                i,
                enclosingTempFacts.GetValueOrDefault(captureTemps[i]));
            if (BorrowsCapture(described, enclosingTempFacts.GetValueOrDefault(captureTemps[i])))
            {
                slots.Add(described with
                {
                    Ownership = CoroutineFrameSlotOwnership.NotOwned,
                    DropKind = OrdinaryHeapChildDropKind.None,
                    Reason = CoroutineFrameSlotReason.NoOwnershipFact,
                });
                continue;
            }

            slots.Add(CaptureSharedWithResult(described, i, resultType, capturesSharedWithResult)
                ? described with
                {
                    Ownership = CoroutineFrameSlotOwnership.NotOwned,
                    DropKind = OrdinaryHeapChildDropKind.None,
                    Reason = CoroutineFrameSlotReason.SharedWithTaskResult,
                }
                : described);
        }

        foreach ((int temp, int offset) in transformResult.SavedTempOffsets.OrderBy(pair => pair.Value))
        {
            slots.Add(DescribeCoroutineFrameSlot(
                offset,
                CoroutineFrameSlotKind.SavedTemp,
                temp,
                _tempOwnershipFacts.GetValueOrDefault(temp)));
        }

        foreach ((int slot, int offset) in transformResult.SavedLocalOffsets.OrderBy(pair => pair.Value))
        {
            CoroutineFrameSlot described = DescribeCoroutineFrameSlot(
                offset,
                CoroutineFrameSlotKind.SavedLocal,
                slot,
                ResolveSavedLocalOwnershipFact(slot, bodyInstructions));
            slots.Add(SavedLocalAliasesSavedTemp(slot, bodyInstructions, transformResult)
                ? described with
                {
                    Ownership = CoroutineFrameSlotOwnership.NotOwned,
                    DropKind = OrdinaryHeapChildDropKind.None,
                    Reason = CoroutineFrameSlotReason.AliasesOwnedFrameWord,
                }
                : described);
        }

        return slots;
    }

    // A capture is the frame's own only by the reference RetainCoroutineCapture took. The parameter of a
    // loop around the task is counted as well, and an `async` written in the loop captures it as it is:
    // its frame released the loop's reference when the task ended (GRC_NO_BORROWEDCAPTURE).
    private static bool BorrowsCapture(CoroutineFrameSlot slot, LoweredTempOwnershipFact? fact)
        => slot.Ownership == CoroutineFrameSlotOwnership.FrameOwnedRuntimeRc
            && fact is { Reason: not LoweredTempOwnershipReason.OwnershipTransfer }
            && RuleSwitches.BORROWEDCAPTURE;

    /// <summary>
    /// True when the frame's reference to a capture can be what the task's result holds. Teardown
    /// runs when the task completes, before the awaiter reads the result, so releasing that word
    /// would free a value the result still points into: the frame keeps the reference instead,
    /// which leaks it rather than corrupt the result. The capture is shared when the result value
    /// can be read from it (<see cref="CoroutineCapturesReachingResult"/>) and the result's type
    /// can hold a part of the capture's type.
    /// </summary>
    private bool CaptureSharedWithResult(
        CoroutineFrameSlot slot,
        int captureIndex,
        TypeRef resultType,
        HashSet<int> capturesSharedWithResult) =>
        slot.Ownership == CoroutineFrameSlotOwnership.FrameOwnedRuntimeRc
        && capturesSharedWithResult.Contains(captureIndex)
        && (slot.Type is null || ResultTypeMayHoldPartOf(Prune(resultType), slot.Type));

    /// <summary>
    /// The capture indices the coroutine body's returned value can have been read from: every
    /// <c>LoadEnv</c> a value-flow walk back from a <c>Return</c> reaches, through slot stores, cell
    /// fields and the operands of any instruction that can carry a pointer, over the linear body.
    /// </summary>
    private HashSet<int> CoroutineCapturesReachingResult()
    {
        var reachedTemps = new HashSet<int>();
        LocalSlotsReachingTemps(
            _inst.OfType<IrInst.Return>().Select(instruction => instruction.Source).ToList(),
            independentTemps: FlatCopyTemps(),
            visitedTemps: reachedTemps);
        var captures = new HashSet<int>();
        foreach (IrInst instruction in _inst)
        {
            if (instruction is IrInst.LoadEnv load && reachedTemps.Contains(load.Target))
            {
                captures.Add(load.Index);
            }
        }

        return captures;
    }

    private static bool FlatCopyCaptureReachEnabled =>
        RuleSwitches.FLATCOPYCAPTUREREACH;

    // The temps a flat copy defines (a string or a big integer copied into fresh bytes): such a
    // copy holds no pointer into the value it was copied from, so a capture read only to be copied
    // (`let u = await ... in text`, normalized at the let scope) is not reached by the result.
    private HashSet<int>? FlatCopyTemps()
    {
        if (!FlatCopyCaptureReachEnabled)
        {
            return null;
        }

        HashSet<int> temps = [];
        foreach (IrInst instruction in _inst)
        {
            if (instruction is IrInst.CopyOutArena { DeferredElementType: null } copy
                && (copy.StaticSizeBytes == -1 || copy.StaticSizeBytes == IrInst.CopyOutArena.BigIntSize))
            {
                temps.Add(copy.DestTemp);
            }
        }

        return temps;
    }

    /// <summary>
    /// True when a saved local word holds the same reference as a saved temp word. A body that binds
    /// a value (<c>let x = ...</c>) leaves it in both a temp and a local, and the transform saves
    /// both, but the body took one reference: releasing both words would release it twice. The temp
    /// word keeps the obligation because it is the definition; this demotes the local to an alias.
    /// </summary>
    /// <remarks>
    /// One aliasing store is enough to demote. A local fed by a saved temp on one path and something
    /// else on another would otherwise carry a double release on the aliasing path, and an unreleased
    /// word leaks where a double release corrupts. Captures are never demoted: each is a reference the
    /// frame took for itself in <see cref="RetainCoroutineCapture"/>.
    /// </remarks>
    private static bool SavedLocalAliasesSavedTemp(
        int localSlot,
        List<IrInst> bodyInstructions,
        StateMachineResult transformResult)
    {
        foreach (IrInst instruction in bodyInstructions)
        {
            if (instruction is IrInst.StoreLocal store
                && store.Slot == localSlot
                && transformResult.SavedTempOffsets.ContainsKey(store.Source))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The ownership fact for a saved local slot: the fact shared by every value stored into it.
    /// Disagreeing stores leave the slot conservatively unowned rather than picking one.
    /// </summary>
    private LoweredTempOwnershipFact? ResolveSavedLocalOwnershipFact(int localSlot, List<IrInst> bodyInstructions)
    {
        LoweredTempOwnershipFact? resolved = null;
        foreach (IrInst instruction in bodyInstructions)
        {
            if (instruction is not IrInst.StoreLocal store || store.Slot != localSlot || _releasedOwnerClears.Contains(store.Source) || IsNotedFunctionTemp(_turnGraphClears, store.Source))
            {
                continue;
            }

            if (!_tempOwnershipFacts.TryGetValue(store.Source, out LoweredTempOwnershipFact? fact))
            {
                return null;
            }

            if (resolved is null)
            {
                resolved = fact;
                continue;
            }

            if (resolved.Representation != fact.Representation)
            {
                return null;
            }
        }

        return resolved;
    }

    private CoroutineFrameSlot DescribeCoroutineFrameSlot(
        int offsetBytes,
        CoroutineFrameSlotKind kind,
        int sourceIndex,
        LoweredTempOwnershipFact? fact)
    {
        if (fact is null)
        {
            return new CoroutineFrameSlot(
                offsetBytes,
                kind,
                sourceIndex,
                CoroutineFrameSlotOwnership.ConservativeUnknown,
                OrdinaryHeapChildDropKind.None,
                Type: null,
                TypeName: null,
                MayBeEmpty: false,
                CoroutineFrameSlotReason.NoOwnershipFact,
                Location: null);
        }

        TypeRef? type = fact.Type is null ? null : Prune(fact.Type);
        (CoroutineFrameSlotOwnership ownership, CoroutineFrameSlotReason reason) = ClassifyCoroutineFrameSlot(fact, type);
        return new CoroutineFrameSlot(
            offsetBytes,
            kind,
            sourceIndex,
            ownership,
            ownership == CoroutineFrameSlotOwnership.FrameOwnedRuntimeRc
                ? CoroutineFrameDropKind(type)
                : OrdinaryHeapChildDropKind.None,
            type,
            type is null ? null : GetOwnedTypeName(type),
            MayBeEmpty: type is TypeRef.TList,
            reason,
            fact.Location);
    }

    private (CoroutineFrameSlotOwnership Ownership, CoroutineFrameSlotReason Reason) ClassifyCoroutineFrameSlot(
        LoweredTempOwnershipFact fact,
        TypeRef? type)
    {
        if (fact.Representation == LoweredTempRepresentation.BorrowedView)
        {
            return (CoroutineFrameSlotOwnership.ResourceOrBorrowedView, CoroutineFrameSlotReason.ResourceOrBorrowedStorage);
        }

        if (type is not null && IsResourceBearing(type))
        {
            return (CoroutineFrameSlotOwnership.FrameOwnedResource, CoroutineFrameSlotReason.FrameOwnedResource);
        }

        if (type is not null && CanArenaReset(type))
        {
            return (CoroutineFrameSlotOwnership.NotOwned, CoroutineFrameSlotReason.CopyTypedValue);
        }

        if (fact.Representation == LoweredTempRepresentation.ArenaRegion)
        {
            return (CoroutineFrameSlotOwnership.RegionOwned, CoroutineFrameSlotReason.RegionBackedValue);
        }

        if (fact.Representation != LoweredTempRepresentation.RuntimeRc)
        {
            return (CoroutineFrameSlotOwnership.ConservativeUnknown, CoroutineFrameSlotReason.NoOwnershipFact);
        }

        return CoroutineFrameDropKind(type) == OrdinaryHeapChildDropKind.None
            ? (CoroutineFrameSlotOwnership.ConservativeUnknown, CoroutineFrameSlotReason.RuntimeRcUndroppableLayout)
            : (CoroutineFrameSlotOwnership.FrameOwnedRuntimeRc, CoroutineFrameSlotReason.RuntimeRcDroppableLayout);
    }

    private OrdinaryHeapChildDropKind CoroutineFrameDropKind(TypeRef? type) => type is null
        ? OrdinaryHeapChildDropKind.None
        : Prune(type) switch
        {
            TypeRef.TStr => OrdinaryHeapChildDropKind.String,
            TypeRef.TBytes => OrdinaryHeapChildDropKind.Bytes,
            TypeRef.TBigInt => OrdinaryHeapChildDropKind.BigInt,
            TypeRef.TList => OrdinaryHeapChildDropKind.List,
            TypeRef.TTuple => OrdinaryHeapChildDropKind.Tuple,
            TypeRef.TNamedType => OrdinaryHeapChildDropKind.Adt,
            // A function-typed capture is a closure cell like any other counted word: the frame's
            // reference is retained and released through the closure protocol (GRC_NO_COROUTINEFUNCCAPTUREDROP).
            TypeRef.TFun => RuleSwitches.COROUTINEFUNCCAPTUREDROP
                ? OrdinaryHeapChildDropKind.Closure
                : OrdinaryHeapChildDropKind.None,
            _ => OrdinaryHeapChildDropKind.None,
        };

    /// <summary>
    /// Generates the coroutine's frame dropper, or returns null when the frame owns nothing. The
    /// dropper takes the task pointer, releases every frame-owned word, and clears it, so it is
    /// idempotent: completion, cancellation, and reaping may all call it and the second call finds
    /// the words already cleared. A word that was never written is zero because task creation clears
    /// the live-variable region.
    /// </summary>
    private string? SynthesizeCoroutineFrameDropper(
        string coroutineLabel,
        IReadOnlyList<CoroutineFrameSlot> slots,
        IReadOnlyList<DetachedCapture> detachedCaptures,
        IrFunctionOrigin? coroutineOrigin)
    {
        List<CoroutineFrameSlot> owned = [.. slots
            .Where(slot => slot.Ownership is CoroutineFrameSlotOwnership.FrameOwnedRuntimeRc
                or CoroutineFrameSlotOwnership.FrameOwnedResource)
            .Concat(DetachedCaptureOwners(detachedCaptures))
            .OrderBy(slot => slot.OffsetBytes)];
        if (owned.Count == 0 && detachedCaptures.Count == 0)
        {
            return null;
        }

        string label = $"{coroutineLabel}_frame_drop";
        SynthesizedBodyState saved = BeginSynthesizedBody();
        EmitCoroutineFrameDropperBody(owned, detachedCaptures, GivenCaptures(slots));
        AddFunction(
            new IrFunction(
                Label: label,
                Instructions: new List<IrInst>(_inst),
                LocalCount: _nextLocalSlot,
                TempCount: _nextTempSlot,
                HasEnvAndArgParams: true),
            new IrFunctionOrigin(
                label,
                IrFunctionOriginKind.CoroutineFrameDropper,
                coroutineOrigin?.Source,
                coroutineLabel,
                coroutineOrigin?.Source is null
                    ? new CompilerFunctionOwner(CompilerFunctionOwnerKind.Program, "coroutine frame")
                    : null,
                $"frame-drop:{coroutineLabel}",
                coroutineOrigin?.GenerationLocation));
        RestoreEnclosingBodyState(saved);
        return label;
    }

    private void EmitCoroutineFrameDropperBody(
        IReadOnlyList<CoroutineFrameSlot> owned,
        IReadOnlyList<DetachedCapture> detachedCaptures,
        List<CoroutineFrameSlot> given)
    {
        int taskSlot = NewLocal(); // slot 0: the task pointer, in the coroutine's own parameter position
        int closingSocketSlot = NewLocal();
        int taskTemp = NewTemp();
        Emit(new IrInst.LoadLocal(taskTemp, taskSlot));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int invalidSocket = zeroTemp;
        if (owned.Any(IsOwnedFrameSocket))
        {
            // Capture words are always initialized. Descriptor zero is valid when stdin was closed.
            invalidSocket = NewTemp();
            Emit(new IrInst.LoadConstInt(invalidSocket, -1));
        }
        EmitGivenCaptureRequests(given, taskTemp, closingSocketSlot, zeroTemp);
        EmitDetachCaptures(detachedCaptures, taskTemp, closingSocketSlot, zeroTemp);
        EmitCoroutineSocketHandoff(owned, taskTemp, closingSocketSlot, zeroTemp, invalidSocket);

        foreach (CoroutineFrameSlot slot in owned)
        {
            int valueTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(valueTemp, taskTemp, slot.OffsetBytes));
            int presentTemp = NewTemp();
            int cleared = IsOwnedFrameSocket(slot) && slot.Kind == CoroutineFrameSlotKind.Capture ? invalidSocket : zeroTemp;
            Emit(new IrInst.CmpIntNe(presentTemp, valueTemp, cleared));
            string clearedLabel = NewLabel("frame_slot_cleared");
            Emit(new IrInst.JumpIfFalse(presentTemp, clearedLabel));
            if (IsOwnedFrameSocket(slot) && cleared == zeroTemp)
            {
                int openTemp = NewTemp();
                Emit(new IrInst.CmpIntNe(openTemp, valueTemp, invalidSocket));
                Emit(new IrInst.JumpIfFalse(openTemp, clearedLabel));
            }

            if (slot.GuardOffsetBytes >= 0)
            {
                int guardTemp = NewTemp();
                Emit(new IrInst.LoadMemOffset(guardTemp, taskTemp, slot.GuardOffsetBytes));
                Emit(new IrInst.JumpIfFalse(guardTemp, clearedLabel));
            }

            EmitCoroutineFrameSlotDrop(slot, valueTemp);
            Emit(new IrInst.StoreMemOffset(taskTemp, slot.OffsetBytes, cleared));
            Emit(new IrInst.Label(clearedLabel));
        }

        Emit(new IrInst.Return(zeroTemp));
    }

    // A nested awaited operation can close a captured socket. Relinquish its frame cleanup
    // before the OS can reuse the descriptor. A zero argument requests normal frame teardown.
    private void EmitCoroutineSocketHandoff(
        IReadOnlyList<CoroutineFrameSlot> owned, int taskTemp, int closingSocketSlot, int zeroTemp, int invalidSocket)
    {
        int request = NewTemp();
        Emit(new IrInst.LoadLocal(request, closingSocketSlot));
        string teardown = NewLabel("frame_teardown");
        string codeAnswer = NewLabel("frame_request_code_answered");
        Emit(new IrInst.JumpIfFalse(request, teardown));
        if (RuleSwitches.SOCKETHANDOFFPOINTERGUARD)
        {
            // The request word is also an integer protocol code (detach, share, return the given
            // captures). A word too small to be any allocated address is one of those codes: the
            // requester takes the frame's captures over, so the dropper answers without releasing
            // anything — never the handoff's dereference of a closing-socket reference
            // (GRC_NO_SOCKETHANDOFFPOINTERGUARD).
            int plausibleTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(plausibleTemp, 4096));
            int isPointerTemp = NewTemp();
            Emit(new IrInst.CmpIntGe(isPointerTemp, request, plausibleTemp));
            Emit(new IrInst.JumpIfFalse(isPointerTemp, codeAnswer));
        }

        foreach (CoroutineFrameSlot slot in owned)
        {
            if (!IsOwnedFrameSocket(slot))
            {
                continue;
            }

            int socket = NewTemp();
            int value = NewTemp();
            int matches = NewTemp();
            Emit(new IrInst.LoadMemOffset(socket, request, 0));
            Emit(new IrInst.LoadMemOffset(value, taskTemp, slot.OffsetBytes));
            Emit(new IrInst.CmpIntEq(matches, value, socket));
            string next = NewLabel("frame_other_socket");
            Emit(new IrInst.JumpIfFalse(matches, next));
            // The body may read the word again: a binding chosen between this socket and another one.
            Emit(new IrInst.StoreMemOffset(taskTemp, slot.OffsetBytes, invalidSocket));
            Emit(new IrInst.Label(next));
        }
        Emit(new IrInst.Return(zeroTemp));
        if (RuleSwitches.SOCKETHANDOFFPOINTERGUARD)
        {
            // An integer protocol code answers here: the requester already holds the frame's captures,
            // so nothing is released for it.
            Emit(new IrInst.Label(codeAnswer));
            Emit(new IrInst.Return(zeroTemp));
        }
        Emit(new IrInst.Label(teardown));
    }

    private static bool IsOwnedFrameSocket(CoroutineFrameSlot slot) =>
        slot.Ownership == CoroutineFrameSlotOwnership.FrameOwnedResource
        && slot.Type is TypeRef.TNamedType { Symbol.Name: "Socket" };

    private void EmitCoroutineFrameSlotDrop(CoroutineFrameSlot slot, int valueTemp)
    {
        TypeRef? type = slot.Type is null ? null : Prune(slot.Type);
        if (slot.Ownership == CoroutineFrameSlotOwnership.FrameOwnedResource && type is not null)
        {
            EmitResourceBearingDrop(valueTemp, type);
            return;
        }

        if (slot.Reason == CoroutineFrameSlotReason.ContractOwnedSlot && type is not null)
        {
            EmitContractOwnedFrameSlotDrop(valueTemp, type);
            return;
        }

        switch (slot.DropKind)
        {
            case OrdinaryHeapChildDropKind.List when type is TypeRef.TList list:
                EmitRuntimeManagedListDrop(valueTemp, list.Element);
                break;
            case OrdinaryHeapChildDropKind.Tuple when type is TypeRef.TTuple tuple:
                EmitRuntimeManagedTupleDrop(valueTemp, tuple);
                break;
            case OrdinaryHeapChildDropKind.Adt when type is TypeRef.TNamedType named:
                EmitRecursiveRuntimeManagedAdtDrop(valueTemp, named);
                break;
            default:
                Emit(new IrInst.RcDrop(
                    valueTemp,
                    slot.TypeName ?? "PatternBinding",
                    RuntimeManaged: true,
                    MayBeEmpty: slot.MayBeEmpty));
                break;
        }
    }

    private void RecordCoroutineFrameRepresentation(
        string coroutineLabel,
        IrFunctionOrigin? origin,
        IReadOnlyList<CoroutineFrameSlot> slots)
    {
        foreach (CoroutineFrameSlot slot in slots)
        {
            _coroutineRepresentationRecords.Add(new CoroutineRepresentationRecord(
                origin,
                coroutineLabel,
                slot.Kind,
                slot.SourceIndex,
                slot.Ownership switch
                {
                    CoroutineFrameSlotOwnership.FrameOwnedRuntimeRc =>
                        CoroutineValueRepresentationDecision.SavedInTaskFrame,
                    CoroutineFrameSlotOwnership.FrameOwnedResource =>
                        CoroutineValueRepresentationDecision.SavedInTaskFrame,
                    CoroutineFrameSlotOwnership.RegionOwned =>
                        CoroutineValueRepresentationDecision.RegionBecauseSuspendGraphUnknown,
                    _ => CoroutineValueRepresentationDecision.Unknown,
                },
                slot.Reason,
                slot.Location));
        }
    }
}
