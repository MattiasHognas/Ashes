using Ashes.Frontend;

namespace Ashes.Semantics;

// A successor `let` (`let next = match last with .. in loop(n - 1)(next)`) binds an arena cell that
// owns the references its children hold. The back edge's copy of the cell releases them; on every
// other way out of the `let` they were never released:
//
// - a back edge in the `let`'s body that does not hand the cell on as a successor
//   (`loop(n - 1)(Full(show(next) + "!"))`) releases the cell's children once its own successors
//   are copied;
// - the copy a join makes of the arm the `let` ends (`if n == 1 then next else loop(n - 1)(next)`,
//   or any other value the arm ends with) is followed by the same release.
//
// The cell is told apart at run time: nothing is released when the slot holds a reference-counted
// value, or the very cell a successor's copy of this back edge released. The copies that borrow a
// cell's children instead (withdrawing its retains) do not follow such a `let`'s slot
// (GRC_NO_SUCCESSORLETCELLRELEASE).
public sealed partial class Lowering
{
    private static bool SuccessorLetCellReleaseEnabled
        => RuleSwitches.SUCCESSORLETCELLRELEASE;

    private sealed record SuccessorLetCell(Expr.Let Let, int Slot, TypeRef Type, TcoContext Loop);

    // A function copied for a type is lowered from the same tree as its generic body. The cells found
    // by a `let` or a call of the tree are those of every lowering so far, and their slots are numbers of
    // the body that bound them: the copy's back edge released a slot once for each body, a double
    // release where both numbered it alike (GRC_NO_SUCCESSORLETCELLSOFONEBODY).
    private static IEnumerable<SuccessorLetCell> CellsBoundByLoop(List<SuccessorLetCell> cells, TcoContext? loop)
        => !RuleSwitches.SUCCESSORLETCELLSOFONEBODY
            ? cells
            : cells.Where(cell => ReferenceEquals(cell.Loop, loop));

    private readonly Dictionary<TcoContext, List<SuccessorLetCell>> _successorLetCellsByLoop = new(ReferenceEqualityComparer.Instance);

    // By the first argument of a tail self call the `let`'s body ends with.
    private readonly Dictionary<Expr, List<SuccessorLetCell>> _successorLetCellsByTailCall = new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<Expr.Let, List<SuccessorLetCell>> _successorLetCellsByLet = new(ReferenceEqualityComparer.Instance);

    // The loop whose back edge is being emitted, once its body is lowered.
    private TcoContext? _resolvingBackEdgeLoop;

    private bool IsSuccessorLetCellType(TypeRef type)
        => IsSuccessorLetTupleType(type) || IsSuccessorLetNamedType(type);

    private bool IsSuccessorLetNamedType(TypeRef type)
        => Prune(type) is TypeRef.TNamedType named
            && !CanArenaReset(named)
            && !CanCopyOutAdt(named, out _)
            && CanRuntimeManageTcoAdt(named)
            && SuccessorOwnsItsChildren(named, null);

    private void NoteSuccessorLetCell(Expr.Let let, int slot, TypeRef type)
    {
        if (!SuccessorLetCellReleaseEnabled
            || !SuccessorLetExitKeepEnabled
            || !CanTestRepresentation
            || _tcoCtx is not { } loop
            || !IsSuccessorLetCellType(type))
        {
            return;
        }

        SuccessorLetCell cell = new(let, slot, type, loop);
        if (!_successorLetCellsByLoop.TryGetValue(loop, out List<SuccessorLetCell>? cells))
        {
            cells = [];
            _successorLetCellsByLoop[loop] = cells;
        }

        bool renames = RenamesSuccessorLetCell(slot, cells);
        cells.Add(cell);
        if (renames)
        {
            return;
        }

        if (!_successorLetCellsByLet.TryGetValue(let, out List<SuccessorLetCell>? bound))
        {
            bound = [];
            _successorLetCellsByLet[let] = bound;
        }

        bound.Add(cell);
        NoteTailSelfCallsOfSuccessorLet(let.Body, cell, loop);
    }

