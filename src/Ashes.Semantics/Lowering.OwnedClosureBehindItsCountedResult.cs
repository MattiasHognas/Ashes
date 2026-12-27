namespace Ashes.Semantics;

/// <summary>
/// A loop whose next state is the closure answered by a closure the round owns in a slot, bound
/// by a pattern (<c>match [deep(2)] with | f :: _ -> loop(i + 1)(n)(f(1))</c>, the same out of an
/// Option or a tuple). The successor names the owned closure, so the back edge kept the slot for
/// it, and the next round stored over the slot: the applied closure and all it reached were left
/// behind each round. The answer of such a call is the function's own whenever it is counted
/// (<c>GRC_NO_CLOSURERESULTOFOWNEDCLOSURE</c>), and a counted closure holds a reference to all it
/// reaches, so the applied closure is released at the back edge when every successor that could
/// hold a part of it is such an answer and is counted at run time. An answer left in the arena
/// may point into the applied closure, and the slot is kept as before
/// (<c>GRC_NO_OWNEDCLOSUREBEHINDITSCOUNTEDRESULT</c>).
/// </summary>
public sealed partial class Lowering
{
    // The calls whose closure answer is the function's own on both paths when it is counted.
    private readonly HashSet<IrInst> _closureAnswersOwnedWhenCounted = new(ReferenceEqualityComparer.Instance);

    private void NoteClosureAnswerOwnedWhenCounted(int resultTemp)
    {
        if (DefinitionOf(resultTemp) is IrInst definition)
        {
            _closureAnswersOwnedWhenCounted.Add(definition);
        }
    }

    // The successors that are such answers, when every other successor owns its parts or cannot
    // hold any; null otherwise.
    private List<int>? SuccessorAnswersOwnedWhenCounted(PendingTcoReset info, bool[] parameterParts, bool successorsNormalized)
    {
        if (!RuleSwitches.OWNEDCLOSUREBEHINDITSCOUNTEDRESULT)
        {
            return null;
        }

        List<int> answers = [];
        for (int index = 0; index < info.ArgTypes.Length; index++)
        {
            if (SuccessorOwnsItsParts(info, index, parameterParts, successorsNormalized))
            {
                continue;
            }

            if (info.ArgTemps[index] < 0
                || DefinitionOf(info.ArgTemps[index]) is not IrInst.CallClosure call
                || !_closureAnswersOwnedWhenCounted.Contains(call))
            {
                return null;
            }

            answers.Add(info.ArgTemps[index]);
        }

        return answers.Count > 0 ? answers : null;
    }

    // The same for a counted cell the round's scope owns and the applied closure is a field of
    // (`match (deep(2), i) with | (f, _) -> loop(i + 1)(n)(f(1))`): the cell's release stood at
    // the end of the arm, behind the back edge's jump, and the back edge kept the cell for the
    // successor.
    private void EmitScopeOwnerDropBehindCountedAnswers(PendingTcoReset info, OwnershipInfo owned)
    {
        bool[] parameterParts = _generalRcBackEdgeParameterParts.GetValueOrDefault(_generalRcBackEdgeId, []);
        if (!OwnedTupleFieldClosureEnabled
            || _closureAnswersOwnedWhenCounted.Count == 0
            || SuccessorAnswersOwnedWhenCounted(info, parameterParts, successorsNormalized: false) is not List<int> answers
            || !answers.Exists(answer => DefinitionOf(answer) is IrInst.CallClosure call && OwnedSlotsHoldingClosure(call.ClosureTemp).Contains(owned.Slot)))
        {
            return;
        }

        string keptLabel = NewLabel("scope_owner_kept_for_arena_answer");
        foreach (int answer in answers)
        {
            EmitSkipUnlessReferenceCounted(answer, keptLabel);
        }

        EmitIterationOwnedDropBesideKeepingBackEdge(info, owned);
        if (!ParksScopeOwnerBehindArenaAnswer(info, owned))
        {
            Emit(new IrInst.Label(keptLabel));
            return;
        }

        string doneLabel = NewLabel("scope_owner_behind_answer_done");
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(keptLabel));
        EmitScopeOwnerParkBehindArenaAnswer(info, owned);
        Emit(new IrInst.Label(doneLabel));
    }

    private void EmitStoreZero(int slot)
    {
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreLocal(slot, zeroTemp));
    }

    // Releases the slot when it was stored on this round, holds a closure one of the answers'
    // calls applied, and every answer is counted.
    private void EmitOwnedClosureDropBehindCountedAnswers(PendingTcoReset info, GeneralRcOwnedSlot owned, bool[] parameterParts, bool successorsNormalized)
    {
        if (_closureAnswersOwnedWhenCounted.Count == 0
            || SuccessorAnswersOwnedWhenCounted(info, parameterParts, successorsNormalized) is not List<int> answers
            || !answers.Exists(answer => DefinitionOf(answer) is IrInst.CallClosure call && OwnedSlotsHoldingClosure(call.ClosureTemp).Contains(owned.Slot)))
        {
            return;
        }

        string keptLabel = NewLabel("owned_closure_kept_for_arena_answer");
        int freshTemp = NewTemp();
        Emit(new IrInst.LoadLocal(freshTemp, owned.FreshSlot));
        Emit(new IrInst.JumpIfFalse(freshTemp, keptLabel));
        foreach (int answer in answers)
        {
            EmitSkipUnlessReferenceCounted(answer, keptLabel);
        }

        EmitGeneralRcOwnedSlotDrops([owned]);
        Emit(new IrInst.Label(keptLabel));
    }
}
