namespace Ashes.Semantics;

/// <summary>
/// A counted arm of a loop successor's join, for a parameter still in the arena when the join is
/// lowered, is copied into the arena (DemoteArenaSuccessorJoinArms). A type without a complete arena
/// copy (a constructor with a function field) is not copied: the join holds the counted value itself
/// with a reference of its own, and nothing released it. Where the parameter then goes onto the
/// counted heap (a mutually recursive group places its parameters at the first back edge) the edge
/// takes a second reference for the parameter: one value a round
/// (<c>match mk(i) with | Ls(js, _) -> Ls(js, g) | o -> o</c>). The join's reference sits in an owned
/// slot of the round, as an applied closure does: each back edge releases it where no successor left
/// in the arena reaches the join, and moves it onto a list released at the function's return where
/// one does (<c>GRC_NO_DEMOTEDARMKEPTFORROUND</c>).
/// </summary>
public sealed partial class Lowering
{
    private void DemoteCountedJoinArm(JoinArm arm, TypeRef type)
    {
        bool owned = IsOwnedJoinArm(arm);
        List<GeneralRcOwnedSlot> kept = [];
        MoveJoinArmStoreBehindArmRestores(arm.Store!);
        ReplaceJoinArmStore(
            arm.Store!,
            source =>
            {
                int copyTemp = EmitArenaCopyOfReferenceCounted(source, type, releasesSource: owned);
                kept = KeepDemotedArmForTheRound(copyTemp, type);
                return NoteDemotedCountedJoinArm(copyTemp, owned);
            },
            runtimeManaged: false);
        _generalRcOwnedSlots.AddRange(kept);
    }

    // The arm's store is emitted into a buffer, whose owned slots are the function's.
    private List<GeneralRcOwnedSlot> KeepDemotedArmForTheRound(int copyTemp, TypeRef type)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_DEMOTEDARMKEPTFORROUND") is not null
            || Environment.GetEnvironmentVariable("GRC_NO_ARENACOPYCOMPLETENESS") is not null
            || _inCoroutineBody
            || copyTemp != _wholeArenaCopyOfCounted
            || EmitDeepCopyIsComplete(type)
            || _inst is not [.., IrInst.LoadLocal kept]
            || kept.Target != copyTemp)
        {
            return [];
        }

        KeepAppliedClosureForTheIteration(kept.Slot, type, copyTemp);
        List<GeneralRcOwnedSlot> slots = [.. _generalRcOwnedSlots];
        _generalRcOwnedSlots.Clear();
        return slots;
    }
}
