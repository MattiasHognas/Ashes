namespace Ashes.Semantics;

// A closure over a let-bound arena cell (`let probe = given (j) -> nameOf(context)`) that is neither
// a successor nor only called can still end with the iteration on two more paths:
// - stored into an arena tuple or record of the body whose elements are read back only into such
//   uses, or captured raw by another arena closure of the body that is a successor of this back
//   edge (`let p = (probe, i) in match p with | (h, n) -> drive(..)(given (k) -> h(n) ..)(i - 1)`):
//   the host is copied into its reference-counted successor by a normalizer that copies the probe
//   with it, so nothing reads the arena probe after the copy. This is decided where the copy is
//   known, at the back edge: the probe is released with a host whose successor positions of that
//   edge copy it (GRC_NO_HOSTEDCELLCLOSURE);
// - passed as the argument of a call (`apply(probe)(i)`) whose result is applied again, or bound by
//   a `let` to a value of a type no closure can be part of (GRC_NO_CALLARGUMENTCELLCLOSURE).
public sealed partial class Lowering
{
    private static bool HostedCellClosureRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_HOSTEDCELLCLOSURE") is null;

    private static bool CallArgumentCellClosureRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CALLARGUMENTCELLCLOSURE") is null;

    // A probe copied onto the reference-counted heap where it is handed on
    // (`match p with | (h, n) -> drive(..)(h)(i - 1)`, EmitStageClosureResultCopy): the copy's
    // normalizer owns every capture, the copy's slot holds the copy and not the probe, and the copy's
    // presence test yields a scalar, so the probe ends with the iteration
    // (GRC_NO_STAGECOPIEDCELLCLOSURE).
    private static bool StageCopiedCellClosureRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_STAGECOPIEDCELLCLOSURE") is null;

    private bool IsStageCopySlot(int slot)
        => StageCopiedCellClosureRuleEnabled
            && _stageClosureResultCopies.Any(copy => copy is IrInst.LoadLocal load && load.Slot == slot);

    // Recorded at the tail call for that back edge alone, as the settled closures are: the arena
    // closures each hosted probe was stored into.
    private Dictionary<(List<IrInst> Body, int ClosureTemp), int[]> _hostedCellClosures = [];

    private Dictionary<(List<IrInst> Body, int ClosureTemp), int[]> TakeHostedCellClosures()
    {
        Dictionary<(List<IrInst> Body, int ClosureTemp), int[]> hosted = _hostedCellClosures;
        _hostedCellClosures = [];
        return hosted;
    }

    private sealed class HostedClosureFlow
    {
        public HashSet<int> Aliases { get; } = [];
        public HashSet<int> Slots { get; } = [];
        public HashSet<int> Aggregates { get; } = [];
        public HashSet<int> AggregateSlots { get; } = [];
        public HashSet<int> AggregateOffsets { get; } = [];
        public HashSet<int> Holders { get; } = [];
        public HashSet<int> Hosts { get; } = [];
        public HashSet<int> CopiedHolders { get; } = [];
        public HashSet<int> CopiedHolderSlots { get; } = [];
    }

    // A call given the probe whose result is a curry stage's closure (`let q = compose(probe) in
    // drive(..)(q)(i - 1)`), copied where it is handed on by the label's normalizer, which copies the
    // probe with it: when the result is only bound, tested and copied, nothing of it outlives the
    // iteration but the copy (GRC_NO_STAGECOPIEDHOLDER).
    private static bool StageCopiedHolderRuleEnabled
        => StageCopiedCellClosureRuleEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_STAGECOPIEDHOLDER") is null;

    private bool IsOwnedCopyStageResult(int target)
        => StageCopiedHolderRuleEnabled
            && !CallResultHoldsClosure(target)
            && DefinitionOf(target) is { } definition
            && _stageClosureResultLabels.TryGetValue(definition, out string? label)
            && IsEnvironmentOwnedWhenCopiedLabel(label);

    private bool PropagateCopiedHolder(IrInst instruction, HostedClosureFlow flow, TcoContext tco)
        => instruction switch
        {
            IrInst.CallClosure call when flow.Aliases.Contains(call.ArgTemp) && !flow.Aliases.Contains(call.ClosureTemp)
                && IsOwnedCopyStageResult(call.Target) => flow.CopiedHolders.Add(call.Target),
            IrInst.CallKnown call when flow.Aliases.Contains(call.ArgTemp) && IsOwnedCopyStageResult(call.Target)
                => flow.CopiedHolders.Add(call.Target),
            IrInst.StoreLocal store when flow.CopiedHolders.Contains(store.Source) && !tco.ParamSlots.Contains(store.Slot) && !IsStageCopySlot(store.Slot)
                => flow.CopiedHolderSlots.Add(store.Slot),
            IrInst.LoadLocal load when flow.CopiedHolderSlots.Contains(load.Slot) => flow.CopiedHolders.Add(load.Target),
            IrInst.Borrow borrow when flow.CopiedHolders.Contains(borrow.SourceTemp) => flow.CopiedHolders.Add(borrow.Target),
            _ => false,
        };

