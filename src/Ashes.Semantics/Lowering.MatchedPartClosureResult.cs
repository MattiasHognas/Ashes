namespace Ashes.Semantics;

/// <summary>
/// A function returning a closure it matched out of a call's result (<c>let run v = match make(v)
/// with | (Action(f), ns) -&gt; f</c>). Where the callee is not known to return its result counted (a
/// local function, called as a value), the result goes to an owned slot once the callee says it handed
/// it over, and the slot is released behind the function's own result. The closure in it was returned
/// as it was, being counted already, and released with the pair: the caller called a freed closure.
/// Such a closure is retained for the result, and a caller that asks is told that it is its own
/// (<c>GRC_NO_MATCHEDPARTCLOSURERESULT</c>). The match records the part it bound, and the return
/// compares the result with it, so another arm's closure is left as it is. Not in a loop, where an
/// earlier iteration's record would be read.
/// </summary>
public sealed partial class Lowering
{
    private void RetainMatchedPartResult(int resultTemp, bool answersCaller, string doneLabel)
    {
        if (!GeneralRcEnabled
            || _tcoCtx is not null
            || _inCoroutineBody
            || _generalRcOwnedSlots.Count == 0
            || Environment.GetEnvironmentVariable("GRC_NO_MATCHEDPARTCLOSURERESULT") is not null)
        {
            return;
        }

        List<IrInst.StoreLocal> parts = [];
        CollectMatchedPartStores(resultTemp, parts, LetOwnerPartResultEnabled ? PartReadsOfFunction() : null, 0);
        if (parts.Count == 0)
        {
            return;
        }

        int partSlot = NewLocal();
        foreach (IrInst.StoreLocal store in parts)
        {
            int index = _inst.FindLastIndex(instruction => ReferenceEquals(instruction, store));
            _inst.Insert(index + 1, new IrInst.StoreLocal(partSlot, store.Source));
            ShiftRecordedInstructionIndices(index, 1);
        }

        string otherLabel = NewLabel("result_other_than_matched_part");
        int partTemp = NewTemp();
        Emit(new IrInst.LoadLocal(partTemp, partSlot));
        EmitSkipUnlessPresent(partTemp, otherLabel);
        int sameTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(sameTemp, partTemp, resultTemp));
        Emit(new IrInst.JumpIfFalse(sameTemp, otherLabel));
        Emit(new IrInst.RcDup(NewTemp(), resultTemp, RuntimeManaged: true));
        if (answersCaller)
        {
            AnswerCallerWithClosureCopy();
        }

        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(otherLabel));
    }

    // The stores, on the way to the result, of a field read out of the value of an owned slot, or out of
    // a cell built here around that value (`match Some(rec(i)) with | Some(r) -> r.go`).
    private void CollectMatchedPartStores(int temp, List<IrInst.StoreLocal> parts, PartReads? reads, int depth)
    {
        IrInst? definition = DefinitionOf(temp);
        while (definition is IrInst.Borrow borrow)
        {
            definition = DefinitionOf(borrow.SourceTemp);
        }

        if (depth > 6 || definition is not IrInst.LoadLocal { Slot: int slot })
        {
            return;
        }

        foreach (IrInst.StoreLocal store in _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == slot).ToList())
        {
            if (!IsFieldOfOwnedSlotValue(store.Source)
                && !(reads is not null && DefinitionOf(store.Source) is IrInst.GetAdtField or IrInst.LoadMemOffset
                    && _generalRcOwnedSlots.Exists(owned => Prune(owned.Type) is not TypeRef.TFun && reads.ReadsPartOf(store.Source, owned.Slot))))
            {
                CollectMatchedPartStores(store.Source, parts, reads, depth + 1);
            }
            else if (!parts.Exists(part => ReferenceEquals(part, store)))
            {
                parts.Add(store);
            }
        }
    }

    private bool IsFieldOfOwnedSlotValue(int temp)
    {
        bool read = false;
        for (int depth = 0; depth < 16; depth++)
        {
            int cell;
            switch (DefinitionOf(temp))
            {
                case IrInst.GetAdtField field:
                    cell = field.Ptr;
                    read = true;
                    break;
                case IrInst.LoadMemOffset field:
                    cell = field.BasePtr;
                    read = true;
                    break;
                case IrInst.Borrow borrow:
                    cell = borrow.SourceTemp;
                    break;
                // The call's result read back from the slot its deferred copy-out may refill: the call
                // was lowered before its result's type was known (`match run(0)([]) with | f :: _ -> f`,
                // `run` a parameter) (GRC_NO_MATCHEDPARTOFOPENCALL).
                case IrInst.LoadLocal { Slot: int slot } when read
                    && Environment.GetEnvironmentVariable("GRC_NO_MATCHEDPARTOFOPENCALL") is null
                    && _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == slot).Take(2).ToList() is [{ Source: int stored }]:
                    if (IsStoredInOwnedDataSlot(temp))
                    {
                        return DefinitionOf(stored) is IrInst.CallClosure or IrInst.CallKnown;
                    }

                    cell = stored;
                    break;
                case IrInst.CallClosure or IrInst.CallKnown:
                    return read && IsStoredInOwnedDataSlot(temp);
                default:
                    return false;
            }

            temp = cell;
        }

        return false;
    }

    // The results of calls lowered with an open type that nobody was found to own at the return: a pair
    // `run(0)(st)` answered may be the program's, so a closure read out of it is borrowed as one read
    // out of an owned slot is. Where the pair was made for the call, that costs the closure a leak
    // beside the pair's own; left out, the caller released a closure somebody else holds.
    private readonly HashSet<(List<IrInst> Body, int Temp)> _unownedOpenCallResults = [];

    private bool IsStoredInOwnedDataSlot(int temp)
        => (_unownedOpenCallResults.Contains((_inst, temp)) && Environment.GetEnvironmentVariable("GRC_NO_MATCHEDPARTOFOPENCALL") is null)
            || _generalRcOwnedSlots.Exists(owned => Prune(owned.Type) is not TypeRef.TFun
            && _inst.Exists(instruction => instruction is IrInst.StoreLocal store && store.Slot == owned.Slot && store.Source == temp));
}
