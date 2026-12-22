namespace Ashes.Semantics;

/// <summary>
/// The wrapped-result hand-over for a constructor with several heap fields other than strings
/// (<c>Wrap(Maybe(Str), (Str, List(Str)))</c>), in a type with a function field
/// (<c>GRC_NO_SEVERALHEAPFIELDHANDOVER</c>). The type is no contract type, so the cell is built in
/// the arena around fields that owned slots of the building function hold, and
/// <see cref="WrappedResultConstructors"/> takes only a constructor with one such field. A caller
/// that asks gets a reference-counted copy of the cell that takes a reference of its own to every
/// heap field: a retain of a counted field, a counted copy of an arena one. The slots whose value
/// is one of the fields then release theirs. A field that may be a list or another value of
/// unbounded size is never copied: the cell is handed over only when it is counted, so building
/// such a result costs the same however much it reaches.
/// </summary>
public sealed partial class Lowering
{
    private static bool SeveralHeapFieldHandOverEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_SEVERALHEAPFIELDHANDOVER") is null;

    // A heap field of such a constructor; an unbounded one is taken only when it is counted.
    private readonly record struct HandedOverHeapField(int Index, TypeRef Type, bool Bounded);

    private sealed record SeveralHeapFieldConstructor(int Tag, int Arity, bool Tagless, List<HandedOverHeapField> HeapFields);

    // The constructors of a type with a function field that hold several heap values besides
    // strings, each of a type a release by type reaches whole and that hides no reference.
    private List<SeveralHeapFieldConstructor> SeveralHeapFieldConstructors(TypeRef resultType)
    {
        List<SeveralHeapFieldConstructor> constructors = [];
        if (!SeveralHeapFieldHandOverEnabled
            || !WrappedResultHandOverEnabled
            || !RequestsClosureHolderResult(resultType)
            || Prune(resultType) is not TypeRef.TNamedType named
            || DeclinesFunctionFieldType(named))
        {
            return constructors;
        }

        foreach (ConstructorSymbol constructor in named.Symbol.Constructors)
        {
            if (HandedOverHeapFields(constructor, named) is { } fields
                && fields.Count(field => field.Type is not TypeRef.TStr) > 1)
            {
                constructors.Add(new SeveralHeapFieldConstructor(GetConstructorTag(constructor), constructor.Arity, IsTaglessConstructor(constructor), fields));
            }
        }

        return constructors;
    }

    // The heap fields of the constructor; null when one of them is of a type no copy of the cell
    // can own.
    private List<HandedOverHeapField>? HandedOverHeapFields(ConstructorSymbol constructor, TypeRef.TNamedType named)
    {
        List<HandedOverHeapField> fields = [];
        for (int index = 0; index < constructor.Arity; index++)
        {
            TypeRef fieldType = Prune(InstantiateConstructorParameterType(constructor, index, named));
            if (CanArenaReset(fieldType))
            {
                continue;
            }

            if (!(fieldType is TypeRef.TStr || IsGeneralRcValueType(fieldType) || IsWrappedOwnFieldType(fieldType))
                || MayHoldHiddenReference(fieldType, new HashSet<string>(StringComparer.Ordinal)))
            {
                return null;
            }

            fields.Add(new HandedOverHeapField(
                index,
                fieldType,
                IsBoundedHeapType(fieldType, new HashSet<string>(StringComparer.Ordinal))));
        }

        return fields;
    }

    // A type whose values are a fixed number of cells and strings, no list and no recursive type,
    // each cell of a type the counted copy is written for.
    private bool IsBoundedHeapType(TypeRef type, HashSet<string> enclosing)
    {
        TypeRef pruned = Prune(type);
        if (CanArenaReset(pruned) || pruned is TypeRef.TStr)
        {
            return true;
        }

        switch (pruned)
        {
            case TypeRef.TTuple tuple:
                return tuple.Elements.All(element => IsBoundedHeapType(element, enclosing));
            case TypeRef.TNamedType named when enclosing.Add(Pretty(named)):
                bool bounded = named.Symbol.Constructors.Count > 0
                    && (IsRuntimeNormalizableParameterType(named) || IsGeneralRcNamedType(named))
                    && named.Symbol.Constructors.All(constructor => Enumerable.Range(0, constructor.Arity).All(index =>
                        IsBoundedHeapType(InstantiateConstructorParameterType(constructor, index, named), enclosing)));
                enclosing.Remove(Pretty(named));
                return bounded;
            default:
                return false;
        }
    }

