namespace Ashes.Semantics;

/// <summary>
/// The hand-over of a list of closures whose first cell a function conses in the arena onto a
/// call's result it copied onto the reference-counted heap (`pre (f) (n) = f :: fresh(n)`). The
/// copy is the function's own reference, and the arena cell holding it was the only thing that
/// did: the caller's copy of the result stops at the counted tail and retains it again, so the
/// copy was never released. A caller that copies such a list out (DeepCopiedCallResultList's
/// closure route) asks the function with the tuple-parts request naming no parts. Asked, the
/// function rebuilds the cell on the reference-counted heap with a reference of its own to the
/// head (a retain of a counted closure, a counted copy of an arena one) and the tail's reference
/// moved into it, and writes <see cref="WholeResultHandedOverBit"/> into the caller's mask; the
/// caller then takes the list as its own owned value instead of copying it.
/// </summary>
public sealed partial class Lowering
{
    private static bool ClosureListCellHandOverEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_CLOSURELISTCELLHANDOVER") is null;

    // The functions, by label, that may hand such a cell over when asked.
    private readonly HashSet<string> _closureListCellHandOverLabels = new(StringComparer.Ordinal);

    // The mask of the call whose result the closure list copy-out is lowering, -1 when the call
    // asked for no hand-over.
    private int _closureListCellMaskTemp = -1;

    // A list of closures the caller copies out element by element, sharing the counted suffix.
    private bool IsClosureListCellHandOverType(TypeRef type)
        => ClosureListCellHandOverEnabled
            && ClosureListCallResultRuleEnabled
            && ClosureListHeadRuleEnabled
            && GeneralRcEnabled
            && WholeResultHandOverEnabled
            && TupleResultPartsEnabled
            && !_inCoroutineBody
            && Prune(type) is TypeRef.TList { Element: var element }
            && Prune(element) is TypeRef.TFun function
            && !ContainsUnresolvedLayoutType(function, [])
            && IsClosureDataAdmissible(function);

    private bool RequestsClosureListCellResult(string label, TypeRef resultType)
        => _closureListCellHandOverLabels.Contains(label) && IsClosureListCellHandOverType(resultType);

