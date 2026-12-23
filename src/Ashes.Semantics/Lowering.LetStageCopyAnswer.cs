namespace Ashes.Semantics;

/// <summary>
/// A function whose result is the counted copy a <c>let</c> made of a stage's closure ahead of its
/// owner's release (<c>let g = single(src) in let h = wrap(g)("w") in h</c>: the copy is made where
/// the scope of <c>g</c> ends, not at the function's return). A caller naming the function reads
/// from its closure that the result is counted and releases it. One that cannot name it
/// (<c>use(make)</c>) asks, and got no answer, since only a copy made at the return answered: the
/// copy was held by no one. The let records that it made the copy, and the return answers a caller
/// that asked when it did (<c>GRC_NO_LETSTAGECOPYANSWER</c>). A closure that was counted already
/// is left unreported, as at the return: something else may hold it.
/// </summary>
public sealed partial class Lowering
{
    private static bool LetStageCopyAnswerEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_LETSTAGECOPYANSWER") is null;

    // By the read a let's copy yields, the local that is set when the copy was made.
    private readonly Dictionary<IrInst, int> _letStageCopyMadeFlags = new(ReferenceEqualityComparer.Instance);

    private int BeginLetStageCopyMadeFlag(int zeroTemp)
    {
        if (!LetStageCopyAnswerEnabled || !GeneralRcEnabled || _inCoroutineBody)
        {
            return -1;
        }

        int slot = NewLocal();
        Emit(new IrInst.StoreLocal(slot, zeroTemp));
        return slot;
    }

    private void MarkLetStageCopyMade(int slot)
    {
        if (slot < 0)
        {
            return;
        }

        int oneTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(oneTemp, 1));
        Emit(new IrInst.StoreLocal(slot, oneTemp));
    }

    private void NoteLetStageCopyMadeFlag(IrInst read, int slot)
    {
        if (slot >= 0)
        {
            _letStageCopyMadeFlags[read] = slot;
        }
    }

    // The flag of the copy the temp reads, through slots stored once: the let ran on every path
    // that yields the value, so the flag is set or cleared.
    private int LetStageCopyMadeFlagOf(int temp, int depth)
    {
        IrInst? definition = DefinitionOf(temp);
        if (definition is null || depth > 6)
        {
            return -1;
        }

        if (_letStageCopyMadeFlags.TryGetValue(definition, out int flag))
        {
            return flag;
        }

        if (definition is not IrInst.LoadLocal { Slot: int slot })
        {
            return -1;
        }

        List<IrInst.StoreLocal> stores = [.. _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == slot)];
        return stores.Count == 1 ? LetStageCopyMadeFlagOf(stores[0].Source, depth + 1) : -1;
    }

    private void AnswerCallerWithLetStageCopy(int resultTemp, TypeRef resultType, bool inLoop)
    {
        if (inLoop
            || _inCoroutineBody
            || !TupleResultPartsEnabled
            || !WholeResultHandOverEnabled
            || Prune(resultType) is not TypeRef.TFun
            || LetStageCopyMadeFlagOf(resultTemp, 0) is not (>= 0 and int flagSlot))
        {
            return;
        }

        string skipLabel = NewLabel("let_stage_copy_not_answered");
        EmitJumpUnlessTuplePartsRequested(skipLabel);
        int flagTemp = NewTemp();
        Emit(new IrInst.LoadLocal(flagTemp, flagSlot));
        Emit(new IrInst.JumpIfFalse(flagTemp, skipLabel));
        EmitSkipUnlessReferenceCounted(resultTemp, skipLabel);
        EmitResultHandOverMask(WholeResultHandedOverBit);
        Emit(new IrInst.Label(skipLabel));
    }
}
