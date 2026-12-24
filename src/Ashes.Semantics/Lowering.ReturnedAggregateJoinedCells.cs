namespace Ashes.Semantics;

// The cells of a returned aggregate that are read through a local: the value of a `let`, or of an `if` or
// a `match` whose branches each build one (`let b = if c then No else Bx(f(i)) in Ok(b)`). The demote
// of a returned literal's owned closures (Lowering.ReturnedAggregateClosureFieldDemote.cs) knew the
// cells written in place only: such a field is neither a constant nor a closure, so the closure
// stored in the cell behind it stayed in its slot and was released by nobody. Which branch built the
// cell is read from its tag at run time, and its fields are treated as those of the literal are
// (GRC_NO_RETURNEDAGGREGATEJOINEDCELLS).
public sealed partial class Lowering
{
    private static bool ReturnedAggregateJoinedCellsEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_RETURNEDAGGREGATEJOINEDCELLS") is null;

    // A field of a cell read through locals: the literal's field holding the outermost of them (null
    // where the result itself is one), and the constructor and field followed in each cell.
    private sealed record JoinedCellField(ArenaLiteralField? Root, List<JoinedCellStep> Steps, bool Text)
    {
        public string Path => $"{Root}/{string.Join('/', Steps)}";
    }

    private readonly record struct JoinedCellStep(int Tag, int Index, bool Tagless);

    // The locals a joined field's cell and value were loaded into, zero where the result that was
    // built has no such field.
    private readonly record struct LoadedJoinedField(int CellSlot, int ValueSlot, JoinedCellStep Last, bool Text);

    // What the instructions of the body say about its cells, gathered once.
    private sealed class BuiltCells
    {
        private readonly Dictionary<int, IrInst> _definitions = [];
        private readonly Dictionary<int, List<int>> _stores = [];
        private readonly Dictionary<int, List<IrInst.SetAdtField>> _fields = [];

        public BuiltCells(List<IrInst> body)
        {
            foreach (IrInst instruction in body)
            {
                switch (instruction)
                {
                    case IrInst.StoreLocal store:
                        Of(_stores, store.Slot).Add(store.Source);
                        break;
                    case IrInst.SetAdtField field:
                        Of(_fields, field.Ptr).Add(field);
                        break;
                }

                foreach (int temp in StateMachineTransform.GetDefinedTemps(instruction))
                {
                    _definitions[temp] = instruction;
                }
            }
        }

        public List<IrInst.SetAdtField> FieldsOf(int cell) => _fields.GetValueOrDefault(cell) ?? [];

        // The constructor cells in the arena the value is one of, whichever branch ran; null when it
        // may be anything else.
        public List<IrInst.AllocAdt>? CellsOf(int temp, int depth = 0)
        {
            switch (_definitions.GetValueOrDefault(temp))
            {
                case IrInst.AllocAdt { RuntimeManaged: false } cell:
                    return [cell];
                case IrInst.LoadConstInt { Value: 0 }:
                    // What a match without a matching arm leaves in its result.
                    return [];
                case IrInst.Borrow borrow when depth < 16:
                    return CellsOf(borrow.SourceTemp, depth + 1);
                case IrInst.LoadLocal load when depth < 16 && _stores.TryGetValue(load.Slot, out List<int>? stores):
                    List<IrInst.AllocAdt> cells = [];
                    foreach (int source in stores)
                    {
                        if (CellsOf(source, depth + 1) is not { } found)
                        {
                            return null;
                        }

                        cells.AddRange(found);
                    }

                    return cells;
                default:
                    return null;
            }
        }

        public bool IsConstant(int temp)
            => _definitions.GetValueOrDefault(temp) is IrInst.LoadConstStr or IrInst.LoadConstInt or IrInst.LoadConstFloat;

        // The function's parameter or a value of its environment: made before the function was
        // called, it holds none of the closures built in it.
        public bool IsReceived(int temp)
            => _definitions.GetValueOrDefault(temp) switch
            {
                IrInst.LoadEnv => true,
                IrInst.LoadLocal { Slot: 1 } => !_stores.ContainsKey(1),
                IrInst.Borrow borrow => IsReceived(borrow.SourceTemp),
                _ => false,
            };

