namespace Ashes.Semantics;

// A function returning an arena aggregate literal that stores a counted closure kept in an owned slot
// (`let f = same(mk(n)) in Held(label = "h", run = f)`, `in [f, f]`: the closure handed through a
// generic identity waits in the slot of the reference handed to the call) left the slot to leak:
// the arena result reaches the closure, so the slot was never released. Right before the return,
// when every field of the literal (nested literals included) is a constant or, at run time, one of
// the owned closures, each owned closure stored there gets its arena copy running the twin of its
// label (Lowering.ArenaClosureTwin.cs), the fields get the copies and the slots are released. The
// literal then holds nothing counted. A dispatcher declining any closure leaves every field and
// slot as it was (`GRC_NO_RETURNEDAGGREGATECLOSUREFIELDDEMOTE`).
public sealed partial class Lowering
{
    private static bool ReturnedAggregateClosureFieldDemoteEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_RETURNEDAGGREGATECLOSUREFIELDDEMOTE") is null;

    // A field of an arena literal: an ADT field by index, or a word of an allocation by offset.
    private sealed record ArenaLiteralField(int BaseTemp, bool Adt, int Index, bool Tagless);

    private void DemoteOwnedValuesOfReturnedResult(int bodyTemp, TypeRef resultType, bool loop)
    {
        DemoteOwnedCapturesOfReturnedClosure(bodyTemp, resultType, loop);
        DemoteOwnedClosureFieldsOfReturnedAggregate(bodyTemp, resultType, loop);
    }

    private void DemoteOwnedClosureFieldsOfReturnedAggregate(int bodyTemp, TypeRef resultType, bool loop)
    {
        if (!ReturnedAggregateClosureFieldDemoteEnabled
            || !ArenaClosureTwinEnabled
            || !GeneralRcEnabled
            || loop
            || resultType is TypeRef.TFun
            || CanArenaReset(resultType)
            || IsRuntimeManagedResultTemp(bodyTemp))
        {
            return;
        }

        List<GeneralRcOwnedSlot> closureSlots = [.. _generalRcOwnedSlots.Where(owned => !owned.Predecessor
            && owned.Loop is null
            && Prune(owned.Type) is TypeRef.TFun function
            && ((!HasFreeTypeVariables(function) && !ContainsUnresolvedLayoutType(function, [])) || IsDemotableEvidenceResultSlot(owned.Slot, function)))];
        List<ArenaLiteralField> fields = [];
        int? resultLiteral = closureSlots.Count == 0 ? null : ArenaLiteralTemp(bodyTemp, 0);
        if (closureSlots.Count == 0
            || (resultLiteral is int collected && !CollectArenaLiteralFields(collected, fields, 0)))
        {
            return;
        }

        List<ArenaLiteralField> strings = resultLiteral is int literalTemp ? TakeScalarAndStringFields(literalTemp, resultType, fields) : [];
        List<JoinedCellField> joined = ReturnedAggregateJoinedCellsEnabled ? TakeJoinedCellFields(bodyTemp, resultLiteral, resultType, fields) : [];
        if (DropEvidenceSlotIndependentFields(fields, closureSlots) == 0 && !joined.Exists(field => !field.Text))
        {
            return;
        }

        EmitDemoteOwnedClosures(bodyTemp, closureSlots, fields, strings, joined);
    }

    private void EmitDemoteOwnedClosures(
        int bodyTemp,
        List<GeneralRcOwnedSlot> closureSlots,
        List<ArenaLiteralField> fields,
        List<ArenaLiteralField> strings,
        List<JoinedCellField> joined)
    {
        string doneLabel = NewLabel("rc_aggregate_closure_field_demote_done");
        EmitSkipIfOwnedClosuresShareValue(closureSlots, doneLabel);
        List<int> fieldValues = [.. fields.Select(EmitLoadArenaLiteralField)];
        foreach (int fieldTemp in fieldValues)
        {
            EmitSkipUnlessOwnedClosure(fieldTemp, closureSlots, doneLabel);
        }

        List<LoadedJoinedField> joinedFields = [.. joined.Select(field => EmitLoadJoinedCellField(field, bodyTemp))];
        List<LoadedJoinedField> joinedClosures = joinedFields.FindAll(field => !field.Text);
        List<int> joinedValues = [.. joinedClosures.Select(EmitJoinedFieldValue)];
        foreach (int valueTemp in joinedValues)
        {
            EmitSkipUnlessJoinedFieldOwned(valueTemp, closureSlots, doneLabel);
        }

        List<int> storedValues = [.. fieldValues, .. joinedValues];
        List<int> copySlots = [.. closureSlots.Select(owned => EmitOwnedClosureFieldCopy(owned, storedValues, doneLabel))];
        for (int index = 0; index < fields.Count; index++)
        {
            for (int slot = 0; slot < closureSlots.Count; slot++)
            {
                EmitStoreCopyIfOwnedClosure(fields[index], fieldValues[index], closureSlots[slot], copySlots[slot]);
            }
        }

        EmitStoreJoinedCopies(joinedClosures, joinedValues, closureSlots, copySlots);
        CopyArenaLiteralStringFields(strings);
        List<LoadedJoinedField> joinedTexts = joinedFields.FindAll(field => field.Text);
        joinedTexts.ForEach(EmitCopyJoinedText);
        for (int slot = 0; slot < closureSlots.Count; slot++)
        {
            EmitReleaseCopiedOwnedClosure(closureSlots[slot], copySlots[slot]);
        }

        if (joinedFields.Count > 0)
        {
            // Every closure the result holds is now a copy of its own, and nothing else in it can hold
            // one: an owned closure it does not hold (the branch storing it did not run) goes too.
            EmitGeneralRcOwnedSlotDrops(closureSlots);
        }

        if (strings.Count > 0 || joinedTexts.Count > 0)
        {
            EmitGeneralRcOwnedSlotDrops(CopiedStringSlots(_generalRcOwnedSlots));
        }

        Emit(new IrInst.Label(doneLabel));
    }

