namespace Ashes.Semantics;

/// <summary>
/// A loop answering, at its exit, an arena value a let or a tuple bound earlier in the round
/// (<c>| (r, _) -> let w = (Name(r), i) in if i == n then (match w with | (a, _) -> a) else ..</c>):
/// the cell stores a borrow of <c>r</c>, a part of the loop's counted parameter, and the exit
/// releases that parameter while the caller still has to read the cell. Written as the result
/// itself the constructor is built counted; reached by a name it was returned as it was. The result
/// is copied beside the parameter's release like one whose cells took references of their own
/// (Lowering.ExitCellsOverLoopParameters.cs), and the copy retains what the cells borrow
/// (<c>GRC_NO_EXITCELLSOVERMATCHEDPARTS</c>).
/// </summary>
public sealed partial class Lowering
{
    private static bool ExitCellsOverMatchedPartsEnabled =>
        System.Environment.GetEnvironmentVariable("GRC_NO_EXITCELLSOVERMATCHEDPARTS") is null;

    // Whether an arena cell the result is, or holds at any depth, stores a part of one of the
    // counted parameters without a reference of its own. The constructor cells found are named to
    // placement as copied without a release, unless a back edge copies them too.
    private bool ResultBorrowsMatchedParts(int bodyTemp, TcoContext tco, HashSet<int> counted, bool ownDuplicates = false)
    {
        if (!ExitCellsOverMatchedPartsEnabled)
        {
            return false;
        }

        HashSet<int> parameterSlots = [.. tco.ParamSlots];
        ResultCellReach reach = new(_inst, parameterSlots);
        HashSet<int> cells = reach.CellsHeldBy([bodyTemp]);
        bool borrows = ExitCellsReachedThroughLetEnabled
            ? cells.Any(cell => StoresPartOfCountedParameter(reach, cell, counted))
            : cells.Any(cell => reach.PartsOf(cell).Any(part => (IsDefinedBy<IrInst.Borrow>(part) || (ownDuplicates && PatternOwnerAggregateDuplicates.Contains(part))) && reach.ReadsPartOf(part, counted)));
        if (borrows)
        {
            foreach (int cell in CellsOnlyTheResultHolds(reach, bodyTemp, parameterSlots).ToList())
            {
                NameCellCopiedWithoutRelease(cell);
            }
        }

        return borrows;
    }

    // The same of a tuple answered whole (`then w`): it has no copy of its own kind among the
    // results copied beside a parameter's release, and moves into a counted tuple as one holding
    // parts of an owned slot does. A part the tuple stores directly is a duplicate of the pattern
    // owner, which the arena tuple never gives up; it is withdrawn with the copy.
    private bool MovesExitTupleOverMatchedParts(int bodyTemp, TypeRef resultType, TcoContext? tco)
    {
        if (tco is null
            || _inCoroutineBody
            || resultType is not TypeRef.TTuple tuple
            || IsRuntimeManagedResultTemp(bodyTemp)
            || ContainsUnresolvedLayoutType(tuple, [])
            || !CanRuntimeManageOwnedTupleType(tuple))
        {
            return false;
        }

        HashSet<int> counted = [.. tco.RuntimeManagedSlotsInOrder.Where(slot => tco.TryGetRuntimeManagedActiveSlot(slot, out _))];
        return counted.Count > 0 && ResultBorrowsMatchedParts(bodyTemp, tco, counted, ownDuplicates: true);
    }

    // What the instructions emitted so far make of the values a result is read from. A slot may be
    // stored from a read of itself (a walk down a list, a let updated on several edges), so the cells
    // a value may be are collected as sets that grow until none changes.
    internal sealed class ResultCellReach
    {
        private readonly HashSet<int> _parameterSlots;
        private readonly Dictionary<int, IrInst> _definitions = [];
        private readonly Dictionary<int, List<int>> _slotSources = [];
        private readonly Dictionary<int, Dictionary<int, int>> _parts = [];
        private readonly Dictionary<int, HashSet<int>> _cellsOfValue = [];
        private readonly List<int> _knownValues = [];