    // An arena result of the constructor, one field of which is an owned slot's reference-counted
    // value: its counted copy becomes the result and is handed over.
    private void EmitSeveralHeapFieldHandOver(
        int resultTemp,
        int resultSlot,
        SeveralHeapFieldConstructor constructor,
        List<GeneralRcOwnedSlot> candidates,
        List<GeneralRcOwnedSlot> releasable,
        string keepLabel,
        string doneLabel)
    {
        string otherLabel = NewLabel("several_heap_fields_other_result");
        string ownedLabel = NewLabel("several_heap_fields_owned");
        EmitSkipUnlessPresent(resultTemp, keepLabel);
        if (!constructor.Tagless)
        {
            int tagTemp = NewTemp();
            Emit(new IrInst.GetAdtTag(tagTemp, resultTemp));
            int expectedTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(expectedTemp, constructor.Tag));
            int sameTagTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(sameTagTemp, tagTemp, expectedTemp));
            Emit(new IrInst.JumpIfFalse(sameTagTemp, otherLabel));
        }

        Dictionary<int, int> fieldTemps = [];
        foreach (HandedOverHeapField field in constructor.HeapFields)
        {
            int fieldTemp = NewTemp();
            Emit(new IrInst.GetAdtField(fieldTemp, resultTemp, field.Index, constructor.Tagless));
            fieldTemps[field.Index] = fieldTemp;
            if (!field.Bounded)
            {
                EmitSkipIfArenaValue(fieldTemp, otherLabel);
            }
        }

        EmitJumpIfAnOwnedSlotHoldsAField(fieldTemps.Values, candidates, ownedLabel);
        Emit(new IrInst.Jump(otherLabel));
        Emit(new IrInst.Label(ownedLabel));
        EmitSeveralHeapFieldCopy(resultTemp, resultSlot, constructor, fieldTemps);
        EmitResultHandOverMask(WholeResultHandedOverBit);
        EmitDropsOfSlotsHoldingAField(fieldTemps.Values, candidates);
        EmitGeneralRcOwnedSlotDrops(releasable);
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(otherLabel));
    }

    // Jumps to the label when the value is there but lies in the arena; the empty list does not.
    private void EmitSkipIfArenaValue(int valueTemp, string skipLabel)
    {
        string takenLabel = NewLabel("several_heap_fields_counted");
        EmitSkipUnlessPresent(valueTemp, takenLabel);
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, valueTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, skipLabel));
        Emit(new IrInst.Label(takenLabel));
    }

    private void EmitJumpIfAnOwnedSlotHoldsAField(IEnumerable<int> fieldTemps, List<GeneralRcOwnedSlot> candidates, string ownedLabel)
    {
        foreach (int fieldTemp in fieldTemps)
        {
            string nextFieldLabel = NewLabel("several_heap_fields_next");
            EmitSkipUnlessReferenceCounted(fieldTemp, nextFieldLabel);
            foreach (GeneralRcOwnedSlot candidate in candidates)
            {
                int valueTemp = NewTemp();
                Emit(new IrInst.LoadLocal(valueTemp, candidate.Slot));
                int differsTemp = NewTemp();
                Emit(new IrInst.CmpIntNe(differsTemp, fieldTemp, valueTemp));
                Emit(new IrInst.JumpIfFalse(differsTemp, ownedLabel));
            }

            Emit(new IrInst.Label(nextFieldLabel));
        }
    }

    private void EmitSeveralHeapFieldCopy(int resultTemp, int resultSlot, SeveralHeapFieldConstructor constructor, Dictionary<int, int> fieldTemps)
    {
        int copyTemp = NewTemp();
        Emit(new IrInst.AllocAdt(copyTemp, constructor.Tag, constructor.Arity, RuntimeManaged: true, Tagless: constructor.Tagless));
        for (int index = 0; index < constructor.Arity; index++)
        {
            int storedTemp;
            if (constructor.HeapFields.FindIndex(field => field.Index == index) is >= 0 and int position)
            {
                HandedOverHeapField field = constructor.HeapFields[position];
                storedTemp = field.Type is TypeRef.TStr ? EmitOwnedStringFieldCopy(fieldTemps[index])
                    : field.Bounded ? EmitRuntimeManagedTcoParamCopy(fieldTemps[index], field.Type)
                    : EmitRuntimeManagedNullableDup(fieldTemps[index]);
            }
            else
            {
                storedTemp = NewTemp();
                Emit(new IrInst.GetAdtField(storedTemp, resultTemp, index, constructor.Tagless));
            }

            Emit(new IrInst.SetAdtField(copyTemp, index, storedTemp, constructor.Tagless));
        }

        Emit(new IrInst.StoreLocal(resultSlot, copyTemp));
    }

    // Each slot gives up its own reference to the field the copy has just taken one to; a slot
    // holding anything else is left as it was.
    private void EmitDropsOfSlotsHoldingAField(IEnumerable<int> fieldTemps, List<GeneralRcOwnedSlot> candidates)
    {
        foreach (GeneralRcOwnedSlot candidate in candidates)
        {
            string dropLabel = NewLabel("several_heap_fields_slot_held");
            string keptLabel = NewLabel("several_heap_fields_slot_kept");
            int valueTemp = NewTemp();
            Emit(new IrInst.LoadLocal(valueTemp, candidate.Slot));
            foreach (int fieldTemp in fieldTemps)
            {
                int differsTemp = NewTemp();
                Emit(new IrInst.CmpIntNe(differsTemp, fieldTemp, valueTemp));
                Emit(new IrInst.JumpIfFalse(differsTemp, dropLabel));
            }

            Emit(new IrInst.Jump(keptLabel));
            Emit(new IrInst.Label(dropLabel));
            EmitGeneralRcOwnedSlotDrops([candidate]);
            Emit(new IrInst.Label(keptLabel));
        }
    }
}
