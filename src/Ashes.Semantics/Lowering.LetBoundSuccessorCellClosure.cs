namespace Ashes.Semantics;

// A closure over a let-bound arena cell that is bound by a `let` (or joined with other values in the
// slot an `if` or `match` joins its arms in) before it becomes a successor
// (`let g = given (k) -> nameOf(context) in .. drive(fresh(i))(g)(i - 1)`) reaches the back edge
// through loads of its slot, not as the temp it was created in, so the successor-only rule never
// recognised it and the cell's retains were kept on that edge. When every use of the closure and of
// its slots is its environment's own fill, a store into the slot, a successor store of this back
// edge, a call of the closure, or a representation test, the back edge's copy into the
// reference-counted successor is the only thing that outlives the iteration, and the retains are
// released after it, as for the closure used directly (GRC_NO_LETSUCCESSORCELLCLOSURE).
public sealed partial class Lowering
{
    private static bool LetSuccessorCellClosureRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_LETSUCCESSORCELLCLOSURE") is null;

    // A call of the closure reads the ownership flags of its header (`let s = g(1) in .. drive(..)(g)`);
    // the read yields a scalar, not the closure (GRC_NO_LETSUCCESSORHEADERLOAD).
    private static bool LetSuccessorHeaderLoadRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_LETSUCCESSORHEADERLOAD") is null;

    // A let-bound successor copied onto the reference-counted heap where it is passed
    // (`let q = given (k) -> h(n + k) in .. drive(..)(q)(i - 1)`, EmitStageClosureResultCopy): the copy
    // tests the closure for presence before its representation test, and the back edge stores the
    // copy, read back from the copy's slot, into the parameter. The comparison yields a scalar, and
    // the copy's normalizer owns every capture as the back edge's own copy would
    // (GRC_NO_STAGECOPIEDLETSUCCESSOR).
    private static bool StageCopiedLetSuccessorRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_STAGECOPIEDLETSUCCESSOR") is null;

    private bool IsStageCopiedSuccessorArgument(HashSet<int> closureTemps, int argTemp)
        => StageCopiedLetSuccessorRuleEnabled
            && closureTemps.Contains(argTemp)
            && DefinitionOf(argTemp) is { } definition
            && _stageClosureResultCopies.Contains(definition);

    private const int ClosureHeaderFlagsOffset = 16;

    // By the body and the closure's creation temp: the temps the closure was read back into.
    private readonly Dictionary<(List<IrInst> Body, int ClosureTemp), HashSet<int>> _letSuccessorCellClosureAliases = [];

    private bool IsLetBoundSuccessorArenaClosure(int closureTemp, List<IrInst> body, int[] newArgTemps, TcoContext tco)
    {
        if (!LetSuccessorCellClosureRuleEnabled
            || !ReferenceEquals(body, _inst)
            || !IsSingleArenaClosureCreation(closureTemp, out bool returnsRuntimeManaged))
        {
            return false;
        }

        HashSet<int> aliases = LetBoundClosureAliases(closureTemp, tco, out HashSet<int> slots);
        HashSet<int> successorSlots = [];
        for (int index = 0; index < newArgTemps.Length && index < tco.ParamSlots.Count; index++)
        {
            if (aliases.Contains(newArgTemps[index]))
            {
                successorSlots.Add(tco.ParamSlots[index]);
            }
        }

        if (slots.Count == 0
            || successorSlots.Count == 0
            || !LetBoundClosureUsesAreSettled(aliases, slots, successorSlots, returnsRuntimeManaged))
        {
            return false;
        }

        _letSuccessorCellClosureAliases[(body, closureTemp)] = aliases;
        return true;
    }

    private bool IsSingleArenaClosureCreation(int closureTemp, out bool returnsRuntimeManaged)
    {
        returnsRuntimeManaged = false;
        int creations = 0;
        foreach (IrInst instruction in _inst)
        {
            if (!StateMachineTransform.GetDefinedTemps(instruction).Contains(closureTemp))
            {
                continue;
            }

            if (instruction is not IrInst.MakeClosure { RuntimeManaged: false } make)
            {
                return false;
            }

            returnsRuntimeManaged = make.ReturnsRuntimeManaged;
            creations++;
        }

        return creations == 1;
    }

    // The closure's temp, the loads of the local slots it is stored into (a parameter slot is a
    // successor store, not a binding), and their borrows.
    private HashSet<int> LetBoundClosureAliases(int closureTemp, TcoContext tco, out HashSet<int> slots)
    {
        HashSet<int> aliases = [closureTemp];
        HashSet<int> found = [];
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (IrInst instruction in _inst)
            {
                changed |= instruction switch
                {
                    IrInst.StoreLocal store when aliases.Contains(store.Source) && !tco.ParamSlots.Contains(store.Slot) => found.Add(store.Slot),
                    IrInst.LoadLocal load when found.Contains(load.Slot) => aliases.Add(load.Target),
                    IrInst.Borrow borrow when aliases.Contains(borrow.SourceTemp) => aliases.Add(borrow.Target),
                    _ => false,
                };
            }
        }

        slots = found;
        return aliases;
    }

    private bool LetBoundClosureUsesAreSettled(HashSet<int> aliases, HashSet<int> slots, HashSet<int> successorSlots, bool returnsRuntimeManaged)
    {
        for (int index = 0; index < _inst.Count; index++)
        {
            IrInst instruction = _inst[index];
            if (instruction is IrInst.MakeClosure
                || !OnCurrentEdgePath(index)
                || !StateMachineTransform.GetUsedTemps(instruction).Any(aliases.Contains))
            {
                continue;
            }

            bool allowed = instruction switch
            {
                IrInst.StoreLocal store => slots.Contains(store.Slot)
                    || successorSlots.Contains(store.Slot) && !SlotReadAfter(store.Slot, index),
                IrInst.Borrow or IrInst.CleanupResource or IrInst.IsReferenceCounted => true,
                IrInst.RcDup dup => GuardedByCountedCheck(dup),
                IrInst.StoreMemOffset envStore => aliases.Contains(envStore.BasePtr) && !aliases.Contains(envStore.Source),
                IrInst.CallClosure call => returnsRuntimeManaged && aliases.Contains(call.ClosureTemp) && !aliases.Contains(call.ArgTemp),
                IrInst.LoadMemOffset header => LetSuccessorHeaderLoadRuleEnabled && header.OffsetBytes == ClosureHeaderFlagsOffset,
                IrInst.CopyOutClosure copy => copy is { RuntimeManaged: true, Purpose: IrInst.CopyOutPurpose.RcNormalization },
                IrInst.CmpIntNe or IrInst.CmpIntEq => StageCopiedLetSuccessorRuleEnabled,
                _ => false,
            };
            if (!allowed)
            {
                return false;
            }
        }

        return true;
    }

    // The temps the back edge's successor positions may hold the closure in.
    private HashSet<int> SuccessorClosureTemps(int closureTemp, List<IrInst> body)
        => _letSuccessorCellClosureAliases.TryGetValue((body, closureTemp), out HashSet<int>? aliases)
            ? aliases
            : [closureTemp];
}
