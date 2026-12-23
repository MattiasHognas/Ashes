using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// The head duplicate of a producer's result cell. An arm consing a pattern-bound head onto the
/// function's own recursive call (`head :: copyAll(rest)`, or a curried `head :: append(rest)(right)`)
/// builds its cell in the arena when the head cannot make it a reference-counted cell, and the cell
/// takes the pattern owner's duplicate of its head. The join then copies that arena cell onto the
/// reference-counted heap with a reference of its own to the head, and an arena cell releases
/// nothing, so the cell's duplicate was released by nothing.
///
/// The duplicate's release is keyed to the join's copy. At the cons an owned slot is registered
/// and zeroed (before any exit of the function is emitted, so every exit releases it); the join
/// writes the duplicate into it right behind its copy of that arm's cell, on that arm's path only.
/// An arm the join does not copy leaves the slot zero, which releases nothing. Each cell's record
/// is taken once by the join, so no duplicate gets two slots; a cell that is a constructor field,
/// a back edge's successor or a call's argument is left to the rules that already own its
/// duplicates. The write reaches the slot only if the duplicate is a real retain once the function's
/// retains are final, and only on the path where the join copied the cell.
/// </summary>
public sealed partial class Lowering
{
    private sealed record ArmCellHeadSlot(List<IrInst> Body, int Slot, int Duplicate, bool Fresh = false);

    private sealed record PendingArmCellHeadWrite(List<IrInst> Body, IrInst.StoreLocal Store, int Duplicate, int Slot);

    private static bool ArmCellHeadSlotRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_ARMCELLHEADSLOT") is null;

    private readonly Dictionary<(object Function, int CellTemp), ArmCellHeadSlot> _armCellHeadSlots = [];

    private readonly List<PendingArmCellHeadWrite> _pendingArmCellHeadWrites = [];

    // The duplicates an arena result cell took of its pattern-owned head and tail, or the fresh head
    // it holds.
    private void KeepResultCellDuplicatesOwned(Expr.Cons cons, int cellTemp, LoweredValue head, int headDuplicate, (int Temp, TypeRef Type) tail)
    {
        KeepResultCellHeadDuplicateOwned(cons, cellTemp, headDuplicate, head.Type);
        KeepArmCellTailMarkerOwned(cons, cellTemp, tail.Temp, tail.Type);
        KeepArmCellHeadTupleMarkersOwned(cons, cellTemp, head.Temp);
        RecordArmCellFreshHeadSlot(cons, cellTemp, head, headDuplicate);
    }

    private static bool ArmCellHeadTupleMarkerSlotRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_ARMCELLHEADTUPLEMARKERSLOT") is null;

