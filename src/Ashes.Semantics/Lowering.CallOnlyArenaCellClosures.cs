namespace Ashes.Semantics;

// Two more closures over a let-bound arena cell leave the cell's retains releasable at the back edge
// (GRC_NO_CALLONLYCELLCLOSURE):
// - a closure created reference-counted in the loop body: each capture was normalized as the
//   environment was filled (the cell itself into a copy of its own), so the closure never reads the
//   arena cell, as the label's normalizer would have it after a back-edge copy;
// - a closure of the loop body that is only called there (`let probe = given (j) -> nameOf(context)
//   in .. probe(i) ..`), whose results the callee hands over as values of their own: once the
//   iteration reaches its back edge, nothing can call it again.
public sealed partial class Lowering
{
    private static bool CallOnlyCellClosureRuleEnabled
        => RuleSwitches.CALLONLYCELLCLOSURE;

    // Recorded at the tail call, while the loop body is the body being lowered, for that back edge
    // alone: a closure only called when an earlier edge was lowered can be a successor of a later one
    // (GRC_NO_PEREDGESETTLEDCELLCLOSURE keeps one set for every edge).
    private HashSet<(List<IrInst> Body, int ClosureTemp)> _settledCellClosures = [];

    private HashSet<(List<IrInst> Body, int ClosureTemp)> TakeSettledCellClosures()
    {
        HashSet<(List<IrInst> Body, int ClosureTemp)> settled = _settledCellClosures;
        if (RuleSwitches.PEREDGESETTLEDCELLCLOSURE)
        {
            _settledCellClosures = [];
        }

        return settled;
    }

    private bool NoteCellClosureSettledInBody(string label, int closureTemp, List<IrInst> body)
    {
        if (!CallOnlyCellClosureRuleEnabled
            || !ReferenceEquals(body, _inst)
            || !(IsCountedCellClosureOfBody(label, closureTemp) || IsCallOnlyClosureOfBody(label, closureTemp)))
        {
            return false;
        }

        _settledCellClosures.Add((body, closureTemp));
        return true;
    }

    private bool IsCountedCellClosureOfBody(string label, int closureTemp)
    {
        int creations = 0;
        foreach (IrInst instruction in _inst)
        {
            if (!StateMachineTransform.GetDefinedTemps(instruction).Contains(closureTemp))
            {
                continue;
            }

            if (instruction is not IrInst.MakeClosure { RuntimeManaged: true })
            {
                return false;
            }

            creations++;
        }

        return creations == 1 && IsEnvironmentOwnedWhenCopiedLabel(label);
    }

    private bool IsCallOnlyClosureOfBody(string label, int closureTemp)
    {
        int creations = 0;
        bool answersStage = false;
        foreach (IrInst instruction in _inst)
        {
            if (!StateMachineTransform.GetDefinedTemps(instruction).Contains(closureTemp))
            {
                continue;
            }

            if (instruction is not (IrInst.MakeClosure { RuntimeManaged: false } or IrInst.MakeClosureStack))
            {
                return false;
            }

            answersStage = instruction is IrInst.MakeClosure { ReturnsRuntimeManaged: false } or IrInst.MakeClosureStack { ReturnsRuntimeManaged: false };
            creations++;
        }

        if (creations != 1 || (answersStage && !CallOnlyStageRuleEnabled))
        {
            return false;
        }

        HashSet<int> aliases = CallOnlyClosureAliases(closureTemp, out HashSet<int> slots);
        return ClosureAliasUsesAreCalls(label, aliases, slots)
            && (!answersStage || StagesAreCallOnly(label, aliases, 0));
    }

    private static bool CallOnlyStageRuleEnabled
        => RuleSwitches.CALLONLYCELLCLOSURESTAGES;

    // A function of the round with more than one parameter (`let recursive inner j a = .. q .. in
    // loop(i + 1)(n)(inner(0)(st))`) answers a stage at every call but the last, and the stage's
    // environment holds the cell as its own does. Where every stage is only called as well, and the
    // last one's results are handed over as values of their own, the round is as done with the cell
    // (GRC_NO_CALLONLYCELLCLOSURESTAGES).
    //
    // The stage itself is one more closure over the cell, created in the body of the stage before it.
    private bool NoteStageOfCallOnlyClosure(string stageLabel, int stageTemp, List<IrInst> stageBody, List<(string Label, int ClosureTemp, List<IrInst> Body)> closures)
    {
        if (!CallOnlyCellClosureRuleEnabled || !CallOnlyStageRuleEnabled || ReferenceEquals(stageBody, _inst))
        {
            return false;
        }

        foreach ((string label, int closureTemp, List<IrInst> body) in closures)
        {
            if (ReferenceEquals(body, _inst) && IsLaterStageOf(label, stageLabel) && IsCallOnlyClosureOfBody(label, closureTemp))
            {
                _settledCellClosures.Add((stageBody, stageTemp));
                return true;
            }
        }

        return false;
    }

    private bool IsLaterStageOf(string label, string stageLabel)
    {
        string current = label;
        for (int depth = 0; depth < 32 && _functionReturnedClosureLabels.TryGetValue(current, out string? next); depth++)
        {
            if (string.Equals(next, stageLabel, StringComparison.Ordinal))
            {
                return true;
            }

            current = next;
        }

        return false;
    }

    private bool StagesAreCallOnly(string label, HashSet<int> aliases, int depth)
    {
        if (depth >= 32 || !_functionReturnedClosureLabels.TryGetValue(label, out string? stage))
        {
            return false;
        }

        bool last = _bodyRuntimeManagedByLabel.GetValueOrDefault(stage);
        for (int index = 0; index < _inst.Count; index++)
        {
            if (_inst[index] is not IrInst.CallClosure call || !aliases.Contains(call.ClosureTemp) || !OnCurrentEdgePath(index))
            {
                continue;
            }

            HashSet<int> stageAliases = CallOnlyClosureAliases(call.Target, out HashSet<int> slots);
            if (!ClosureAliasUsesAreCalls(stage, stageAliases, slots)
                || (!last && !StagesAreCallOnly(stage, stageAliases, depth + 1)))
            {
                return false;
            }
        }

        return true;
    }

