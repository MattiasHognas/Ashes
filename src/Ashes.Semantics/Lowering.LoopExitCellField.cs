namespace Ashes.Semantics;

/// <summary>
/// The references a loop's result takes to the loop's parameters when it stays in the arena because
/// a type with a function field the closure data gate declines is somewhere in it (<c>if i == n then
/// Jobs(prev) :: acc else ..</c>, <c>([Jobs(prev)], [label])</c>, <c>All([Jobs(prev)])([older, last])</c>).
/// No copy at the return takes such a reference over, an arena cell releases nothing, and the exit
/// releases the parameters' own references alone. At the return the arena cells the result is made of
/// are walked, whatever form each has, and every such reference gets an owned slot, handed to the
/// caller with the result as the owner of a replaced cell's field is
/// (Lowering.ReplacedCellRetainedField.cs, <c>GRC_NO_LOOPEXITCELLFIELD</c>).
/// </summary>
public sealed partial class Lowering
{
    private static bool LoopExitCellFieldEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_LOOPEXITCELLFIELD") is null;

    // The slots given to such a reference, until the function's retains are final.
    private readonly List<(List<IrInst> Body, int Slot, int RetainedTemp)> _loopExitRetainOwners = [];

    private void HandLoopExitRetainsToOwnedSlots(int resultTemp, TypeRef resultType, bool inLoop)
    {
        if (!LoopExitCellFieldEnabled
            || !GeneralRcEnabled
            || !inLoop
            || _inCoroutineBody
            || (_tcoCtx ?? _generalRcBackEdgeLoop) is not { TmcShapePresent: false } tco
            || !(ResultHandsKeptOwnersOver(resultType) || IsClosureResultWithOwners(resultType))
            || Prune(resultType) is TypeRef.TFun)
        {
            return;
        }

        HashSet<int> visited = [];
        List<(int Retained, TypeRef Type)> references = [];
        Stack<int> pending = new([resultTemp]);
        while (pending.TryPop(out int temp))
        {
            if (!visited.Add(temp))
            {
                continue;
            }

            if (IsArenaCell(temp))
            {
                PushStoredWords(temp, pending);
            }
            else if (DefinitionOf(temp) is IrInst.RcDup { RuntimeManaged: true } retain)
            {
                if (LoopParameterReadBy(retain.SourceTemp, tco) is { } type)
                {
                    references.Add((temp, type));
                }
            }
            else
            {
                PushCarriedValues(temp, tco, pending);
            }
        }

        AddReferencesBehindMatchedParts(visited, tco, references);
        foreach ((int retained, TypeRef type) in references)
        {
            KeepLoopExitRetainOwned(retained, type);
        }
    }

    private void PushStoredWords(int cellTemp, Stack<int> pending)
    {
        foreach (IrInst instruction in _inst)
        {
            switch (instruction)
            {
                case IrInst.SetAdtField field when field.Ptr == cellTemp:
                    pending.Push(field.Source);
                    break;
                case IrInst.StoreMemOffset store when store.BasePtr == cellTemp:
                    pending.Push(store.Source);
                    break;
            }
        }
    }

    // A borrow, or the slot a join writes: more than once, or, where the other arm is the self call,
    // once and right before the jump to the join or its label. A slot only the result reads is the way
    // out of a let (`let c = mk(3) in (c, a)`, the let's own closure released between the store and the
    // read): nothing but the result holds its cell (GRC_NO_LOOPEXITLETRESULT). Any other slot is a name
    // a let bound, whose cell may have been built on a round that went on and be held by the loop's own
    // state: it is left out.
    private void PushCarriedValues(int temp, TcoContext tco, Stack<int> pending)
    {
        switch (DefinitionOf(temp))
        {
            case IrInst.Borrow borrow:
                pending.Push(borrow.SourceTemp);
                break;
            case IrInst.LoadLocal load when !tco.ParamSlots.Contains(load.Slot):
                List<int> stores = [.. Enumerable.Range(0, _inst.Count).Where(index => _inst[index] is IrInst.StoreLocal store && store.Slot == load.Slot)];
                if (stores.Count > 1
                    || (stores.Count == 1 && stores[0] + 1 < _inst.Count && _inst[stores[0] + 1] is IrInst.Jump or IrInst.Label)
                    || (stores.Count == 1 && IsReadByResultOnly(temp, load.Slot)))
                {
                    stores.ForEach(index => pending.Push(((IrInst.StoreLocal)_inst[index]).Source));
                }

                break;
        }
    }