    // The same loop result cell with a tuple head holding a binding matched out of the parameter
    // (`(key, value) :: tail`, the replacing arm of an upsert): the arena tuple took the pattern
    // owner's duplicate of each such element, and the copy that normalizes the result holds a
    // reference of its own, so each duplicate goes to an owned slot exactly as the tail's does.
    private void KeepArmCellHeadTupleMarkersOwned(Expr.Cons cons, int cellTemp, int headTemp)
    {
        if (!ArmCellHeadTupleMarkerSlotRuleEnabled
            || !GeneralRcEnabled
            || _tcoCtx is not { InTailPosition: true }
            || !(StripOrSelf(cons.Tail) is Expr.Var || IsCallTailOfTupleHeadedResultCell(cons) || IsChainOverCallOrBinder(cons.Tail))
            || _backEdgeArgumentPosition is not null
            || _tcoArgumentDestination is not null
            || _callArgumentRetainFrame is not null)
        {
            return;
        }

        HandArenaCellHeadTupleDuplicates(cons, cellTemp, headTemp);
        int tailOffset = HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex);
        int headOffset = HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListHeadIndex);
        for (Expr tail = StripOrSelf(cons.Tail); tail is Expr.Cons inner && IsChainOverCallOrBinder(inner); tail = StripOrSelf(inner.Tail))
        {
            if (StoredWordOf(cellTemp, tailOffset) is not int innerCell)
            {
                return;
            }

            if (StoredWordOf(innerCell, headOffset) is int innerHead)
            {
                HandArenaCellHeadTupleDuplicates(inner, innerCell, innerHead);
            }

            cellTemp = innerCell;
        }
    }

    private static bool ArmCellHeadTupleChainRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_ARMCELLHEADTUPLECHAIN") is null;

    // A chain of cells over a call's result or a matched tail (`(name, name) :: (name, "z") ::
    // keep(name)(self(rest))`, `(name, name) :: first :: (name, name) :: more`): every cell is the
    // result's, copied by the same normalizing copy, so each tuple head's pattern-owner duplicates
    // are left behind as the outer head's are.
    private bool IsChainOverCallOrBinder(Expr expression)
        => ArmCellHeadTupleChainRuleEnabled
            && StripOrSelf(expression) is Expr.Cons inner
            && (StripOrSelf(inner.Tail) is Expr.Call or Expr.Var || IsChainOverCallOrBinder(inner.Tail));

    // The one word stored at the offset of a cell this body built.
    private int? StoredWordOf(int cellTemp, int offset)
    {
        List<IrInst.StoreMemOffset> stores = [.. _inst.OfType<IrInst.StoreMemOffset>().Where(store => store.BasePtr == cellTemp && store.OffsetBytes == offset)];
        return stores.Count == 1 ? stores[0].Source : null;
    }

    private void HandArenaCellHeadTupleDuplicates(Expr.Cons cons, int cellTemp, int headTemp)
    {
        if (StripOrSelf(cons.Head) is not Expr.TupleLit
            || IsBackEdgeCopiedCell(cons)
            || _backEdgeLateCopiedCells.Contains(cons)
            || _backEdgeRecordFieldCells.Contains(cons)
            || _constructorFieldArgument is not null
            || IsRuntimeManagedResultTemp(cellTemp)
            || DefinitionOf(cellTemp) is not IrInst.Alloc { RuntimeManaged: false }
            || DefinitionOf(headTemp) is not IrInst.Alloc { RuntimeManaged: false }
            || !_arenaTupleOwnerDuplicatesByBody.TryGetValue(_inst, out Dictionary<int, List<(int Temp, TypeRef Type)>>? byTuple)
            || !byTuple.TryGetValue(headTemp, out List<(int Temp, TypeRef Type)>? duplicates))
        {
            return;
        }

        List<(int Temp, TypeRef Type)> kept = [];
        foreach ((int temp, TypeRef type) in duplicates)
        {
            TypeRef elementType = Prune(type);
            if (IsArenaCellPatternOwnerMarker(temp)
                && IsBorrowedRetainableParameterType(elementType)
                && !ContainsUnresolvedLayoutType(elementType, []))
            {
                HandArenaCellMarkerToOwnedSlot(temp, elementType);
            }
            else
            {
                kept.Add((temp, type));
            }
        }

        byTuple[headTemp] = kept;
    }

    // The same cell over a call's result (`(name, name) :: keep(name)(self(rest))`): the tail is the
    // call's own value, and the tuple's duplicates are left behind by the copy that normalizes the
    // result exactly as over a tail matched out of the parameter
    // (`GRC_NO_ARMCELLHEADTUPLECALLTAIL`).
    private bool IsCallTailOfTupleHeadedResultCell(Expr.Cons cons)
        => Environment.GetEnvironmentVariable("GRC_NO_ARMCELLHEADTUPLECALLTAIL") is null
            && StripOrSelf(cons.Tail) is Expr.Call;

    private static bool ArmCellTailMarkerSlotRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_ARMCELLTAILMARKERSLOT") is null;

    // A loop's result cell built in tail position over a tail matched out of a reference-counted loop
    // parameter (`(key, value) :: tail`): the cell takes the pattern owner's duplicate of the tail,
    // still a marker while the cell is built, and the copy that normalizes the result holds a
    // reference of its own to whatever it keeps of that tail, so once the owner is placed the
    // duplicate is a retain the arena cell holds with nothing to release it. As a constructor's arena
    // cell does with such a marker (`HandArenaCellMarkerToOwnedSlot`), the duplicate goes to an owned
    // slot registered and zeroed at the cons, which takes it once the loop's finalize promotes it.
    private void KeepArmCellTailMarkerOwned(Expr.Cons cons, int cellTemp, int duplicateTemp, TypeRef tailType)
    {
        if (duplicateTemp < 0
            || !ArmCellTailMarkerSlotRuleEnabled
            || !GeneralRcEnabled
            || _tcoCtx is not { InTailPosition: true }
            || StripOrSelf(cons.Tail) is not Expr.Var
            || _backEdgeArgumentPosition is not null
            || _tcoArgumentDestination is not null
            || _callArgumentRetainFrame is not null
            || IsBackEdgeCopiedCell(cons)
            || _backEdgeLateCopiedCells.Contains(cons)
            || _backEdgeRecordFieldCells.Contains(cons)
            || _constructorFieldArgument is not null
            || IsRuntimeManagedResultTemp(cellTemp)
            || DefinitionOf(cellTemp) is not IrInst.Alloc { RuntimeManaged: false }
            || !IsArenaCellPatternOwnerMarker(duplicateTemp)
            || !IsBorrowedRetainableParameterType(Prune(tailType))
            || ContainsUnresolvedLayoutType(Prune(tailType), []))
        {
            return;
        }

        HandArenaCellMarkerToOwnedSlot(duplicateTemp, Prune(tailType));
    }

    // The duplicate a result cell took of its head: a constructor field cell's goes to its owned slot
    // at once, an arm's own cell's to the slot its join writes.
    private void KeepResultCellHeadDuplicateOwned(Expr.Cons cons, int cellTemp, int duplicateTemp, TypeRef headType)
    {
        KeepLoopResultFieldCellHeadDuplicateOwned(cons, cellTemp, duplicateTemp, headType);
        RecordArmCellHeadSlot(cons, cellTemp, duplicateTemp, headType);
    }

    // At the cons: the arm's own arena cell over the function's recursive producer call, holding the
    // duplicate it took of its pattern-owned head.
    private void RecordArmCellHeadSlot(Expr.Cons cons, int cellTemp, int duplicateTemp, TypeRef headType)
    {
        if (duplicateTemp < 0
            || !ArmCellHeadSlotRuleEnabled
            || !GeneralRcEnabled
            || _backEdgeArgumentPosition is not null
            || _tcoArgumentDestination is not null
            || _callArgumentRetainFrame is not null
            || IsBackEdgeCopiedCell(cons)
            || _backEdgeLateCopiedCells.Contains(cons)
            || _backEdgeRecordFieldCells.Contains(cons)
            || _constructorFieldArgument is not null && ReferenceEquals(StripOrSelf(_constructorFieldArgument), cons)
            || !(IsRecursiveProducerTail(cons.Tail) || _loweringFunctionLabels.TryPeek(out string? label) && IsConsChainOntoSelfCall(cons, label))
            || IsRuntimeManagedResultTemp(cellTemp)
            || DefinitionOf(cellTemp) is not IrInst.Alloc { RuntimeManaged: false }
            || ContainsUnresolvedLayoutType(Prune(headType), []))
        {
            return;
        }

        int ownedSlot = NewLocal();
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreLocal(ownedSlot, zeroTemp));
        RegisterGeneralRcOwnedSlot(ownedSlot, Prune(headType));
        _armCellHeadSlots[(TempNoteScopeKey, cellTemp)] = new ArmCellHeadSlot(_inst, ownedSlot, duplicateTemp);
    }

    private static bool ArmCellFreshHeadSlotRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_ARMCELLFRESHHEADSLOT") is null;

    private readonly Dictionary<object, HashSet<int>> _freshHeadsOwnedBySlot = NewFunctionTempNotes();

    private void NoteFreshHeadOwnedBySlot(int headTemp) => NoteFunctionTemp(_freshHeadsOwnedBySlot, headTemp);

    private bool IsFreshHeadOwnedBySlot(int headTemp) => IsNotedFunctionTemp(_freshHeadsOwnedBySlot, headTemp);

    // An arm's arena cell holding a value produced right there (`Ashes.Byte.allocate(1) :: pieces`)
    // is that value's only holder, and the join's copy of the cell takes a reference of its own to
    // it. The value's reference goes to a slot registered at the cons, which the join writes behind
    // its copy of the cell, as it does for a head's duplicate. A value another rule already keeps in
    // an owned slot is left to it.
    private void RecordArmCellFreshHeadSlot(Expr.Cons cons, int cellTemp, LoweredValue head, int lateHeadDuplicate)
    {
        if (lateHeadDuplicate >= 0
            || !ArmCellFreshHeadSlotRuleEnabled
            || !GeneralRcEnabled
            || cons.Head is Expr.Var or Expr.QualifiedVar
            || !IsNewlyProducedRcTemp(head.Temp)
            || IsNotedFunctionTemp(_freshHeadsOwnedBySlot, head.Temp)
            || CollectsCallArgumentRetain(head.Temp)
            || _armCellHeadSlots.ContainsKey((TempNoteScopeKey, cellTemp))
            || _backEdgeArgumentPosition is not null
            || _tcoArgumentDestination is not null
            || _callArgumentRetainFrame is not null
            || IsBackEdgeCopiedCell(cons)
            || _backEdgeLateCopiedCells.Contains(cons)
            || _backEdgeRecordFieldCells.Contains(cons)
            || _constructorFieldArgument is not null
            || IsRuntimeManagedResultTemp(cellTemp)
            || DefinitionOf(cellTemp) is not IrInst.Alloc { RuntimeManaged: false }
            || ContainsUnresolvedLayoutType(Prune(head.Type), [])
            || !(IsGeneralRcValueType(head.Type) || Prune(head.Type) is TypeRef.TBytes))
        {
            return;
        }

        int ownedSlot = NewLocal();
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreLocal(ownedSlot, zeroTemp));
        RegisterGeneralRcOwnedSlot(ownedSlot, Prune(head.Type));
        _armCellHeadSlots[(TempNoteScopeKey, cellTemp)] = new ArmCellHeadSlot(_inst, ownedSlot, head.Temp, Fresh: true);
    }

    private static bool LoopResultLiteralParameterRetainRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_LOOPRESULTLITERALPARAM") is null;

    // A text parameter in such a literal (`if i <= 0 then [a] else go(a + "x")(i - 1)`) leaves its
    // retain behind the same way.
    private static bool LoopResultLiteralTextParameterEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_LOOPRESULTLITERALTEXTPARAM") is null;

    // A loop's result literal holding its list parameters (`| 0 -> [xs, ys]`) stays in the arena,
    // and each cell retains the parameter it holds because the value leaves the loop, which
    // releases the parameters at its exit. The return copies the result with references of its own,
    // and an arena cell releases nothing, so the retain goes to an owned slot released behind that
    // copy. The write is settled once the loop's retains are final, so a retain a later rule
    // withdraws leaves the slot zero.
    private void KeepLoopResultLiteralParameterRetainOwned(Expr element, LoweredValue head, bool inTailPosition)
    {
        if (!LoopResultLiteralParameterRetainRuleEnabled
            || !GeneralRcEnabled
            || !inTailPosition
            || _tcoCtx is null
            || _tcoArgumentDestination is not null
            || _backEdgeArgumentPosition is not null
            || _callArgumentRetainFrame is not null
            || _constructorFieldArgument is not null
            || element is not Expr.Var variable
            || Lookup(variable.Name) is not Binding.Local local
            || !_tcoCtx.ParamSlots.Contains(local.Slot)
            || !(Prune(head.Type) is TypeRef.TList || LoopResultLiteralTextParameterEnabled && IsFlatCountedType(head.Type))
            || DefinitionOf(head.Temp) is not IrInst.RcDup { RuntimeManaged: true }
            || ContainsUnresolvedLayoutType(Prune(head.Type), []))
        {
            return;
        }

        int ownedSlot = NewLocal();
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreLocal(ownedSlot, zeroTemp));
        RegisterGeneralRcOwnedSlot(ownedSlot, Prune(head.Type));
        IrInst.StoreLocal store = new(NewLocal(), head.Temp);
        Emit(store);
        _pendingArmCellHeadWrites.Add(new PendingArmCellHeadWrite(_inst, store, head.Temp, ownedSlot));
    }

    // The record of the arm cell `cellTemp` of the function being lowered, taken by its join.
    private ArmCellHeadSlot? TakeArmCellHeadSlot(int cellTemp)
    {
        if (!_armCellHeadSlots.TryGetValue((TempNoteScopeKey, cellTemp), out ArmCellHeadSlot? record) || !ReferenceEquals(record.Body, _inst))
        {
            return null;
        }

        _armCellHeadSlots.Remove((TempNoteScopeKey, cellTemp));
        return record;
    }

    // Right behind the join's copy (emitted into the join's buffer, which replaces the arm's store):
    // the duplicate goes into the slot registered at the cons, but only once the function's
    // ownership is final. The write is emitted into a slot nothing reads and retargeted to the
    // registered slot by `SettlePendingArmCellHeadWrites` only when the duplicate is then still a
    // real retain: a marker left an identity, a retain a later rule withdraws, or a duplicate the
    // pattern-owner placement replaced by a plain read retained nothing, and its release would free
    // a value the cell's source still owns. The write runs only when the cell was in fact copied: a
    // cell that is reference-counted at run time is shared by the copy as it is and keeps its head's
    // duplicate.
    private void WriteArmCellHeadSlot(ArmCellHeadSlot? record, int cellTemp, List<IrInst> functionBody)
    {
        if (record is null
            || (!record.Fresh && _tcoCtx is null && DefinitionInBody(functionBody, record.Duplicate) is not IrInst.RcDup { RuntimeManaged: true }))
        {
            return;
        }

        int referenceCountedTemp = NewTemp();
        string writeLabel = NewLabel("arm_cell_head_copied");
        string doneLabel = NewLabel("arm_cell_head_shared");
        Emit(new IrInst.IsReferenceCounted(referenceCountedTemp, cellTemp));
        Emit(new IrInst.JumpIfFalse(referenceCountedTemp, writeLabel));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(writeLabel));
        if (record.Fresh)
        {
            Emit(new IrInst.StoreLocal(record.Slot, record.Duplicate));
            Emit(new IrInst.Label(doneLabel));
            return;
        }

        IrInst.StoreLocal store = new(NewLocal(), record.Duplicate);
        Emit(store);
        Emit(new IrInst.Label(doneLabel));
        _pendingArmCellHeadWrites.Add(new PendingArmCellHeadWrite(functionBody, store, record.Duplicate, record.Slot));
    }

    // Once the function's retains are final (its loop's pattern owners placed and its withdrawals
    // done): a write whose duplicate is a real retain goes to the registered slot; any other stays in
    // the slot nothing reads, so the registered slot stays zero and releases nothing.
    private void SettlePendingArmCellHeadWrites()
    {
        if (_pendingArmCellHeadWrites.Count == 0)
        {
            return;
        }

        List<PendingArmCellHeadWrite> settled = [];
        foreach (PendingArmCellHeadWrite pending in _pendingArmCellHeadWrites)
        {
            if (!ReferenceEquals(pending.Body, _inst))
            {
                continue;
            }

            settled.Add(pending);
            if (DefinitionOf(pending.Duplicate) is not IrInst.RcDup { RuntimeManaged: true })
            {
                continue;
            }

            int index = _inst.FindIndex(instruction => instruction is IrInst.StoreLocal write && write.Slot == pending.Store.Slot && write.Source == pending.Duplicate);
            if (index >= 0)
            {
                _inst[index] = new IrInst.StoreLocal(pending.Slot, pending.Duplicate);
            }
        }

        foreach (PendingArmCellHeadWrite pending in settled)
        {
            _pendingArmCellHeadWrites.Remove(pending);
        }
    }

    private static IrInst? DefinitionInBody(List<IrInst> body, int temp)
    {
        for (int i = body.Count - 1; i >= 0; i--)
        {
            if (body[i] is IrInst.RcDup dup && dup.Target == temp)
            {
                return dup;
            }
        }

        return null;
    }
}

