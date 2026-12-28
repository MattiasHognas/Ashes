using Ashes.Frontend;

namespace Ashes.Semantics;

// An arena cell built for a loop's successor or result holds retains its construction made for the
// loop-parameter reads it stores (`RetainRuntimeManagedTcoConstructorArguments`,
// `DuplicateTcoParameterReadForAggregate`). Each retain is balanced by one release or by none:
//
// - A successor whose copy releases the dying cell's children (a record literal built at the
//   self-call) releases exactly the children the construction retained. A child the construction
//   only borrowed (a retain marker finalization left an identity, say a pattern binding matched
//   out of a parameter kept in the arena) is not released.
// - A cell a normalizer copies instead (a record update successor, a let-bound successor, a loop's
//   result), or one built only to be matched, borrows its children: the copy takes references of
//   its own before the loop parameter is released, so the construction's retain of a parameter
//   read is withdrawn, provided the cell holds that retain's only reference and no path releases
//   the parameter earlier.
// - A retain such a copied successor holds of anything else (a head matched out of a list the loop
//   releases before the back edge) keeps its child alive until the copy takes its own reference, and
//   is released right after that copy.
//
// The retains are read back from the instructions that built the cell, which by the time a back
// edge or a function's result is emitted carry their final, finalized form.
public sealed partial class Lowering
{
    /// <summary>
    /// The index of the last instruction of the function being lowered that <paramref name="matches"/>,
    /// or -1.
    /// </summary>
    private int FindLastInstruction(Func<IrInst, bool> matches)
    {
        for (int index = _inst.Count - 1; index >= 0; index--)
        {
            if (matches(_inst[index]))
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>
    /// The temp the construction of <paramref name="cellTemp"/> stored into field
    /// <paramref name="fieldIndex"/>, when that cell was built by this function; otherwise null.
    /// </summary>
    private int? ConstructionFieldSource(int cellTemp, int fieldIndex)
    {
        int index = FindLastInstruction(instruction =>
            instruction is IrInst.SetAdtField field && field.Ptr == cellTemp && field.FieldIndex == fieldIndex);
        return index >= 0 ? ((IrInst.SetAdtField)_inst[index]).Source : null;
    }

    /// <summary>
    /// The temp the construction of the list or tuple cell <paramref name="cellTemp"/> stored at
    /// <paramref name="offsetBytes"/>, when that cell was built by this function; otherwise null.
    /// </summary>
    private int? ConstructionWordSource(int cellTemp, int offsetBytes)
    {
        int index = FindLastInstruction(instruction =>
            instruction is IrInst.StoreMemOffset store && store.BasePtr == cellTemp && store.OffsetBytes == offsetBytes);
        return index >= 0 ? ((IrInst.StoreMemOffset)_inst[index]).Source : null;
    }

    /// <summary>
    /// True when <paramref name="storedTemp"/> is a retain the construction emitted that finalization
    /// left without effect: a retain marker never made real, or a pending field retain whose flag
    /// was zeroed. The cell only borrows such a child.
    /// </summary>
    private bool IsUnrealizedConstructionRetain(int storedTemp)
    {
        int index = FindLastInstruction(instruction => instruction switch
        {
            IrInst.RcDup duplicate => duplicate.Target == storedTemp,
            IrInst.LoadLocal load => load.Target == storedTemp,
            _ => false,
        });
        return index >= 0 && _inst[index] switch
        {
            IrInst.RcDup duplicate => !duplicate.RuntimeManaged,
            IrInst.LoadLocal => PendingFieldRetainFlagIndex(index) is int flagIndex
                && _inst[flagIndex] is IrInst.LoadConstInt { Value: 0 },
            _ => false,
        };
    }

    /// <summary>
    /// For the reload at <paramref name="reloadIndex"/> that ends a pending constructor field retain
    /// (<see cref="EmitPendingRuntimeManagedConstructorFieldRetain"/>), the index of the instruction
    /// defining its flag; otherwise null.
    /// </summary>
    private int? PendingFieldRetainFlagIndex(int reloadIndex)
    {
        if (reloadIndex < 6
            || _inst[reloadIndex] is not IrInst.LoadLocal reload
            || _inst[reloadIndex - 1] is not IrInst.Label done
            || _inst[reloadIndex - 2] is not IrInst.StoreLocal retainedStore
            || _inst[reloadIndex - 3] is not IrInst.RcDup { RuntimeManaged: true } retain
            || _inst[reloadIndex - 4] is not IrInst.JumpIfFalse skip
            || _inst[reloadIndex - 5] is not IrInst.StoreLocal borrowedStore
            || _inst[reloadIndex - 6] is not IrInst.LoadConstInt flag
            || retainedStore.Slot != reload.Slot
            || borrowedStore.Slot != reload.Slot
            || retainedStore.Source != retain.Target
            || !string.Equals(skip.Target, done.Name, StringComparison.Ordinal)
            || skip.CondTemp != flag.Target)
        {
            return null;
        }

        return reloadIndex - 6;
    }
    /// <summary>
    /// The retains the arena cells reaching <paramref name="valueTemp"/> still hold once the
    /// loop-parameter reads among them are withdrawn, each with its field's type: a head matched
    /// out of a parameter the loop releases before the back edge (the walked cell of a list), kept
    /// alive by the cell until the copy takes its own reference. Released right after that copy,
    /// since the arena cell never releases anything. A constructor cell nested in such a cell as a
    /// field (`Node(seen, Item(name))`) is copied by the same normalizer, so its retains are
    /// collected too.
    /// </summary>
    private List<(int Temp, TypeRef Type)> RetainsHeldPastTheCopy(int valueTemp, TypeRef.TNamedType named, IReadOnlyCollection<(int Slot, int ActiveSlot)> parameters)
    {
        List<(int Temp, TypeRef Type)> retains = [];
        if (!RuleSwitches.RELEASEAFTERCOPY)
        {
            return retains;
        }

        HashSet<int> parameterSlots = [.. parameters.Select(parameter => parameter.Slot)];
        var visited = new HashSet<int>();
        foreach (int cell in ArenaCellsCarrying(valueTemp, BorrowingCopyCarrierSlots(parameterSlots)))
        {
            CollectRetainsHeldByCell(cell, named, retains, visited);
        }

        return retains;
    }

    private void CollectRetainsHeldByCell(int cell, TypeRef.TNamedType named, List<(int Temp, TypeRef Type)> retains, HashSet<int> visited)
    {
        int allocation = FindLastInstruction(instruction => instruction is IrInst.AllocAdt adt && adt.Target == cell);
        if (!visited.Add(cell)
            || allocation < 0
            || named.Symbol.Constructors.FirstOrDefault(candidate => GetConstructorTag(candidate) == ((IrInst.AllocAdt)_inst[allocation]).Tag) is not { } constructor)
        {
            return;
        }

        bool nestedCells = RuleSwitches.NESTEDHELDRETAINS;
        foreach (IrInst.SetAdtField field in _inst.OfType<IrInst.SetAdtField>().Where(field => field.Ptr == cell))
        {
            TypeRef fieldType = InstantiateConstructorParameterType(constructor, field.FieldIndex, named);
            int retain = FindLastInstruction(instruction => instruction is IrInst.RcDup duplicate && duplicate.Target == field.Source);
            if (retain >= 0
                && _inst[retain] is IrInst.RcDup { RuntimeManaged: true }
                && TempUseCount(field.Source, retain) == 1)
            {
                retains.Add((field.Source, fieldType));
            }
            else if (nestedCells && Prune(fieldType) is TypeRef.TNamedType nested && IsArenaCell(field.Source))
            {
                CollectRetainsHeldByCell(field.Source, nested, retains, visited);
            }
        }
    }

    /// <summary>
    /// Withdraws the retains of loop-parameter reads that the arena cells reaching
    /// <paramref name="valueTemp"/> were built with, for a copy that borrows those cells' children:
    /// a normalizer's copy takes its own reference to every reference-counted child before the loop
    /// releases its parameters. Each of <paramref name="parameters"/> is a parameter slot with its
    /// active flag, or -1. A retain is withdrawn only when the cell holds its sole reference and the
    /// parameter it reads is not released ahead of the loop's end.
    /// </summary>
    private void WithdrawLoopParameterRetainsOfCopiedCells(int valueTemp, IReadOnlyCollection<(int Slot, int ActiveSlot)> parameters, bool resultCopy = false, string? bodyLabel = null)
    {
        if (parameters.Count == 0 || !RuleSwitches.COPIEDCELLRETAINS)
        {
            return;
        }

        HashSet<int> parameterSlots = [.. parameters.Select(parameter => parameter.Slot)];
        HashSet<int> heldSlots = ParametersHeldToTheEnd(parameters, bodyLabel);
        var visited = new HashSet<int>();
        foreach (int cell in ArenaCellsCarrying(valueTemp, resultCopy ? ResultCopyCarrierSlots(parameterSlots) : BorrowingCopyCarrierSlots(parameterSlots)))
        {
            WithdrawLoopParameterRetainsOfCell(cell, heldSlots, visited, carrierSlots: parameterSlots);
        }
    }

    // A field of a copied arena cell read from a `let` binding of another arena cell
    // (`let rest = head :: matched in Wrap(rest)`) is that cell as surely as a field built in
    // place is: the copy walks it, and its children's retains are withdrawn the same way
    // (`GRC_NO_LETCARRIEDCELLRETAINS`).
    private static bool LetCarriedCellRetainsEnabled =>
        RuleSwitches.LETCARRIEDCELLRETAINS;

    // The cons-cell counterpart of WithdrawLoopParameterRetainsOfCopiedCells: only the head of each
    // arena cell carrying the successor is walked, never its tail. A retain left pending (one the
    // frame's finalize settles) is left to it.
    private void WithdrawLoopParameterRetainsOfCopiedConsHead(int valueTemp, IReadOnlyCollection<(int Slot, int ActiveSlot)> parameters)
    {
        if (parameters.Count == 0)
        {
            return;
        }

        HashSet<int> parameterSlots = [.. parameters.Select(parameter => parameter.Slot)];
        HashSet<int> heldSlots = ParametersHeldToTheEnd(parameters);
        var visited = new HashSet<int>();
        int headOffset = HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListHeadIndex);
        foreach (int cell in ArenaCellsCarrying(valueTemp, BorrowingCopyCarrierSlots(parameterSlots)))
        {
            foreach (IrInst.StoreMemOffset store in _inst.OfType<IrInst.StoreMemOffset>().Where(store => store.BasePtr == cell && store.OffsetBytes == headOffset).ToList())
            {
                if (IsArenaCell(store.Source))
                {
                    WithdrawLoopParameterRetainsOfCell(store.Source, heldSlots, visited, keepPendingRetains: true);
                }
                else if (LetBoundConsHeadCell(store.Source, parameterSlots, BackEdgeCopiedHeadReads(store.Source)) is int letBoundHead)
                {
                    WithdrawLoopParameterRetainsOfCell(letBoundHead, heldSlots, visited, keepPendingRetains: true);
                }
            }
        }
    }

    private static bool SuccessorResetFlagClearEnabled =>
        RuleSwitches.BACKEDGEFLAGRESET;

    // The active-flag clears a self call emits for a root it releases while its pattern-bound
    // successor takes the parameter's place, by function body: the back edge stores the retained
    // successor and sets the flag again, so the parameter is held to the loop's end all the same.
    private readonly Dictionary<List<IrInst>, HashSet<int>> _successorResetActiveFlagClearsByBody =
        new(ReferenceEqualityComparer.Instance);

    private void NoteSuccessorResetActiveFlagClear(int zeroTemp)
    {
        if (!_successorResetActiveFlagClearsByBody.TryGetValue(_inst, out HashSet<int>? temps))
        {
            temps = [];
            _successorResetActiveFlagClearsByBody[_inst] = temps;
        }

        temps.Add(zeroTemp);
    }

    /// <summary>
    /// The parameter slots no path releases ahead of the loop's end: a parameter a self call hands
    /// on as the root of a pattern-bound successor is released there and its active flag cleared,
    /// unless the back edge sets it again for the retained successor.
    /// </summary>
    private HashSet<int> ParametersHeldToTheEnd(IReadOnlyCollection<(int Slot, int ActiveSlot)> parameters, string? bodyLabel = null)
    {
        var zeroTemps = new HashSet<int>();
        var clearedSlots = new HashSet<int>();
        HashSet<int> transientClears = SuccessorResetFlagClearEnabled
            ? _successorResetActiveFlagClearsByBody.GetValueOrDefault(_inst) ?? []
            : [];
        bool inBody = bodyLabel is null;
        foreach (IrInst instruction in _inst)
        {
            switch (instruction)
            {
                case IrInst.Label label when string.Equals(label.Name, bodyLabel, StringComparison.Ordinal):
                    inBody = true;
                    break;
                case IrInst.LoadConstInt { Value: 0 } zero when !transientClears.Contains(zero.Target):
                    zeroTemps.Add(zero.Target);
                    break;
                case IrInst.StoreLocal store when inBody && zeroTemps.Contains(store.Source):
                    clearedSlots.Add(store.Slot);
                    break;
            }
        }

        return [.. parameters
            .Where(parameter => parameter.ActiveSlot < 0 || !clearedSlots.Contains(parameter.ActiveSlot))
            .Select(parameter => parameter.Slot)];
    }

    /// <summary>
    /// The arena cells built by this function whose value reaches <paramref name="valueTemp"/>: the
    /// cell itself, or one a borrow or a local slot (a `let` binding, the join of a `match`) carries
    /// there. A loop parameter's own slot is not followed, since its stores are other iterations'.
    /// A fresh aggregate a value was built from carries its children through the construction's own
    /// stores and its normalized duplicates back to the cells they were made of
    /// (<c>GRC_NO_CONSTRUCTIONCARRIEDCELLRETAINS</c>).
    /// </summary>
    private List<int> ArenaCellsCarrying(int valueTemp, HashSet<int> parameterSlots)
    {
        var cells = new List<int>();
        var visited = new HashSet<int>();
        var pending = new Stack<int>();
        pending.Push(valueTemp);
        while (pending.Count > 0)
        {
            int temp = pending.Pop();
            if (!visited.Add(temp))
            {
                continue;
            }

            if (IsArenaCell(temp))
            {
                cells.Add(temp);
                continue;
            }

            int index = FindLastInstruction(instruction =>
                instruction is IrInst.Borrow borrow && borrow.Target == temp
                    || instruction is IrInst.LoadLocal load && load.Target == temp
                    || ConstructionCarriedCellRetainsEnabled
                        && (instruction is IrInst.Alloc alloc && alloc.Target == temp
                            || instruction is IrInst.AllocAdt adt && adt.Target == temp
                            || instruction is IrInst.RcDup duplicate && duplicate.Target == temp));
            switch (index >= 0 ? _inst[index] : null)
            {
                case IrInst.Borrow borrow:
                    pending.Push(borrow.SourceTemp);
                    break;
                case IrInst.LoadLocal load when !parameterSlots.Contains(load.Slot):
                    foreach (IrInst instruction in _inst)
                    {
                        if (instruction is IrInst.StoreLocal store && store.Slot == load.Slot)
                        {
                            pending.Push(store.Source);
                        }
                    }

                    break;
                case IrInst.RcDup duplicate when ConstructionCarriedCellRetainsEnabled:
                    // A normalized copy carries the cell it was made of.
                    pending.Push(duplicate.SourceTemp);
                    break;
                case IrInst.Alloc or IrInst.AllocAdt when ConstructionCarriedCellRetainsEnabled:
                    PushConstructionChildren(temp, pending);
                    break;
            }
        }

        return cells;
    }

    // A fresh aggregate carries the cells its fields and words store.
    private void PushConstructionChildren(int cellTemp, Stack<int> pending)
    {
        foreach (IrInst instruction in _inst)
        {
            if (instruction is IrInst.SetAdtField field && field.Ptr == cellTemp)
            {
                pending.Push(field.Source);
            }
            else if (instruction is IrInst.StoreMemOffset store && store.BasePtr == cellTemp)
            {
                pending.Push(store.Source);
            }
        }
    }

    // A value built as a fresh aggregate carries its arena children through the construction's own
    // stores, so their loop-parameter retains are collected and withdrawn like a let-carried cell's.
    private static bool ConstructionCarriedCellRetainsEnabled =>
        RuleSwitches.CONSTRUCTIONCARRIEDCELLRETAINS;

    // A constructed cell's counted field children are released where the cell is copied: once the
    // copy carries its own references, the source's die with it (GRC_NO_CONSTRUCTEDFIELDCHILDRETAIN).
    private static bool ConstructedFieldChildRetainEnabled =>
        RuleSwitches.CONSTRUCTEDFIELDCHILDRETAIN;

    private void WithdrawLoopParameterRetainsOfCell(int cellTemp, HashSet<int> heldSlots, HashSet<int> visited, bool keepPendingRetains = false, HashSet<int>? carrierSlots = null)
    {
        if (!visited.Add(cellTemp))
        {
            return;
        }

        var stored = new List<int>();
        foreach (IrInst instruction in _inst)
        {
            switch (instruction)
            {
                case IrInst.SetAdtField field when field.Ptr == cellTemp:
                    stored.Add(field.Source);
                    break;
                case IrInst.StoreMemOffset store when store.BasePtr == cellTemp:
                    stored.Add(store.Source);
                    break;
            }
        }

        foreach (int value in stored)
        {
            if (WithdrawLoopParameterRetain(value, heldSlots, keepPendingRetains))
            {
                continue;
            }

            if (IsArenaCell(value))
            {
                WithdrawLoopParameterRetainsOfCell(value, heldSlots, visited, keepPendingRetains, carrierSlots);
            }
            else if (carrierSlots is not null && LetCarriedCellRetainsEnabled)
            {
                foreach (int carried in ArenaCellsCarrying(value, carrierSlots))
                {
                    WithdrawLoopParameterRetainsOfCell(carried, heldSlots, visited, keepPendingRetains, carrierSlots);
                }
            }
        }
    }

    private bool IsArenaCell(int temp)
        => FindLastInstruction(instruction => instruction switch
        {
            IrInst.AllocAdt { RuntimeManaged: false } cell => cell.Target == temp,
            IrInst.Alloc { RuntimeManaged: false } cell => cell.Target == temp,
            IrInst.AllocAdtStack cell => cell.Target == temp,
            _ => false,
        }) >= 0;

    // How many instructions read the temp the instruction at `definitionIndex` defines: every reader
    // follows the definition.
    private int TempUseCount(int temp, int definitionIndex)
    {
        int count = 0;
        for (int index = definitionIndex + 1; index < _inst.Count; index++)
        {
            if (StateMachineTransform.GetUsedTemps(_inst[index]).Contains(temp))
            {
                count++;
            }
        }

        return count;
    }

    // A pattern owner's duplicate an arena cell stores (`(irInst, 0)` matched only by its shape) is
    // promoted to a retain like a loop-parameter read's, and the arena cell releases it just as
    // little; it is withdrawn the same way unless a promoted release was paired with it.
    private bool IsWithdrawablePatternOwnerDuplicate(int storedTemp)
        => RuleSwitches.SCRUTINEEOWNERDUPWITHDRAW
            && PatternOwnerAggregateDuplicates.Contains(storedTemp)
            && !ReleasedPatternOwnerDuplicates.Contains(storedTemp);

    // The retains a constructor made of a runtime-managed loop parameter's reads for an arena cell
    // (RetainRuntimeManagedTcoConstructorArguments), by loop. When the cell is the head of a cons
    // successor the back edge copies, the copy takes its own reference, so such a retain is withdrawn
    // even when it may be the empty list: no frame settles it, so it is no pending retain
    // (`GRC_NO_CONSHEADPARAMETERRETAIN`).
    private readonly Dictionary<TcoContext, HashSet<int>> _loopParameterAggregateRetainsByLoop = new(ReferenceEqualityComparer.Instance);

    private void NoteLoopParameterAggregateRetain(int temp)
    {
        if (_tcoCtx is not { } loop)
        {
            return;
        }

        if (!_loopParameterAggregateRetainsByLoop.TryGetValue(loop, out HashSet<int>? temps))
        {
            temps = [];
            _loopParameterAggregateRetainsByLoop[loop] = temps;
        }

        temps.Add(temp);
    }

    // The loop whose back edge is copying a cons head, while its retains are withdrawn.
    private TcoContext? _consHeadWithdrawLoop;

    private bool IsLoopParameterAggregateRetain(int temp)
        => RuleSwitches.CONSHEADPARAMETERRETAIN
            && _consHeadWithdrawLoop is { } loop
            && _loopParameterAggregateRetainsByLoop.TryGetValue(loop, out HashSet<int>? temps)
            && temps.Contains(temp);

    /// <summary>
    /// Withdraws the retain <paramref name="storedTemp"/> names when it reads a parameter of
    /// <paramref name="heldSlots"/> and the cell storing it is its only reader: a real retain becomes
    /// an identity, a pending field retain's flag is zeroed. True when <paramref name="storedTemp"/>
    /// was a retain at all.
    /// </summary>
    private bool WithdrawLoopParameterRetain(int storedTemp, HashSet<int> heldSlots, bool keepPendingRetains = false)
    {
        int index = FindLastInstruction(instruction => instruction switch
        {
            IrInst.RcDup duplicate => duplicate.Target == storedTemp,
            IrInst.LoadLocal load => load.Target == storedTemp,
            _ => false,
        });
        if (index < 0)
        {
            return false;
        }

        if (_inst[index] is IrInst.RcDup duplicate)
        {
            if (duplicate.RuntimeManaged && !(keepPendingRetains && duplicate.MayBeEmpty && !IsLoopParameterAggregateRetain(storedTemp)) && (ReadsLoopParameter(duplicate.SourceTemp, heldSlots) || IsWithdrawablePatternOwnerDuplicate(storedTemp)) && TempUseCount(storedTemp, index) == 1 && !FeedsArenaListCellTail(storedTemp) && !IsRetainReleasedBehindCellCopy(storedTemp))
            {
                _inst[index] = duplicate with { RuntimeManaged = false, MayBeEmpty = false };
            }

            return true;
        }

        if (PendingFieldRetainFlagIndex(index) is not int flagIndex || (keepPendingRetains && !WithdrawsPendingConsHeadRetain(index)))
        {
            return false;
        }

        var retain = (IrInst.RcDup)_inst[index - 3];
        if (ReadsLoopParameter(retain.SourceTemp, heldSlots) && TempUseCount(storedTemp, index) == 1)
        {
            _inst[flagIndex] = new IrInst.LoadConstInt(((IrInst.LoadConstInt)_inst[flagIndex]).Target, 0)
            {
                Location = _inst[flagIndex].Location,
            };
        }

        return true;
    }

    // True when the retain is what a cell of this function stores in a field whose child the cell's
    // copy already released behind it: that release is the retain's own, so the retain stays real
    // (GRC_NO_CONSTRUCTEDFIELDCHILDRETAIN).
    private bool IsRetainReleasedBehindCellCopy(int storedTemp)
        => ConstructedFieldChildRetainEnabled
            && _childrenReleasedBySuccessorCopy.Any(child => ReferenceEquals(child.Function, TempNoteScopeKey)
                && ConstructionFieldSource(child.Successor, child.Field) == storedTemp);

    // True when the value's reads reach an arena list cell's tail word (directly or through the
    // slot it is stored to): there the cell takes a reference of its own for the tail and
    // releases it where the iteration ends, so the duplicate is not withdrawn — a bare tail read
    // would leave the tail without any owner once the arena cell is reclaimed.
    private bool FeedsArenaListCellTail(int valueTemp)
    {
        HashSet<int> values = [valueTemp];
        HashSet<int> slots = [];
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (IrInst instruction in _inst)
            {
                switch (instruction)
                {
                    case IrInst.StoreLocal store when values.Contains(store.Source):
                        changed |= slots.Add(store.Slot);
                        break;
                    case IrInst.LoadLocal load when slots.Contains(load.Slot):
                        changed |= values.Add(load.Target);
                        break;
                    case IrInst.Borrow borrow when values.Contains(borrow.SourceTemp):
                        changed |= values.Add(borrow.Target);
                        break;
                }
            }
        }

        int tailOffset = HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex);
        foreach (IrInst instruction in _inst)
        {
            if (instruction is IrInst.StoreMemOffset store
                && store.OffsetBytes == tailOffset
                && values.Contains(store.Source)
                && IsArenaListCellAllocation(store.BasePtr)
                && !IsTupleLiteralCell(store.BasePtr))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// True when <paramref name="temp"/> reads one of <paramref name="parameterSlots"/> or a field,
    /// at any depth, of one: a value that parameter keeps alive. A provisional copy of a tuple
    /// element whose type was unresolved when the tuple was built is a plain read once that type
    /// turns out not to be a string (ResolveDeferredTupleMaterializations makes it one at the end).
    /// With <paramref name="definitionOf"/> the instructions are asked instead of searched.
    /// </summary>
    private bool ReadsLoopParameter(int temp, HashSet<int> parameterSlots, Func<int, IrInst?>? definitionOf = null)
    {
        for (int hops = 0; hops < 16; hops++)
        {
            int current = temp;
            switch (definitionOf is null ? LastReadInto(current) : definitionOf(current) is { } read && ReadsInto(read, current) ? read : null)
            {
                case IrInst.LoadLocal load:
                    return parameterSlots.Contains(load.Slot);
                case IrInst.Borrow borrow:
                    temp = borrow.SourceTemp;
                    break;
                case IrInst.CopyOutArena copy:
                    temp = copy.SrcTemp;
                    break;
                case IrInst.GetAdtField field:
                    temp = field.Ptr;
                    break;
                default:
                    return false;
            }
        }

        return false;
    }

    private IrInst? LastReadInto(int temp)
    {
        int index = FindLastInstruction(instruction => ReadsInto(instruction, temp));
        return index >= 0 ? _inst[index] : null;
    }

    private bool ReadsInto(IrInst instruction, int temp)
        => instruction switch
        {
            IrInst.Borrow borrow => borrow.Target == temp,
            IrInst.LoadLocal load => load.Target == temp,
            IrInst.GetAdtField field => field.Target == temp,
            IrInst.CopyOutArena { DeferredElementType: { } deferred } copy => copy.DestTemp == temp
                && Prune(deferred) is not TypeRef.TStr
                && RuleSwitches.DEFERREDCOPYREAD,
            _ => false,
        };

    // A pending field retain in the head of a cons successor the back edge copies
    // (`loop(rest)(next)(Slot(annotation = fixed, ..) :: reversed)`, `fixed` a parameter placed on the
    // reference-counted heap only after the cell was built) is no retain a frame settles: nothing but
    // the cell's slot reads it, the copy takes a reference of its own and the arena cell releases
    // nothing, so it is withdrawn like a retain taken outright (`GRC_NO_CONSHEADPENDINGRETAIN`).
    private bool WithdrawsPendingConsHeadRetain(int reloadIndex)
        => RuleSwitches.CONSHEADPENDINGRETAIN
            && _consHeadWithdrawLoop is not null
            && TempUseCount(((IrInst.RcDup)_inst[reloadIndex - 3]).Target, reloadIndex - 3) == 1;

    // Each loop parameter's slot beside its active flag, -1 for one without.
    private static List<(int Slot, int ActiveSlot)> LoopParametersOf(TcoContext tco)
        => [.. tco.ParamSlots.Select(slot => (slot, tco.TryGetRuntimeManagedActiveSlot(slot, out int activeSlot) ? activeSlot : -1))];


    // A fresh aggregate a loop body builds only to match it, with no arm binding a heap-typed part
    // of it, keeps nothing past the match: its cell dies in the arena, so the construction's
    // retains of loop-parameter reads have no release to balance them. They are withdrawn once the
    // loop's placements are final and the retains carry their resolved form.
    private readonly record struct BorrowedScrutinee(TcoContext Tco, int CellTemp);

    private readonly List<BorrowedScrutinee> _borrowedScrutinees = [];

    private void RecordBorrowedScrutinee(Expr.Match match, int valueTemp, TypeRef valueType)
    {
        if (_tcoCtx is TcoContext tco
            && IsFreshAggregateLiteral(match.Value)
            && !match.Cases.Any(matchCase => PatternBindsHeapValue(matchCase.Pattern, valueType) && !BindsOnlyUnusedNames(matchCase)))
        {
            _borrowedScrutinees.Add(new BorrowedScrutinee(tco, valueTemp));
        }
    }

    // A fresh arena cell a loop body hands to a join whose normalization copies it: the copy takes
    // its own reference to every reference-counted child, and the arena cell never releases the
    // retains its construction took of loop-parameter reads, so they are withdrawn like a
    // borrowed scrutinee's. An arm whose value is itself a join (an `if` whose one arm builds the
    // cell) hands over the cells that join carries the same way, and so does an arm built inline as
    // a fresh aggregate (`GRC_NO_CONSTRUCTIONCARRIEDCELLRETAINS`).
    private void RecordJoinCopiedArenaCell(int cellTemp)
    {
        if (_tcoCtx is TcoContext tco
            && (IsArenaCell(cellTemp) || CarriesJoinedArenaCell(cellTemp, tco))
            && RuleSwitches.JOINCOPYWITHDRAW)
        {
            _borrowedScrutinees.Add(new BorrowedScrutinee(tco, cellTemp));
        }
    }

    private bool CarriesJoinedArenaCell(int temp, TcoContext tco)
        => RuleSwitches.NESTEDJOINCOPYWITHDRAW
            && (FindLastInstruction(instruction => instruction is IrInst.LoadLocal load && load.Target == temp) >= 0
                || ConstructionCarriedCellRetainsEnabled
                    && FindLastInstruction(instruction => instruction is IrInst.Alloc alloc && alloc.Target == temp
                        || instruction is IrInst.AllocAdt adt && adt.Target == temp) >= 0)
            && ArenaCellsCarrying(temp, [.. LoopParametersOf(tco).Select(parameter => parameter.Slot)]).Count > 0;

    private void WithdrawBorrowedScrutineeRetains(TcoContext? tco)
    {
        WithdrawNormalizedElementCellRetains(tco);
        for (int index = _borrowedScrutinees.Count - 1; index >= 0; index--)
        {
            BorrowedScrutinee scrutinee = _borrowedScrutinees[index];
            if (!ReferenceEquals(scrutinee.Tco, tco))
            {
                continue;
            }

            _borrowedScrutinees.RemoveAt(index);
            WithdrawLoopParameterRetainsOfCopiedCells(scrutinee.CellTemp, LoopParametersOf(scrutinee.Tco), resultCopy: true);
        }
    }

    /// <summary>
    /// A loop body's `let` binding of an arena cons cell over a pattern-bound list
    /// (`let rest = 0 :: matched in Wrap(rest)`) whose every read is copied onto the
    /// reference-counted heap: the copy shares the reference-counted tail with a reference of its
    /// own, and the arena cell releases nothing, so the pattern-owner duplicate the cell took of
    /// its tail is withdrawn, as a copied successor cell's is. A read that does anything else (a
    /// field of another cell, a call argument, the result) keeps the duplicate.
    /// </summary>
    private void WithdrawLetCopiedCellTailDuplicates(TcoContext? tco)
    {
        if (tco is null
            || !GeneralRcEnabled
            || !RuleSwitches.LETCOPIEDCELLTAILDUP)
        {
            return;
        }

        LetCellScan scan = ScanLetCells();
        foreach ((int slot, List<int> sources) in scan.SlotStores)
        {
            if (sources.Count != 1
                || tco.ParamSlots.Contains(slot)
                || !scan.ArenaCells.Contains(sources[0])
                || !scan.SlotLoads.TryGetValue(slot, out List<int>? loads)
                || !loads.Any(load => ReadIsCopiedOntoHeap(load, scan.Uses, 4))
                || !loads.All(load => ReadIsCopiedOntoHeap(load, scan.Uses, 4) || IsOwnReleaseRead(load, slot, scan.Uses)))
            {
                continue;
            }

            int cell = sources[0];
            foreach (IrInst.StoreMemOffset store in scan.TailStores.Where(store => store.BasePtr == cell))
            {
                if (scan.Duplicates.TryGetValue(store.Source, out int duplicateIndex)
                    && IsWithdrawablePatternOwnerDuplicate(store.Source)
                    && scan.Uses.TryGetValue(store.Source, out List<IrInst>? readers)
                    && readers.Count == 1)
                {
                    var duplicate = (IrInst.RcDup)_inst[duplicateIndex];
                    _inst[duplicateIndex] = duplicate with { RuntimeManaged = false, MayBeEmpty = false };
                }
            }
        }
    }

    /// <summary>
    /// A loop body's `let` binding of an arena aggregate (`let merged = Reach(parts = key :: rest)`)
    /// whose every read is copied onto the reference-counted heap, by a list copy or by the type's
    /// normalizer: the copy takes its own reference to each reference-counted child before the
    /// pattern owners it read are released, and the arena cell releases nothing, so the
    /// pattern-owner duplicates the aggregate and the arena cells nested in it took are withdrawn.
    /// A binding never read keeps nothing either. A read that does anything else keeps them
    /// (`GRC_NO_LETCOPIEDAGGREGATEDUP`).
    /// </summary>
    private void WithdrawLetCopiedAggregateDuplicates(TcoContext? tco)
    {
        if (tco is null
            || !GeneralRcEnabled
            || !RuleSwitches.LETCOPIEDAGGREGATEDUP)
        {
            return;
        }

        LetCellScan scan = ScanLetCells();
        HashSet<string> normalizers = [.. _runtimeManagedAdtNormalizerLabels.Values, .. _sharedNormalizerLabels.Values];
        foreach ((int slot, List<int> sources) in scan.SlotStores)
        {
            if (sources.Count != 1
                || tco.ParamSlots.Contains(slot)
                || !scan.AggregateCells.Contains(sources[0])
                || (scan.SlotLoads.TryGetValue(slot, out List<int>? loads)
                    && !loads.All(load => ReadIsCopiedOntoHeap(load, scan.Uses, 4, normalizers) || IsOwnReleaseRead(load, slot, scan.Uses))))
            {
                continue;
            }

            WithdrawPatternOwnerDuplicatesHeldBy(sources[0], scan, []);
        }
    }

    private void WithdrawPatternOwnerDuplicatesHeldBy(int cell, LetCellScan scan, HashSet<int> visited)
    {
        if (!visited.Add(cell) || !scan.CellStores.TryGetValue(cell, out List<int>? stored))
        {
            return;
        }

        foreach (int source in stored)
        {
            if (scan.Duplicates.TryGetValue(source, out int duplicateIndex)
                && IsWithdrawablePatternOwnerDuplicate(source)
                && scan.Uses.TryGetValue(source, out List<IrInst>? readers)
                && readers.Count == 1)
            {
                var duplicate = (IrInst.RcDup)_inst[duplicateIndex];
                _inst[duplicateIndex] = duplicate with { RuntimeManaged = false, MayBeEmpty = false };
            }
            else if (scan.AggregateCells.Contains(source))
            {
                WithdrawPatternOwnerDuplicatesHeldBy(source, scan, visited);
            }
        }
    }

    private sealed record LetCellScan(
        HashSet<int> ArenaCells,
        HashSet<int> AggregateCells,
        Dictionary<int, int> Duplicates,
        Dictionary<int, List<int>> SlotStores,
        Dictionary<int, List<int>> SlotLoads,
        Dictionary<int, List<IrInst>> Uses,
        List<IrInst.StoreMemOffset> TailStores,
        Dictionary<int, List<int>> CellStores);

    // One pass over the body: its arena cons cells and every arena cell, its runtime retains by
    // index, each slot's stored and loaded temps, each temp's readers, the stores of a cell's tail
    // word, and each cell's stored words and fields.
    private LetCellScan ScanLetCells()
    {
        int tailOffset = HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex);
        var scan = new LetCellScan([], [], [], [], [], [], [], []);
        for (int index = 0; index < _inst.Count; index++)
        {
            IrInst instruction = _inst[index];
            ScanLetCellInstruction(scan, instruction, index, tailOffset);
            foreach (int used in StateMachineTransform.GetUsedTemps(instruction))
            {
                AddScanned(scan.Uses, used, instruction);
            }
        }

        return scan;
    }

