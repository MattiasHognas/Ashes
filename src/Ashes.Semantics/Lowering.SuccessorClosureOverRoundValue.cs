namespace Ashes.Semantics;

/// <summary>
/// A successor of a loop's arena-kept closure parameter that is an arena closure over a part of a
/// value the round owns (<c>match mks(i) with | x :: _ -> loop(i + 1)(n)(wrap(x))</c>, where
/// <c>wrap</c> answers <c>given (u) -> f(Unit) + "!"</c> over the head of <c>x</c>, or the closure
/// written in place over a head matched out of the value). The closure borrows the value, so the
/// back edge kept it for the closure and the next round stored over its slot: the value was left
/// behind each round. The closure is copied onto the counted heap as one over a replaced parameter
/// is (Lowering.SuccessorClosureBesideReplacedParameter.cs), and the round's reference to the value
/// is released at the back edge when every successor that could hold a part of it is such a
/// position and owns, at run time, what it captured. A closure whose header does not say that a
/// copy owns its environment is handed on as it is, and the value is kept as before
/// (<c>GRC_NO_SUCCESSORCLOSUREOVERROUNDVALUE</c>).
/// </summary>
public sealed partial class Lowering
{
    private static bool SuccessorClosureOverRoundValueEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORCLOSUREOVERROUNDVALUE") is null;

    // Whether the successor may point into a value this round owns, in an owned slot or as a scope's
    // owner. An answer that is the function's own when it is counted keeps the rule it has
    // (Lowering.OwnedClosureBehindItsCountedResult.cs).
    private bool SuccessorReachesRoundValue(PendingTcoReset info, int successorTemp, HashSet<int> reached)
        => SuccessorClosureOverRoundValueEnabled
            && !(DefinitionOf(successorTemp) is IrInst definition && _closureAnswersOwnedWhenCounted.Contains(definition))
            && (_generalRcBackEdgeSlots.GetValueOrDefault(_generalRcBackEdgeId, [])
                    .Exists(owned => IsRoundValueSlot(owned) && reached.Contains(owned.Slot))
                || info.IterationOwnedDrops.Concat(info.OwnersKeptForSuccessorClosures).Any(owned => IsRoundValueOwner(info, owned) && reached.Contains(owned.Slot)));

    private static bool IsRoundValueSlot(GeneralRcOwnedSlot owned)
        => owned is { Predecessor: false, FreshSlot: >= 0, PartDuplicate: false, KeptOf: < 0, HandedOwnersOf: < 0, UnstartedTask: false };

    // Not an owner a parameter's slot may take at the back edge (Lowering.KeptOwnerSlotMove.cs).
    private bool IsRoundValueOwner(PendingTcoReset info, OwnershipInfo owned)
        => IsPlainRuntimeManagedData(owned)
            && owned.Type is not null
            && !(info.Tco.KeptOwnerSlots.Length > 0 && IsKeptOwnerSlotDroppable(owned));

    private void EmitOwnedSlotDropBehindSuccessorClosures(PendingTcoReset info, GeneralRcOwnedSlot owned, bool[] parameterParts, bool successorsNormalized)
    {
        EmitOwnedClosureDropBehindCountedAnswers(info, owned, parameterParts, successorsNormalized);
        if (!IsRoundValueSlot(owned)
            || SuccessorClosuresHoldingPartsOf(info, owned.Type, parameterParts, successorsNormalized) is not List<int> closures)
        {
            return;
        }

        string keptLabel = NewLabel("round_value_kept_for_arena_closure");
        int freshTemp = NewTemp();
        Emit(new IrInst.LoadLocal(freshTemp, owned.FreshSlot));
        Emit(new IrInst.JumpIfFalse(freshTemp, keptLabel));
        EmitJumpUnlessClosuresOwnTheirCaptures(closures, keptLabel);
        EmitGeneralRcOwnedSlotDrops([owned]);
        Emit(new IrInst.Label(keptLabel));
    }

    // The same for a value a scope of the round owns, which the back edge keeps.
    private void EmitScopeOwnerDropBehindSuccessorClosures(PendingTcoReset info, OwnershipInfo owned, bool successorsNormalized)
    {
        if (!IsRoundValueOwner(info, owned)
            || SuccessorClosuresHoldingPartsOf(info, Prune(owned.Type!), [], successorsNormalized) is not List<int> closures)
        {
            return;
        }

        string keptLabel = NewLabel("round_owner_kept_for_arena_closure");
        EmitJumpUnlessClosuresOwnTheirCaptures(closures, keptLabel);
        EmitIterationOwnedDropBesideKeepingBackEdge(info, owned);
        Emit(new IrInst.Label(keptLabel));
    }

    // The owners the self call took out of the back edge's releases because a closure literal it
    // hands on captures them (Lowering.ArenaSuccessorClosureCaptures.cs).
    private void EmitCapturedOwnerDropsBehindSuccessorClosures(PendingTcoReset info, bool successorsNormalized)
    {
        foreach (OwnershipInfo owned in info.OwnersKeptForSuccessorClosures)
        {
            EmitScopeOwnerDropBehindSuccessorClosures(info, owned, successorsNormalized);
        }
    }

    // The successors that could hold a part of a value of the type and do not own it by their
    // placement, when each is a closure position whose successor was copied where a copy owns what
    // it captured; null otherwise.
    private List<int>? SuccessorClosuresHoldingPartsOf(PendingTcoReset info, TypeRef ownedType, bool[] parameterParts, bool successorsNormalized)
    {
        if (!SuccessorClosureOverRoundValueEnabled)
        {
            return null;
        }

        List<int> closures = [];
        for (int index = 0; index < info.ArgTypes.Length; index++)
        {
            if (SuccessorOwnsItsParts(info, index, parameterParts, successorsNormalized)
                || !ResultTypeMayHoldPartOf(Prune(info.ArgTypes[index]), ownedType))
            {
                continue;
            }

            if (!_successorClosuresOverReplacedParameters.ContainsKey(info.ArgTemps[index]))
            {
                return null;
            }

            closures.Add(info.ArgTemps[index]);
        }

        return closures.Count > 0 ? closures : null;
    }

    // A closure without captures holds nothing; one with captures owns them when it is counted and
    // has a dropper for its environment.
    private void EmitJumpUnlessClosuresOwnTheirCaptures(List<int> closures, string borrowsLabel)
    {
        foreach (int closureTemp in closures)
        {
            string ownsLabel = NewLabel("closure_owns_its_captures");
            EmitSkipUnlessPresent(closureTemp, ownsLabel);
            int packedTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(packedTemp, closureTemp, 16));
            int maskTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(maskTemp, ClosureEnvironmentSizeMask));
            int sizeTemp = NewTemp();
            Emit(new IrInst.AndInt(sizeTemp, packedTemp, maskTemp));
            EmitSkipUnlessPresent(sizeTemp, ownsLabel);
            EmitSkipUnlessReferenceCounted(closureTemp, borrowsLabel);
            int dropperTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(dropperTemp, closureTemp, 24));
            EmitSkipUnlessPresent(dropperTemp, borrowsLabel);
            Emit(new IrInst.Label(ownsLabel));
        }
    }
}