        private static List<TItem> Of<TItem>(Dictionary<int, List<TItem>> table, int key)
        {
            if (!table.TryGetValue(key, out List<TItem>? items))
            {
                items = [];
                table[key] = items;
            }

            return items;
        }
    }

    // Takes the fields holding such cells, and those holding received values, out of the literal's
    // fields; returns the cells' own fields that may hold a closure or a text. A field whose cells
    // are not all known stays, and stops the demote as before.
    private List<JoinedCellField> TakeJoinedCellFields(int bodyTemp, int? literalTemp, TypeRef resultType, List<ArenaLiteralField> fields)
    {
        List<JoinedCellField> joined = [];
        BuiltCells built = new(_inst);
        if (literalTemp is not int literal)
        {
            return built.CellsOf(bodyTemp) is { } results && CollectJoinedCellFields(built, results, resultType, null, [], joined)
                ? joined
                : [];
        }

        Dictionary<int, TypeRef> literalTypes = [];
        NoteArenaLiteralTypes(literal, resultType, literalTypes, 0);
        fields.RemoveAll(field =>
        {
            if (ArenaLiteralFieldSource(field) is not int source)
            {
                return false;
            }

            if (built.IsReceived(source))
            {
                return true;
            }

            List<JoinedCellField> found = [];
            if (built.CellsOf(source) is not { } cells
                || !literalTypes.TryGetValue(field.BaseTemp, out TypeRef? literalType)
                || ArenaLiteralFieldType(field, literalType) is not { } type
                || !CollectJoinedCellFields(built, cells, type, field, [], found))
            {
                return false;
            }

            joined.AddRange(found);
            return true;
        });
        return joined;
    }

    private bool CollectJoinedCellFields(
        BuiltCells built,
        List<IrInst.AllocAdt> cells,
        TypeRef type,
        ArenaLiteralField? root,
        List<JoinedCellStep> steps,
        List<JoinedCellField> joined)
    {
        if (steps.Count > 8 || Prune(type) is not TypeRef.TNamedType named)
        {
            return false;
        }

        foreach (IrInst.AllocAdt cell in cells)
        {
            if (named.Symbol.Constructors.FirstOrDefault(constructor => GetConstructorTag(constructor) == cell.Tag) is not { } constructor)
            {
                return false;
            }

            foreach (IrInst.SetAdtField field in built.FieldsOf(cell.Target))
            {
                TypeRef fieldType = Prune(InstantiateConstructorParameterType(constructor, field.FieldIndex, named));
                if (CanArenaReset(fieldType) || built.IsConstant(field.Source) || built.IsReceived(field.Source))
                {
                    continue;
                }

                List<JoinedCellStep> path = [.. steps, new JoinedCellStep(cell.Tag, field.FieldIndex, cell.Tagless)];
                if (built.CellsOf(field.Source) is { } nested)
                {
                    if (!CollectJoinedCellFields(built, nested, fieldType, root, path, joined))
                    {
                        return false;
                    }

                    continue;
                }

                if (fieldType is not (TypeRef.TFun or TypeRef.TStr))
                {
                    return false;
                }

                JoinedCellField found = new(root, path, fieldType is TypeRef.TStr);
                if (!joined.Exists(other => string.Equals(other.Path, found.Path, StringComparison.Ordinal)))
                {
                    joined.Add(found);
                }
            }
        }

        return true;
    }