    private static void ScanLetCellInstruction(LetCellScan scan, IrInst instruction, int index, int tailOffset)
    {
        switch (instruction)
        {
            case IrInst.Alloc { RuntimeManaged: false } cell:
                scan.ArenaCells.Add(cell.Target);
                scan.AggregateCells.Add(cell.Target);
                break;
            case IrInst.AllocAdt { RuntimeManaged: false } cell:
                scan.AggregateCells.Add(cell.Target);
                break;
            case IrInst.SetAdtField field:
                AddScanned(scan.CellStores, field.Ptr, field.Source);
                break;
            case IrInst.RcDup { RuntimeManaged: true } duplicate:
                scan.Duplicates[duplicate.Target] = index;
                break;
            case IrInst.StoreLocal store:
                AddScanned(scan.SlotStores, store.Slot, store.Source);
                break;
            case IrInst.LoadLocal load:
                AddScanned(scan.SlotLoads, load.Slot, load.Target);
                break;
            case IrInst.StoreMemOffset cellStore:
                AddScanned(scan.CellStores, cellStore.BasePtr, cellStore.Source);
                if (cellStore.OffsetBytes == tailOffset)
                {
                    scan.TailStores.Add(cellStore);
                }

                break;
        }
    }

    private static void AddScanned<T>(Dictionary<int, List<T>> map, int key, T value)
    {
        if (!map.TryGetValue(key, out List<T>? values))
        {
            values = [];
            map[key] = values;
        }

        values.Add(value);
    }