    private bool CopiedHolderUseAllowed(IrInst instruction, HostedClosureFlow flow)
        => instruction switch
        {
            IrInst.StoreLocal store => flow.CopiedHolderSlots.Contains(store.Slot) || IsStageCopySlot(store.Slot),
            IrInst.Borrow or IrInst.CleanupResource or IrInst.IsReferenceCounted or IrInst.CmpIntNe or IrInst.CmpIntEq => true,
            IrInst.CopyOutClosure copy => copy is { RuntimeManaged: true, Purpose: IrInst.CopyOutPurpose.RcNormalization },
            IrInst.LoadMemOffset load => load.OffsetBytes == ClosureHeaderFlagsOffset,
            _ => false,
        };

    private bool NoteHostedCellClosure(string label, int closureTemp, List<IrInst> body, int[] newArgTemps, TcoContext tco)
    {
        if (!(HostedCellClosureRuleEnabled || CallArgumentCellClosureRuleEnabled)
            || !ReferenceEquals(body, _inst)
            || !IsSingleArenaClosureCreation(closureTemp, out bool returnsRuntimeManaged)
            || !IsEnvironmentOwnedWhenCopiedLabel(label))
        {
            return false;
        }

        HostedClosureFlow flow = HostedClosureAliases(closureTemp, tco);
        if (!HostedClosureUsesAreSettled(flow, tco, returnsRuntimeManaged)
            || flow.Hosts.Count > 0 && !flow.Hosts.All(host => IsSuccessorHostClosure(host, newArgTemps, tco)))
        {
            return false;
        }

        if (flow.Hosts.Count == 0)
        {
            _settledCellClosures.Add((body, closureTemp));
        }
        else
        {
            _hostedCellClosures[(body, closureTemp)] = [.. flow.Hosts];
        }

        return true;
    }

    private bool IsSuccessorHostClosure(int host, int[] newArgTemps, TcoContext tco)
        => HostClosureLabel(host) is { } hostLabel
            && IsEnvironmentOwnedWhenCopiedLabel(hostLabel)
            && (IsSuccessorOnlyArenaClosure(host, _inst, newArgTemps, tco) || IsLetBoundSuccessorArenaClosure(host, _inst, newArgTemps, tco));

    private string? HostClosureLabel(int host)
        => _inst.OfType<IrInst.MakeClosure>().FirstOrDefault(make => make.Target == host && !make.RuntimeManaged)?.FuncLabel;

    // The temps holding the probe, the arena aggregates holding it, and the call results that may.
    private HostedClosureFlow HostedClosureAliases(int closureTemp, TcoContext tco)
    {
        HostedClosureFlow flow = new();
        flow.Aliases.Add(closureTemp);
        bool changed = true;
        while (changed)
        {
            changed = false;
            for (int index = 0; index < _inst.Count; index++)
            {
                if (OnCurrentEdgePath(index))
                {
                    changed |= PropagateHostedClosureAlias(_inst[index], flow, tco);
                    changed |= PropagateCopiedHolder(_inst[index], flow, tco);
                }
            }
        }

        return flow;
    }

    private bool PropagateHostedClosureAlias(IrInst instruction, HostedClosureFlow flow, TcoContext tco)
        => instruction switch
        {
            IrInst.StoreLocal store when flow.Aliases.Contains(store.Source) && !tco.ParamSlots.Contains(store.Slot) && !IsStageCopySlot(store.Slot)
                => flow.Slots.Add(store.Slot),
            IrInst.StoreLocal store when flow.Aggregates.Contains(store.Source) && !tco.ParamSlots.Contains(store.Slot) => flow.AggregateSlots.Add(store.Slot),
            IrInst.LoadLocal load when flow.Slots.Contains(load.Slot) => flow.Aliases.Add(load.Target),
            IrInst.LoadLocal load when flow.AggregateSlots.Contains(load.Slot) => flow.Aggregates.Add(load.Target),
            IrInst.Borrow borrow when flow.Aliases.Contains(borrow.SourceTemp) => flow.Aliases.Add(borrow.Target),
            IrInst.Borrow borrow when flow.Aggregates.Contains(borrow.SourceTemp) => flow.Aggregates.Add(borrow.Target),
            IrInst.Borrow borrow when flow.Holders.Contains(borrow.SourceTemp) => flow.Holders.Add(borrow.Target),
            IrInst.StoreMemOffset store when HostedCellClosureRuleEnabled && flow.Aliases.Contains(store.Source) && IsArenaAggregate(store.BasePtr)
                => AddAggregate(flow, store),
            IrInst.LoadMemOffset load when flow.Aggregates.Contains(load.BasePtr) && flow.AggregateOffsets.Contains(load.OffsetBytes)
                => flow.Aliases.Add(load.Target),
            IrInst.CallClosure call when CallArgumentCellClosureRuleEnabled
                && (flow.Aliases.Contains(call.ArgTemp) && !flow.Aliases.Contains(call.ClosureTemp) || flow.Holders.Contains(call.ClosureTemp))
                && CallResultHoldsClosure(call.Target) => flow.Holders.Add(call.Target),
            _ => false,
        };