    private LoadedJoinedField EmitLoadJoinedCellField(JoinedCellField field, int bodyTemp)
    {
        int cellSlot = NewLocal();
        int valueSlot = NewLocal();
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreLocal(cellSlot, zeroTemp));
        Emit(new IrInst.StoreLocal(valueSlot, zeroTemp));
        string absentLabel = NewLabel("joined_cell_field_absent");
        int cellTemp = bodyTemp;
        int valueTemp = field.Root is { } root ? EmitLoadArenaLiteralField(root) : bodyTemp;
        foreach (JoinedCellStep step in field.Steps)
        {
            cellTemp = valueTemp;
            EmitSkipUnlessPresent(cellTemp, absentLabel);
            if (!step.Tagless)
            {
                int tagTemp = NewTemp();
                Emit(new IrInst.GetAdtTag(tagTemp, cellTemp));
                int expectedTemp = NewTemp();
                Emit(new IrInst.LoadConstInt(expectedTemp, step.Tag));
                int sameTemp = NewTemp();
                Emit(new IrInst.CmpIntEq(sameTemp, tagTemp, expectedTemp));
                Emit(new IrInst.JumpIfFalse(sameTemp, absentLabel));
            }

            valueTemp = NewTemp();
            Emit(new IrInst.GetAdtField(valueTemp, cellTemp, step.Index, step.Tagless));
        }

        Emit(new IrInst.StoreLocal(cellSlot, cellTemp));
        Emit(new IrInst.StoreLocal(valueSlot, valueTemp));
        Emit(new IrInst.Label(absentLabel));
        return new LoadedJoinedField(cellSlot, valueSlot, field.Steps[^1], field.Text);
    }

    private int EmitJoinedFieldValue(LoadedJoinedField field)
    {
        int valueTemp = NewTemp();
        Emit(new IrInst.LoadLocal(valueTemp, field.ValueSlot));
        return valueTemp;
    }

    // Unless the field, where the result has it, holds one owned slot's counted closure, nothing is
    // demoted.
    private void EmitSkipUnlessJoinedFieldOwned(int valueTemp, List<GeneralRcOwnedSlot> closureSlots, string doneLabel)
    {
        string absentLabel = NewLabel("joined_cell_field_not_there");
        EmitSkipUnlessPresent(valueTemp, absentLabel);
        EmitSkipUnlessOwnedClosure(valueTemp, closureSlots, doneLabel);
        Emit(new IrInst.Label(absentLabel));
    }

    private void EmitStoreJoinedCopies(List<LoadedJoinedField> fields, List<int> values, List<GeneralRcOwnedSlot> closureSlots, List<int> copySlots)
    {
        for (int index = 0; index < fields.Count; index++)
        {
            for (int slot = 0; slot < closureSlots.Count; slot++)
            {
                EmitStoreJoinedCopyIfOwnedClosure(fields[index], values[index], closureSlots[slot], copySlots[slot]);
            }
        }
    }

    private void EmitStoreJoinedCopyIfOwnedClosure(LoadedJoinedField field, int valueTemp, GeneralRcOwnedSlot owned, int copySlot)
    {
        string keptLabel = NewLabel("joined_cell_field_kept");
        EmitSkipUnlessPresent(valueTemp, keptLabel);
        int ownedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(ownedTemp, owned.Slot));
        int sameTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(sameTemp, valueTemp, ownedTemp));
        Emit(new IrInst.JumpIfFalse(sameTemp, keptLabel));
        int copyTemp = NewTemp();
        Emit(new IrInst.LoadLocal(copyTemp, copySlot));
        EmitSetJoinedField(field, copyTemp);
        Emit(new IrInst.Label(keptLabel));
    }

    private void EmitSetJoinedField(LoadedJoinedField field, int sourceTemp)
    {
        int cellTemp = NewTemp();
        Emit(new IrInst.LoadLocal(cellTemp, field.CellSlot));
        Emit(new IrInst.SetAdtField(cellTemp, field.Last.Index, sourceTemp, field.Last.Tagless));
    }

    // A text may be one a closure captured, handed back by its call: it is copied before the slots
    // are released, as a literal's text field is.
    private void EmitCopyJoinedText(LoadedJoinedField field)
    {
        string absentLabel = NewLabel("joined_cell_text_not_there");
        int valueTemp = EmitJoinedFieldValue(field);
        EmitSkipUnlessPresent(valueTemp, absentLabel);
        EmitSetJoinedField(field, EmitDeepCopyBehindRelease(valueTemp, new TypeRef.TStr()));
        Emit(new IrInst.Label(absentLabel));
    }
}