    private void NoteTailSelfCallsOfSuccessorLet(Expr body, SuccessorLetCell cell, TcoContext loop)
    {
        switch (body)
        {
            case Expr.If iff:
                NoteTailSelfCallsOfSuccessorLet(iff.Then, cell, loop);
                NoteTailSelfCallsOfSuccessorLet(iff.Else, cell, loop);
                break;
            case Expr.Match match:
                foreach (MatchCase matchCase in match.Cases)
                {
                    HashSet<string> binders = new(StringComparer.Ordinal);
                    CollectPatternBinders(matchCase.Pattern, binders);
                    if (!binders.Contains(loop.SelfName))
                    {
                        NoteTailSelfCallsOfSuccessorLet(matchCase.Body, cell, loop);
                    }
                }

                break;
            case Expr.Let inner when !string.Equals(inner.Name, loop.SelfName, StringComparison.Ordinal):
                NoteTailSelfCallsOfSuccessorLet(inner.Body, cell, loop);
                break;
            // A function the round defines (`let recursive inner j a = .. q .. in loop(i + 1)(n)(inner(0)(st))`)
            // stands between the `let` and the call (GRC_NO_SUCCESSORLETBEHINDLOCALFUNCTION).
            case Expr.LetRecursive function when !string.Equals(function.Name, loop.SelfName, StringComparison.Ordinal)
                && RuleSwitches.SUCCESSORLETBEHINDLOCALFUNCTION:
                NoteTailSelfCallsOfSuccessorLet(function.Body, cell, loop);
                break;
            case Expr.Call call:
                List<Expr> arguments = [];
                if (CollectCallArgs(call, arguments) is Expr.Var root
                    && string.Equals(root.Name, loop.SelfName, StringComparison.Ordinal)
                    && arguments.Count == loop.ParamCount
                    && arguments.Count > 0)
                {
                    if (!_successorLetCellsByTailCall.TryGetValue(arguments[0], out List<SuccessorLetCell>? cells))
                    {
                        cells = [];
                        _successorLetCellsByTailCall[arguments[0]] = cells;
                    }

                    cells.Add(cell);
                }

                break;
        }
    }

    private SuccessorLetCell[] SuccessorLetCellsOfTailCall(TcoContext tco, List<Expr> arguments)
        => arguments.Count > 0 && _successorLetCellsByTailCall.TryGetValue(arguments[0], out List<SuccessorLetCell>? cells)
            ? [.. CellsBoundByLoop(cells, tco)]
            : [];

    // The slots a copy that borrows its cells' children does not follow: a successor `let`'s cell
    // keeps its retains, for the release every way out of the `let` makes.
    private HashSet<int> BorrowingCopyCarrierSlots(HashSet<int> parameterSlots)
    {
        if ((_resolvingBackEdgeLoop ?? _tcoCtx) is not { } loop
            || !_successorLetCellsByLoop.TryGetValue(loop, out List<SuccessorLetCell>? cells))
        {
            return parameterSlots;
        }

        return [.. parameterSlots, .. cells.Select(cell => cell.Slot)];
    }

    // The successor `let`s an arm's value closes: those the arm's body opens with, whose binding
    // every path through the arm has run.
    private List<SuccessorLetCell> SuccessorLetCellsClosedBy(Expr? armBody)
    {
        List<SuccessorLetCell> cells = [];
        while (armBody is Expr.Let let)
        {
            if (_successorLetCellsByLet.TryGetValue(let, out List<SuccessorLetCell>? bound))
            {
                cells.AddRange(CellsBoundByLoop(bound, _tcoCtx));
            }

            armBody = let.Body;
        }

        return cells;
    }

