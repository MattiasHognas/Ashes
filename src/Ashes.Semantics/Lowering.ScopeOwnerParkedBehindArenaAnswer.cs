namespace Ashes.Semantics;

/// <summary>
/// A loop whose next state is the answer of a closure the round made over a let of the round
/// (<c>let s = tx(i) in let q = cl(s) in let recursive inner j a = .. q .. in
/// loop(i + 1)(n)(inner(0)(st))</c>, the closures' type declined for counted data). A counted answer
/// is the function's own and the back edge releases the let's value behind it
/// (Lowering.OwnedClosureBehindItsCountedResult.cs); an answer left in the arena may point into the
/// value, so the back edge kept it, and the next round stored over the let's slot: one value a round
/// was left behind. The let's own end stands behind the back edge's jump, so the back edge pushes
/// the value onto the list beside the loop that a let ending inside the round pushes it onto
/// (Lowering.LoopLetBehindEscapingClosure.cs): released at the return, or handed on with a result
/// that reaches the answer (<c>GRC_NO_SCOPEOWNERPARKEDBEHINDARENAANSWER</c>).
/// </summary>
public sealed partial class Lowering
{
    private void ParkOwnersBehindArenaSuccessors(TcoContext tco, PendingTcoReset info)
    {
        ParkOwnersBehindArenaCallSuccessors(tco, info);
        PlaceScopeOwnerParksBehindArenaAnswer(info);
    }

    // Asked at the self call, where the loop's slots can still be placed: a list for each owner of
    // the round a slot of which holds the closure whose call answers the only such successor.
    private void PlaceScopeOwnerParksBehindArenaAnswer(PendingTcoReset info)
    {
        if (!RuleSwitches.SCOPEOWNERPARKEDBEHINDARENAANSWER
            || info.CoroutineLoop
            || _closureAnswersOwnedWhenCounted.Count == 0)
        {
            return;
        }

        List<IrInst.CallClosure> answers = [.. info.ArgTemps
            .Where(temp => temp >= 0)
            .Select(DefinitionOf)
            .OfType<IrInst.CallClosure>()
            .Where(_closureAnswersOwnedWhenCounted.Contains)];
        if (answers is not [IrInst.CallClosure answer])
        {
            return;
        }

        HashSet<int>? holding = null;
        foreach (OwnershipInfo owned in info.IterationOwnedDrops)
        {
            if (!KeepsLoopLetBehindEscapingClosure(owned)
                || !(holding ??= OwnedSlotsHoldingClosure(answer.ClosureTemp)).Contains(owned.Slot))
            {
                continue;
            }

            TypeRef type = Prune(owned.Type!);
            int keptSlot = NewLocal();
            _generalRcOwnedSlots.Add(new GeneralRcOwnedSlot(
                keptSlot, new TypeRef.TList(type), Loop: null, Branches: [], HandedOwnersOf: answer.Target));
            NoteRoundParkList(keptSlot, type);
            HandLoopLetListOnBehindMixedResult(type);
            info.ScopeOwnerParks[owned] = keptSlot;
        }
    }

    // Whether a list was placed for the owner and no other rule of the back edge releases it for a
    // successor closure that owns its captures.
    private bool ParksScopeOwnerBehindArenaAnswer(PendingTcoReset info, OwnershipInfo owned)
        => info.ScopeOwnerParks.ContainsKey(owned)
            && !(IsRoundValueOwner(info, owned)
                && SuccessorClosuresHoldingPartsOf(info, Prune(owned.Type!), [], successorsNormalized: true) is not null);

    // At the back edge, on the path of an answer left in the arena: the scope's reference goes onto
    // the list placed for it.
    private void EmitScopeOwnerParkBehindArenaAnswer(PendingTcoReset info, OwnershipInfo owned)
    {
        string noneLabel = NewLabel("scope_owner_parked_for_arena_answer_none");
        int valueTemp = NewTemp();
        Emit(new IrInst.LoadLocal(valueTemp, owned.Slot));
        EmitSkipUnlessReferenceCounted(valueTemp, noneLabel);
        EmitParkClosureReference(valueTemp, info.ScopeOwnerParks[owned]);
        Emit(new IrInst.Label(noneLabel));
    }
}
