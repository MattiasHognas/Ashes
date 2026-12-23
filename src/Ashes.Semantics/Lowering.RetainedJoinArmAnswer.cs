namespace Ashes.Semantics;

/// <summary>
/// A function returning a join one arm of which retained a let's counted closure for it
/// (<c>let h = wrap(g)("w") in let k = single(xs) in if c then h else k</c>, <c>k</c> retained in
/// its arm and released with its let): on that arm the result is a reference the function owns,
/// on the other a closure it copies. A caller naming the function reads from its closure that the
/// result is counted and releases it; one that cannot name it asks, and only the copy answered, so
/// the retained arm's closure was held by no one. The arm records the reference it retained, and
/// the return answers a caller that asked when the result is that reference
/// (<c>GRC_NO_RETAINEDJOINARMANSWER</c>). Not in a loop, where an earlier iteration's record
/// would be read.
/// </summary>
public sealed partial class Lowering
{
    private static bool RetainedJoinArmAnswerEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_RETAINEDJOINARMANSWER") is null;

    private void AnswerCallerWithRetainedJoinArm(int resultTemp, bool answersCaller)
    {
        if (!answersCaller
            || !RetainedJoinArmAnswerEnabled
            || !GeneralRcEnabled
            || _tcoCtx is not null
            || _inCoroutineBody
            || RetainedJoinArmStores(resultTemp, 0) is not { Count: > 0 } retained)
        {
            return;
        }

        int armSlot = NewLocal();
        foreach (IrInst.StoreLocal store in retained)
        {
            int index = _inst.FindLastIndex(instruction => ReferenceEquals(instruction, store));
            _inst.Insert(index + 1, new IrInst.StoreLocal(armSlot, store.Source));
            ShiftRecordedInstructionIndices(index, 1);
        }

        string skipLabel = NewLabel("retained_join_arm_not_returned");
        int armTemp = NewTemp();
        Emit(new IrInst.LoadLocal(armTemp, armSlot));
        EmitSkipUnlessPresent(armTemp, skipLabel);
        int sameTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(sameTemp, armTemp, resultTemp));
        Emit(new IrInst.JumpIfFalse(sameTemp, skipLabel));
        AnswerCallerWithClosureCopy();
        Emit(new IrInst.Label(skipLabel));
    }

    // The join's stores of a reference an arm retained for it and no owned slot holds, when the
    // join has other arms too; the join is read through slots stored once.
    private List<IrInst.StoreLocal>? RetainedJoinArmStores(int temp, int depth)
    {
        if (DefinitionOf(temp) is not IrInst.LoadLocal { Slot: int slot } || depth > 6)
        {
            return null;
        }

        List<IrInst.StoreLocal> stores = [.. _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == slot)];
        if (stores.Count == 1)
        {
            return RetainedJoinArmStores(stores[0].Source, depth + 1);
        }

        List<IrInst.StoreLocal> retained = [.. stores.Where(store =>
            DefinitionOf(store.Source) is IrInst.RcDup { RuntimeManaged: true } && !StoredIntoOwnedSlot(store.Source))];
        return retained.Count < stores.Count ? retained : null;
    }
}