    // The arena literal the temp holds: made here, or stored once into the slot it is loaded from.
    private int? ArenaLiteralTemp(int temp, int depth)
    {
        IrInst? definition = DefinitionOf(temp);
        if (definition is IrInst.AllocAdt { RuntimeManaged: false } or IrInst.Alloc { RuntimeManaged: false })
        {
            return temp;
        }

        if (definition is not IrInst.LoadLocal { Slot: int slot } || depth > 4)
        {
            return null;
        }

        List<IrInst.StoreLocal> stores = [.. _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == slot)];
        return stores.Count == 1 ? ArenaLiteralTemp(stores[0].Source, depth + 1) : null;
    }

    // The fields of the literal and of the literals nested in it that are neither constants nor
    // nested literals; false when a store into the literal is not one of its fields.
    private bool CollectArenaLiteralFields(int literalTemp, List<ArenaLiteralField> fields, int depth)
    {
        if (depth > 32)
        {
            return false;
        }

        foreach (IrInst instruction in _inst)
        {
            (ArenaLiteralField Field, int Source)? store = instruction switch
            {
                IrInst.SetAdtField set when set.Ptr == literalTemp => (new ArenaLiteralField(literalTemp, true, set.FieldIndex, set.Tagless), set.Source),
                IrInst.StoreMemOffset memory when memory.BasePtr == literalTemp => (new ArenaLiteralField(literalTemp, false, memory.OffsetBytes, false), memory.Source),
                _ => null,
            };
            if (store is not { } found)
            {
                continue;
            }

            IrInst? source = DefinitionOf(found.Source);
            if (source is IrInst.LoadConstStr or IrInst.LoadConstInt or IrInst.LoadConstFloat)
            {
                continue;
            }

            if (ArenaLiteralTemp(found.Source, 0) is int nested)
            {
                if (!CollectArenaLiteralFields(nested, fields, depth + 1))
                {
                    return false;
                }

                continue;
            }

            fields.Add(found.Field);
        }

        return true;
    }

    // Two owned slots holding the same closure: which reference the literal stands for is unknown,
    // so nothing is demoted.
    private void EmitSkipIfOwnedClosuresShareValue(List<GeneralRcOwnedSlot> closureSlots, string doneLabel)
    {
        for (int first = 0; first < closureSlots.Count; first++)
        {
            for (int second = first + 1; second < closureSlots.Count; second++)
            {
                int firstTemp = NewTemp();
                Emit(new IrInst.LoadLocal(firstTemp, closureSlots[first].Slot));
                int secondTemp = NewTemp();
                Emit(new IrInst.LoadLocal(secondTemp, closureSlots[second].Slot));
                string distinctLabel = NewLabel("rc_aggregate_closure_slots_distinct");
                int zeroTemp = NewTemp();
                Emit(new IrInst.LoadConstInt(zeroTemp, 0));
                int presentTemp = NewTemp();
                Emit(new IrInst.CmpIntNe(presentTemp, firstTemp, zeroTemp));
                Emit(new IrInst.JumpIfFalse(presentTemp, distinctLabel));
                int differsTemp = NewTemp();
                Emit(new IrInst.CmpIntNe(differsTemp, firstTemp, secondTemp));
                Emit(new IrInst.JumpIfFalse(differsTemp, doneLabel));
                Emit(new IrInst.Label(distinctLabel));
            }
        }
    }

    private int EmitLoadArenaLiteralField(ArenaLiteralField field)
    {
        int valueTemp = NewTemp();
        Emit(field.Adt
            ? new IrInst.GetAdtField(valueTemp, field.BaseTemp, field.Index, field.Tagless)
            : new IrInst.LoadMemOffset(valueTemp, field.BaseTemp, field.Index));
        return valueTemp;
    }

    // Unless the field holds one owned slot's counted closure, nothing is demoted.
    private void EmitSkipUnlessOwnedClosure(int fieldTemp, List<GeneralRcOwnedSlot> closureSlots, string doneLabel)
    {
        string matchedLabel = NewLabel("rc_aggregate_closure_field_owned");
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int presentTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(presentTemp, fieldTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, doneLabel));
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, fieldTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, doneLabel));
        foreach (GeneralRcOwnedSlot owned in closureSlots)
        {
            int valueTemp = NewTemp();
            Emit(new IrInst.LoadLocal(valueTemp, owned.Slot));
            string nextLabel = NewLabel("rc_aggregate_closure_field_other");
            int sameTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(sameTemp, fieldTemp, valueTemp));
            Emit(new IrInst.JumpIfFalse(sameTemp, nextLabel));
            Emit(new IrInst.Jump(matchedLabel));
            Emit(new IrInst.Label(nextLabel));
        }

        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(matchedLabel));
    }

    // The slot holding the arena copy of the owned closure when a field holds it, 0 otherwise; a
    // declined copy skips the whole demote.
    private int EmitOwnedClosureFieldCopy(GeneralRcOwnedSlot owned, List<int> fieldValues, string doneLabel)
    {
        int copySlot = NewLocal();
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreLocal(copySlot, zeroTemp));
        int valueTemp = NewTemp();
        Emit(new IrInst.LoadLocal(valueTemp, owned.Slot));
        string skipLabel = NewLabel("rc_aggregate_closure_field_unused");
        string copyLabel = NewLabel("rc_aggregate_closure_field_copy");
        int presentTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(presentTemp, valueTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, skipLabel));
        foreach (int fieldTemp in fieldValues)
        {
            string nextLabel = NewLabel("rc_aggregate_closure_field_next");
            int sameTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(sameTemp, fieldTemp, valueTemp));
            Emit(new IrInst.JumpIfFalse(sameTemp, nextLabel));
            Emit(new IrInst.Jump(copyLabel));
            Emit(new IrInst.Label(nextLabel));
        }

        Emit(new IrInst.Jump(skipLabel));
        Emit(new IrInst.Label(copyLabel));
        int copyTemp = NewTemp();
        Emit(new IrInst.CallKnown(copyTemp, ArenaClosureCopyDispatcherLabel(Prune(owned.Type)), zeroTemp, valueTemp));
        _resultIndependentArgumentCalls.Add(_inst[^1]);
        int copiedTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(copiedTemp, copyTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(copiedTemp, doneLabel));
        Emit(new IrInst.StoreLocal(copySlot, copyTemp));
        Emit(new IrInst.Label(skipLabel));
        return copySlot;
    }

    private void EmitStoreCopyIfOwnedClosure(ArenaLiteralField field, int fieldTemp, GeneralRcOwnedSlot owned, int copySlot)
    {
        int valueTemp = NewTemp();
        Emit(new IrInst.LoadLocal(valueTemp, owned.Slot));
        string keptLabel = NewLabel("rc_aggregate_closure_field_kept");
        int sameTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(sameTemp, fieldTemp, valueTemp));
        Emit(new IrInst.JumpIfFalse(sameTemp, keptLabel));
        int copyTemp = NewTemp();
        Emit(new IrInst.LoadLocal(copyTemp, copySlot));
        if (field.Adt)
        {
            Emit(new IrInst.SetAdtField(field.BaseTemp, field.Index, copyTemp, field.Tagless));
        }
        else
        {
            Emit(new IrInst.StoreMemOffset(field.BaseTemp, field.Index, copyTemp));
        }

        Emit(new IrInst.Label(keptLabel));
    }

    private void EmitReleaseCopiedOwnedClosure(GeneralRcOwnedSlot owned, int copySlot)
    {
        int copyTemp = NewTemp();
        Emit(new IrInst.LoadLocal(copyTemp, copySlot));
        string keptLabel = NewLabel("rc_aggregate_closure_field_slot_kept");
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int copiedTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(copiedTemp, copyTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(copiedTemp, keptLabel));
        int valueTemp = NewTemp();
        Emit(new IrInst.LoadLocal(valueTemp, owned.Slot));
        EmitRuntimeManagedChildDrop(valueTemp, Prune(owned.Type));
        Emit(new IrInst.StoreLocal(owned.Slot, zeroTemp));
        Emit(new IrInst.Label(keptLabel));
    }
}