    // An exit answering a number (`let w = (h, t) in if i > 4 then size(w) else loop(i + 1)(w)`)
    // has read the cell and keeps nothing of it (GRC_NO_SCALAREXITLETRELEASE).
    private bool HoldsNoPartOfSuccessorLet(TypeRef resultType)
        => RuleSwitches.SCALAREXITLETRELEASE
            && CanArenaReset(Prune(resultType));

    // A join left as it is still ends the `let`s of an arm that hands it a reference of its own.
    private void ReleaseSuccessorLetCellsBehindOwnedArms(List<JoinArm> arms)
    {
        if (!GeneralRcEnabled || _tcoCtx is null || _successorLetCellsByLet.Count == 0)
        {
            return;
        }

        foreach (JoinArm arm in arms)
        {
            if (arm.Store is { } store && arm.Body is Expr.Let && (IsOwnedJoinArm(arm) || HoldsNoPartOfSuccessorLet(arm.Type)))
            {
                EmitSuccessorLetCellExitReleases(_inst.FindLastIndex(instruction => ReferenceEquals(instruction, store)), arm.Body);
            }
        }
    }

    // A release an exit emitted before the loop's retains were settled: whether the cells own their
    // children is known only at the loop's end, which clears the guard when one borrows a child.
    private sealed record PendingSuccessorLetCellRelease(
        TcoContext Tco,
        int FlagTemp,
        int CellTemp,
        TypeRef Type,
        List<(int Temp, TypeRef.TTuple Type)> Tuples,
        List<(int Temp, TypeRef.TList Type, ArenaConsWords Words)> Lists)
    {
        // The further cells the released value may be (Lowering.ArenaTupleConstructorElement.cs).
        public int[] OtherCells { get; init; } = [];
    }

    private readonly List<PendingSuccessorLetCellRelease> _pendingSuccessorLetCellReleases = [];

    private PendingSuccessorLetCellRelease? _emittingSuccessorLetCellRelease;

    // Emits, right after the store at storeIndex that hands an arm's own value to its join, the
    // release of the cells the arm's `let`s bound. A cell an arena scope closed before the store
    // gave back is left alone.
    private void EmitSuccessorLetCellExitReleases(int storeIndex, Expr? armBody)
    {
        if (_tcoCtx is null || storeIndex < 0)
        {
            return;
        }

        List<SuccessorLetCell> cells = SuccessorLetCellsClosedBy(armBody);
        cells.RemoveAll(cell => !IsSuccessorLetCellType(cell.Type) || !CellOutlivesStore(cell.Slot, storeIndex));
        EmitSuccessorLetCellExitReleasesAt(storeIndex + 1, cells);
    }

    // A `let` whose scope gives its arena back as it ends hands on a value that holds references of
    // its own: the cell is released right before the arena goes.
    private void ReleaseSuccessorLetCellAtScopeEnd(Expr.Let let, int scopeEndStart, bool ownedResult)
    {
        if (!ownedResult
            || !_successorLetCellsByLet.TryGetValue(let, out List<SuccessorLetCell>? bound)
            || CellsBoundByLoop(bound, _tcoCtx).Where(cell => IsSuccessorLetCellType(cell.Type)).ToList() is not { Count: > 0 } cells)
        {
            return;
        }

        int restore = _inst.FindIndex(scopeEndStart, instruction => instruction is IrInst.RestoreArenaState);
        if (restore >= 0)
        {
            EmitSuccessorLetCellExitReleasesAt(restore, cells);
            _letCellsReleasedAtScopeEnd.UnionWith(cells);
        }
    }