    // The temps holding the closure: its own, the loads of the let slots it is stored into, and their
    // borrows.
    private HashSet<int> CallOnlyClosureAliases(int closureTemp, out HashSet<int> slots)
    {
        HashSet<int> aliases = [closureTemp];
        slots = [];
        bool changed = true;
        while (changed)
        {
            changed = false;
            for (int index = 0; index < _inst.Count; index++)
            {
                IrInst instruction = _inst[index];
                changed |= instruction switch
                {
                    IrInst.StoreLocal store when aliases.Contains(store.Source) && OnCurrentEdgePath(index) => slots.Add(store.Slot),
                    IrInst.LoadLocal load when slots.Contains(load.Slot) => aliases.Add(load.Target),
                    IrInst.Borrow borrow when aliases.Contains(borrow.SourceTemp) => aliases.Add(borrow.Target),
                    _ => false,
                };
            }
        }

        return aliases;
    }

    private bool ClosureAliasUsesAreCalls(string label, HashSet<int> aliases, HashSet<int> slots)
    {
        for (int index = 0; index < _inst.Count; index++)
        {
            IrInst instruction = _inst[index];
            if (!OnCurrentEdgePath(index))
            {
                continue;
            }

            if (instruction is IrInst.StoreLocal store && slots.Contains(store.Slot) && !aliases.Contains(store.Source) && !IsOtherJoinArmValue(store.Source, aliases))
            {
                return false;
            }

            if (instruction is IrInst.MakeClosure or IrInst.MakeClosureStack
                || !StateMachineTransform.GetUsedTemps(instruction).Any(aliases.Contains))
            {
                continue;
            }

            bool allowed = instruction switch
            {
                IrInst.StoreLocal slotStore => _tcoCtx is not { } tco || !tco.ParamSlots.Contains(slotStore.Slot),
                IrInst.Borrow => true,
                IrInst.CleanupResource => true,
                IrInst.IsReferenceCounted => true,
                IrInst.RcDrop drop => IsStageReleaseOfCallOnlyClosure(drop),
                IrInst.RcDup dup => GuardedByCountedCheck(dup),
                IrInst.CopyOutClosure copy => copy is { RuntimeManaged: true, Purpose: IrInst.CopyOutPurpose.RcNormalization }
                    && IsEnvironmentOwnedWhenCopiedLabel(label),
                IrInst.CallClosure call => aliases.Contains(call.ClosureTemp) && !aliases.Contains(call.ArgTemp)
                    || !aliases.Contains(call.ClosureTemp) && _successorCopiedStageCallArguments.Contains((_inst, call.ArgTemp)),
                IrInst.CallKnown known => !aliases.Contains(known.EnvTemp) && _successorCopiedStageCallArguments.Contains((_inst, known.ArgTemp)),
                IrInst.LoadMemOffset load => aliases.Contains(load.BasePtr),
                IrInst.StoreMemOffset envStore => aliases.Contains(envStore.BasePtr) && !aliases.Contains(envStore.Source),
                _ => false,
            };
            if (!allowed)
            {
                return false;
            }
        }

        return true;
    }

    // The release of a stage a curried call applied (`inner(j + 1)(..)`, the stage `inner(j + 1)`):
    // the helper frees a counted stage and leaves an arena one alone, so the stage is called and
    // then gone, and the round is as done with the cell (GRC_NO_CALLONLYSTAGERELEASEUSE).
    private bool IsStageReleaseOfCallOnlyClosure(IrInst.RcDrop drop)
        => RuleSwitches.CALLONLYSTAGERELEASEUSE
            && drop.StructuralDropperLabel is { } releaser
            && (string.Equals(releaser, _stageClosureReleaserLabel, StringComparison.Ordinal)
                || string.Equals(releaser, _owningStageClosureReleaserLabel, StringComparison.Ordinal));

    // Another arm of a join the closure is stored into (`let g = if .. then emit("p")(fresh(i)) else
    // given (k) -> nameOf(context) ..`): the arm's value is a call or closure built from none of the
    // closure's temps, so it is not the closure and holds nothing of it; the loads of the join slot
    // stay aliases, and each of their uses is still checked (GRC_NO_JOINEDCALLONLYCELLCLOSURE).
    private bool IsOtherJoinArmValue(int source, HashSet<int> aliases)
        => RuleSwitches.JOINEDCALLONLYCELLCLOSURE
            && DefinitionOf(source) is { } definition
            && definition is IrInst.CallKnown or IrInst.CallClosure or IrInst.MakeClosure { RuntimeManaged: true }
            && !StateMachineTransform.GetUsedTemps(definition).Any(aliases.Contains);

    // A retain of the arena closure runs only on the branch of a representation test of the same
    // temp that found it reference-counted, which the arena closure never takes.
    private bool GuardedByCountedCheck(IrInst.RcDup dup)
    {
        int dupIndex = _inst.IndexOf(dup);
        for (int index = dupIndex - 1; index >= 0 && index >= dupIndex - 4; index--)
        {
            if (_inst[index] is IrInst.JumpIfFalse jump
                && DefinitionOf(jump.CondTemp) is IrInst.IsReferenceCounted test
                && test.SourceTemp == dup.SourceTemp)
            {
                return true;
            }

            if (_inst[index] is IrInst.Label or IrInst.Jump)
            {
                return false;
            }
        }

        return false;
    }
}