public sealed partial class Lowering
{
    private static bool TmcCloseArmCellHeadSlotRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_TMCCLOSEARMCELLHEADSLOT") is null;

    /// <summary>
    /// A tail-modulo-cons loop's exit arm consing onto the function's own recursive call reaches no
    /// join when the loop's other arms are back edges: the value goes straight to the closing of the
    /// chain, which copies it onto the reference-counted heap with a reference of its own to each
    /// head. That copy is the join's copy for the arm's cell, so the duplicate the cell took of its
    /// head goes to the slot registered at the cons, written right behind the arm's store of its cell
    /// (on that arm's path only). Done only when the closing copies the exit value on every path.
    /// </summary>
    private void WriteArmCellHeadSlotsCopiedByTmcClose(TcoContext tco, bool bodyRuntimeManaged)
    {
        if (!TmcCloseArmCellHeadSlotRuleEnabled
            || bodyRuntimeManaged
            || tco.ResultType is null
            || !(IsGeneralRcValueType(Prune(tco.ResultType)) || OwnsBorrowedTmcListBase(tco, bodyRuntimeManaged)))
        {
            return;
        }

        foreach (((object function, int cellTemp), ArmCellHeadSlot record) in _armCellHeadSlots.ToList())
        {
            if (!ReferenceEquals(record.Body, _inst))
            {
                continue;
            }

            int storeIndex = _inst.FindIndex(instruction => instruction is IrInst.StoreLocal store && store.Source == cellTemp);
            if (storeIndex < 0)
            {
                continue;
            }

            _armCellHeadSlots.Remove((function, cellTemp));
            // The closing runs once the loop's retains are final, so a duplicate that is still a
            // real retain is written to its slot at once; any other retained nothing to release.
            if (DefinitionOf(record.Duplicate) is IrInst.RcDup { RuntimeManaged: true })
            {
                _inst.Insert(storeIndex + 1, new IrInst.StoreLocal(record.Slot, record.Duplicate));
            }
        }
    }
}
