namespace Ashes.Semantics;

/// <summary>
/// A generic result that joins a call's result with other values (<c>if flag then f(x) else x</c>,
/// a match arm returning <c>f(x)</c>): the call asked for an arena result for itself, since its
/// result type is unresolved here, but on its branch its result is the function's result, which
/// the function's own caller may own. That caller then received an arena copy made inside the
/// region it reclaims right after the call (a top-level <c>"a" + pick(0)</c> printed bytes the
/// concatenation had written over). Each such call asks for the arena only when this function's
/// caller does (GRC_NO_JOINEDCALLARENAREQUEST).
/// </summary>
public sealed partial class Lowering
{
    private static bool JoinedCallArenaRequestRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_JOINEDCALLARENAREQUEST") is null;

    // The arena-requesting calls whose results reach the returned value only through join slots,
    // each asking for the arena as this function's caller asks.
    private void ForwardCallerArenaRequestIntoJoinedCalls(int resultTemp)
    {
        if (!ForwardsArenaResultRequest || !ForwardedRequestReplacesOwnRuleEnabled || !JoinedCallArenaRequestRuleEnabled)
        {
            return;
        }

        List<IrInst.CallClosure> calls = [];
        CollectCallsReturnedThroughJoins(resultTemp, calls, 0);
        foreach (IrInst.CallClosure call in calls)
        {
            if (!_arenaResultRequestingCalls.Contains(call)
                || call.RuntimeManagedArgumentFlagTemp < 0
                || _tupleResultPartsRequests.ContainsKey(call)
                || _withdrawnTupleResultPartsRequests.ContainsKey(call))
            {
                continue;
            }

            int callIndex = _inst.FindLastIndex(instruction => ReferenceEquals(instruction, call));
            if (callIndex >= 0)
            {
                ReplaceCallWord(call, callIndex, CallerArenaRequestWord(call.RuntimeManagedArgumentFlagTemp, out List<IrInst> word), word);
            }
        }
    }

    // The calls a value is, on some path, the result of: through borrows and locals, every store of
    // a local followed, each value on the way used by nothing but the next step and each local read
    // once, so nothing but the returned value holds the call's result.
    private void CollectCallsReturnedThroughJoins(int temp, List<IrInst.CallClosure> calls, int depth)
    {
        if (depth >= 16)
        {
            return;
        }

        switch (DefinitionOf(temp))
        {
            case IrInst.CallClosure call when depth > 0:
                calls.Add(call);
                break;
            case IrInst.Borrow borrow when UseCountOfTemp(borrow.SourceTemp) == 1:
                CollectCallsReturnedThroughJoins(borrow.SourceTemp, calls, depth + 1);
                break;
            case IrInst.LoadLocal load when _inst.Count(instruction => instruction is IrInst.LoadLocal other && other.Slot == load.Slot) == 1:
                foreach (IrInst.StoreLocal store in _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == load.Slot).ToList())
                {
                    if (UseCountOfTemp(store.Source) == 1)
                    {
                        CollectCallsReturnedThroughJoins(store.Source, calls, depth + 1);
                    }
                }

                break;
        }
    }

    // The instructions reading a temp, a deferred copy-out of a call result aside: resolved, it
    // copies the value it reads into the arena the value already flows to.
    private int UseCountOfTemp(int temp)
        => _inst.Count(instruction => instruction is not IrInst.CallResultCopyOutPending
            && StateMachineTransform.GetUsedTemps(instruction).Contains(temp));

    // The call's word with its own arena request replaced by this function's caller's (bit 1 of
    // its ownership word), the own request kept when that caller asks for a tuple's parts.
    private int CallerArenaRequestWord(int callWordTemp, out List<IrInst> word)
    {
        word = [];
        int ownershipTemp = NewTemp();
        word.Add(new IrInst.LoadArgumentOwnership(ownershipTemp));
        int maskedTemp = WithoutOwnArenaRequest(callWordTemp, ownershipTemp, word);
        int bitTemp = NewTemp();
        word.Add(new IrInst.LoadConstInt(bitTemp, ArenaResultRequestBit));
        int callerBitTemp = NewTemp();
        word.Add(new IrInst.AndInt(callerBitTemp, ownershipTemp, bitTemp));
        int wordTemp = NewTemp();
        word.Add(new IrInst.OrInt(wordTemp, maskedTemp, callerBitTemp));
        return wordTemp;
    }
}
