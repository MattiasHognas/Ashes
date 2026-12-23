namespace Ashes.Semantics;

/// <summary>
/// A mixed join of a type with a function field that is used where it stands
/// (<c>show(if c then f(i) else app(f))</c>) rather than returned: one arm owns its cell, the other
/// does not, and no normalizer or arena copy exists for the type, so the join is no owned value and
/// its reader releases nothing. The owned arm's cell is kept in an owned slot, as a call's
/// handed-over result is, and released at the function's exit or the loop's back edge
/// (<c>GRC_NO_OWNEDARMOFMIXEDJOIN</c>). The join's value fills the slot, so the names bound to it
/// are the slot's names too.
/// </summary>
public sealed partial class Lowering
{
    private static bool OwnedArmOfMixedJoinEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_OWNEDARMOFMIXEDJOIN") is null;

    private void KeepOwnedArmsOfMixedJoin(int resultTemp, IReadOnlyList<JoinArm> arms, TypeRef resultType)
    {
        if (!OwnedArmOfMixedJoinEnabled || !GeneralRcEnabled || !RequestsClosureHolderResult(resultType))
        {
            return;
        }

        List<JoinArm> reaching = arms.Where(arm => !IsOwnershipNeutralArm(arm)).ToList();
        List<IrInst.StoreLocal> ownedStores = reaching.Select(arm => arm.Store).OfType<IrInst.StoreLocal>().Where(IsOwnedArmReadByJoinOnly).ToList();
        if (ownedStores.Count == 0 || ownedStores.Count == reaching.Count)
        {
            return;
        }

        int armSlot = NewLocal();
        foreach (IrInst.StoreLocal store in ownedStores)
        {
            int index = _inst.FindLastIndex(instruction => ReferenceEquals(instruction, store));
            _inst.Insert(index + 1, new IrInst.StoreLocal(armSlot, store.Source));
            ShiftRecordedInstructionIndices(index, 1);
        }

        int ownedSlot = NewLocal();
        int predecessorSlot = SaveGeneralRcOwnedPredecessor(ownedSlot, RequestsClosureHolderResult(resultType) ? resultType : null);
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreLocal(ownedSlot, zeroTemp));
        int armTemp = NewTemp();
        Emit(new IrInst.LoadLocal(armTemp, armSlot));
        Emit(new IrInst.StoreLocal(armSlot, zeroTemp));
        string notOwnedLabel = NewLabel("mixed_join_arm_not_owned");
        EmitSkipUnlessPresent(armTemp, notOwnedLabel);
        Emit(new IrInst.StoreLocal(ownedSlot, resultTemp));
        Emit(new IrInst.Label(notOwnedLabel));
        HandedOverClosureResults().Temps.Add(resultTemp);
        GeneralRcOwnedSlot owned = RegisterGeneralRcOwnedSlot(ownedSlot, Prune(resultType));
        NoteHandedOverClosureResultSlot(owned);
        NoteKeptClosureHolderResult(owned, resultTemp, resultType);
        RegisterGeneralRcOwnedPredecessor(predecessorSlot, Prune(resultType), owned.Binders, ownedSlot);
    }

    // An arm whose value the function owns and only the join reads; one read elsewhere may already
    // have another owner.
    private bool IsOwnedArmReadByJoinOnly(IrInst.StoreLocal store)
        => EveryJoinedStoreIsAnOwnedCallResult(store.Source, 1)
            && UseCountOfTemp(store.Source) == 1
            && _inst.Exists(instruction => ReferenceEquals(instruction, store));
}
