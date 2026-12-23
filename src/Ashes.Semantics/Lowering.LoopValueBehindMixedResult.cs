namespace Ashes.Semantics;

// `let recursive go b i = if i <= 0 then b else go(make(i))(i - 1)` over a user type with a declined
// closure beside counted fields: each call's counted value waits in an owned slot of the loop, and
// the back edge releases the one before. The last one is what the loop returns, or what the value it
// returns was built over (`Box(s, xs) -> go(Full(xs)(..))(i - 1)`), and nobody was told.
//
// - A counted result that a loop's slot holds goes to the caller that asks with the slot's reference,
//   as a function without a loop hands one over (TryHandOverOwnedResultWhole). It owns what it holds,
//   so the loop's other values are released behind it.
// - Behind an arena result the loop's counted values go into the bag of owners. None of them is the
//   result, which is not counted. A slot holding an arena value is left as it is: it stands for a
//   field the value owns, which the rules for wrapped fields read.
//
// A loop passing a value from one parameter to the next (`go(b)(make(i))(i - 1)`) puts the values it
// could not release yet on a list, which belongs to no loop by its mark and goes the same way.
//
// (GRC_NO_LOOPVALUEBEHINDMIXEDRESULT)
public sealed partial class Lowering
{
    private bool IsLoopValueBehindMixedResult(GeneralRcOwnedSlot owned, TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_LOOPVALUEBEHINDMIXEDRESULT") is null
            && Prune(resultType) is TypeRef.TNamedType
            && IsMixedHolderResult(resultType)
            && (owned.Loop is not null || owned.KeptOf >= 0)
            && owned is { HandedOwnersOf: < 0, AliasTemp: < 0, HandedOverParts: false, PartDuplicate: false }
            && Prune(owned.Type) is not TypeRef.TFun
            && IsKeptOwnerReleasableType(owned.Type);

    private void HandOverLoopsCountedMixedResult(string label, int resultTemp, TypeRef resultType, List<GeneralRcOwnedSlot> kept, bool inLoop)
    {
        List<GeneralRcOwnedSlot> values = [.. kept.Where(owned => IsLoopValueBehindMixedResult(owned, resultType))];
        List<GeneralRcOwnedSlot> candidates = [.. values.Where(owned => owned.KeptOf < 0 && string.Equals(Pretty(Prune(owned.Type)), Pretty(Prune(resultType)), StringComparison.Ordinal))];
        if (!inLoop || candidates.Count == 0 || !WholeResultHandOverEnabled || !TupleResultPartsEnabled || !GeneralRcEnabled || _inCoroutineBody)
        {
            return;
        }

        string doneLabel = NewLabel("loop_result_not_handed_over");
        EmitJumpUnlessTuplePartsRequested(doneLabel);
        EmitSkipUnlessReferenceCounted(resultTemp, doneLabel);
        foreach (GeneralRcOwnedSlot candidate in candidates)
        {
            int valueTemp = NewTemp();
            Emit(new IrInst.LoadLocal(valueTemp, candidate.Slot));
            EmitHandOverIfSame(resultTemp, valueTemp, [.. values.Where(other => other.Slot != candidate.Slot)], doneLabel, () => EmitClearSlot(candidate.Slot));
        }

        Emit(new IrInst.Label(doneLabel));
        _wholeResultHandOverLabels.Add(label);
        _tupleResultPartLabels.TryAdd(label, []);
    }

    private void EmitClearSlot(int slot)
    {
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreLocal(slot, zeroTemp));
    }

    // Behind a bag: the slot gave its value up, unless it holds an arena value.
    private void ClearHandedOverSlot(GeneralRcOwnedSlot owned, TypeRef resultType)
    {
        if (owned.KeptOf >= 0 || !IsLoopValueBehindMixedResult(owned, resultType))
        {
            EmitClearSlot(owned.Slot);
            return;
        }

        string arenaLabel = NewLabel("handed_over_slot_in_arena");
        int valueTemp = NewTemp();
        Emit(new IrInst.LoadLocal(valueTemp, owned.Slot));
        EmitSkipUnlessReferenceCounted(valueTemp, arenaLabel);
        EmitClearSlot(owned.Slot);
        Emit(new IrInst.Label(arenaLabel));
    }
}