    private void EmitSuccessorLetCellExitReleasesAt(int insertIndex, List<SuccessorLetCell> cells)
    {
        if (_tcoCtx is not { } loop || cells.Count == 0)
        {
            return;
        }

        int from = _inst.Count;
        foreach ((SuccessorLetCell cell, TypeRef type) in cells.SelectMany(cell => TuplePartsApart(cell.Type).Select(type => (cell, type))))
        {
            int flagTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(flagTemp, 1));
            int cellTemp = NewTemp();
            Emit(new IrInst.LoadLocal(cellTemp, cell.Slot));
            PendingSuccessorLetCellRelease pending = new(loop, flagTemp, cellTemp, type, [], []);
            _emittingSuccessorLetCellRelease = pending;
            EmitSuccessorLetCellRelease(cellTemp, Prune(type), loop, [], flagTemp);
            _emittingSuccessorLetCellRelease = null;
            _pendingSuccessorLetCellReleases.Add(pending);
        }

        List<IrInst> emitted = _inst.GetRange(from, _inst.Count - from);
        _inst.RemoveRange(from, emitted.Count);
        _inst.InsertRange(insertIndex, emitted);
        ShiftRecordedInstructionIndices(insertIndex - 1, emitted.Count);
    }

    private bool CellOutlivesStore(int slot, int storeIndex)
    {
        int bound = _inst.FindLastIndex(storeIndex, instruction => instruction is IrInst.StoreLocal store && store.Slot == slot);
        if (bound < 0)
        {
            return false;
        }

        for (int index = bound + 1; index <= storeIndex; index++)
        {
            if (_inst[index] is IrInst.RestoreArenaState restore
                && _inst.FindLastIndex(index, instruction => instruction is IrInst.SaveArenaState save && save.CursorLocalSlot == restore.CursorLocalSlot) < bound)
            {
                return false;
            }
        }

        return true;
    }

    // Run at the loop's end, once its retains are settled.
    private void SettleSuccessorLetCellReleases(TcoContext? tco)
    {
        for (int index = _pendingSuccessorLetCellReleases.Count - 1; index >= 0; index--)
        {
            PendingSuccessorLetCellRelease pending = _pendingSuccessorLetCellReleases[index];
            if (!ReferenceEquals(pending.Tco, tco))
            {
                continue;
            }

            _pendingSuccessorLetCellReleases.RemoveAt(index);
            if (WithParameterFieldRetains(pending.Tco, () =>
                pending.Tuples.TrueForAll(tuple => ArenaTupleStoresOwnedElements(tuple.Temp, tuple.Type))
                && pending.Lists.TrueForAll(list => ArenaConsWordsOf(list.Temp, list.Type, [.. pending.Tco.ParamSlots]) == list.Words)
                && pending.OtherCells.Prepend(pending.CellTemp).All(cell => SuccessorLetCellsOwnTheirChildren(cell, pending.Type, pending.Tco))))
            {
                continue;
            }

            int flagIndex = FindLastInstruction(instruction => instruction is IrInst.LoadConstInt flag && flag.Target == pending.FlagTemp);
            if (flagIndex >= 0)
            {
                _inst[flagIndex] = new IrInst.LoadConstInt(pending.FlagTemp, 0);
            }
        }
    }

    // A retain marker the loop's end has yet to settle (make real, or leave an identity), while an
    // exit's release is emitted.
    private bool IsPendingRetainOfExitRelease(int storedTemp)
        => _emittingSuccessorLetCellRelease is not null
            && FindLastInstruction(instruction => instruction is IrInst.RcDup { RuntimeManaged: false } marker && marker.Target == storedTemp) >= 0;

    private void NoteExitReleaseList(int consTemp, TypeRef.TList list, ArenaConsWords words)
        => _emittingSuccessorLetCellRelease?.Lists.Add((consTemp, list, words));

    private void NoteExitReleaseTuple(int tupleTemp, TypeRef.TTuple tuple)
        => _emittingSuccessorLetCellRelease?.Tuples.Add((tupleTemp, tuple));

    // Every value reaching the slot's read is a cell this function built, and each stores, for
    // every heap child, a reference of the cell's own: not a retain left without effect, a bare
    // read of another value's field, a value an owned slot or a let holds, or a borrow.
    private bool SuccessorLetCellsOwnTheirChildren(int cellTemp, TypeRef type, TcoContext loop)
    {
        if (Prune(type) is TypeRef.TTuple tuple)
        {
            return SuccessorTuplesOwnTheirElements(cellTemp, tuple, [.. loop.ParamSlots]);
        }

        if (Prune(type) is not TypeRef.TNamedType named
            || !TryCollectSuccessorCells(cellTemp, [.. loop.ParamSlots], out List<int> cells))
        {
            return false;
        }

        foreach (int cell in cells)
        {
            int allocation = FindLastInstruction(instruction => instruction is IrInst.AllocAdt { RuntimeManaged: false } adt && adt.Target == cell);
            if (allocation < 0
                || named.Symbol.Constructors.FirstOrDefault(candidate => GetConstructorTag(candidate) == ((IrInst.AllocAdt)_inst[allocation]).Tag) is not { } constructor)
            {
                return false;
            }

            foreach (OrdinaryHeapLayoutChild child in GetOwnedOrdinaryHeapChildren(named, constructor))
            {
                if (!CellOwnsChild(cell, child, loop))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private bool CellOwnsChild(int cell, OrdinaryHeapLayoutChild child, TcoContext loop)
        => ConstructionFieldSource(cell, child.Index) is int stored
            && !IsUnrealizedConstructionRetain(stored)
            && !IsBareFieldRead(stored)
            && !IsHeldByOwnedSlot(stored, loop)
            && (!IsDefinedBy<IrInst.Borrow>(stored) || IsOwnedLetBoundArenaTupleChild(stored, child.Type, [.. loop.ParamSlots]));

    // The cell a back edge is releasing, and the children of its constructors it only borrows.
    private (int Cell, HashSet<(int Tag, int Index)> Children)? _borrowedCellChildren;

    // The constructors of a chosen cell hold their children apart from each other: `| Ok(js) ->
    // Ok("r" :: js) | Error(e) -> Error(e)` takes a reference to the list and only reads the text, and
    // judged as one the text kept the list from being released. At a back edge, where the retains are
    // settled, each child is judged by itself and a borrowed one is passed by
    // (GRC_NO_CELLCHILDRENAPART).
    private bool SomeCellChildIsOwned(int cellTemp, TypeRef type, TcoContext loop, out HashSet<(int Tag, int Index)> borrowed)
    {
        borrowed = [];
        if (!RuleSwitches.CELLCHILDRENAPART
            || Prune(type) is not TypeRef.TNamedType named
            || !TryCollectSuccessorCells(cellTemp, [.. loop.ParamSlots], out List<int> cells))
        {
            return false;
        }

        HashSet<(int Tag, int Index)> owned = [];
        foreach (int cell in cells)
        {
            int allocation = FindLastInstruction(instruction => instruction is IrInst.AllocAdt { RuntimeManaged: false } adt && adt.Target == cell);
            if (allocation < 0
                || named.Symbol.Constructors.FirstOrDefault(candidate => GetConstructorTag(candidate) == ((IrInst.AllocAdt)_inst[allocation]).Tag) is not { } constructor)
            {
                return false;
            }

            foreach (OrdinaryHeapLayoutChild child in GetOwnedOrdinaryHeapChildren(named, constructor))
            {
                _ = (CellOwnsChild(cell, child, loop) ? owned : borrowed).Add((GetConstructorTag(constructor), child.Index));
            }
        }

        owned.ExceptWith(borrowed);
        return owned.Count > 0;
    }

    // Releases what the cell a back edge leaves behind owns, all of its children or some.
    private void ReleaseOwnedPartsOfCell(int valueTemp, int cellTemp, TypeRef type, TcoContext loop, List<int> consumed)
    {
        if (SuccessorLetCellsOwnTheirChildren(valueTemp, type, loop))
        {
            EmitSuccessorLetCellRelease(cellTemp, Prune(type), loop, consumed, flagTemp: null);
        }
        else if (SomeCellChildIsOwned(valueTemp, type, loop, out HashSet<(int Tag, int Index)> borrowed))
        {
            _borrowedCellChildren = (cellTemp, borrowed);
            EmitSuccessorLetCellRelease(cellTemp, Prune(type), loop, consumed, flagTemp: null);
            _borrowedCellChildren = null;
        }
    }

    // At a back edge, once its successors are copied: the cells of the `let`s the call sits in.
    private void EmitSuccessorLetCellBackEdgeReleases(PendingTcoReset info)
    {
        if (info.SuccessorLetCells.Length == 0 || !SuccessorLetCellReleaseEnabled)
        {
            return;
        }

        List<int> consumed = [];
        for (int index = 0; index < info.ArgTemps.Length; index++)
        {
            if (Prune(info.ArgTypes[index]) is TypeRef.TNamedType or TypeRef.TTuple
                && !IsTupleAnsweredByCall(info.ArgTemps[index], info.ArgTypes[index]))
            {
                consumed.Add(info.ArgTemps[index]);
            }
        }

        _cellRetainsReleasedOnBackEdge = CellRetainsReleasedByOwners(info, IsArenaCellRetainOwner);
        _cellRetainsReleasedOnBackEdge.UnionWith(TakeParkedCellRetainsReleased(info));
        foreach (SuccessorLetCell cell in info.SuccessorLetCells)
        {
            if (!IsSuccessorLetCellType(cell.Type))
            {
                continue;
            }

            // The copy of this cell's successor already released the dying tuple's elements; the
            // release here would take the same references a second time.
            if (_tupleSuccessorElementsReleasedByCopy.Contains(cell.Slot))
            {
                continue;
            }

            int cellTemp = NewTemp();
            Emit(new IrInst.LoadLocal(cellTemp, cell.Slot));
            foreach (TypeRef type in TuplePartsApart(cell.Type))
            {
                ReleaseOwnedPartsOfCell(cellTemp, cellTemp, type, info.Tco, consumed);
            }
        }

        _cellRetainsReleasedOnBackEdge = [];
    }

    private void EmitSuccessorLetCellRelease(int cellTemp, TypeRef type, TcoContext loop, List<int> consumedTemps, int? flagTemp)
    {
        NoteSuccessorCopyLoop(LoopParametersOf(loop));
        string doneLabel = NewLabel("rc_let_cell_release_done");
        if (flagTemp is int flag)
        {
            Emit(new IrInst.JumpIfFalse(flag, doneLabel));
        }

        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        foreach (int other in consumedTemps
                     .Where(candidate => !ConsumedWordAliasLeavesGuard || !ConsumedTempCarriesCellWord(candidate, cellTemp))
                     .Prepend(zeroTemp))
        {
            int differsTemp = NewTemp();
            Emit(new IrInst.CmpIntNe(differsTemp, cellTemp, other));
            Emit(new IrInst.JumpIfFalse(differsTemp, doneLabel));
        }

        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, cellTemp));
        string arenaLabel = NewLabel("rc_let_cell_in_arena");
        Emit(new IrInst.JumpIfFalse(countedTemp, arenaLabel));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(arenaLabel));
        if (type is TypeRef.TTuple tuple)
        {
            EmitArenaTupleElementsRelease(cellTemp, tuple);
        }
        else if (type is TypeRef.TNamedType named)
        {
            EmitSuccessorLetNamedCellRelease(cellTemp, named, doneLabel);
        }

        Emit(new IrInst.Label(doneLabel));
    }

    // The alias rule answers a successor copy that leaves the cell's children to this release. A
    // copy that keeps its move's own releases (GRC_NO_CALLERASKEDCHILDRELEASEKEPT) has released them,
    // so the guard keeps comparing the cell against the word handed on.
    private static bool ConsumedWordAliasLeavesGuard
        => RuleSwitches.CONSUMEDWORDALIAS && !RuleSwitches.CALLERASKEDCHILDRELEASEKEPT;

    // Whether a consumed temp carries the cell's own word: a back-edge argument is handed on as a
    // borrow of the cell slot's load, so tracing its word back through borrows lands on a load of
    // that same slot. Such a temp is not another holder of the children — counting it in the
    // differs guard would compare the cell against itself and release nothing (GRC_NO_CONSUMEDWORDALIAS).
    private bool ConsumedTempCarriesCellWord(int other, int cellTemp)
    {
        int cellSlot = FindLastInstruction(instruction =>
            instruction is IrInst.LoadLocal { Target: var loadTarget } && loadTarget == cellTemp) is int index
                ? ((IrInst.LoadLocal)_inst[index]).Slot
                : -1;

        var visited = new HashSet<int>();
        var pending = new Stack<int>();
        pending.Push(other);
        while (pending.Count > 0)
        {
            int temp = pending.Pop();
            if (!visited.Add(temp))
            {
                continue;
            }

            int definition = FindLastInstruction(instruction =>
                instruction is IrInst.Borrow { Target: var borrowTarget } && borrowTarget == temp);
            if (definition >= 0)
            {
                pending.Push(((IrInst.Borrow)_inst[definition]).SourceTemp);
                continue;
            }

            definition = FindLastInstruction(instruction =>
                instruction is IrInst.LoadLocal { Target: var loadTarget } && loadTarget == temp);
            return definition >= 0 && ((IrInst.LoadLocal)_inst[definition]).Slot == cellSlot;
        }

        return false;
    }

    private void EmitSuccessorLetNamedCellRelease(int cellTemp, TypeRef.TNamedType named, string doneLabel)
    {
        if (named.Symbol.Constructors.Count == 1)
        {
            EmitSuccessorLetCellChildrenRelease(cellTemp, named, named.Symbol.Constructors[0]);
        }
        else
        {
            int tagTemp = NewTemp();
            Emit(new IrInst.GetAdtTag(tagTemp, cellTemp));
            List<(long Tag, string Label)> cases = named.Symbol.Constructors
                .Select(constructor => ((long)GetConstructorTag(constructor), NewLabel("rc_let_cell_release")))
                .ToList();
            Emit(new IrInst.SwitchTag(tagTemp, cases, cases[0].Label));
            for (int index = 0; index < cases.Count; index++)
            {
                Emit(new IrInst.Label(cases[index].Label));
                EmitSuccessorLetCellChildrenRelease(cellTemp, named, named.Symbol.Constructors[index]);
                Emit(new IrInst.Jump(doneLabel));
            }
        }
    }

    private void EmitSuccessorLetCellChildrenRelease(int cellTemp, TypeRef.TNamedType named, ConstructorSymbol constructor)
    {
        foreach (OrdinaryHeapLayoutChild child in GetOwnedOrdinaryHeapChildren(named, constructor))
        {
            if (IsCellChildReleasedByOwner(cellTemp, child.Index)
                || (_borrowedCellChildren is { } partial && partial.Cell == cellTemp && partial.Children.Contains((GetConstructorTag(constructor), child.Index))))
            {
                continue;
            }

            int childTemp = NewTemp();
            Emit(new IrInst.GetAdtField(childTemp, cellTemp, child.Index, IsTaglessConstructor(constructor)));
            if (!TryEmitArenaTupleChildRelease(cellTemp, constructor, child.Index, childTemp, child.Type, namedSuccessor: true)
                && !TryEmitArenaListChildRelease(cellTemp, constructor, child.Index, childTemp, child.Type, namedSuccessor: true))
            {
                EmitRuntimeManagedTcoSourceChildRelease(childTemp, child.Type);
            }
        }
    }
}
