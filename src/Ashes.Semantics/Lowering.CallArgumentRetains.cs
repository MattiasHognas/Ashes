using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    /// <summary>
    /// The runtime-managed children an arena aggregate built as a call's argument retained, because
    /// the callee's result may reach the argument: they are released once the call's result holds
    /// its own references (a scalar, or a result normalized onto the reference-counted heap), since
    /// the arena aggregate itself is never released. Retains are collected only after every
    /// earlier branch in the argument has rejoined, so each dominates the release after the call.
    /// </summary>
    private sealed class CallArgumentRetainFrame(List<IrInst> body)
    {
        public List<IrInst> Body { get; } = body;

        // A retain of a loop parameter whose placement is not known yet (a marker
        // FinalizeTcoParameterAggregateRetains resolves) carries the parameter's slot; -1 otherwise.
        public List<(int Temp, TypeRef Type, int PendingSlot)> Retains { get; } = [];

        public bool Collecting { get; set; }

        public int ArgumentStart { get; set; }

        // The pattern-owner duplicates an arena aggregate of an argument stored, each with whether the
        // callee's result may reach the argument it was taken for.
        public List<(int Temp, TypeRef Type, bool ResultMayReach)> PatternOwnerDuplicates { get; } = [];

        // The pattern-owner duplicates taken behind a branch of the argument, each kept in a local
        // that holds zero on every path that did not take it.
        public List<(int Slot, TypeRef Type, bool ResultMayReach)> BranchPatternOwnerDuplicates { get; } = [];

        // The retains a branch of the argument took for an arena cell it builds, as in Retains.
        public List<(int Temp, TypeRef Type, int PendingSlot)> BranchRetains { get; } = [];

        // The unbalanced retains of each arena cell argument the frame did not collect, with whether
        // the callee's summary proves its result cannot reach that argument.
        public List<(List<(int Temp, TypeRef Type)> Retains, bool Proven)> UnreachedArgumentCellRetains { get; } = [];

        // The retains taken over from a let-bound literal the call reads, each also in one of the
        // lists above.
        public List<(int Temp, TypeRef Type)> LiteralRetains { get; } = [];
    }

    private CallArgumentRetainFrame? _callArgumentRetainFrame;

    private CallArgumentRetainFrame? EnterCallArgumentRetainFrame()
    {
        CallArgumentRetainFrame? outer = _callArgumentRetainFrame;
        _callArgumentRetainFrame = new CallArgumentRetainFrame(_inst);
        return outer;
    }

    /// <summary>Starts or stops collecting for the argument about to be lowered; returns the previous state.</summary>
    private bool BeginCallArgumentRetains(bool transfersChildren)
    {
        if (_callArgumentRetainFrame is not { } frame)
        {
            return false;
        }

        bool previous = frame.Collecting;
        frame.Collecting = transfersChildren;
        frame.ArgumentStart = _inst.Count;
        return previous;
    }

    // Whether the current frame already collected this retain for its release after the call.
    private bool CollectsCallArgumentRetain(int temp)
    {
        if (_callArgumentRetainFrame is not { } frame)
        {
            return false;
        }

        foreach ((int Temp, TypeRef Type, int PendingSlot) retain in frame.Retains)
        {
            if (retain.Temp == temp)
            {
                return true;
            }
        }

        return false;
    }

    private void EndCallArgumentRetains(bool previous)
    {
        if (_callArgumentRetainFrame is { } frame)
        {
            frame.Collecting = previous;
        }
    }

    /// <summary>
    /// Records a retain an arena aggregate child took while a call argument is lowered: a real
    /// runtime retain emitted into the frame's own function after any earlier argument branches
    /// have rejoined. A
    /// loop parameter's retain marker (<paramref name="pendingSlot"/> its slot) is recorded too: it
    /// becomes a real retain once the parameter is placed on the reference-counted heap, and its
    /// release after the call is guarded by a flag zeroed where the parameter stays in the arena.
    /// </summary>
    private bool RecordCallArgumentArenaRetain(int elementTemp, int retainedTemp, TypeRef elementType, int pendingSlot = -1)
    {
        if (retainedTemp == elementTemp
            || Environment.GetEnvironmentVariable("GRC_NO_ARGRET") is not null
            || _callArgumentRetainFrame is not { Collecting: true } frame
            || !ReferenceEquals(frame.Body, _inst)
            || _inst.Count == 0
            || _inst[^1] is not IrInst.RcDup retain
            || retain.Target != retainedTemp
            || !retain.RuntimeManaged && !RecordsPendingParameterRetain(pendingSlot))
        {
            return false;
        }

        if (!CallArgumentRetainDominatesCompletion(_inst, frame.ArgumentStart))
        {
            return false;
        }

        frame.Retains.Add((retainedTemp, Prune(elementType), retain.RuntimeManaged ? -1 : pendingSlot));
        return true;
    }

    // A completed nested call may have emitted normalizer branches before this retain.
    // A branch targeting an un-emitted label can still bypass it, so reject such open paths.
    // This replaces the old label scan; it does not infer ownership from a branch condition.
    private static bool CallArgumentRetainDominatesCompletion(IReadOnlyList<IrInst> instructions, int start)
        => BranchesClosedBetween(instructions, start, instructions.Count);

    // Whether every branch emitted in [start, end) targets a label defined in the same range.
    private static bool BranchesClosedBetween(IReadOnlyList<IrInst> instructions, int start, int end)
    {
        HashSet<string> defined = new(StringComparer.Ordinal);
        HashSet<string> open = new(StringComparer.Ordinal);
        bool completedRegions = Environment.GetEnvironmentVariable("GRC_NO_ARGRETCLOSEDREGION") is null;
        for (int index = start; index < end; index++)
        {
            switch (instructions[index])
            {
                case IrInst.Label label:
                    if (!completedRegions)
                    {
                        return false;
                    }

                    defined.Add(label.Name);
                    open.Remove(label.Name);
                    break;
                case IrInst.Jump jump when !defined.Contains(jump.Target):
                    open.Add(jump.Target);
                    break;
                case IrInst.JumpIfFalse branch when !defined.Contains(branch.Target):
                    open.Add(branch.Target);
                    break;
                case IrInst.SwitchTag branch:
                    foreach ((_, string target) in branch.Cases)
                    {
                        if (!defined.Contains(target))
                        {
                            open.Add(target);
                        }
                    }

                    if (!defined.Contains(branch.DefaultLabel))
                    {
                        open.Add(branch.DefaultLabel);
                    }

                    break;
            }
        }

        return open.Count == 0;
    }

    /// <summary>
    /// A collected retain released where it was taken (an arena cell that stores a copy of its head
    /// instead) leaves the frame, so the call does not release it a second time.
    /// </summary>
    private void ForgetCallArgumentArenaRetain(int retainedTemp)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_FORGETARGRET") is null
            && _callArgumentRetainFrame is { } frame)
        {
            _ = frame.Retains.RemoveAll(retain => retain.Temp == retainedTemp && retain.PendingSlot < 0);
            _ = frame.BranchRetains.RemoveAll(retain => retain.Temp == retainedTemp && retain.PendingSlot < 0);
        }
    }

    /// <summary>
    /// An arena tuple built inside a call's argument holds the duplicates its pattern owners took
    /// (DuplicatePerceusPatternOwnerForAggregate), and the arena cell never releases them. Each is
    /// released after the call: the duplicate and its release are markers promoted together with the
    /// owner, so a root that stays in the arena keeps neither. A duplicate taken behind a branch of
    /// the argument does not dominate the release and keeps its reference.
    /// </summary>
    private void RecordCallArgumentTupleOwnerDuplicates(Expr.TupleLit tuple, List<(int Temp, TypeRef Type)> duplicates, bool runtimeManaged, bool copiedSuccessor)
    {
        if (runtimeManaged
            || copiedSuccessor
            || duplicates.Count == 0
            || Environment.GetEnvironmentVariable("GRC_NO_ARGUMENTTUPLEOWNERDUP") is not null
            || _backEdgeLateCopiedHeadTuples.Contains(tuple)
            || _callArgumentRetainFrame is not { } frame
            || !ReferenceEquals(frame.Body, _inst))
        {
            return;
        }

        if (!OwnerDuplicatesDominateCall(frame, duplicates.ConvertAll(duplicate => duplicate.Temp)))
        {
            foreach ((int temp, TypeRef type) in duplicates)
            {
                HoldBranchPatternOwnerDuplicate(frame, temp, type);
            }

            return;
        }

        foreach ((int temp, TypeRef type) in duplicates)
        {
            frame.PatternOwnerDuplicates.Add((temp, Prune(type), frame.Collecting));
        }
    }

    private static bool BranchOwnerDuplicateSlotRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_BRANCHOWNERDUPSLOT") is null;

    // A duplicate taken behind a branch of the argument does not dominate the call. The aggregate
    // storing it is built here, after the duplicate, so the duplicate goes to a local of its own
    // here; the local holds zero on every path that did not take it (locals start zeroed, and the
    // release after the call zeroes it again for a loop's next iteration). The release reads the
    // local, and the placement promoting the duplicate follows it through that local.
    private void HoldBranchPatternOwnerDuplicate(CallArgumentRetainFrame frame, int temp, TypeRef type)
    {
        if (temp < 0 || !BranchOwnerDuplicateSlotRuleEnabled || !PatternOwnerAggregateDuplicates.Contains(temp))
        {
            return;
        }

        int slot = NewLocal();
        Emit(new IrInst.StoreLocal(slot, temp));
        PatternOwnerDuplicateHolderSlots.Add(slot);
        frame.BranchPatternOwnerDuplicates.Add((slot, Prune(type), frame.Collecting));
    }

    // After the call: each branch duplicate's local is released when the path took it.
    private void ReleaseBranchPatternOwnerDuplicates(CallArgumentRetainFrame frame, bool resultOwnsItself)
    {
        foreach ((int slot, TypeRef type, bool resultMayReach) in frame.BranchPatternOwnerDuplicates)
        {
            if (resultMayReach && !resultOwnsItself)
            {
                continue;
            }

            int held = NewTemp();
            Emit(new IrInst.LoadLocal(held, slot));
            int zeroTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(zeroTemp, 0));
            int presentTemp = NewTemp();
            Emit(new IrInst.CmpIntNe(presentTemp, held, zeroTemp));
            string skipLabel = NewLabel("branch_owner_duplicate_absent");
            Emit(new IrInst.JumpIfFalse(presentTemp, skipLabel));
            ReleasedPatternOwnerDuplicates.Add(held);
            Emit(new IrInst.RcDrop(held, GetOwnedTypeName(type) ?? "PatternBinding"));
            Emit(new IrInst.StoreLocal(slot, zeroTemp));
            Emit(new IrInst.Label(skipLabel));
        }
    }

    private static bool RecordsPendingParameterRetain(int pendingSlot)
        => pendingSlot >= 0 && Environment.GetEnvironmentVariable("GRC_NO_ARGRETMARKER") is null;

    private static bool OwnerDuplicateAfterClosedRegionRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_OWNERDUPAFTERCLOSEDREGION") is null;

    // An aggregate built inside a branch the argument has not rejoined yet (a jump to a label not
    // emitted so far, as in the first arm of a conditional) is not on every path to the call, even
    // when no label has been emitted since the argument began.
    private static bool OwnerDuplicateInsideOpenBranchRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_OWNERDUPOPENBRANCH") is null;

    // Whether every pattern-owner duplicate (a temp of -1 is none) is taken on every path that
    // reaches the call: the argument so far has no label, or each duplicate is followed by no label
    // and every branch emitted since the argument began has rejoined (a nested call's retain test
    // before the duplicate is such a closed region).
    private bool OwnerDuplicatesDominateCall(CallArgumentRetainFrame frame, List<int> duplicateTemps)
    {
        if (!_inst.Skip(frame.ArgumentStart).Any(instruction => instruction is IrInst.Label)
            && (!OwnerDuplicateInsideOpenBranchRuleEnabled || BranchesClosedBetween(_inst, frame.ArgumentStart, _inst.Count)))
        {
            return true;
        }

        if (!OwnerDuplicateAfterClosedRegionRuleEnabled || !CallArgumentRetainDominatesCompletion(_inst, frame.ArgumentStart))
        {
            return false;
        }

        foreach (int temp in duplicateTemps)
        {
            if (temp < 0)
            {
                continue;
            }

            int defined = _inst.FindLastIndex(instruction => StateMachineTransform.GetDefinedTemps(instruction).Contains(temp));
            if (defined < frame.ArgumentStart
                || _inst.Skip(defined + 1).Any(instruction => instruction is IrInst.Label)
                    && !OwnerDuplicateBeforeClosedRegion(frame, defined))
            {
                return false;
            }
        }

        return true;
    }

    // A duplicate defined where every branch opened since the argument began has rejoined is outside
    // any branch; the regions after it rejoin before the call (checked by the caller), so it is
    // taken on every path to the call. A tuple argument takes its first element's duplicate before a
    // later element's nested call emits its retain test.
    private bool OwnerDuplicateBeforeClosedRegion(CallArgumentRetainFrame frame, int defined)
        => Environment.GetEnvironmentVariable("GRC_NO_OWNERDUPBEFORECLOSEDREGION") is null
            && BranchesClosedBetween(_inst, frame.ArgumentStart, defined + 1);

    // Like an arena tuple argument, an arena cons does not release the pattern-owner
    // references stored in it. Keep them until the completed call owns its result.
    private void RecordCallArgumentCellOwnerDuplicates(
        Expr.Cons cons, int cellTemp, (int Temp, TypeRef Type) head, (int Temp, TypeRef Type) tail)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_ARGUMENTCELLOWNERDUP") is not null
            || head.Temp < 0 && tail.Temp < 0
            || IsRuntimeManagedResultTemp(cellTemp)
            || IsBackEdgeCopiedCell(cons)
            || _backEdgeLateCopiedCells.Contains(cons)
            || _backEdgeRecordFieldCells.Contains(cons)
            || _callArgumentRetainFrame is not { } frame
            || !ReferenceEquals(frame.Body, _inst))
        {
            return;
        }

        if (!OwnerDuplicatesDominateCall(frame, [head.Temp, tail.Temp]))
        {
            HoldBranchPatternOwnerDuplicate(frame, head.Temp, head.Type);
            HoldBranchPatternOwnerDuplicate(frame, tail.Temp, tail.Type);
            return;
        }

        if (head.Temp >= 0)
        {
            frame.PatternOwnerDuplicates.Add((head.Temp, Prune(head.Type), frame.Collecting));
        }
        if (tail.Temp >= 0)
        {
            frame.PatternOwnerDuplicates.Add((tail.Temp, Prune(tail.Type), frame.Collecting));
        }
    }

    /// <summary>
    /// An arena aggregate that retained a child of the contract's own types for the scopes it
    /// outlives (a loop's result, a successor argument) is normalized where it goes, and the
    /// normalized value takes a reference of its own. The aggregate's reference, which no call
    /// argument frame releases, goes to an owned slot instead of staying with the arena cell, which
    /// never releases it: the slot is released only once the function's result, or the loop's
    /// successor state, holds its own references. The aggregate's own type may still be unresolved
    /// here (a `None` beside the state), so the child's decides.
    /// </summary>
    private void HandArenaAggregateRetainToOwnedSlot(int elementTemp, int retainedTemp, TypeRef elementType)
    {
        if (retainedTemp == elementTemp
            || !GeneralRcEnabled
            || Environment.GetEnvironmentVariable("GRC_NO_AGGRETSLOT") is not null
            || _inst.Count == 0
            || _inst[^1] is not IrInst.RcDup { RuntimeManaged: true } retain
            || retain.Target != retainedTemp
            || ContainsUnresolvedLayoutType(elementType, [])
            || !IsGeneralRcValueType(elementType))
        {
            return;
        }

        int ownedSlot = NewLocal();
        Emit(new IrInst.StoreLocal(ownedSlot, retainedTemp));
        RegisterGeneralRcOwnedSlot(ownedSlot, Prune(elementType));
    }

    // Per function body, the successor temps a tail self-call retained for the transfer out of an
    // iteration-local owner.
    private readonly Dictionary<List<IrInst>, HashSet<int>> _transferRetainedSuccessorsByBody =
        new(ReferenceEqualityComparer.Instance);

    private void RecordTransferRetainedSuccessor(int borrowedTemp, int successorTemp)
    {
        if (successorTemp == borrowedTemp || Environment.GetEnvironmentVariable("GRC_NO_ARENASUCCESSORCOPY") is not null)
        {
            return;
        }

        if (!_transferRetainedSuccessorsByBody.TryGetValue(_inst, out HashSet<int>? temps))
        {
            temps = [];
            _transferRetainedSuccessorsByBody[_inst] = temps;
        }

        temps.Add(successorTemp);
    }

    private bool IsTransferRetainedSuccessor(int temp)
        => _transferRetainedSuccessorsByBody.TryGetValue(_inst, out HashSet<int>? temps) && temps.Contains(temp);

    /// <summary>
    /// A back edge that keeps the iteration's arena (no reset) hands an arena parameter a successor
    /// it retained out of an owner the iteration releases. The parameter releases nothing, so that
    /// reference was never released: the parameter takes an arena copy instead, and the retained
    /// reference is released after the copy. The arena copy lives as long as the loop's arena does,
    /// which no reset on this edge shortens.
    /// </summary>
    private void CopyTransferRetainedSuccessorsIntoArena(PendingTcoReset info)
    {
        for (int i = 0; i < info.TransferRetainedArgs.Length && i < info.ParamSlots.Length; i++)
        {
            TypeRef type = Prune(info.ArgTypes[i]);
            if (!info.TransferRetainedArgs[i]
                || info.ParamPlacements[i]?.Representation == TcoPlacementRepresentation.RuntimeRc
                || CanArenaReset(type)
                || ContainsUnresolvedLayoutType(type, [])
                || !IsGeneralRcAdmissible(type)
                || !HasBoundedCopy(type, []))
            {
                continue;
            }

            int slot = info.ParamSlots[i];
            int successorTemp = NewTemp();
            Emit(new IrInst.LoadLocal(successorTemp, slot));
            Emit(new IrInst.StoreLocal(slot, EmitArenaCopyOfReferenceCounted(successorTemp, type, releasesSource: true)));
        }

        ReleaseParkedFreshCallResults(info);
    }

    // Whether a value of the type is a bounded graph: no list and no recursive type, so copying it
    // on every iteration costs the same each time rather than growing with what the loop builds.
    private bool HasBoundedCopy(TypeRef type, HashSet<string> path)
    {
        switch (Prune(type))
        {
            case TypeRef.TList:
                return false;
            case TypeRef.TTuple tuple:
                return tuple.Elements.All(element => HasBoundedCopy(element, path));
            case TypeRef.TNamedType named:
                if (IsNonRegularRecursiveType(named))
                {
                    return false;
                }

                string key = Pretty(named);
                if (!path.Add(key))
                {
                    return false;
                }

                bool bounded = named.Symbol.Constructors.All(constructor =>
                    Enumerable.Range(0, constructor.Arity).All(index =>
                        HasBoundedCopy(InstantiateConstructorParameterType(constructor, index, named), path)));
                path.Remove(key);
                return bounded;
            default:
                return true;
        }
    }

    // Whether a back edge that does not take the counted reset normalizes its reference-counted
    // successors all the same.
    private bool TcoBackEdgeTakesRuntimeManagedSuccessorsWithoutReset(PendingTcoReset info)
        => (GeneralRcEnabled || Environment.GetEnvironmentVariable("GRC_NO_BACKEDGERCOUTSIDECONTRACT") is null)
            && Environment.GetEnvironmentVariable("GRC_NO_BACKEDGERC") is null
            && (!info.CoroutineLoop || info.Tco.CoroutineLoopFollowsContract)
            && Enumerable.Range(0, info.ArgTypes.Length).Any(i =>
                info.ParamPlacements[i]?.Representation == TcoPlacementRepresentation.RuntimeRc
                && Prune(info.ArgTypes[i]) is not TypeRef.TFun)
            && !Enumerable.Range(0, info.ArgTypes.Length).All(i => TcoBackEdgeArgPlainResetSafe(info, i))
            && (!TcoBackEdgeAllArgsCopyable(info) || TcoBackEdgeCompactionCopiesRuntimeManagedList(info));

    /// <summary>
    /// A loop that can neither reset its arena plainly nor copy every argument out still owns the
    /// reference-counted parameters it placed there: each successor takes a reference of its own
    /// and the predecessor is released, as the reset path does, only without the reset. The
    /// iteration's owned drops follow the successors, which may borrow from them. A loop whose
    /// only such parameters are closures gains nothing: with no reset, the closure each iteration
    /// builds stays in the arena beside the copy made of it. Parameters are placed there outside the
    /// general contract too, where an arena successor went into the counted slot as it was and the
    /// next iteration's retain, or the exit's release, wrote into the arena
    /// (GRC_NO_BACKEDGERCOUTSIDECONTRACT).
    /// </summary>
    private bool TcoBackEdgeTryEmitRuntimeManagedSuccessorsWithoutReset(PendingTcoReset info)
    {
        if (!TcoBackEdgeTakesRuntimeManagedSuccessorsWithoutReset(info))
        {
            return false;
        }

        int[] normalizedTemps = TcoBackEdgeNormalizeAndReleaseRuntimeManagedArgs(info);
        EmitSuccessorLetCellReleasesWithoutReset(info, normalizedTemps);
        for (int i = 0; i < normalizedTemps.Length; i++)
        {
            if (normalizedTemps[i] < 0)
            {
                continue;
            }

            Emit(new IrInst.StoreLocal(info.ParamSlots[i], normalizedTemps[i]));
            if (info.RuntimeManagedParamActiveSlots[i] >= 0)
            {
                int activeTemp = NewTemp();
                Emit(new IrInst.LoadConstInt(activeTemp, 1));
                Emit(new IrInst.StoreLocal(info.RuntimeManagedParamActiveSlots[i], activeTemp));
            }

            if (info.RuntimeManagedClosureActiveSlots[i] >= 0)
            {
                int activeTemp = NewTemp();
                Emit(new IrInst.LoadConstInt(activeTemp, 1));
                Emit(new IrInst.StoreLocal(info.RuntimeManagedClosureActiveSlots[i], activeTemp));
            }
        }

        ReleaseParkedFreshCallResults(info);
        return true;
    }

    // A list parameter on the reference-counted heap whose successor the two-pass copy-out would
    // compact beside an arena sibling's. An arena cell built for such a parameter borrows its
    // children (BackEdgeCopiesListSuccessor), and the compaction copies the cell only after the
    // iteration's owners are released, so the successor takes its references here instead, with
    // the reset given up.
    private bool TcoBackEdgeCompactionCopiesRuntimeManagedList(PendingTcoReset info)
        => Enumerable.Range(0, info.ArgTypes.Length).Any(i =>
            info.ParamPlacements[i]?.Representation == TcoPlacementRepresentation.RuntimeRc
            && !info.PassThrough[i]
            && Prune(info.ArgTypes[i]) is TypeRef.TList
            && TcoBackEdgeArgCopyOutKind(info, i, out _, out _) != CopyOutKind.None);

    // A list literal's head retained for the list that owns or carries it; an arena list's retain is
    // recorded for the call it is an argument of.
    private LoweredValue RetainListLiteralElement(Expr element, LoweredValue lowered, bool runtimeManagedList)
    {
        int retainedTemp = RetainRuntimeManagedAggregateChild(element, lowered.Temp, lowered.Type, strictlyHeld: true);
        if (!runtimeManagedList)
        {
            NoteArenaListHeadRetain(lowered.Temp, retainedTemp, lowered.Type);
            int pendingSlot = PendingTcoParameterRetainSlot(retainedTemp, lowered.Type);
            _ = RecordCallArgumentArenaRetain(lowered.Temp, retainedTemp, lowered.Type, pendingSlot)
                || HoldBranchArgumentCellRetain(lowered.Temp, retainedTemp, lowered.Type, pendingSlot);
        }

        return CreateLoweredValue(retainedTemp, lowered.Type);
    }

    private static bool LiteralParameterRetainMarkerRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_LITERALPARAMRETAINMARKER") is null;

    // The loop parameter whose retain marker `retainedTemp` is, while its placement is not known
    // yet (`[name]` handed to a call in a loop whose `name` is placed later); -1 otherwise. An arena
    // cell never releases its head, so the marker is recorded with the parameter's slot: once the
    // parameter turns out reference-counted the marker is a real retain and the call releases it,
    // and where the parameter stays in the arena the release is skipped with the erased marker. A
    // scalar, or a type not resolved yet (it may turn out scalar), has no release and is left alone.
    private int PendingTcoParameterRetainSlot(int retainedTemp, TypeRef elementType)
    {
        TypeRef pruned = Prune(elementType);
        if (!LiteralParameterRetainMarkerRuleEnabled
            || _tcoCtx is not { } tco
            || CanArenaReset(pruned)
            || ContainsUnresolvedLayoutType(pruned, []))
        {
            return -1;
        }

        int index = _tcoParameterAggregateRetains.FindIndex(retain => retain.DupTemp == retainedTemp && ReferenceEquals(retain.Tco, tco));
        return index >= 0 ? _tcoParameterAggregateRetains[index].Slot : -1;
    }

    /// <summary>
    /// Closes the frame opened for a call: releases the collected retains when the call's result
    /// holds its own references, and keeps them otherwise (an arena result may still point at them).
    /// </summary>
    private void LeaveCallArgumentRetainFrame(CallArgumentRetainFrame? outer, (int Temp, TypeRef Type)? result)
    {
        CallArgumentRetainFrame? frame = _callArgumentRetainFrame;
        _callArgumentRetainFrame = outer;
        if (frame is not null)
        {
            ReleaseUnreachedArgumentCellRetains(frame, result);
        }

        if (result is not { } finished
            || frame is null
            || frame.Retains.Count == 0 && frame.PatternOwnerDuplicates.Count == 0 && frame.BranchPatternOwnerDuplicates.Count == 0 && frame.BranchRetains.Count == 0
            || !ReferenceEquals(frame.Body, _inst))
        {
            return;
        }

        TypeRef pruned = Prune(finished.Type);
        bool resultOwnsItself = CanArenaReset(pruned)
            || IsRuntimeManagedResultTemp(finished.Temp)
            || IsGeneralRcValueType(pruned);
        foreach ((int temp, TypeRef type, bool resultMayReach) in frame.PatternOwnerDuplicates)
        {
            if ((!resultMayReach || resultOwnsItself)
                && (ReleasedPatternOwnerDuplicates.Add(temp) || TakeFunctionTempNote(_unreadBranchReleasedLiteralMarkers, temp)))
            {
                Emit(new IrInst.RcDrop(temp, GetOwnedTypeName(type) ?? "PatternBinding"));
            }
        }

        ReleaseBranchPatternOwnerDuplicates(frame, resultOwnsItself);
        ReleaseBranchArgumentCellRetains(frame, resultOwnsItself, finished);
        KeepLiteralRetainsBehindUnownedResult(frame, resultOwnsItself);
        if (!resultOwnsItself || frame.Retains.Count == 0)
        {
            KeepArgumentRetainsBehindClosureRecord(frame, finished);
            return;
        }

        foreach ((int temp, TypeRef type, int pendingSlot) in frame.Retains)
        {
            int zeroTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(zeroTemp, 0));
            int presentTemp = NewTemp();
            Emit(new IrInst.CmpIntNe(presentTemp, temp, zeroTemp));
            if (pendingSlot >= 0)
            {
                _pendingRuntimeArgumentFlags[presentTemp] = pendingSlot;
            }

            string skipLabel = NewLabel("call_argument_retain_absent");
            Emit(new IrInst.JumpIfFalse(presentTemp, skipLabel));
            EmitRuntimeManagedChildDrop(temp, type);
            Emit(new IrInst.Label(skipLabel));
        }
    }
}