    private static bool AddAggregate(HostedClosureFlow flow, IrInst.StoreMemOffset store)
    {
        bool added = flow.Aggregates.Add(store.BasePtr);
        return flow.AggregateOffsets.Add(store.OffsetBytes) || added;
    }

    // An arena tuple or record of the body, not a closure environment.
    private bool IsArenaAggregate(int temp)
        => DefinitionOf(temp) is IrInst.Alloc { RuntimeManaged: false }
            && !_inst.Any(instruction => instruction is IrInst.MakeClosure make && make.EnvPtrTemp == temp
                || instruction is IrInst.MakeClosureStack stack && stack.EnvPtrTemp == temp);

    // A call result applied again is a partial application that may hold the probe; one that is not is
    // the value the uses check settles.
    private bool CallResultHoldsClosure(int target)
        => _inst.Any(instruction => instruction is IrInst.CallClosure call && call.ClosureTemp == target);

    private bool HostedClosureUsesAreSettled(HostedClosureFlow flow, TcoContext tco, bool returnsRuntimeManaged)
    {
        for (int index = 0; index < _inst.Count; index++)
        {
            IrInst instruction = _inst[index];
            if (!OnCurrentEdgePath(index)
                || instruction is IrInst.MakeClosure make && flow.Aliases.Contains(make.Target))
            {
                continue;
            }

            HashSet<int> used = [.. StateMachineTransform.GetUsedTemps(instruction)];
            if (instruction is IrInst.StoreLocal slotStore
                && (flow.Slots.Contains(slotStore.Slot) && !flow.Aliases.Contains(slotStore.Source)
                    || flow.AggregateSlots.Contains(slotStore.Slot) && !flow.Aggregates.Contains(slotStore.Source)
                    || flow.CopiedHolderSlots.Contains(slotStore.Slot) && !flow.CopiedHolders.Contains(slotStore.Source)))
            {
                return false;
            }

            if (used.Overlaps(flow.Aliases) && !HostedProbeUseAllowed(instruction, index, flow, returnsRuntimeManaged)
                || used.Overlaps(flow.Aggregates) && !AggregateUseAllowed(instruction, flow, tco)
                || used.Overlaps(flow.Holders) && !HolderUseAllowed(instruction, flow)
                || used.Overlaps(flow.CopiedHolders) && !CopiedHolderUseAllowed(instruction, flow))
            {
                return false;
            }
        }

        return true;
    }

    private bool HostedProbeUseAllowed(IrInst instruction, int index, HostedClosureFlow flow, bool returnsRuntimeManaged)
        => instruction switch
        {
            IrInst.StoreLocal store => flow.Slots.Contains(store.Slot) || IsStageCopySlot(store.Slot),
            IrInst.Borrow or IrInst.CleanupResource or IrInst.IsReferenceCounted => true,
            IrInst.CmpIntNe or IrInst.CmpIntEq => StageCopiedCellClosureRuleEnabled,
            IrInst.RcDup dup => GuardedByCountedCheck(dup),
            IrInst.LoadMemOffset load => flow.Aliases.Contains(load.BasePtr) && load.OffsetBytes == ClosureHeaderFlagsOffset
                || flow.Aggregates.Contains(load.BasePtr),
            IrInst.StoreMemOffset store => flow.Aliases.Contains(store.BasePtr) && !flow.Aliases.Contains(store.Source)
                || flow.Aggregates.Contains(store.BasePtr) && IsArenaAggregate(store.BasePtr)
                || HostedCellClosureRuleEnabled && NoteClosureHost(store, index, flow),
            IrInst.CopyOutClosure copy => copy is { RuntimeManaged: true, Purpose: IrInst.CopyOutPurpose.RcNormalization },
            IrInst.CallClosure call => flow.Aliases.Contains(call.ClosureTemp)
                ? returnsRuntimeManaged && !flow.Aliases.Contains(call.ArgTemp)
                : flow.Holders.Contains(call.Target) || flow.CopiedHolders.Contains(call.Target)
                    || CallArgumentCellClosureRuleEnabled && IsClosureFreeCallValue(call, flow),
            IrInst.CallKnown known => flow.CopiedHolders.Contains(known.Target) && !flow.Aliases.Contains(known.EnvTemp),
            _ => false,
        };