        public ResultCellReach(List<IrInst> instructions, HashSet<int> parameterSlots)
        {
            _parameterSlots = parameterSlots;
            foreach (IrInst instruction in instructions)
            {
                foreach (int target in StateMachineTransform.GetDefinedTemps(instruction))
                {
                    _definitions[target] = instruction;
                }

                switch (instruction)
                {
                    case IrInst.StoreLocal store:
                        Listed(_slotSources, store.Slot).Add(store.Source);
                        break;
                    case IrInst.SetAdtField field:
                        Listed(_parts, field.Ptr)[field.FieldIndex] = field.Source;
                        break;
                    case IrInst.StoreMemOffset store:
                        Listed(_parts, store.BasePtr)[store.OffsetBytes / 8] = store.Source;
                        break;
                }
            }
        }

        public IEnumerable<int> PartsOf(int cell)
            => _parts.TryGetValue(cell, out Dictionary<int, int>? parts) ? parts.Values : [];

        public List<int> StoredInto(int slot)
            => _slotSources.TryGetValue(slot, out List<int>? sources) ? sources : [];

        // The environments of the arena closures among the cells.
        public IEnumerable<int> EnvironmentsOf(IEnumerable<int> cells)
            => cells.Select(cell => _definitions.GetValueOrDefault(cell)).OfType<IrInst.MakeClosure>().Select(closure => closure.EnvPtrTemp);

        // The arena cells the values are, or hold at any depth, a closure among them without what it
        // captures.
        public HashSet<int> CellsHeldBy(IEnumerable<int> values)
        {
            HashSet<int> cells = [];
            Stack<int> pending = new(values);
            HashSet<int> visited = [];
            while (pending.TryPop(out int value))
            {
                if (!visited.Add(value))
                {
                    continue;
                }

                foreach (int cell in CellsOf(value).Where(cells.Add))
                {
                    foreach (int part in PartsOf(cell))
                    {
                        pending.Push(part);
                    }
                }
            }

            return cells;
        }

        // Whether the value is a part, at any depth, of one of the counted parameters, read through
        // the slots of pattern binders.
        public bool ReadsPartOf(int value, HashSet<int> counted)
        {
            HashSet<int> visited = [];
            Stack<int> pending = new([value]);
            while (pending.TryPop(out int current))
            {
                if (!visited.Add(current))
                {
                    continue;
                }

                switch (_definitions.GetValueOrDefault(current))
                {
                    case IrInst.Borrow borrow:
                        pending.Push(borrow.SourceTemp);
                        break;
                    case IrInst.RcDup duplicate:
                        pending.Push(duplicate.SourceTemp);
                        break;
                    case IrInst.LoadMemOffset read:
                        pending.Push(read.BasePtr);
                        break;
                    case IrInst.GetAdtField read:
                        pending.Push(read.Ptr);
                        break;
                    case IrInst.LoadLocal load when counted.Contains(load.Slot):
                        return true;
                    case IrInst.LoadLocal load:
                        SourcesOf(load.Slot).ForEach(pending.Push);
                        break;
                }
            }

            return false;
        }

        // Whether the value is one of the counted parameters, or a part of one that is a heap value
        // itself: a number read out of the parameter holds nothing. A field read whose own type is
        // not known (`inlineType` answers null) counts once it was borrowed or retained.
        public bool ReadsHeapPartOf(int value, HashSet<int> counted, Func<int, bool?> inlineType)
        {
            HashSet<(int Temp, bool Heap)> visited = [];
            Stack<(int Temp, bool Heap)> pending = new([(value, false)]);
            while (pending.TryPop(out (int Temp, bool Heap) current))
            {
                if (!visited.Add(current))
                {
                    continue;
                }

                bool? inline = current.Heap ? false : inlineType(current.Temp);
                if (inline == true)
                {
                    continue;
                }

                bool heap = inline == false;
                switch (_definitions.GetValueOrDefault(current.Temp))
                {
                    case IrInst.Borrow borrow:
                        pending.Push((borrow.SourceTemp, true));
                        break;
                    case IrInst.RcDup duplicate:
                        pending.Push((duplicate.SourceTemp, true));
                        break;
                    case IrInst.LoadMemOffset read when heap:
                        pending.Push((read.BasePtr, true));
                        break;
                    case IrInst.GetAdtField read when heap:
                        pending.Push((read.Ptr, true));
                        break;
                    case IrInst.LoadLocal load when counted.Contains(load.Slot):
                        return true;
                    case IrInst.LoadLocal load:
                        SourcesOf(load.Slot).ForEach(source => pending.Push((source, heap)));
                        break;
                }
            }

            return false;
        }