    // A read of the binding only its own lexical release takes, which releases nothing for an
    // arena cell.
    private static bool IsOwnReleaseRead(int temp, int slot, Dictionary<int, List<IrInst>> uses)
        => uses.TryGetValue(temp, out List<IrInst>? readers)
            && readers.All(reader => reader is IrInst.RcDrop drop && drop.OwnerSlot == slot);

    // Whether every reader of `temp` copies it onto the reference-counted heap: a representation
    // test whose reference-counted branch retains and whose other branch copies, or a borrow whose
    // readers do the same. A call of one of `normalizers` on it copies it as well.
    private static bool ReadIsCopiedOntoHeap(int temp, Dictionary<int, List<IrInst>> uses, int depth, HashSet<string>? normalizers = null)
    {
        if (!uses.TryGetValue(temp, out List<IrInst>? readers) || readers.Count == 0)
        {
            return false;
        }

        bool copied = false;
        bool tested = false;
        foreach (IrInst reader in readers)
        {
            switch (reader)
            {
                case IrInst.IsReferenceCounted:
                    tested = true;
                    break;
                case IrInst.RcDup:
                    break;
                case IrInst.CopyOutList { RuntimeManaged: true, Purpose: IrInst.CopyOutPurpose.RcNormalization }:
                    copied = true;
                    break;
                case IrInst.CallKnown call when normalizers is not null && call.ArgTemp == temp && call.EnvTemp != temp && normalizers.Contains(call.FuncLabel):
                    copied = true;
                    break;
                case IrInst.Borrow borrow when depth > 0:
                    if (!ReadIsCopiedOntoHeap(borrow.Target, uses, depth - 1, normalizers))
                    {
                        return false;
                    }

                    copied = true;
                    tested = true;
                    break;
                default:
                    return false;
            }
        }

        return copied && tested;
    }