    // The probe stored raw into the environment of an arena closure of the body created after it.
    private bool NoteClosureHost(IrInst.StoreMemOffset store, int index, HostedClosureFlow flow)
    {
        if (flow.Aliases.Contains(store.BasePtr))
        {
            return false;
        }

        for (int later = index + 1; later < _inst.Count; later++)
        {
            if (_inst[later] is IrInst.MakeClosure { RuntimeManaged: false } make && make.EnvPtrTemp == store.BasePtr)
            {
                flow.Hosts.Add(make.Target);
                return DefinitionOf(store.BasePtr) is IrInst.Alloc { RuntimeManaged: false };
            }
        }

        return false;
    }

    private static bool AggregateUseAllowed(IrInst instruction, HostedClosureFlow flow, TcoContext tco)
        => instruction switch
        {
            IrInst.StoreLocal store => flow.AggregateSlots.Contains(store.Slot) && !tco.ParamSlots.Contains(store.Slot),
            IrInst.Borrow or IrInst.CleanupResource or IrInst.RcDrop => true,
            IrInst.LoadMemOffset load => flow.Aggregates.Contains(load.BasePtr),
            IrInst.StoreMemOffset store => flow.Aggregates.Contains(store.BasePtr) && !flow.Aggregates.Contains(store.Source),
            _ => false,
        };

    private bool HolderUseAllowed(IrInst instruction, HostedClosureFlow flow)
        => instruction switch
        {
            IrInst.Borrow or IrInst.CleanupResource or IrInst.IsReferenceCounted or IrInst.RcDrop => true,
            IrInst.LoadMemOffset load => load.OffsetBytes == ClosureHeaderFlagsOffset,
            IrInst.CallClosure call => flow.Holders.Contains(call.ClosureTemp)
                && !flow.Holders.Contains(call.ArgTemp)
                && !flow.Aliases.Contains(call.ArgTemp)
                && (flow.Holders.Contains(call.Target) || IsClosureFreeCallValue(call, flow)),
            _ => false,
        };

    // The final application of a curried call passes no ownership word when the lowering already
    // holds its result as a reference-counted value of its own (`apply2(probe)(i)(1)`, whose last
    // stage copies the probe's result into a counted string): that value owns its bytes and reads
    // nothing of the probe's environment (GRC_NO_COUNTEDFINALAPPLICATION).
    private bool IsCountedFinalApplication(IrInst.CallClosure call)
        => Environment.GetEnvironmentVariable("GRC_NO_COUNTEDFINALAPPLICATION") is null
            && IsRuntimeManagedResultTemp(call.Target);

    // The final application's value: handed over by a callee that follows the ownership protocol,
    // and only bound by `let`s to a type no closure or cell can be part of.
    private bool IsClosureFreeCallValue(IrInst.CallClosure call, HostedClosureFlow flow)
    {
        if (call.RuntimeManagedArgumentFlagTemp < 0 && !IsCountedFinalApplication(call) || flow.Holders.Contains(call.Target))
        {
            return false;
        }

        bool bound = false;
        foreach (IrInst instruction in _inst)
        {
            if (!StateMachineTransform.GetUsedTemps(instruction).Contains(call.Target))
            {
                continue;
            }

            if (instruction is not IrInst.StoreLocal store
                || !_localTypes.TryGetValue(store.Slot, out TypeRef? type)
                || Prune(type) is not (TypeRef.TStr or TypeRef.TInt or TypeRef.TUInt or TypeRef.TFloat or TypeRef.TBool or TypeRef.TRune))
            {
                return false;
            }

            bound = true;
        }

        return bound;
    }

    // At the back edge: a hosted probe is released with its hosts when each host's successor
    // positions of this edge are reference-counted and copied by the host's normalizer.
    private bool HostedClosureCopiedOnEdge(PendingTcoReset info, (string Label, int ClosureTemp, List<IrInst> Body) closure)
        => info.ArenaCellEdgeCaptures.Hosted.TryGetValue((closure.Body, closure.ClosureTemp), out int[]? hosts)
            && hosts.All(host => HostClosureLabel(host) is { } hostLabel
                && IsEnvironmentOwnedWhenCopiedLabel(hostLabel)
                && SuccessorClosureTemps(host, closure.Body).Any(info.ArgTemps.Contains)
                && SuccessorPositionsCopyClosure(info, host, closure.Body));
}
