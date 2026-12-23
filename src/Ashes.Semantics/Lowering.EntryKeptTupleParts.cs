using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool EntryKeptTuplePartsRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_ENTRYKEPTTUPLEPARTS") is null;

    // A call in the program's entry code, outside any loop, of a known function that hands the parts
    // of its tuple result over on request, whose result is not copied out under the contract (a
    // tuple of a map and a list of functions): the request stands instead of being withdrawn. The
    // entry code returns no result, so it never forwards the request to a caller of its own, and a
    // callee left with the references has no place to release them: its result names them.
    private TupleResultPartsRequest? TakeEntryKeptTuplePartsRequest(Expr rootExpr, int argumentCount, int resultTemp, TypeRef resultType)
    {
        if (!EntryKeptTuplePartsRuleEnabled
            || !GeneralRcEnabled
            || !KeepsTuplePartsInThisBody()
            || _inCoroutineBody
            || (_tcoCtx ?? _generalRcBackEdgeLoop) is not null
            || Prune(resultType) is not TypeRef.TTuple tuple
            || !TryResolveKnownFunctionLabel(rootExpr, out string label))
        {
            return null;
        }

        for (int i = 1; i < argumentCount; i++)
        {
            if (!_functionReturnedClosureLabels.TryGetValue(label, out string? nextLabel))
            {
                return null;
            }

            label = nextLabel;
        }

        // A request with a closure part is the copy's (CopyReleasingHandedOverClosureParts).
        if (!_tupleResultPartLabels.ContainsKey(label)
            || (CallReturnedClosurePartEnabled && AsksForClosureParts(resultTemp, resultType))
            || _wholeResultHandOverLabels.Contains(label)
            || _listHeadHandOverLabels.Contains(label)
            || TakeTupleResultPartsRequest(resultTemp, withdraw: false) is not { } request)
        {
            return null;
        }

        if (request.Parts.Length > 0 && Array.TrueForAll(request.Parts, part => part < tuple.Elements.Count && IsGeneralRcValueType(tuple.Elements[part])))
        {
            WithdrawUntilTheReturn(resultTemp, request);
            return request;
        }

        WithdrawTakenTupleResultPartsRequest(request);
        return null;
    }

    private void WithdrawTakenTupleResultPartsRequest(TupleResultPartsRequest request)
    {
        for (int j = _inst.Count - 1; j >= 0 && j >= _inst.Count - 64; j--)
        {
            if (_inst[j] is IrInst.LoadConstInt constant && constant.Target == request.ConstantTemp)
            {
                _inst[j] = constant with { Value = 0 };
                return;
            }
        }
    }

    // Each part the callee's mask names holds a reference the callee handed over: it is kept in an
    // owned slot of the entry code, released where the entry code releases its owned values.
    private List<GeneralRcOwnedSlot> KeepHandedOverTuplePartsInEntry(TypeRef resultType, TupleResultPartsRequest? request, (int MaskTemp, int[] PartTemps) loaded)
    {
        if (request is null || Prune(resultType) is not TypeRef.TTuple tuple)
        {
            return [];
        }

        List<GeneralRcOwnedSlot> slots = [];
        for (int i = 0; i < request.Parts.Length; i++)
        {
            int part = request.Parts[i];
            string skipLabel = NewLabel("entry_tuple_part_not_handed_over");
            int shiftTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(shiftTemp, part));
            int shiftedTemp = NewTemp();
            Emit(new IrInst.ShrInt(shiftedTemp, loaded.MaskTemp, shiftTemp));
            int oneTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(oneTemp, 1));
            int handedTemp = NewTemp();
            Emit(new IrInst.AndInt(handedTemp, shiftedTemp, oneTemp));
            int ownedSlot = NewLocal();
            int zeroTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(zeroTemp, 0));
            Emit(new IrInst.StoreLocal(ownedSlot, zeroTemp));
            Emit(new IrInst.JumpIfFalse(handedTemp, skipLabel));
            EmitSkipUnlessReferenceCounted(loaded.PartTemps[i], skipLabel);
            Emit(new IrInst.StoreLocal(ownedSlot, loaded.PartTemps[i]));
            Emit(new IrInst.Label(skipLabel));
            slots.Add(RegisterGeneralRcOwnedSlot(ownedSlot, Prune(tuple.Elements[part])));
        }

        return slots;
    }
}