    // The references to the loop's parameters in the arena cells a name of the round holds that the
    // result is read from: its parts were matched out of the cell (`let t = (c, b) in match t with
    // | (f, g) -> if n <= 0 then (f, g) else go(n - 1)(b)(a)`), or the cell is the result and was
    // matched as well. Where no successor of a back edge is read from such a reference, it is the
    // result's alone, whichever parts the result takes (GRC_NO_LOOPEXITMATCHEDPART).
    private void AddReferencesBehindMatchedParts(IEnumerable<int> resultTemps, TcoContext tco, List<(int Retained, TypeRef Type)> references)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_LOOPEXITMATCHEDPART") is not null)
        {
            return;
        }

        HashSet<int> visited = [];
        Stack<int> pending = new(resultTemps);
        List<(int Retained, TypeRef Type)> matched = [];
        while (pending.TryPop(out int temp))
        {
            if (!visited.Add(temp))
            {
                continue;
            }

            switch (DefinitionOf(temp))
            {
                case IrInst.Borrow borrow:
                    pending.Push(borrow.SourceTemp);
                    break;
                case IrInst.LoadLocal load when !tco.ParamSlots.Contains(load.Slot):
                    foreach (IrInst.StoreLocal store in _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == load.Slot))
                    {
                        pending.Push(store.Source);
                    }

                    break;
                case IrInst.LoadMemOffset part:
                    pending.Push(part.BasePtr);
                    break;
                case IrInst.GetAdtField part:
                    pending.Push(part.Ptr);
                    break;
                case IrInst.RcDup { RuntimeManaged: true } retain when LoopParameterReadBy(retain.SourceTemp, tco) is { } type:
                    matched.Add((temp, type));
                    break;
                case not null when IsArenaCell(temp):
                    PushStoredWords(temp, pending);
                    break;
            }
        }

        if (matched.Count == 0)
        {
            return;
        }

        HashSet<int> handedOn = [];
        _ = LocalSlotsReachingTemps(
            _pendingTcoResets.Values
                .Where(edge => ReferenceEquals(edge.Tco, tco))
                .SelectMany(edge => edge.ArgTemps.Where((_, index) => !CanArenaReset(Prune(edge.ArgTypes[index])))),
            visitedTemps: handedOn);
        references.AddRange(matched.Where(reference => !handedOn.Contains(reference.Retained)
            && !references.Exists(known => known.Retained == reference.Retained)));
    }

    // The slot's one read is handed on once, on the way to the result, or is the result itself, which
    // nothing reads yet.
    private bool IsReadByResultOnly(int temp, int slot)
        => Environment.GetEnvironmentVariable("GRC_NO_LOOPEXITLETRESULT") is null
            && ReadersBesideRelease(temp) <= 1
            && _inst.OfType<IrInst.LoadLocal>().Where(read => read.Slot == slot && read.Target != temp).All(read => IsReadToReleaseOnly(read.Target));

    // The end of a name's scope reads its slot to release it, which does nothing to an arena value.
    private bool IsReadToReleaseOnly(int temp)
        => UseCountOfTemp(temp) > 0 && ReadersBesideRelease(temp) == 0;

    private int ReadersBesideRelease(int temp)
        => _inst.Count(instruction => !(instruction is IrInst.RcDrop { RuntimeManaged: false } release && release.SourceTemp == temp)
            && StateMachineTransform.GetUsedTemps(instruction).Contains(temp));

    // The slots given to a reference only the result can reach, by loop. A cell built ahead of the
    // exit's test (`let t = (let c = mk(n) in (c, a)) in if n <= 0 then t else go(n - 1)(b)(a)`) takes
    // one on every round, and on a round that goes on the cell is dead: the back edge releases the
    // slot, empty where the round built none. The loop's parameters keep references of their own.
    private readonly Dictionary<TcoContext, List<GeneralRcOwnedSlot>> _exitOnlyRetainSlots = new(ReferenceEqualityComparer.Instance);

    private void NoteExitOnlyRetainSlot(TcoContext tco, GeneralRcOwnedSlot owned)
    {
        if (!_exitOnlyRetainSlots.TryGetValue(tco, out List<GeneralRcOwnedSlot>? slots))
        {
            slots = [];
            _exitOnlyRetainSlots[tco] = slots;
        }

        slots.Add(owned);
    }

    private void ReleaseExitOnlyRetains(TcoContext tco)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_EXITONLYRETAINRELEASE") is null
            && _exitOnlyRetainSlots.TryGetValue(tco, out List<GeneralRcOwnedSlot>? slots))
        {
            EmitGeneralRcOwnedSlotDrops(slots);
        }
    }

    // The type of the loop parameter the temp is a read of.
    private TypeRef? LoopParameterReadBy(int temp, TcoContext tco)
        => DefinitionOf(temp) switch
        {
            IrInst.Borrow borrow => LoopParameterReadBy(borrow.SourceTemp, tco),
            IrInst.LoadLocal load when tco.ParamSlots.IndexOf(load.Slot) is >= 0 and int index
                && tco.ParamTypes.TryGetValue(index, out TypeRef? type)
                && !ContainsUnresolvedLayoutType(Prune(type), []) => Prune(type),
            _ => null,
        };

    private void KeepLoopExitRetainOwned(int retained, TypeRef type)
    {
        // A slot that owns the reference already is handed over too.
        GeneralRcOwnedSlot? owner = _generalRcOwnedSlots.Find(owned =>
            _inst.Exists(instruction => instruction is IrInst.StoreLocal store && store.Slot == owned.Slot && store.Source == retained));
        if (owner is not null)
        {
            _ = _replacedCellFieldSlots.Add((_inst, owner.Slot));
            return;
        }

        // A write of the reference still to be settled (KeepLoopResultLiteralParameterRetainOwned) is
        // for a copy of the result, which this one has none of: the reference gets the one owner here.
        _ = _pendingArmCellHeadWrites.RemoveAll(write => ReferenceEquals(write.Body, _inst) && write.Duplicate == retained);
        int index = _inst.FindIndex(instruction => instruction is IrInst.RcDup duplicate && duplicate.Target == retained);
        int ownedSlot = NewLocal();
        _inst.Insert(index + 1, new IrInst.StoreLocal(ownedSlot, retained));
        ShiftRecordedInstructionIndices(index, 1);
        _generalRcOwnedSlots.Add(new GeneralRcOwnedSlot(ownedSlot, type, Loop: null, Branches: []));
        _ = _replacedCellFieldSlots.Add((_inst, ownedSlot));
        _loopExitRetainOwners.Add((_inst, ownedSlot, retained));
        if ((_tcoCtx ?? _generalRcBackEdgeLoop) is { } tco)
        {
            NoteExitOnlyRetainSlot(tco, _generalRcOwnedSlots[^1]);
        }
    }

    // Once the function's retains are final: a retain a later rule withdrew leaves its slot empty.
    private void SettleLoopExitRetainOwners()
    {
        foreach ((List<IrInst> body, int slot, int retained) in _loopExitRetainOwners.Where(owner => ReferenceEquals(owner.Body, _inst)).ToList())
        {
            if (DefinitionOf(retained) is not IrInst.RcDup { RuntimeManaged: true })
            {
                int index = body.FindIndex(instruction => instruction is IrInst.StoreLocal store && store.Slot == slot && store.Source == retained);
                body[index] = new IrInst.LoadConstInt(NewTemp(), 0);
            }
        }

        _loopExitRetainOwners.RemoveAll(owner => ReferenceEquals(owner.Body, _inst));
    }
}