    /// <summary>
    /// At the return of a function whose result is an arena cell consing a closure onto a call's
    /// result deep-copied onto the reference-counted heap: when the caller asks, the counted cell
    /// described above is returned in its place and the mask says so. Returns the temp to return.
    /// </summary>
    private int HandOverClosureListCell(string label, int resultTemp, TypeRef resultType)
    {
        int headOffset = HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListHeadIndex);
        int tailOffset = HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex);
        if (!IsClosureListCellHandOverType(resultType)
            || DefinitionOf(resultTemp) is not IrInst.Alloc { RuntimeManaged: false }
            || SoleCellFieldSource(resultTemp, tailOffset) is not int tailTemp
            || !IsOwnedClosureListTail(tailTemp)
            || SoleCellFieldSource(resultTemp, headOffset) is null)
        {
            return resultTemp;
        }

        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, resultTemp));
        string keepLabel = NewLabel("closure_list_cell_not_requested");
        EmitJumpUnlessTuplePartsRequested(keepLabel);
        int headTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(headTemp, resultTemp, headOffset));
        int ownedHeadTemp = EmitOwnedClosureListHead(headTemp);
        int ownedTailTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(ownedTailTemp, resultTemp, tailOffset));
        int cellTemp = NewTemp();
        Emit(new IrInst.Alloc(cellTemp, HeapLayouts.List.AllocationSizeBytes(2), RuntimeManaged: true));
        Emit(new IrInst.StoreMemOffset(cellTemp, headOffset, ownedHeadTemp));
        Emit(new IrInst.StoreMemOffset(cellTemp, tailOffset, ownedTailTemp));
        Emit(new IrInst.StoreLocal(resultSlot, cellTemp));
        EmitResultHandOverMask(WholeResultHandedOverBit);
        Emit(new IrInst.Label(keepLabel));
        _closureListCellHandOverLabels.Add(label);
        _tupleResultPartLabels.TryAdd(label, []);
        int handedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(handedTemp, resultSlot));
        return handedTemp;
    }

    // A reference of the counted cell's own to the head: a retain of a counted closure, a counted
    // copy of an arena one, complete since the closure's type is admitted to reference-counted data
    // (the caller's own copy of such a list copies its arena elements the same way).
    private int EmitOwnedClosureListHead(int headTemp)
    {
        int headSlot = NewLocal();
        string copyLabel = NewLabel("closure_list_cell_head_copy");
        string doneLabel = NewLabel("closure_list_cell_head_owned");
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, headTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, copyLabel));
        int retainedTemp = NewTemp();
        Emit(new IrInst.RcDup(retainedTemp, headTemp, RuntimeManaged: true));
        Emit(new IrInst.StoreLocal(headSlot, retainedTemp));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(copyLabel));
        int copyTemp = NewTemp();
        Emit(new IrInst.CopyOutClosure(copyTemp, headTemp, RuntimeManaged: true, IrInst.CopyOutPurpose.RcNormalization));
        Emit(new IrInst.StoreLocal(headSlot, copyTemp));
        Emit(new IrInst.Label(doneLabel));
        int ownedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(ownedTemp, headSlot));
        return ownedTemp;
    }

    // A tail the function holds a reference of its own to that nothing else releases: a call's
    // result deep-copied onto the reference-counted heap here, or one its callee returned
    // runtime-managed, stored straight into the cell.
    private bool IsOwnedClosureListTail(int tailTemp)
        => GenericDeepCopiedListTemps.Contains(tailTemp)
            || (IsRuntimeManagedResultTemp(tailTemp) && DefinitionOf(tailTemp) is IrInst.CallClosure);

    // The value stored into a cell's field when exactly one store writes it, else null.
    private int? SoleCellFieldSource(int cellTemp, int offsetBytes)
    {
        List<IrInst.StoreMemOffset> stores = [.. _inst.OfType<IrInst.StoreMemOffset>().Where(store => store.BasePtr == cellTemp && store.OffsetBytes == offsetBytes)];
        return stores.Count == 1 ? stores[0].Source : null;
    }

    /// <summary>
    /// The request of a call whose closure list result may be handed over, taken off the pending
    /// requests, and its mask loaded before the call's window is restored; -1 when it asked for none.
    /// </summary>
    private int TakeClosureListCellMask(int resultTemp, TypeRef resultType)
    {
        if (!IsClosureListCellHandOverType(resultType)
            || GetCallCopyOutKind(resultType, out _, out _) != CopyOutKind.None
            || TakeTupleResultPartsRequest(resultTemp, withdraw: false) is not { } request)
        {
            return -1;
        }

        int maskTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(maskTemp, request.MaskCellTemp, 0));
        int bitTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(bitTemp, WholeResultHandedOverBit));
        int wholeTemp = NewTemp();
        Emit(new IrInst.AndInt(wholeTemp, maskTemp, bitTemp));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int handedTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(handedTemp, wholeTemp, zeroTemp));
        return handedTemp;
    }

    // The flag the closure list copy-out branches on: the callee's runtime-managed result flag, the
    // hand-over the mask reports, or either.
    private int ClosureListCopyOutFlag(int runtimeManagedResultFlagTemp)
    {
        if (_closureListCellMaskTemp < 0)
        {
            return runtimeManagedResultFlagTemp;
        }

        if (runtimeManagedResultFlagTemp < 0)
        {
            return _closureListCellMaskTemp;
        }

        int eitherTemp = NewTemp();
        Emit(new IrInst.OrInt(eitherTemp, runtimeManagedResultFlagTemp, _closureListCellMaskTemp));
        return eitherTemp;
    }
}