    /// <summary>
    /// True when <paramref name="pattern"/>, matched against a value of <paramref name="type"/>,
    /// may bind a value that is not a copy type; any shape it cannot see through counts as one.
    /// </summary>
    private bool PatternBindsHeapValue(Pattern pattern, TypeRef type)
    {
        TypeRef pruned = Prune(type);
        switch (pattern)
        {
            case Pattern.Wildcard or Pattern.EmptyList or Pattern.IntLit or Pattern.StrLit or Pattern.RuneLit or Pattern.BoolLit:
                return false;
            case Pattern.Var:
                return !CanArenaReset(pruned);
            case Pattern.As alias:
                return !CanArenaReset(pruned) || PatternBindsHeapValue(alias.Inner, type);
            case Pattern.Or alternatives:
                return alternatives.Alternatives.Any(alternative => PatternBindsHeapValue(alternative, type));
            case Pattern.Tuple tuple when pruned is TypeRef.TTuple tupleType && tupleType.Elements.Count == tuple.Elements.Count:
                return tuple.Elements.Where((element, index) => PatternBindsHeapValue(element, tupleType.Elements[index])).Any();
            case Pattern.Cons cons when pruned is TypeRef.TList list:
                return PatternBindsHeapValue(cons.Head, list.Element) || PatternBindsHeapValue(cons.Tail, pruned);
            case Pattern.Constructor constructor when pruned is TypeRef.TNamedType named:
                return ConstructorPatternBindsHeapValue(named, constructor.Name, constructor.Patterns.Select((field, index) => (index, field)));
            case Pattern.Record record when pruned is TypeRef.TNamedType named && named.Symbol.Constructors.Count == 1:
                List<string> fieldNames = [.. named.Symbol.Constructors[0].DeclaringSyntax.FieldNames];
                return ConstructorPatternBindsHeapValue(
                    named,
                    named.Symbol.Constructors[0].Name,
                    record.Fields.Select(field => (fieldNames.FindIndex(name => string.Equals(name, field.Name, StringComparison.Ordinal)), field.Pattern)));
            // A shape matched against a value whose type is still a variable (a loop generic in it)
            // binds nothing when no part of it names a binder.
            case Pattern.Record or Pattern.Constructor or Pattern.Tuple or Pattern.Cons when pruned is TypeRef.TVar && ShapeOnlyPatternsBindNothingEnabled:
                return !BindsNoName(pattern);
            default:
                return true;
        }
    }

