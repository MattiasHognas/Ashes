namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool ScalarTupleArenaJoinEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_SCALARTUPLEARENAJOIN") is null;

    // A tuple of scalars only holds no heap part and is placed in the arena like any scalar value.
    private bool IsScalarOnlyTuple(TypeRef pruned)
        => pruned is TypeRef.TTuple tuple
            && tuple.Elements.All(element => CanArenaReset(Prune(element)) && !IsGeneralRcValueType(element));

    /// <summary>
    /// A join of a tuple of scalars that mixes an owned reference-counted arm (a function's fresh
    /// tuple result) with an arena arm: its readers take a tuple of scalars as an arena value and
    /// release nothing, so the reference-counted cell would never be released. After the join, in
    /// the window the join's value lives in, a reference-counted value is copied into the arena and
    /// released when its arm owned it (a flag each arm's store sets). The copy is made after the join
    /// rather than in the arm, whose own window may already be rewound by then. Returns the arena
    /// value, or the join's value as it is when the join is left alone.
    /// </summary>
    private int DemoteScalarTupleJoin(int resultTemp, IReadOnlyList<JoinArm>? arms, TypeRef resultType)
    {
        TypeRef pruned = Prune(resultType);
        if (!ScalarTupleArenaJoinEnabled
            || !GeneralRcEnabled
            || arms is null
            || !IsScalarOnlyTuple(pruned)
            || IsNormalizedJoinTemp(resultTemp))
        {
            return resultTemp;
        }

        List<JoinArm> reaching = arms.Where(arm => !IsOwnershipNeutralArm(arm)).ToList();
        if (reaching.Count < 2
            || arms.Any(arm => arm.Store is null && Prune(arm.Type) is not TypeRef.TNever)
            || !reaching.Any(IsOwnedJoinArm)
            || reaching.Any(arm => arm.JoinsRuntimeManaged)
            || reaching.All(IsReferenceCountedJoinArm))
        {
            return resultTemp;
        }

        int ownedFlagSlot = NewLocal();
        foreach (JoinArm arm in arms)
        {
            if (arm.Store is { } store)
            {
                bool owned = !IsOwnershipNeutralArm(arm) && IsOwnedJoinArm(arm);
                ReplaceJoinArmStore(store, source => SetJoinArmOwnedFlag(source, ownedFlagSlot, owned), runtimeManaged: false);
            }
        }

        return EmitArenaCopyOfReferenceCounted(resultTemp, pruned, releasesSource: false, ownedFlagSlot);
    }

    private int SetJoinArmOwnedFlag(int sourceTemp, int ownedFlagSlot, bool owned)
    {
        int flagTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(flagTemp, owned ? 1 : 0));
        Emit(new IrInst.StoreLocal(ownedFlagSlot, flagTemp));
        return sourceTemp;
    }
}
