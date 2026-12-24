namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool ResultReachedOwnedSlotsEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_RESULTREACHEDSLOTS") is null;

    /// <summary>
    /// The owned slots of <paramref name="ownedSlots"/> a function's result cannot point into: no
    /// value that can flow into the result is read from them. A result outside the contract's types
    /// that holds no part of an owned value leaves that value to be released at the return. A value
    /// whose type no part of an owned value's type occurs in cannot hold it either, whatever flowed
    /// into it (an owned name handed to a call returning an opaque handle, say).
    /// </summary>
    private List<GeneralRcOwnedSlot> OwnedSlotsOutOfResultReach(int resultTemp, TypeRef resultType, List<GeneralRcOwnedSlot> ownedSlots, HashSet<int>? independentTemps = null)
    {
        if (!ResultReachedOwnedSlotsEnabled || ownedSlots.Count == 0)
        {
            return [];
        }

        HashSet<int> visitedTemps = [];
        HashSet<int> reached = LocalSlotsReachingTemps([resultTemp], IndependentOwnedSlots(ownedSlots), independentTemps, visitedTemps);
        AddAliasOwnerRetainsOfReachedAliases(reached, visitedTemps, ownedSlots);
        AddPredecessorsOfReachedSlots(reached, ownedSlots);
        AddOwnedClosureParameterSlotsOfReachedParameters(reached);
        AddKeptListsOfReachedSlots(reached, ownedSlots);
        return [.. ownedSlots.Where(owned => !reached.Contains(owned.Slot) || !ResultTypeMayHoldPartOf(resultType, owned.Type))];
    }

    private static bool KeptListReachRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_KEPTLISTREACH") is null;

    // The list keeping a call's results until the function returns (KeepGeneralRcCallResultUntilExit)
    // holds every value its slot was stored: this iteration's, which the reach walk finds in the
    // slot, and each earlier one, which flowed the same way through an arena-kept loop parameter
    // the walk does not follow back. A result reaching the slot points into the kept values (a
    // loop-carried arena record holding a part of one, returned as it is), so the list is not
    // released behind it.
    private static void AddKeptListsOfReachedSlots(HashSet<int> reached, List<GeneralRcOwnedSlot> ownedSlots)
    {
        if (!KeptListReachRuleEnabled)
        {
            return;
        }

        foreach (GeneralRcOwnedSlot owned in ownedSlots)
        {
            if (owned.KeptOf >= 0 && reached.Contains(owned.KeptOf))
            {
                reached.Add(owned.Slot);
            }
        }
    }

    private static bool ReachedPredecessorRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_REACHEDPREDECESSOR") is null;

    // A predecessor slot holds what its owned slot held in an earlier iteration, and that value flowed
    // on the way this iteration's does, through a loop parameter the reach walk does not follow back
    // (`acc |> expandedArms(expand(pattern)(environment)) |> loop(rest)`: each iteration's expanded
    // patterns end up in the accumulator). A result reaching the owned slot reaches its predecessor
    // too, so the earlier value is not released while the result still holds its parts.
    private static void AddPredecessorsOfReachedSlots(HashSet<int> reached, List<GeneralRcOwnedSlot> ownedSlots)
    {
        if (!ReachedPredecessorRuleEnabled)
        {
            return;
        }

        foreach (GeneralRcOwnedSlot owned in ownedSlots)
        {
            if (owned.Predecessor && owned.Origin >= 0 && reached.Contains(owned.Origin))
            {
                reached.Add(owned.Slot);
            }
        }
    }

    private static bool AliasOwnerReachRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_ALIASOWNERREACH") is null;

    // The reference an escaping arena alias keeps of an owner it borrows sits in a slot of its own,
    // which no value flowing into the result is read from: the alias points at the owner's value
    // while the slot alone holds it. A result reaching the alias reaches that slot, so the owner is
    // not released while the result still points into it. The owners a callee handed over for its
    // arena result sit the same way beside that result, which points into them.
    private static void AddAliasOwnerRetainsOfReachedAliases(HashSet<int> reached, HashSet<int> visitedTemps, List<GeneralRcOwnedSlot> ownedSlots)
    {
        foreach (GeneralRcOwnedSlot owned in ownedSlots)
        {
            if ((owned.AliasTemp >= 0 && visitedTemps.Contains(owned.AliasTemp))
                || (owned.HandedOwnersOf >= 0 && visitedTemps.Contains(owned.HandedOwnersOf)))
            {
                reached.Add(owned.Slot);
            }
        }
    }

    private static bool IndependentOwnedSlotsEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_INDEPENDENTOWNEDSLOTS") is null;

    // The owned slots holding a call result of the contract's types: the value holds references of
    // its own, so what reaches the result through it ends there, and the arguments its call
    // borrowed are not reached through it.
    private HashSet<int> IndependentOwnedSlots(List<GeneralRcOwnedSlot> ownedSlots)
        => IndependentOwnedSlotsEnabled
            ? [.. ownedSlots.Where(owned => !owned.Predecessor && IsGeneralRcValueType(owned.Type)).Select(owned => owned.Slot)]
            : [];

    private static bool OwnedTupleResultEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_OWNEDTUPLERESULT") is null;

    /// <summary>
    /// Whether a tuple result that holds a part of an owned value is placed on the
    /// reference-counted heap at the return: each element the owned values hold is retained into
    /// it, the others copied, so the owned slots are released behind it and their parts live on in
    /// the result, as a move. A tuple a runtime-managed parent can own outright qualifies; one with
    /// an element of unresolved layout does not.
    /// </summary>
    private bool MovesOwnedPartsIntoTupleResult(int bodyTemp, TypeRef resultType)
        => OwnedTupleResultEnabled
            && ResultReachedOwnedSlotsEnabled
            && _generalRcOwnedSlots.Count > 0
            && resultType is TypeRef.TTuple tuple
            && !IsRuntimeManagedResultTemp(bodyTemp)
            && !ContainsUnresolvedLayoutType(tuple, [])
            && CanCopyTupleResultWithItsParts(tuple)
            && OwnedSlotsOutOfResultReach(bodyTemp, resultType, _generalRcOwnedSlots).Count < _generalRcOwnedSlots.Count;

    private static bool ArenaTupleChildMoveEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_ARENATUPLECHILDMOVE") is null;

    /// <summary>
    /// A result built as an arena tuple whose layout was unresolved when it was built (a phantom
    /// element read as <c>Never</c> only at the return) holds the references of the
    /// reference-counted values freshly produced into it: the arena cell took them and can release
    /// nothing. Once the tuple is copied onto the reference-counted heap, which takes references of
    /// its own, those references are released, so the fresh values move into the copy.
    /// </summary>
    private void ReleaseFreshChildrenOfCopiedArenaTuple(int bodyTemp, TypeRef type)
    {
        if (!ArenaTupleChildMoveEnabled || Prune(type) is not TypeRef.TTuple tuple)
        {
            return;
        }

        int cell = SoleArenaCellOf(bodyTemp);
        if (cell < 0)
        {
            return;
        }

        foreach (IrInst instruction in _inst.ToList())
        {
            if (instruction is not IrInst.StoreMemOffset { BasePtr: var basePtr, OffsetBytes: var offset, Source: var source }
                || basePtr != cell
                || offset % 8 != 0
                || offset / 8 >= tuple.Elements.Count)
            {
                continue;
            }

            TypeRef elementType = Prune(tuple.Elements[offset / 8]);
            if (CanArenaReset(elementType))
            {
                continue;
            }

            if (!IsNewlyProducedRcTemp(source))
            {
                ReleaseOwnedFieldsOfCopiedArenaRecordElement(source, elementType);
                continue;
            }

            int childTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(childTemp, bodyTemp, offset));
            EmitRuntimeManagedChildDrop(childTemp, elementType);
        }
    }

    private static bool ArenaTupleRecordElementMoveEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_ARENATUPLERECORDELEMENTMOVE") is null;

    // An element of such a tuple built as an arena record of one constructor (`(Record(f = if c then
    // None else owned), state)`): the copy of the tuple copies the record too, retaining its fields,
    // so the record's own retained fields are released as for a record result.
    private void ReleaseOwnedFieldsOfCopiedArenaRecordElement(int elementTemp, TypeRef elementType)
    {
        if (ArenaTupleRecordElementMoveEnabled && SoleArenaCellOf(elementTemp, allowRecord: true) >= 0)
        {
            ReleaseOwnedFieldsOfCopiedArenaRecord(elementTemp, elementType);
        }
    }

    private static bool ArenaRecordChildMoveEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_ARENARECORDCHILDMOVE") is null;

    /// <summary>
    /// The same move for a result built as an arena record of one constructor: a field joining
    /// retains the function took, which no owned slot releases, with fresh arena values that own
    /// nothing is released from the arena record once the record is copied onto the
    /// reference-counted heap, so the copy holds the only reference. A field joined with a value the
    /// function only borrows keeps its reference where it is.
    /// </summary>
    private void ReleaseOwnedFieldsOfCopiedArenaRecord(int bodyTemp, TypeRef type)
    {
        if (!ArenaRecordChildMoveEnabled
            || Prune(type) is not TypeRef.TNamedType { Symbol.Constructors: [var constructor] } named)
        {
            return;
        }

        List<int> updates = [];
        int cell = SoleArenaCellOf(bodyTemp, allowRecord: true);
        if (cell < 0 && (!ArenaRecordJoinMoveEnabled || !TryArenaRecordWithRawUpdates(bodyTemp, out cell, updates)))
        {
            return;
        }

        foreach (IrInst instruction in _inst.ToList())
        {
            if (instruction is not IrInst.SetAdtField { Ptr: var ptr, FieldIndex: var index, Source: var source, Tagless: var tagless }
                || ptr != cell
                || index >= constructor.Arity)
            {
                continue;
            }

            TypeRef fieldType = Prune(InstantiateConstructorParameterType(constructor, index, named));
            bool fromRecord = updates.Count > 0 && ArenaRecordReplacedFieldEnabled;
            if (CanArenaReset(fieldType)
                || !HoldsOwnReference(source)
                || !fromRecord && !updates.All(update => CopiesFieldRaw(update, index, cell)))
            {
                continue;
            }

            // With updates in the join, the reference the record took is released through the value
            // stored into it, since the record itself may already be released as the scope's owner.
            int childTemp = source;
            if (!fromRecord)
            {
                childTemp = NewTemp();
                Emit(new IrInst.GetAdtField(childTemp, bodyTemp, index, tagless));
            }

            EmitRuntimeManagedChildDrop(childTemp, fieldType);
        }
    }

    private static bool ArenaRecordJoinMoveEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_ARENARECORDJOINMOVE") is null;

    // With updates in the join, the record's own reference is released from the record itself, on
    // every arm: an update that copies the field leaves the copy's retain, one that replaces it leaves
    // the field with no holder but the dead arena record.
    private static bool ArenaRecordReplacedFieldEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_ARENARECORDREPLACEDFIELD") is null;

    // A result joining one arena record with arena record updates of it (`if c then built with
    // { f = v } else built`): the record, and each update, whose fields are read from the record
    // without a retain. A field every update copies that way is the same reference on every arm.
    private bool TryArenaRecordWithRawUpdates(int bodyTemp, out int cell, List<int> updates)
    {
        cell = -1;
        HashSet<int> cells = [];
        if (!CollectArenaRecordsOfJoin(bodyTemp, cells, 8))
        {
            return false;
        }

        if (TryLetBoundRecordBehindJoin(cells, out cell, updates))
        {
            return true;
        }

        List<int> fresh = cells.Where(candidate => !ReadsFieldsOfRecord(candidate)).ToList();
        if (fresh.Count != 1)
        {
            return false;
        }

        cell = fresh[0];

        int record = cell;
        updates.AddRange(cells.Where(candidate => candidate != record));
        return updates.Count > 0;
    }

    private bool ReadsFieldsOfRecord(int candidate)
        => _inst.Any(instruction => instruction is IrInst.SetAdtField { Ptr: var ptr, Source: var source }
            && ptr == candidate
            && DefinitionOf(source) is IrInst.GetAdtField);

    private static bool ArenaRecordDerivedJoinEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_ARENARECORDDERIVEDJOIN") is null;

    // A join whose arms are all records built from one let-bound arena record (updates of it, or a
    // record of the type assembled from its fields with one replaced) or fresh records that read
    // nothing of it (`match built.slot with | Some(s) -> built with f = v | None -> Record(...)`):
    // the let-bound record is the one whose retained fields no arm's copy takes over. Its binding
    // encloses the join, so it is defined on every arm.
    private bool TryLetBoundRecordBehindJoin(HashSet<int> cells, out int record, List<int> updates)
    {
        record = -1;
        if (!ArenaRecordDerivedJoinEnabled)
        {
            return false;
        }

        HashSet<int> origins = [];
        foreach (IrInst instruction in _inst)
        {
            if (instruction is not IrInst.SetAdtField { Ptr: var ptr, Source: var source }
                || !cells.Contains(ptr)
                || DefinitionOf(source) is not IrInst.GetAdtField { Ptr: var from })
            {
                continue;
            }

            if (DefinitionOf(from) is IrInst.Borrow { SourceTemp: var borrowed })
            {
                from = borrowed;
            }

            if (DefinitionOf(from) is not IrInst.LoadLocal { Slot: var slot }
                || StoredRecordOf(slot) is not { } stored)
            {
                return false;
            }

            origins.Add(stored);
        }

        if (origins.Count != 1 || cells.Contains(origins.First()) || !DefinedOnEveryPathTo(origins.First(), cells))
        {
            return false;
        }

        record = origins.First();
        updates.AddRange(cells);
        return true;
    }

    // Whether the record is defined before every arm of the join: no branch taken before its
    // definition lands between the definition and the last arm, so a path reaching an arm that does
    // not read the record (a fresh record) has still defined it.
    private bool DefinedOnEveryPathTo(int record, HashSet<int> cells)
    {
        int definition = _inst.FindIndex(instruction => StateMachineTransform.GetDefinedTemps(instruction).Contains(record));
        int last = cells.Max(cell => _inst.FindIndex(instruction => StateMachineTransform.GetDefinedTemps(instruction).Contains(cell)));
        if (definition < 0 || last < definition)
        {
            return false;
        }

        HashSet<string> enteredLabels = [];
        for (int index = definition + 1; index <= last; index++)
        {
            if (_inst[index] is IrInst.Label label)
            {
                enteredLabels.Add(label.Name);
            }
        }

        for (int index = 0; index < definition; index++)
        {
            string? target = _inst[index] switch
            {
                IrInst.Jump jump => jump.Target,
                IrInst.JumpIfFalse branch => branch.Target,
                _ => null,
            };
            if (target is not null && enteredLabels.Contains(target))
            {
                return false;
            }
        }

        return true;
    }

    // The arena record a let slot was stored from once, or nothing.
    private int? StoredRecordOf(int slot)
    {
        List<IrInst.StoreLocal> stores = _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == slot).ToList();
        return stores is [{ Source: var source }] && DefinitionOf(source) is IrInst.AllocAdt { RuntimeManaged: false, FieldCount: > 0 }
            ? source
            : null;
    }

    // The arena records a value is, through locals and borrows; false when a store is anything else
    // than an arena record, the value a match without an arm stores, or a back edge's placeholder.
    private bool CollectArenaRecordsOfJoin(int temp, HashSet<int> cells, int budget)
    {
        if (budget == 0)
        {
            return false;
        }

        switch (DefinitionOf(temp))
        {
            case IrInst.AllocAdt { RuntimeManaged: false, FieldCount: > 0 }:
                cells.Add(temp);
                return true;
            case IrInst.Borrow borrow:
                return CollectArenaRecordsOfJoin(borrow.SourceTemp, cells, budget - 1);
            case IrInst.LoadLocal load:
                bool any = false;
                foreach (IrInst instruction in _inst)
                {
                    if (instruction is not IrInst.StoreLocal store || store.Slot != load.Slot)
                    {
                        continue;
                    }

                    if (DefinitionOf(store.Source) is IrInst.LoadConstInt { Value: 0 })
                    {
                        continue;
                    }

                    if (!CollectArenaRecordsOfJoin(store.Source, cells, budget - 1))
                    {
                        return false;
                    }

                    any = true;
                }

                return any;
            default:
                return false;
        }
    }

    // Whether an arena record update stores the record's own field `index`, read without a retain.
    private bool CopiesFieldRaw(int update, int index, int cell)
    {
        foreach (IrInst instruction in _inst)
        {
            if (instruction is not IrInst.SetAdtField { Ptr: var ptr, FieldIndex: var field, Source: var source }
                || ptr != update
                || field != index)
            {
                continue;
            }

            if (DefinitionOf(source) is not IrInst.GetAdtField { FieldIndex: var read, Ptr: var from } || read != index)
            {
                return false;
            }

            HashSet<int> origins = [];
            return CollectArenaRecordsOfJoin(from, origins, 8) && origins.Count == 1 && origins.Contains(cell);
        }

        return false;
    }

    // A join holding a reference this function took on every arm: a retain no owned slot releases,
    // or a fresh arena value that owns nothing. Values produced or retained outside a join are left
    // to the owned slots that hold them.
    private bool HoldsOwnReference(int temp)
    {
        if (DefinitionOf(temp) is not IrInst.LoadLocal load)
        {
            return false;
        }

        bool anyOwned = false;
        foreach (IrInst instruction in _inst)
        {
            if (instruction is not IrInst.StoreLocal store || store.Slot != load.Slot)
            {
                continue;
            }

            IrInst? stored = DefinitionOf(store.Source);
            if (stored is IrInst.AllocAdt { RuntimeManaged: false, FieldCount: 0 } or IrInst.LoadConstInt { Value: 0 })
            {
                continue;
            }

            if (stored is not IrInst.RcDup || StoredIntoOwnedSlot(store.Source))
            {
                return false;
            }

            anyOwned = true;
        }

        return anyOwned;
    }

    private bool StoredIntoOwnedSlot(int temp)
        => _inst.Any(instruction => instruction is IrInst.StoreLocal store
            && store.Source == temp
            && _generalRcOwnedSlots.Any(owned => owned.Slot == store.Slot));

    // The arena cell a value is, directly or through the one store into a local that is not the
    // placeholder a back edge writes; -1 otherwise.
    private int SoleArenaCellOf(int temp, bool allowRecord = false)
    {
        IrInst? definition = DefinitionOf(temp);
        if (definition is IrInst.Alloc { RuntimeManaged: false } || (allowRecord && definition is IrInst.AllocAdt { RuntimeManaged: false }))
        {
            return temp;
        }

        if (definition is not IrInst.LoadLocal load)
        {
            return -1;
        }

        int cell = -1;
        foreach (IrInst instruction in _inst)
        {
            if (instruction is not IrInst.StoreLocal store || store.Slot != load.Slot)
            {
                continue;
            }

            IrInst? stored = DefinitionOf(store.Source);
            if (stored is IrInst.LoadConstInt { Value: 0 })
            {
                continue;
            }

            bool arenaCell = stored is IrInst.Alloc { RuntimeManaged: false }
                || (allowRecord && stored is IrInst.AllocAdt { RuntimeManaged: false });
            if (!arenaCell || cell >= 0)
            {
                return -1;
            }

            cell = store.Source;
        }

        return cell;
    }

    private IrInst? DefinitionOf(int temp)
    {
        for (int i = _inst.Count - 1; i >= 0; i--)
        {
            if (StateMachineTransform.GetDefinedTemps(_inst[i]).Contains(temp))
            {
                return _inst[i];
            }
        }

        return null;
    }

    /// <summary>
    /// The local slots a value can have been read from or stored into: following, backwards from the temp, a
    /// slot's every store, a cell's every stored field, and every operand of any other instruction,
    /// and stopping at an instruction whose value carries no pointer into another value (a
    /// constant, a comparison or arithmetic, a string built fresh).
    /// </summary>
    private HashSet<int> LocalSlotsReachingTemp(int temp) => LocalSlotsReachingTemps([temp]);

    private HashSet<int> LocalSlotsReachingTemps(IEnumerable<int> temps, HashSet<int>? independentSlots = null, HashSet<int>? independentTemps = null, HashSet<int>? visitedTemps = null, bool throughDemotedSlots = false)
    {
        var definitions = new Dictionary<int, List<IrInst>>();
        var slotStores = new Dictionary<int, List<int>>();
        var cellStores = new Dictionary<int, List<int>>();
        foreach (IrInst instruction in _inst)
        {
            IndexValueFlow(instruction, definitions, slotStores, cellStores);
        }

        HashSet<int> frameWords = RemoveCoroutineFrameReads(definitions);
        HashSet<int> demoted = throughDemotedSlots ? [] : ArenaDemotedSlots();
        foreach (int slot in demoted)
        {
            slotStores.Remove(slot);
        }

        var slots = new HashSet<int>();
        var visited = new HashSet<int>();
        var pending = new Stack<int>(temps);
        while (pending.Count > 0)
        {
            int current = pending.Pop();
            if (!visited.Add(current) || !definitions.TryGetValue(current, out List<IrInst>? defining) || independentTemps?.Contains(current) == true || IsScalarTupleElementTemp(current))
            {
                continue;
            }

            foreach (IrInst definition in defining)
            {
                foreach (int source in ValueFlowSources(definition, current, slots, slotStores, cellStores, independentSlots, _resultIndependentArgumentCalls))
                {
                    pending.Push(source);
                }
            }
        }

        // A slot holding one of the values found is reached too, through whichever copy of the
        // pointer the result was built from.
        foreach ((int slot, List<int> sources) in slotStores)
        {
            if (sources.Exists(visited.Contains))
            {
                slots.Add(slot);
            }
        }

        visitedTemps?.UnionWith(visited.Where(temp => !frameWords.Contains(temp)));
        return slots;
    }

    /// <summary>
    /// In a coroutine every capture, and every local saved across an await, is a word read out of
    /// the frame. Followed to the frame's pointer, any two of them were made from one value (the
    /// closure of a call and the function another closure captured), so an owned result was taken
    /// for a part of every successor and never released. A word is what was stored into it: a saved
    /// local is reached through the stores of its slot, and a capture is older than every round, so
    /// two values made with the same captured function have nothing of a round in common. Answers
    /// the temps that are such words and nothing else; an awaited task's result, one value however
    /// often it is read, is none of them (GRC_NO_FRAMEWORDISITSOWNVALUE).
    /// </summary>
    private HashSet<int> RemoveCoroutineFrameReads(Dictionary<int, List<IrInst>> definitions)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_FRAMEWORDISITSOWNVALUE") is not null)
        {
            return [];
        }

        List<IrInst.Resume> resumes = [.. _inst.OfType<IrInst.Resume>()];
        HashSet<int> frames = [.. resumes.Select(resume => resume.StateStructTemp)];
        if (frames.Count == 0)
        {
            return [];
        }

        foreach (List<IrInst> defining in definitions.Values)
        {
            defining.RemoveAll(definition => definition is IrInst.LoadMemOffset load && frames.Contains(load.BasePtr));
        }

        List<int> results = [.. resumes.Select(resume => resume.ResultTemp)];
        return [.. definitions.Where(defined => defined.Value.Count == 0 && !results.Contains(defined.Key)).Select(defined => defined.Key)];
    }

    private static bool ArenaDemotedSlotsEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_DEMOTEDSLOTREACH") is null;

    /// <summary>
    /// The slots an element of an arena aggregate is demoted through: the value is stored, and
    /// replaced by an independent arena copy when it is reference-counted. What the slot holds
    /// afterwards is either that copy or a value outside the reference-counted heap, so it is
    /// never a part of an owned value.
    /// </summary>
    private HashSet<int> ArenaDemotedSlots()
    {
        var demoted = new HashSet<int>(SharedEvidenceClosureCopySlots());
        demoted.UnionWith(_copiedArenaCellSlots.Where(copied => ReferenceEquals(copied.Body, _inst)).Select(copied => copied.Slot));
        if (!ArenaDemotedSlotsEnabled)
        {
            return demoted;
        }

        for (int i = 0; i + 2 < _inst.Count; i++)
        {
            if (_inst[i] is IrInst.StoreLocal store
                && _inst[i + 1] is IrInst.IsReferenceCounted test
                && test.SourceTemp == store.Source
                && _inst[i + 2] is IrInst.JumpIfFalse jump
                && jump.CondTemp == test.Target
                && jump.Target.StartsWith("rc_arena_demote_done", StringComparison.Ordinal)
                && !MayHoldArenaCellBuiltHere(store.Source))
            {
                demoted.Add(store.Slot);
            }
        }

        return demoted;
    }

    private static void IndexValueFlow(
        IrInst instruction,
        Dictionary<int, List<IrInst>> definitions,
        Dictionary<int, List<int>> slotStores,
        Dictionary<int, List<int>> cellStores)
    {
        switch (instruction)
        {
            case IrInst.StoreLocal store:
                AddValueFlow(slotStores, store.Slot, store.Source);
                break;
            case IrInst.StoreMemOffset store:
                AddValueFlow(cellStores, store.BasePtr, store.Source);
                break;
            case IrInst.SetAdtField field:
                AddValueFlow(cellStores, field.Ptr, field.Source);
                break;
        }

        foreach (int defined in StateMachineTransform.GetDefinedTemps(instruction))
        {
            if (!definitions.TryGetValue(defined, out List<IrInst>? list))
            {
                list = [];
                definitions[defined] = list;
            }

            list.Add(instruction);
        }
    }

    private static void AddValueFlow(Dictionary<int, List<int>> flows, int key, int source)
    {
        if (!flows.TryGetValue(key, out List<int>? sources))
        {
            sources = [];
            flows[key] = sources;
        }

        sources.Add(source);
    }

    private static IEnumerable<int> ValueFlowSources(
        IrInst definition,
        int temp,
        HashSet<int> slots,
        Dictionary<int, List<int>> slotStores,
        Dictionary<int, List<int>> cellStores,
        HashSet<int>? independentSlots,
        HashSet<IrInst> resultIndependentCalls)
    {
        switch (definition)
        {
            case IrInst.LoadLocal load:
                slots.Add(load.Slot);
                if (independentSlots?.Contains(load.Slot) == true)
                {
                    return [];
                }

                return slotStores.GetValueOrDefault(load.Slot) ?? [];
            case IrInst.Alloc or IrInst.AllocAdt or IrInst.AllocAdtStack or IrInst.AllocStack:
                return cellStores.GetValueOrDefault(temp) ?? [];
            // A call whose result holds nothing of its argument (CallResultHoldsNothingOfArgument)
            // reaches only what its closure does.
            case IrInst.CallClosure call when resultIndependentCalls.Contains(call):
                return [call.ClosureTemp];
            default:
                return CarriesNoPointer(definition) ? [] : StateMachineTransform.GetUsedTemps(definition);
        }
    }

    // An instruction whose value holds no pointer into any value it reads: a constant, a
    // comparison, arithmetic, a length, or a string it builds fresh.
    private static bool CarriesNoPointer(IrInst instruction) => instruction is
        IrInst.LoadConstInt or IrInst.LoadConstFloat or IrInst.LoadConstBool or IrInst.LoadConstStr
        or IrInst.AddInt or IrInst.SubInt or IrInst.MulInt or IrInst.DivInt or IrInst.DivUInt
        or IrInst.AndInt or IrInst.OrInt or IrInst.XorInt or IrInst.ShlInt or IrInst.ShrInt
        or IrInst.AddFloat or IrInst.SubFloat or IrInst.MulFloat or IrInst.DivFloat
        or IrInst.CmpIntGt or IrInst.CmpIntGe or IrInst.CmpIntLt or IrInst.CmpIntLe
        or IrInst.CmpUIntGt or IrInst.CmpUIntGe or IrInst.CmpUIntLt or IrInst.CmpUIntLe
        or IrInst.CmpIntEq or IrInst.CmpIntNe
        or IrInst.CmpFloatGt or IrInst.CmpFloatGe or IrInst.CmpFloatLt or IrInst.CmpFloatLe
        or IrInst.CmpFloatEq or IrInst.CmpFloatNe
        or IrInst.CmpStrEq or IrInst.CmpStrNe or IrInst.IntToFloat or IrInst.FloatToInt
        or IrInst.ConcatStr or IrInst.ConcatStrN or IrInst.TextByteLength or IrInst.TextFromInt
        or IrInst.TextFromFloat or IrInst.TextFormatFloat or IrInst.TextToHex
        or IrInst.IsReferenceCounted or IrInst.RcIsUnique or IrInst.GetAdtTag or IrInst.BytesLength
        or IrInst.LoadArgumentOwnership or IrInst.MonotonicMillis;
}

public sealed partial class Lowering
{
    /// <summary>
    /// A reference-counted tuple literal copies an element built in place as an arena record of one
    /// constructor (`(Record(f = if c then None else owned), state)`) onto the heap, retaining its
    /// fields: the record is dead once copied, so the references it took are released as for a
    /// record result.
    /// </summary>
    private void ReleaseFieldsOfCopiedConstructorElements(
        Ashes.Frontend.Expr.TupleLit tuple,
        int[] elementTemps,
        List<LoweredValue> elements,
        bool[] normalized)
    {
        for (int i = 0; i < elements.Count && i < tuple.Elements.Count; i++)
        {
            if (normalized[i]
                && elements[i].Temp != elementTemps[i]
                && StripOrSelf(tuple.Elements[i]) is var element
                && (element is Ashes.Frontend.Expr.RecordLit || IsConstructorExpression(element)))
            {
                ReleaseOwnedFieldsOfCopiedArenaRecordElement(elementTemps[i], Prune(elements[i].Type));
                NoteCellCopiedIntoCountedTuple(elementTemps[i]);
            }
        }
    }
}
