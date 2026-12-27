namespace Ashes.Semantics;

// A join in a function that may run under a pending arena post (`if i > 1 then tx(i) else "k"`,
// `if f(a) > 0 then append(r)(a) else r` in the post itself). Such a function keeps its values in
// the arena the post captures and follows no ownership contract, while a call's result is still
// normalized onto the reference-counted heap: one arm hands the join a reference of its own, the
// other an arena value or one it does not own, and the join as a whole is owned by nobody, so
// whoever reads it copies or retains it again and the call's reference stays behind. The owned
// arm's value is copied into the arena behind the arm's own arena bracket and its reference
// released after the copy, which leaves the join an arena value on every arm
// (GRC_NO_OWNEDARMBESIDEARENAJOINUNDERPOST).
public sealed partial class Lowering
{
    private bool JoinsArenaValuesUnderPendingArenaPost
        => RuleSwitches.OWNEDARMBESIDEARENAJOINUNDERPOST
            && !_inCoroutineBody
            && !_ownedPostsLowering
            && !GeneralRcEnabled
            && AllowsAsyncIndependentRcPlacement
            && (!AllowsOrdinaryRcPlacement || ProgramMayRunUnderLiveHandlerPost);

    private bool DemoteOwnedArmsBesideArenaJoinUnderPendingPost(int resultTemp, IReadOnlyList<JoinArm> arms, TypeRef resultType)
    {
        if (!JoinsArenaValuesUnderPendingArenaPost)
        {
            return false;
        }

        TypeRef pruned = Prune(resultType);
        List<JoinArm> reaching = arms.Where(arm => !IsOwnershipNeutralArm(arm)).ToList();
        if (reaching.Count < 2
            || reaching.Any(arm => arm.Store is null || BorrowsLoopParameter(arm) || arm.JoinsRuntimeManaged)
            || !reaching.Any(HandsJoinOwnedCallResult)
            || reaching.Any(arm => IsReferenceCountedJoinArm(arm) && !HandsJoinOwnedCallResult(arm))
            || reaching.All(HandsJoinOwnedCallResult)
            || CanArenaReset(pruned)
            || ContainsUnresolvedLayoutType(pruned, [])
            || !IsGeneralRcAdmissible(pruned)
            || !ArenaJoinCopySharesNothing(pruned)
            || reaching.Any(arm => HandsJoinOwnedCallResult(arm) && ArenaJoinDemotionIndex(arm.Store!) < 0))
        {
            return false;
        }

        foreach (JoinArm arm in reaching)
        {
            if (HandsJoinOwnedCallResult(arm))
            {
                DemoteJoinArmAfterBracket(arm.Store!, pruned);
            }
        }

        RecordControlFlowJoinTemp(resultTemp, resultType, runtimeManaged: false);
        return true;
    }

    // An arm whose value is a call's result the call's own normalization made owned on every path:
    // the counted result taken over as it is, or the counted copy of an arena one. A value counted
    // on some paths only (a copy made where no post is pending) is not this arm's to release.
    private readonly Dictionary<object, HashSet<int>> _copiedOutOwnedCallResults = NewFunctionTempNotes();

    private bool HandsJoinOwnedCallResult(JoinArm arm)
        => IsOwnedJoinArm(arm)
            && arm.Store is { } store
            && IsRuntimeManagedResultTemp(store.Source)
            && (IsNotedFunctionTemp(_copiedOutOwnedCallResults, store.Source)
                || IsNotedFunctionTemp(_normalizedOwnedCallResults, store.Source)
                || IsNotedFunctionTemp(_deepCopiedOwnedListResults, store.Source));
}
