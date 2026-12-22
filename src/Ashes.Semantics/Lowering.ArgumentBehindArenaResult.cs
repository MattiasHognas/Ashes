namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool ArgumentBehindArenaResultRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_ARGUMENTBEHINDARENARESULT") is null;

    // The list of arguments kept behind a call's arena result, whatever its element type.
    private static bool IsKeptArgumentList(GeneralRcOwnedSlot owned)
        => ArgumentBehindArenaResultRuleEnabled && owned is { HandedOwnersOf: >= 0, Type: TypeRef.TList };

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

        string doneLabel = NewLabel("argument_behind_arena_result_none");
        EmitSkipUnlessReferenceCounted(temp, doneLabel);
        int keptSlot = NewLocal();
        TypeRef keptType = new TypeRef.TList(valueType);
        int previousTemp = NewTemp();
        Emit(new IrInst.LoadLocal(previousTemp, keptSlot));
        int keptTemp = NewTemp();
        Emit(new IrInst.Alloc(keptTemp, 16, RuntimeManaged: true));
        Emit(new IrInst.StoreMemOffset(keptTemp, 0, temp));
        Emit(new IrInst.StoreMemOffset(keptTemp, 8, previousTemp));
        Emit(new IrInst.StoreLocal(keptSlot, keptTemp));
        Emit(new IrInst.Label(doneLabel));
        _generalRcOwnedSlots.Add(new GeneralRcOwnedSlot(
            keptSlot,
            keptType,
            Loop: null,
            Branches: [],
            HandedOwnersOf: _finishingCallResultTemp));
        return true;
    }
}
