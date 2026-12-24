namespace Ashes.Semantics;

// `loop(i + 1)(n)(match x with | Name(s) -> Jobs([s]) | o -> o)`: the arm's constructor lies in the
// arena with the list it holds, and the list's cell took a reference to `s`. The join copies the
// constructor onto the reference-counted heap with the list, the copy taking a reference of its own,
// and only the references of the constructor's own fields were released behind it
// (Lowering.CopiedArenaCellRetains.cs): the one the inner cell took was left to nobody. The cells of
// a list only the constructor holds give theirs up as well, and so does what else was built for them
// and copied: a counted pair as a head (`Box([(s, js)])`), and the fields of an arena constructor or
// tuple (`Box([Some(s)])`) (GRC_NO_COPIEDARENALISTINCELL).
public sealed partial class Lowering
{
    // The references heads of arena list literals took and nobody was found to release yet, by the
    // function's instructions and the temp.
    private readonly Dictionary<List<IrInst>, Dictionary<int, TypeRef>> _arenaListHeadRetains = new(ReferenceEqualityComparer.Instance);

    private void NoteArenaListHeadRetain(int borrowedTemp, int retainedTemp, TypeRef type)
    {
        if (retainedTemp == borrowedTemp || DefinitionOf(retainedTemp) is not IrInst.RcDup { RuntimeManaged: true })
        {
            return;
        }

        if (!_arenaListHeadRetains.TryGetValue(_inst, out Dictionary<int, TypeRef>? retains))
        {
            retains = [];
            _arenaListHeadRetains[_inst] = retains;
        }

        retains[retainedTemp] = Prune(type);
    }

    // With builtOnTheArm the cell is the value the arm itself hands to the join: every reference is
    // there when the copy is made, and needs neither a slot nor a test.
    private void KeepRetainsOfListsInArenaCell(int cell, bool builtOnTheArm, HashSet<int> parameterSlots, List<CopiedCellRetain> kept)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_COPIEDARENALISTINCELL") is not null)
        {
            return;
        }

        List<int> lists = [.. _inst.OfType<IrInst.SetAdtField>().Where(field => field.Ptr == cell).Select(field => field.Source).Where(IsArenaListCellAllocation)];
        if (lists.Count == 0)
        {
            return;
        }

        Dictionary<int, TypeRef> noted = _arenaListHeadRetains.TryGetValue(_inst, out Dictionary<int, TypeRef>? retained) ? retained : [];
        ArenaListIndex index = new(_inst);
        List<ListWordPart> parts = [];
        foreach (int list in lists)
        {
            int before = parts.Count;
            bool everyHead = CollectPartsOfArenaListCells(list, index, noted, parameterSlots, parts);
            if (!builtOnTheArm || parts.Count - before <= LongestReleasedHeadByHead)
            {
                continue;
            }

            List<ReferenceField>? fields = everyHead ? null : ReferenceFieldsOfEveryHead(list, index, parts.GetRange(before, parts.Count - before));
            if (everyHead || fields is not null)
            {
                foreach (ListWordPart part in parts.Skip(before))
                {
                    TakeListWordPart(part, noted);
                }

                kept.Add(new CopiedCellRetain(-1, parts[before].Type, list, CopiedCellPart.ListOfReferences, fields));
                parts.RemoveRange(before, parts.Count - before);
            }
        }