    // An arm whose every binder is left unread (`(Shape { location = loc }, _)` with `loc` unused)
    // keeps nothing of the scrutinee past the match.
    private static bool BindsOnlyUnusedNames(MatchCase matchCase)
        => RuleSwitches.UNUSEDSCRUTINEEBINDER
            && PatternBindings(matchCase.Pattern).All(name =>
                !ExprMentionsName(matchCase.Body, name, 0)
                && (matchCase.Guard is null || !ExprMentionsName(matchCase.Guard, name, 0)));

    private static bool ShapeOnlyPatternsBindNothingEnabled
        => RuleSwitches.SHAPEONLYPATTERN;

    private static bool BindsNoName(Pattern pattern)
        => pattern switch
        {
            Pattern.Wildcard or Pattern.EmptyList or Pattern.IntLit or Pattern.StrLit or Pattern.RuneLit or Pattern.BoolLit => true,
            Pattern.Record record => record.Fields.All(field => BindsNoName(field.Pattern)),
            Pattern.Constructor constructor => constructor.Patterns.All(BindsNoName),
            Pattern.Tuple tuple => tuple.Elements.All(BindsNoName),
            Pattern.Cons cons => BindsNoName(cons.Head) && BindsNoName(cons.Tail),
            Pattern.Or alternatives => alternatives.Alternatives.All(BindsNoName),
            _ => false,
        };

    private bool ConstructorPatternBindsHeapValue(TypeRef.TNamedType named, string constructorName, IEnumerable<(int Index, Pattern Pattern)> fields)
    {
        ConstructorSymbol? constructor = named.Symbol.Constructors.FirstOrDefault(candidate => string.Equals(candidate.Name, constructorName, StringComparison.Ordinal));
        return constructor is null
            || fields.Any(field => field.Index < 0
                || field.Index >= constructor.Arity
                || PatternBindsHeapValue(field.Pattern, InstantiateConstructorParameterType(constructor, field.Index, named)));
    }

}
