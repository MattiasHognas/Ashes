namespace Ashes.Semantics;

// A constrained curried function applied at concrete types runs a copy lowered at those types. When
// its body reads a counted value of an outer let (a top-level list, say), the copy's stage is a
// counted closure whose environment retains that value; the call applied the stage and dropped it,
// so every call kept the stage, its environment and the whole value it read. The call releases such
// a stage behind the result when the result holds nothing of it: a scalar, a string in the arena, or
// a value taken over with references of its own. Only a stage of a known label whose environment
// retained every outer value it reads: its dropper then gives back this call's references alone
// (GRC_NO_OPERATORCOPYSTAGERELEASE).
public sealed partial class Lowering
{
    // The copy's closure applied to its arguments, the closures returned before the last collected.
    private int ApplyOperatorCopyArguments(string label, List<int> argumentTemps, bool requestsArenaResult, List<int> stageTemps)
    {
        int applied = LowerTraitOperatorSpecializationClosure(label);
        for (int i = 0; i < argumentTemps.Count; i++)
        {
            bool last = i == argumentTemps.Count - 1;
            int next = NewTemp();
            EmitClosureCall(next, applied, argumentTemps[i], borrowsArgument: false, requestsArenaResult: requestsArenaResult && last);
            applied = next;
            if (!last)
            {
                stageTemps.Add(next);
            }
        }

        return applied;
    }

    private void ReleaseOperatorCopyStages(string label, List<int> stageTemps, int resultTemp, TypeRef resultType, bool takesOwnedResult, bool arenaStringResult)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_OPERATORCOPYSTAGERELEASE") is not null
            || !GeneralRcEnabled
            || _inCoroutineBody
            || !(takesOwnedResult || arenaStringResult || CanArenaReset(resultType)))
        {
            return;
        }

        List<int> released = [];
        string current = label;
        foreach (int stageTemp in stageTemps)
        {
            if (!TryGetStageReturnedClosureLabel(current, out string returned))
            {
                break;
            }

            if (StageOwnsRetainedOuterCaptures(returned))
            {
                released.Add(stageTemp);
            }

            current = returned;
        }

        if (released.Count == 0)
        {
            return;
        }

        // A string still counted after its arena request may be one a stage holds: it keeps them.
        string keptLabel = NewLabel("operator_copy_stages_kept");
        if (arenaStringResult)
        {
            int countedTemp = NewTemp();
            Emit(new IrInst.IsReferenceCounted(countedTemp, resultTemp));
            int zeroTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(zeroTemp, 0));
            int arenaTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(arenaTemp, countedTemp, zeroTemp));
            Emit(new IrInst.JumpIfFalse(arenaTemp, keptLabel));
        }

        string releaser = SynthesizeStageClosureReleaser(keepsDropper: true);
        foreach (int stageTemp in released)
        {
            Emit(new IrInst.RcDrop(stageTemp, "Function", RuntimeManaged: true, StructuralDropperLabel: releaser));
        }

        Emit(new IrInst.Label(keptLabel));
    }
}