        // From the last one back, so that a store put behind a retain moves none still to be placed.
        foreach (ListWordPart part in parts.OrderByDescending(part => index.PositionOf(part.Temp)))
        {
            if (builtOnTheArm)
            {
                TakeListWordPart(part, noted);
                kept.Add(new CopiedCellRetain(-1, part.Type, part.Temp, part.Part));
            }
            else
            {
                TakeListWordPart(part, noted);
                kept.Add(new CopiedCellRetain(KeepListWordPartInSlot(part, index.PositionOf(part.Temp)), part.Type));
            }
        }
    }

    // What a cell of such a list was given with its head, or the last one with its tail.
    private readonly record struct ListWordPart(int Temp, TypeRef Type, CopiedCellPart Part);

    private void TakeListWordPart(ListWordPart part, Dictionary<int, TypeRef> noted)
    {
        if (!noted.Remove(part.Temp))
        {
            _ = ConstructorTransferDuplicates.Remove(part.Temp);
            NoteFreshHeadOwnedBySlot(part.Temp);
        }
    }

    // A marker's slot holds zero unless the marker becomes a real retain.
    private int KeepListWordPartInSlot(ListWordPart part, int position)
    {
        int slot = NewLocal();
        SourceLocation? location = _inst[position].Location;
        if (part.Part != CopiedCellPart.Marker)
        {
            _inst.Insert(position + 1, new IrInst.StoreLocal(slot, part.Temp) { Location = location });
            ShiftRecordedInstructionIndices(position, 1);
            return slot;
        }

        int zeroTemp = NewTemp();
        _inst.InsertRange(
            position + 1,
            [new IrInst.LoadConstInt(zeroTemp, 0) { Location = location }, new IrInst.StoreLocal(slot, zeroTemp) { Location = location }]);
        ShiftRecordedInstructionIndices(position, 2);
        _handedOverMarkerSlots.Add(new HandedOverMarkerSlot(_inst, part.Temp, slot, zeroTemp));
        return slot;
    }

    // The part a word of a cell was filled with: a reference it took (of a value bound by a let, or out
    // of a pattern, where it is a marker until the owner is placed), or a counted tuple built there as
    // the head. One a loop's parameter was read for is the loop's to withdraw, and one an owned slot
    // holds is released with that slot.
    private ListWordPart? PartOfListWord(int stored, ArenaListIndex index, Dictionary<int, TypeRef> noted, HashSet<int> parameterSlots)
    {
        IrInst? definition = index.DefinitionOf(stored);
        if (CollectsCallArgumentRetain(stored)
            || index.LocalsHolding(stored).Any(slot => _generalRcOwnedSlots.Any(owned => owned.Slot == slot))
            || (definition is IrInst.RcDup retain && ReadsLoopParameter(retain.SourceTemp, parameterSlots, index.DefinitionOf)))
        {
            return null;
        }

        if (noted.TryGetValue(stored, out TypeRef? notedType) && definition is IrInst.RcDup { RuntimeManaged: true })
        {
            return new ListWordPart(stored, notedType, CopiedCellPart.Reference);
        }

        if (!index.IsUsedOnce(stored)
            || IsFreshHeadOwnedBySlot(stored)
            || _handedOverMarkerSlots.Exists(marker => marker.MarkerTemp == stored && ReferenceEquals(marker.Body, _inst))
            || !_tempOwnershipFacts.TryGetValue(stored, out LoweredTempOwnershipFact? fact)
            || fact.Type is null
            || Prune(fact.Type) is not { } type
            || type is TypeRef.TFun
            || CanArenaReset(type)
            || ContainsUnresolvedLayoutType(type, []))
        {
            return null;
        }

        return definition switch
        {
            IrInst.RcDup { RuntimeManaged: true } => new ListWordPart(stored, type, CopiedCellPart.Reference),
            IrInst.RcDup when PatternOwnerAggregateDuplicates.Contains(stored) && !ReleasedPatternOwnerDuplicates.Contains(stored)
                => new ListWordPart(stored, type, CopiedCellPart.Marker),
            IrInst.Alloc { RuntimeManaged: true } when type is TypeRef.TTuple => new ListWordPart(stored, type, CopiedCellPart.Reference),
            _ => null,
        };
    }

    // An arena constructor, tuple or list in the list (`[Some(s)]`, `[("a", [s])]`) was copied with its
    // cell, so the parts are those of what it is filled with. Answers whether the word itself is a
    // reference.
    private bool CollectPartsOfListWord(int stored, ArenaListIndex index, Dictionary<int, TypeRef> noted, HashSet<int> parameterSlots, List<ListWordPart> parts)
    {
        bool reference = false;
        Stack<int> pending = new([stored]);
        while (pending.TryPop(out int word))
        {
            if (index.DefinitionOf(word) is IrInst.AllocAdt { RuntimeManaged: false } or IrInst.Alloc { RuntimeManaged: false }
                && index.IsUsedOnce(word))
            {
                foreach (int filled in index.WordsOf(word))
                {
                    pending.Push(filled);
                }
            }
            else if (PartOfListWord(word, index, noted, parameterSlots) is { } part)
            {
                parts.Add(part);
                reference = word == stored && part.Part == CopiedCellPart.Reference;
            }
        }

        return reference;
    }

    // A longer literal whose every head took a reference is walked once more when the program runs,
    // behind the copy that has just read it: a release written out for each head of a literal of
    // thousands costs the code generator far more than the literal itself.
    private const int LongestReleasedHeadByHead = 4;

    // With `fields`, the heads are arena constructors that each took a reference for those fields.
    private readonly record struct ReferenceField(int Index, TypeRef Type, bool Tagless);

    // The same for a long literal of arena constructors (`Box([Some(s), Some(t), ..])`): the fields that
    // took a reference, when they are the same ones in every head and nothing else in the list did.
    private static List<ReferenceField>? ReferenceFieldsOfEveryHead(int listTemp, ArenaListIndex index, List<ListWordPart> parts)
    {
        if (parts.Exists(part => part.Part != CopiedCellPart.Reference))
        {
            return null;
        }

        Dictionary<int, TypeRef> references = parts.ToDictionary(part => part.Temp, part => part.Type);
        List<ReferenceField>? every = null;
        int found = 0;
        int tag = -1;
        int link = listTemp;
        while (index.IsArenaListCellHeldOnce(link))
        {
            int head = index.WordAt(link, HeapLayouts.ListHeadIndex);
            if (index.DefinitionOf(head) is not IrInst.AllocAdt { RuntimeManaged: false } constructor || !index.IsUsedOnce(head))
            {
                return null;
            }

            List<ReferenceField> fields = [.. index.FieldsOf(head)
                .Where(field => references.ContainsKey(field.Source))
                .Select(field => new ReferenceField(field.FieldIndex, references[field.Source], field.Tagless))];
            if (every is not null && (tag != constructor.Tag || !fields.Select(field => field.Index).SequenceEqual(every.Select(field => field.Index))))
            {
                return null;
            }

            every ??= fields;
            tag = constructor.Tag;
            found += fields.Count;
            link = index.WordAt(link, HeapLayouts.ListTailIndex);
        }

        return found == parts.Count && index.DefinitionOf(link) is IrInst.LoadConstInt { Value: 0 } ? every : null;
    }

    private void EmitReleaseOfArenaListHeads(int listTemp, TypeRef headType, IReadOnlyList<ReferenceField>? fields)
    {
        int linkSlot = NewLocal();
        Emit(new IrInst.StoreLocal(linkSlot, listTemp));
        string nextLabel = NewLabel("copied_list_heads_next");
        string endLabel = NewLabel("copied_list_heads_end");
        Emit(new IrInst.Label(nextLabel));
        int linkTemp = NewTemp();
        Emit(new IrInst.LoadLocal(linkTemp, linkSlot));
        EmitSkipUnlessPresent(linkTemp, endLabel);
        int headTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(headTemp, linkTemp, HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListHeadIndex)));
        if (fields is null)
        {
            EmitRuntimeManagedChildDrop(headTemp, headType);
        }

        foreach (ReferenceField field in fields ?? [])
        {
            int fieldTemp = NewTemp();
            Emit(new IrInst.GetAdtField(fieldTemp, headTemp, field.Index, field.Tagless));
            EmitRuntimeManagedChildDrop(fieldTemp, field.Type);
        }

        int tailTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(tailTemp, linkTemp, HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex)));
        Emit(new IrInst.StoreLocal(linkSlot, tailTemp));
        Emit(new IrInst.Jump(nextLabel));
        Emit(new IrInst.Label(endLabel));
    }

    // Answers whether each cell of the list, down to its empty end, gave a reference.
    private bool CollectPartsOfArenaListCells(
        int listTemp,
        ArenaListIndex index,
        Dictionary<int, TypeRef> noted,
        HashSet<int> parameterSlots,
        List<ListWordPart> parts)
    {
        int link = listTemp;
        int references = 0;
        int cells = 0;
        while (index.IsArenaListCellHeldOnce(link))
        {
            cells++;
            int tail = -1;
            foreach (IrInst.StoreMemOffset store in index.StoresInto(link))
            {
                if (store.OffsetBytes == HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex))
                {
                    tail = store.Source;
                }
                else if (CollectPartsOfListWord(store.Source, index, noted, parameterSlots, parts))
                {
                    references++;
                }
            }

            link = tail;
        }

        if (index.DefinitionOf(link) is IrInst.LoadConstInt { Value: 0 })
        {
            return references == cells;
        }

        // The list the cells were put in front of (`Jobs(s :: js)`).
        if (cells > 0
            && index.DefinitionOf(link) is IrInst.RcDup
            && PartOfListWord(link, index, noted, parameterSlots) is { Type: TypeRef.TList } rest)
        {
            parts.Add(rest);
        }

        return false;
    }

    // What the walk along a list asks of the function's instructions, read in one pass: a literal has
    // as many cells as elements.
    private sealed class ArenaListIndex
    {
        private readonly Dictionary<int, int> _positions = [];
        private readonly Dictionary<int, int> _uses = [];
        private readonly Dictionary<int, List<IrInst.StoreMemOffset>> _stores = [];
        private readonly Dictionary<int, List<IrInst.SetAdtField>> _fields = [];
        private readonly Dictionary<int, List<int>> _locals = [];
        private readonly Dictionary<int, IrInst> _definitions = [];

        public ArenaListIndex(List<IrInst> instructions)
        {
            for (int position = 0; position < instructions.Count; position++)
            {
                IrInst instruction = instructions[position];
                foreach (int defined in StateMachineTransform.GetDefinedTemps(instruction))
                {
                    _positions[defined] = position;
                    _definitions[defined] = instruction;
                }

                NoteUses(instruction);
            }
        }

        public int PositionOf(int temp) => _positions[temp];

        public IrInst? DefinitionOf(int temp) => _definitions.GetValueOrDefault(temp);

        public IReadOnlyList<IrInst.StoreMemOffset> StoresInto(int cell) => _stores.TryGetValue(cell, out List<IrInst.StoreMemOffset>? stores) ? stores : [];

        public IReadOnlyList<int> LocalsHolding(int temp) => _locals.TryGetValue(temp, out List<int>? locals) ? locals : [];

        public IReadOnlyList<IrInst.SetAdtField> FieldsOf(int constructor) => _fields.TryGetValue(constructor, out List<IrInst.SetAdtField>? fields) ? fields : [];

        public int WordAt(int listCell, int wordIndex)
        {
            int offset = HeapLayouts.List.PayloadWordOffsetBytes(wordIndex);
            return StoresInto(listCell).LastOrDefault(store => store.OffsetBytes == offset)?.Source ?? -1;
        }

        // What the fields of a constructor, or the words of a tuple or a list cell, were filled with.
        public IEnumerable<int> WordsOf(int cell)
            => StoresInto(cell).Select(store => store.Source)
                .Concat(FieldsOf(cell).Select(field => field.Source));

        // Beside the stores filling it, where it is a cell.
        public bool IsUsedOnce(int temp) => _uses.GetValueOrDefault(temp) == 1;

        // An arena list cell whose only use, beside the stores filling it, is the store into its holder.
        public bool IsArenaListCellHeldOnce(int temp)
            => DefinitionOf(temp) is IrInst.Alloc { RuntimeManaged: false } cell
                && cell.SizeBytes == HeapLayouts.List.FixedAllocationSizeBytes
                && _uses.GetValueOrDefault(temp) == 1;

        private void NoteUses(IrInst instruction)
        {
            int filled = -1;
            if (instruction is IrInst.StoreMemOffset fill && fill.Source != fill.BasePtr)
            {
                filled = fill.BasePtr;
                Add(_stores, filled, fill);
            }
            else if (instruction is IrInst.SetAdtField field && field.Source != field.Ptr)
            {
                filled = field.Ptr;
                Add(_fields, filled, field);
            }
            else if (instruction is IrInst.StoreLocal store)
            {
                Add(_locals, store.Source, store.Slot);
            }

            foreach (int used in StateMachineTransform.GetUsedTemps(instruction).Distinct())
            {
                if (used != filled)
                {
                    _uses[used] = _uses.GetValueOrDefault(used) + 1;
                }
            }
        }

        private static void Add<T>(Dictionary<int, List<T>> lists, int key, T value)
        {
            if (!lists.TryGetValue(key, out List<T>? list))
            {
                list = [];
                lists[key] = list;
            }

            list.Add(value);
        }
    }
}