        // Whether the value is one of the held parameters or a part of one on every way it may have
        // been stored, the empty list aside.
        public bool IsKeptBy(int value, HashSet<int> held)
        {
            HashSet<int> visited = [];
            Stack<int> pending = new([value]);
            while (pending.TryPop(out int current))
            {
                if (!visited.Add(current))
                {
                    continue;
                }

                switch (_definitions.GetValueOrDefault(current))
                {
                    case IrInst.Borrow borrow:
                        pending.Push(borrow.SourceTemp);
                        break;
                    case IrInst.RcDup duplicate:
                        pending.Push(duplicate.SourceTemp);
                        break;
                    case IrInst.LoadMemOffset read:
                        pending.Push(read.BasePtr);
                        break;
                    case IrInst.GetAdtField read:
                        pending.Push(read.Ptr);
                        break;
                    case IrInst.LoadLocal load when held.Contains(load.Slot):
                    case IrInst.LoadConstInt { Value: 0 }:
                        break;
                    case IrInst.LoadLocal load when SourcesOf(load.Slot) is { Count: > 0 } sources:
                        sources.ForEach(pending.Push);
                        break;
                    default:
                        return false;
                }
            }

            return true;
        }

        private static TList Listed<TList>(Dictionary<int, TList> table, int key)
            where TList : new()
        {
            if (!table.TryGetValue(key, out TList? listed))
            {
                listed = new TList();
                table[key] = listed;
            }

            return listed;
        }

        // A loop parameter's own slot is not followed: its stores are other rounds'.
        private List<int> SourcesOf(int slot)
            => _parameterSlots.Contains(slot) ? [] : StoredInto(slot);

        // The arena cells the value may be. Every value asked for so far is settled together, so a
        // value read out of itself only grows its own set.
        private HashSet<int> CellsOf(int value)
        {
            bool changed = Know(value);
            while (changed)
            {
                changed = false;
                for (int index = 0; index < _knownValues.Count; index++)
                {
                    changed |= GrowCellsOf(_knownValues[index]);
                }
            }

            return _cellsOfValue[value];
        }

        private bool Know(int value)
        {
            if (!_cellsOfValue.TryAdd(value, []))
            {
                return false;
            }

            _knownValues.Add(value);
            return true;
        }

        // Adds what the value's definition makes of the cells known so far; true when a set grew or
        // a value was met for the first time.
        private bool GrowCellsOf(int value)
        {
            switch (_definitions.GetValueOrDefault(value))
            {
                case IrInst.AllocAdt { RuntimeManaged: false } or IrInst.Alloc { RuntimeManaged: false } or IrInst.AllocAdtStack or IrInst.MakeClosure { RuntimeManaged: false }:
                    return _cellsOfValue[value].Add(value);
                case IrInst.Borrow borrow:
                    return GrowFrom(value, borrow.SourceTemp);
                case IrInst.LoadLocal load:
                    bool grew = false;
                    foreach (int source in SourcesOf(load.Slot))
                    {
                        grew |= GrowFrom(value, source);
                    }

                    return grew;
                case IrInst.LoadMemOffset read:
                    return GrowFromPart(value, read.BasePtr, read.OffsetBytes / 8);
                case IrInst.GetAdtField read:
                    return GrowFromPart(value, read.Ptr, read.FieldIndex);
                default:
                    return false;
            }
        }

        private bool GrowFrom(int value, int source)
        {
            bool grew = Know(source);
            HashSet<int> cells = _cellsOfValue[value];
            int before = cells.Count;
            cells.UnionWith(_cellsOfValue[source]);
            return grew || cells.Count != before;
        }

        private bool GrowFromPart(int value, int holder, int part)
        {
            bool grew = Know(holder);
            foreach (int cell in _cellsOfValue[holder].ToList())
            {
                if (_parts.TryGetValue(cell, out Dictionary<int, int>? parts) && parts.TryGetValue(part, out int stored))
                {
                    grew |= GrowFrom(value, stored);
                }
            }

            return grew;
        }
    }
}
