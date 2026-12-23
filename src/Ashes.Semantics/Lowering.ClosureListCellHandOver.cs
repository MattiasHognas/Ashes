using Ashes.Frontend;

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
        if (HandOverOwnedClosureListResultCopy(label, resultTemp, resultType))
        {
            return resultTemp;
        }

        if (!IsClosureListCellHandOverType(resultType)
            || DefinitionOf(resultTemp) is not IrInst.Alloc { RuntimeManaged: false }
            || SoleCellFieldSource(resultTemp, tailOffset) is not int tailTemp
            || SoleCellFieldSource(resultTemp, headOffset) is not int storedHeadTemp)
        {
            return resultTemp;
        }

        bool tailOwned = IsOwnedClosureListTail(tailTemp);
        bool headOwned = ClosureListOwnedHeadEnabled && IsRuntimeManagedResultTemp(storedHeadTemp) && DefinitionOf(storedHeadTemp) is IrInst.CallClosure;
        if (!tailOwned && !headOwned)
        {
            return resultTemp;
        }

        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, resultTemp));
        string keepLabel = NewLabel("closure_list_cell_not_requested");
        EmitJumpUnlessTuplePartsRequested(keepLabel);
        int headTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(headTemp, resultTemp, headOffset));
        int ownedHeadTemp = headOwned ? headTemp : EmitOwnedClosureListHead(headTemp);
        int ownedTailTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(ownedTailTemp, resultTemp, tailOffset));
        if (!tailOwned)
        {
            ownedTailTemp = EmitRuntimeManagedTcoListDeepCopy(ownedTailTemp, ((TypeRef.TList)Prune(resultType)).Element);
        }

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

    // A head the function holds a reference of its own to only through the arena cell (a closure a
    // call returned runtime-managed, `renderer(cases)(env) :: acc`) is moved into the counted cell,
    // and the tail, then the caller's or a part of it, is copied with references of its own
    // (GRC_NO_CLOSURELISTOWNEDHEAD).
    private static bool ClosureListOwnedHeadEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_CLOSURELISTOWNEDHEAD") is null;

    // A counted closure a literal's arena cell holds as it was produced there (`[mk(n)]`, a call
    // returning a closure on the reference-counted heap) has no other holder, and the arena cell
    // releases nothing: it is kept in an owned slot like a fresh string head. A callee keeping it
    // retains it, and a copy of the list out of the arena copies or retains it, since reference-
    // counted data may hold closures of a type the gate admits (GRC_NO_LITERALFRESHCLOSUREHEAD).
    private bool IsLiteralFreshClosureHead(TypeRef type)
        => Environment.GetEnvironmentVariable("GRC_NO_LITERALFRESHCLOSUREHEAD") is null
            && Prune(type) is TypeRef.TFun
            && IsClosureDataAdmissible(type);

    private static bool ClosureListResultCopyHandOverEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_CLOSURELISTRESULTCOPYHANDOVER") is null;

    // The function's result made its own on the reference-counted heap at the return (an arena
    // list normalized there, its counted tail's reference moved into the copy): a recursive
    // producer consing a closure onto its own call's result returns such a copy, and its caller,
    // the producer itself among them, retained the copy's counted cells again and left the
    // reference it was handed behind (GRC_NO_CLOSURELISTRESULTCOPYHANDOVER).
    private bool IsOwnedClosureListResultCopy(int resultTemp)
        => ClosureListResultCopyHandOverEnabled
            && resultTemp >= 0
            && ((resultTemp == _generalRcIndependentResultTemp && IsRuntimeManagedResultTemp(resultTemp))
                || IsJoinOfMovedTailCopies(resultTemp)
                || IsClosureListCallResultCopy(resultTemp)
                || IsRuntimeManagedClosureListResult(resultTemp));

    private static bool RuntimeManagedClosureListResultHandOverEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_RUNTIMEMANAGEDCLOSURELISTRESULT") is null;

    // A result the function returns as a reference-counted value of its own (another function's
    // such result handed on as it is, `given (_u) -> mapG(adder)(xs)`, or a join whose other arm
    // was retained or copied to match it): the fact that marks the function's closure as returning
    // its result runtime-managed, by which a caller that can name the function takes the result
    // over and releases it. A caller that cannot asks through the mask, got no answer, retained
    // the list as a borrowed one, and the function's reference stayed behind
    // (GRC_NO_RUNTIMEMANAGEDCLOSURELISTRESULT).
    private bool IsRuntimeManagedClosureListResult(int resultTemp)
        => RuntimeManagedClosureListResultHandOverEnabled
            && IsRuntimeManagedResultTemp(resultTemp)
            && !IsBorrowedOwnershipTemp(resultTemp);

    private static bool ClosureListCallCopyHandOverEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_CLOSURELISTCALLCOPYHANDOVER") is null;

    // A call's result the function copied out of the call onto the reference-counted heap (a
    // counted whole retained, an arena list rebuilt with references of its own), returned as it is
    // or through a join every arm of which stores such a copy, a moved-tail copy or the empty list:
    // the function's own reference, which a caller copying the list out again only retained, so
    // the reference was left behind at every level (GRC_NO_CLOSURELISTCALLCOPYHANDOVER).
    private bool IsClosureListCallResultCopy(int resultTemp)
    {
        if (!ClosureListCallCopyHandOverEnabled)
        {
            return false;
        }

        if (GenericDeepCopiedListTemps.Contains(resultTemp))
        {
            return true;
        }

        if (DefinitionOf(resultTemp) is not IrInst.LoadLocal { Slot: int slot })
        {
            return false;
        }

        HashSet<int> moved = _movedTailJoinCopies.GetValueOrDefault(_inst, []);
        List<int> sources = [.. _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == slot).Select(store => store.Source)];
        return sources.Any(GenericDeepCopiedListTemps.Contains)
            && sources.All(source => GenericDeepCopiedListTemps.Contains(source) || moved.Contains(source) || DefinitionOf(source) is IrInst.LoadConstInt { Value: 0 });
    }

    // The cons tails being lowered, innermost last, with the list type of their cells.
    private readonly Stack<(Expr Tail, TypeRef ListType)> _closureListConsTails = new();

    // The copies the join normalization made of arms consing onto the function's own call's
    // result, taking over the reference the last arena cell held, by function body.
    private readonly Dictionary<List<IrInst>, HashSet<int>> _movedTailJoinCopies = new(ReferenceEqualityComparer.Instance);

    private void NoteMovedTailJoinCopy(List<IrInst> body, int copiedTemp)
    {
        if (!_movedTailJoinCopies.TryGetValue(body, out HashSet<int>? copies))
        {
            copies = [];
            _movedTailJoinCopies[body] = copies;
        }

        copies.Add(copiedTemp);
    }

    // A result read from a join every arm of which stores such a copy or the empty list.
    private bool IsJoinOfMovedTailCopies(int resultTemp)
    {
        if (DefinitionOf(resultTemp) is not IrInst.LoadLocal { Slot: int slot }
            || !_movedTailJoinCopies.TryGetValue(_inst, out HashSet<int>? copies))
        {
            return false;
        }

        List<int> sources = [.. _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == slot).Select(store => store.Source)];
        return sources.Any(copies.Contains)
            && sources.All(source => copies.Contains(source) || DefinitionOf(source) is IrInst.LoadConstInt { Value: 0 });
    }

    // Asked, such a copy is handed over as it is. Whether the result was one.
    private bool HandOverOwnedClosureListResultCopy(string label, int resultTemp, TypeRef resultType)
    {
        if (!(IsClosureListCellHandOverType(resultType) || IsCountedListHandOverType(resultType)) || !IsOwnedClosureListResultCopy(resultTemp))
        {
            return false;
        }

        string keepLabel = NewLabel("closure_list_result_copy_not_requested");
        EmitJumpUnlessTuplePartsRequested(keepLabel);
        EmitResultHandOverMask(WholeResultHandedOverBit);
        Emit(new IrInst.Label(keepLabel));
        if (!ReleasesResultBehindArenaCopy(resultType))
        {
            PushOwnedResultToUnknownCaller(resultTemp, resultType);
        }

        NoteAnsweredCountedListRequest(resultType);
        _closureListCellHandOverLabels.Add(label);
        _tupleResultPartLabels.TryAdd(label, []);
        return true;
    }

    // The callee a call's root names: the variable under its applications.
    private static Expr CallRoot(Expr expression)
    {
        while (expression is Expr.Call call)
        {
            expression = call.Func;
        }

        return expression;
    }

    // A self-call of a function whose result is such a list: the function being lowered may hand
    // its result over, and its caller reads only the whole-result bit, so it is asked before its
    // own returns are lowered.
    private bool IsClosureListSelfCall(Expr rootExpr, TypeRef resultType)
    {
        // The tail of a cons whose head is lowered has the cell's list type before the call's own
        // result type, still the function's, is unified with it.
        Expr root = CallRoot(rootExpr);
        TypeRef type = Prune(resultType) is not TypeRef.TFun
            && _closureListConsTails.TryPeek(out (Expr Tail, TypeRef ListType) consTail)
            && ReferenceEquals(CallRoot(consTail.Tail), root)
            ? consTail.ListType
            : resultType;
        // A curried function's inner stage reaches itself through its environment: the callee is
        // then a function whose body is still being lowered.
        return ClosureListResultCopyHandOverEnabled
            && IsClosureListCellHandOverType(type)
            && root is Expr.Var callee
            && (Lookup(callee.Name) is Binding.Self
                || (TryResolveKnownFunctionLabel(root, out string label) && _loweringFunctionLabels.Contains(label)));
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
        if (!(IsClosureListCellHandOverType(resultType) || IsCountedListHandOverType(resultType))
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
