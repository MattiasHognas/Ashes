namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A match join an owned reference-counted arm shares with an arena arm, when the join could not
    // be normalized onto the reference-counted heap (no normalizer for its type), is an arena value
    // as a whole: nothing owns the reference the owned arm hands over, and a caller reading the
    // function's result as an alias of its arguments never releases it. The owned arm's value is
    // copied into the arena instead, behind the arm's own arena bracket so the copy lives where the
    // arena arm's value lives, and the reference released after its copy
    // (`GRC_NO_OWNEDARMBESIDEARENAJOIN`).
    private static bool OwnedArmBesideArenaJoinEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_OWNEDARMBESIDEARENAJOIN") is null;

    private bool DemoteOwnedArmsBesideArenaJoin(int resultTemp, IReadOnlyList<JoinArm> arms, TypeRef resultType)
    {
        TypeRef pruned = Prune(resultType);
        List<JoinArm> reaching = arms.Where(arm => !IsOwnershipNeutralArm(arm)).ToList();
        if (!OwnedArmBesideArenaJoinEnabled
            || !GeneralRcEnabled
            || reaching.Count < 2
            || reaching.Any(arm => arm.Store is null || BorrowsLoopParameter(arm) || arm.JoinsRuntimeManaged)
            || !reaching.Any(IsOwnedJoinArm)
            || reaching.All(IsReferenceCountedJoinArm)
            || reaching.Any(arm => IsReferenceCountedJoinArm(arm) && !IsOwnedJoinArm(arm))
            || CanArenaReset(pruned)
            || ContainsUnresolvedLayoutType(pruned, [])
            || !IsGeneralRcAdmissible(pruned)
            || !ArenaJoinCopySharesNothing(pruned)
            || reaching.Any(arm => IsOwnedJoinArm(arm) && ArenaJoinDemotionIndex(arm.Store!) < 0))
        {
            return false;
        }

        foreach (JoinArm arm in reaching)
        {
            if (IsOwnedJoinArm(arm))
            {
                DemoteJoinArmAfterBracket(arm.Store!, pruned);
            }
        }

        RecordControlFlowJoinTemp(resultTemp, resultType, runtimeManaged: false);
        return true;
    }

    // A list is copied cell by cell through the synthesized list copier, every head by its own deep
    // copy: complete when the element's copy shares nothing, its own recursion included.
    private bool ArenaJoinCopySharesNothing(TypeRef type)
        => type is TypeRef.TList list && !IsDeepCopyOutSafeType(type)
            ? Prune(list.Element) is not TypeRef.TFun && ArenaCopySharesNothing(list.Element, new HashSet<string>(StringComparer.Ordinal))
            : ArenaCopySharesNothing(type, new HashSet<string>(StringComparer.Ordinal));

    // Where the arena copy of an owned arm's value goes: behind the arm's store and behind every
    // arena restore between the store and the arm's exit, which would reclaim a copy made before it.
    // The releases of the arm's pattern owners may sit between the store and such a restore, and one
    // that walks a list (the matched list's cells and heads) is a loop: the walk of the instructions
    // stops at its first label, in front of the restore. The arm's recorded end is behind both, on
    // every path, a restore guarded by a live handler post included (GRC_NO_OWNEDARMCOPYATARMEND).
    private int ArenaJoinDemotionIndex(IrInst.StoreLocal store)
    {
        int walked = ArenaJoinDemotionIndexByWalk(store);
        if (Environment.GetEnvironmentVariable("GRC_NO_OWNEDARMCOPYATARMEND") is not null
            || !_armEndByStore.TryGetValue(store, out IrInst? end))
        {
            return walked;
        }

        int armEnd = _inst.FindLastIndex(instruction => ReferenceEquals(instruction, end));
        int from = walked >= 0 ? walked : 0;
        return armEnd >= from
            && (walked < 0 || _inst.FindIndex(from, armEnd - from, instruction => instruction is IrInst.RestoreArenaState or IrInst.ReclaimArenaChunks) >= 0)
                ? armEnd
                : walked;
    }

    // A restore reached only through other instructions (a restore guarded by a live handler post, a
    // conditional release) has no position this walk knows to be behind it on every path: -1.
    private int ArenaJoinDemotionIndexByWalk(IrInst.StoreLocal store)
    {
        int index = _inst.FindLastIndex(instruction => ReferenceEquals(instruction, store));
        if (index < 0)
        {
            throw new InvalidOperationException("A control-flow join arm's store is no longer in its function.");
        }

        int insertIndex = index + 1;
        bool straightLine = true;
        HashSet<string> armLabels = new(StringComparer.Ordinal);
        for (int i = index + 1; i < _inst.Count; i++)
        {
            switch (_inst[i])
            {
                case IrInst.RestoreArenaState or IrInst.ReclaimArenaChunks:
                    if (!straightLine)
                    {
                        return -1;
                    }

                    insertIndex = i + 1;
                    break;
                case IrInst.RcDrop or IrInst.LoadLocal or IrInst.Borrow:
                    break;
                case IrInst.Jump or IrInst.Return or IrInst.PanicStr:
                    return insertIndex;
                case IrInst.Label label when !armLabels.Contains(label.Name):
                    return insertIndex;
                case IrInst.JumpIfFalse branch:
                    armLabels.Add(branch.Target);
                    straightLine = false;
                    break;
                default:
                    straightLine = false;
                    break;
            }
        }

        return insertIndex;
    }

    private void DemoteJoinArmAfterBracket(IrInst.StoreLocal store, TypeRef type)
    {
        int insertIndex = ArenaJoinDemotionIndex(store);
        if (insertIndex < 0)
        {
            throw new InvalidOperationException("A control-flow join arm has no position for its arena copy.");
        }

        List<IrInst> function = _inst;
        List<IrInst> buffer = [];
        _inst = buffer;
        try
        {
            int valueTemp = NewTemp();
            Emit(new IrInst.LoadLocal(valueTemp, store.Slot));
            Emit(new IrInst.StoreLocal(store.Slot, EmitArenaJoinCopy(valueTemp, type)));
        }
        finally
        {
            _inst = function;
        }

        _inst.InsertRange(insertIndex, buffer);
        ShiftRecordedInstructionIndices(insertIndex - 1, buffer.Count);
    }

    // The arena copy of the owned value, the reference released behind it.
    private int EmitArenaJoinCopy(int sourceTemp, TypeRef type)
    {
        if (type is not TypeRef.TList list || IsDeepCopyOutSafeType(type))
        {
            return EmitArenaCopyOfReferenceCounted(sourceTemp, type, releasesSource: true);
        }

        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, sourceTemp));
        int referenceCountedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(referenceCountedTemp, sourceTemp));
        string doneLabel = NewLabel("rc_arena_join_demote_done");
        Emit(new IrInst.JumpIfFalse(referenceCountedTemp, doneLabel));
        string listLabel = SynthesizeListDeepCopier(Prune(list.Element));
        int environmentTemp = NewTemp();
        Emit(new IrInst.Alloc(environmentTemp, 8));
        int copierTemp = NewTemp();
        Emit(new IrInst.MakeClosure(copierTemp, listLabel, environmentTemp, 8));
        Emit(new IrInst.StoreMemOffset(environmentTemp, 0, copierTemp));
        int copiedTemp = NewTemp();
        Emit(new IrInst.CallClosure(copiedTemp, copierTemp, sourceTemp));
        MarkDeepCopierArgumentBorrowed(list);
        Emit(new IrInst.StoreLocal(resultSlot, copiedTemp));
        EmitRuntimeManagedChildDrop(sourceTemp, type);
        Emit(new IrInst.Label(doneLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        return resultTemp;
    }
}
