namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool ArgumentBehindArenaResultRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_ARGUMENTBEHINDARENARESULT") is null;

    // The result of the call being finished, as its last application produced it. A call is finished
    // after every one of its arguments is lowered and lowers none itself, so no other call's result
    // is ever read here.
    private int _finishingCallResultTemp = -1;

    // A consumed argument of a call whose result can hold a value of a non-regular type: that
    // result is the callee's arena value, which the caller does not copy, and it can point into
    // the argument itself (an arena accumulator holding the tails of the list the callee walked).
    // Releasing the argument after the call, even its cells alone, would free what the result
    // reads. The argument is kept like the owners a callee hands over for such a result: until this
    // function returns, released there unless its own result reaches the call's, in which case it
    // is handed on with them. It is pushed onto a list of the slot's own, so a loop keeps each
    // iteration's argument. An argument the callee's result is proven not to reach is not asked
    // about here: it is released whole after the call. True when the argument was kept.
    private bool KeepsArgumentBehindUncopiedArenaResult(int temp, TypeRef valueType, TypeRef? resultType)
    {
        if (!ArgumentBehindArenaResultRuleEnabled
            || !GeneralRcEnabled
            || _inCoroutineBody
            || resultType is null
            || _finishingCallResultTemp < 0
            || !ReachesNonRegularType(resultType)
            || ContainsUnresolvedLayoutType(valueType, [])
            || !IsGeneralRcValueType(valueType) && valueType is not TypeRef.TList
            || !CallResultMayContainArgumentType(resultType, valueType, new HashSet<string>(StringComparer.Ordinal)))
        {
            return false;
        }

        if (!TryKeepArgumentUntilNextCall(temp, valueType))
        {
            KeepOwnerBehindArenaValue(temp, valueType, _finishingCallResultTemp);
        }

        return true;
    }

    private static bool HandedArgumentBehindArenaResultRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_HANDEDARGUMENTBEHINDARENARESULT") is null;

    // The same for an argument handed over under the callee's adoption flag, because nothing is
    // known of what the callee's result keeps (`bump(f)(range(50)([]))(state)`, where `f` decides
    // whether the list is in the result). A callee that adopted the reference consumed it; any other
    // one left it here. A plain owned slot keeps one such argument: in a loop, whose state holds
    // the arena result, no back edge can release it and the next iteration's would overwrite it.
    private bool KeepsHandedOverArgumentBehindUncopiedArenaResult(int temp, TypeRef valueType, int adoptionFlagTemp, TypeRef resultType)
    {
        if (!HandedArgumentBehindArenaResultRuleEnabled
            || !GeneralRcEnabled
            || _inCoroutineBody
            || _finishingCallResultTemp < 0
            || !ReachesNonRegularType(resultType)
            || ReachesNonRegularType(valueType))
        {
            return false;
        }

        int leftSlot = NewLocal();
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreLocal(leftSlot, zeroTemp));
        string leftLabel = NewLabel("handed_argument_left");
        string doneLabel = NewLabel("handed_argument_done");
        Emit(new IrInst.JumpIfFalse(adoptionFlagTemp, leftLabel));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(leftLabel));
        Emit(new IrInst.StoreLocal(leftSlot, temp));
        Emit(new IrInst.Label(doneLabel));
        int leftTemp = NewTemp();
        Emit(new IrInst.LoadLocal(leftTemp, leftSlot));
        KeepOwnerBehindArenaValue(leftTemp, valueType, _finishingCallResultTemp);
        return true;
    }
}
