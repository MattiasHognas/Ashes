using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A loop that asks a callee for a result of a type with a function field
/// (<see cref="RequestsClosureHolderResult"/>) keeps the handed-over cell in an owned slot. A self
/// call that conses the name bound to that result onto an arena accumulator hands the cell to a
/// list whose cells own nothing: the slot may not release it while the list names it, and the next
/// iteration overwrites the slot, so the cell was never released. The accumulator cannot be placed
/// on the reference-counted heap either: its other elements are arena cells whose closures the
/// function type's admission declined.
/// Before such a self call's arguments are lowered, the kept cell is copied into the arena (the
/// kept constructors hold no function, and their fields are deep-copied), the name is rebound to
/// the copy, and the slot releases the cell. The successor then holds an arena value like the ones
/// the callee did not hand over (<c>GRC_NO_CONSEDHANDOVERARENACOPY</c>).
/// </summary>
public sealed partial class Lowering
{
    private static bool ConsedHandOverArenaCopyEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_CONSEDHANDOVERARENACOPY") is null;

    // The call result each loop slot keeps when the callee handed it over, and the arena copies
    // this rule stored in place of one.
    private sealed class KeptClosureHolderResults
    {
        public Dictionary<int, int> ResultTemps { get; } = [];

        public HashSet<int> CopyTemps { get; } = [];
    }

    private readonly Dictionary<List<IrInst>, KeptClosureHolderResults> _keptClosureHolderResults = new(ReferenceEqualityComparer.Instance);

    private void NoteKeptClosureHolderResult(GeneralRcOwnedSlot owned, int resultTemp, TypeRef resultType)
    {
        NoteLoopKeptClosureResult(owned, resultTemp);
        if (!ConsedHandOverArenaCopyEnabled || owned.Loop is null || !RequestsClosureHolderResult(resultType))
        {
            return;
        }

        if (!_keptClosureHolderResults.TryGetValue(_inst, out KeptClosureHolderResults? kept))
        {
            kept = new KeptClosureHolderResults();
            _keptClosureHolderResults[_inst] = kept;
        }

        kept.ResultTemps[owned.Slot] = resultTemp;
    }

    private static bool ConsedHandOverDerivedNamesEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_CONSEDHANDOVERDERIVEDNAMES") is null;

    // The slots of the names in scope that hold the kept cell itself, and of those holding one of
    // its fields or a value read out of one (the binders of a pattern it was matched against): the
    // field, and the reads that lead from it to the value.
    // Beside them, the slots of names a let built from either, with the value it stored.
    private sealed record KeptResultNames(HashSet<int> WholeSlots, List<(int Slot, int Field, List<IrInst> Reads)> PartSlots, List<(int Slot, int Temp)> BuiltSlots);

    private void CopyKeptHandOversNamedByArenaSuccessors(TcoContext tco, List<Expr> arguments)
    {
        if (!ConsedHandOverArenaCopyEnabled
            || tco.TmcShapePresent
            || tco.Body is not { } body
            || !_keptClosureHolderResults.TryGetValue(_inst, out KeptClosureHolderResults? kept))
        {
            return;
        }

        foreach (GeneralRcOwnedSlot owned in _generalRcOwnedSlots.ToList())
        {
            if (!owned.Predecessor
                && ReferenceEquals(owned.Loop, tco)
                && owned.Binders is { Count: > 0 } binders
                && !_selfCallsBehindKeptCopy.Contains((arguments[^1], owned.Slot))
                && kept.ResultTemps.TryGetValue(owned.Slot, out int resultTemp)
                && Prune(owned.Type) is TypeRef.TNamedType named
                && CollectDerivedNames(body, binders, tco.ParamNames, tco.FlowPolicy) is { } derived
                && (ConsedHandOverDerivedNamesEnabled || derived.Count == binders.Count)
                && ArenaSuccessorsNameTheResult(tco, arguments, derived)
                && ResolveKeptResultNames(name => arguments.Exists(argument => ExprMentionsName(argument, name, 0)), derived, resultTemp, kept.CopyTemps) is { } names
                && ArenaCopyableKeptConstructors(named) is { } constructors)
            {
                EmitKeptHandOverArenaCopy(owned, named, constructors, names, kept.CopyTemps);
            }
        }
    }

    // Some successor may hold the result, or a part of it, through one of the names bound from it,
    // and none of those successors sits at a parameter placed on the reference-counted heap (its
    // normalization takes references of its own).
    private static bool ArenaSuccessorsNameTheResult(TcoContext tco, List<Expr> arguments, HashSet<string> derived)
    {
        List<string> parameters = tco.ParamNames;
        bool named = false;
        for (int position = 0; position < arguments.Count; position++)
        {
            Expr argument = arguments[position];
            if (!derived.Any(name => FlowMentionsName(argument, name, parameters, tco.FlowPolicy, 0)))
            {
                continue;
            }

            if (position >= tco.ParamSlots.Count
                || !tco.ParamPlacements.TryGetValue(tco.ParamSlots[position], out TcoParamPlacementState? placement)
                || placement.Current?.Representation == TcoPlacementRepresentation.RuntimeRc)
            {
                return false;
            }

            named = true;
        }

        return named;
    }

    // What each name bound from the result holds where the self call stands, read off the one
    // store into its slot: the cell itself (the let of the call, an alias of it, a pattern naming
    // the whole scrutinee) or one field of the cell (a constructor pattern's binder). The
    // arguments reach the cell only through names, so every name they mention must be one of
    // these: a name bound to anything else built from the cell (a constructor over a field, a
    // closure, a nested pattern's part) declines. A name the arguments do not mention is not
    // rebound, and nothing else holds its value.
    // `isRead` tells whether anything evaluated from here on reads a name as it is bound here.
    private KeptResultNames? ResolveKeptResultNames(Func<string, bool> isRead, HashSet<string> derived, int resultTemp, HashSet<int> copyTemps)
    {
        Dictionary<string, int> storedTemps = new(StringComparer.Ordinal);
        Dictionary<string, int> slots = new(StringComparer.Ordinal);
        foreach (string name in derived)
        {
            int slot = Lookup(name) switch
            {
                Binding.Local local => local.Slot,
                Binding.Scheme { S.Quantified.Count: 0 } scheme => scheme.Slot,
                _ => -1,
            };
            if (slot >= 0 && SoleStoredTemp(slot, copyTemps) is { } storedTemp)
            {
                slots[name] = slot;
                storedTemps[name] = storedTemp;
            }
        }

        KeptResultNames names = new([], [], []);
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach ((string name, int storedTemp) in storedTemps)
            {
                changed |= IsKeptCellTemp(storedTemp, names.WholeSlots, resultTemp) && names.WholeSlots.Add(slots[name]);
            }
        }

        foreach ((string name, int storedTemp) in storedTemps)
        {
            if (!names.WholeSlots.Contains(slots[name])
                && KeptCellFieldReads(storedTemp, names.WholeSlots, resultTemp) is { } path)
            {
                names.PartSlots.Add((slots[name], path.Field, path.Reads));
            }
        }

        ResolveBuiltNames(names, storedTemps, slots, isRead);
        bool resolved = derived.All(name => !isRead(name)
            || (slots.TryGetValue(name, out int slot)
                && (names.WholeSlots.Contains(slot) || names.PartSlots.Exists(part => part.Slot == slot) || names.BuiltSlots.Exists(built => built.Slot == slot))));
        return resolved && names.WholeSlots.Count > 0 ? names : null;
    }

    // A value read out of the kept cell: the field of the cell it comes from and the reads below
    // that field (a cons cell's head or tail, a tuple's element, a nested constructor's field),
    // outermost first. The pattern that bound it has checked every cell on the way.
    private (int Field, List<IrInst> Reads)? KeptCellFieldReads(int temp, HashSet<int> wholeSlots, int resultTemp)
    {
        List<IrInst> reads = [];
        for (int depth = 0; depth < 8; depth++)
        {
            switch (DefinitionOf(temp))
            {
                case IrInst.GetAdtField { Tagless: false } field when IsKeptCellTemp(field.Ptr, wholeSlots, resultTemp):
                    return (field.FieldIndex, reads);
                case IrInst.GetAdtField nested:
                    reads.Insert(0, nested);
                    temp = nested.Ptr;
                    break;
                case IrInst.LoadMemOffset load:
                    reads.Insert(0, load);
                    temp = load.BasePtr;
                    break;
                case IrInst.Borrow borrow:
                    temp = borrow.SourceTemp;
                    break;
                default:
                    return null;
            }
        }

        return null;
    }

    // The one value stored into the slot, this rule's own copies aside; null when there are several.
    private int? SoleStoredTemp(int slot, HashSet<int> copyTemps)
    {
        int? stored = null;
        foreach (IrInst instruction in _inst)
        {
            if (instruction is IrInst.StoreLocal store && store.Slot == slot && !copyTemps.Contains(store.Source))
            {
                if (stored is not null && stored != store.Source)
                {
                    return null;
                }

                stored = store.Source;
            }
        }

        return stored;
    }

    // The call's result, or a read of a slot holding it, through borrows.
    private bool IsKeptCellTemp(int temp, HashSet<int> wholeSlots, int resultTemp)
    {
        for (int depth = 0; depth < 8; depth++)
        {
            if (temp == resultTemp)
            {
                return true;
            }

            switch (DefinitionOf(temp))
            {
                case IrInst.Borrow borrow:
                    temp = borrow.SourceTemp;
                    break;
                case IrInst.LoadLocal load:
                    return wholeSlots.Contains(load.Slot) || ReachesThroughJoins(temp, resultTemp);
                default:
                    return false;
            }
        }

        return false;
    }

    // The constructors a kept cell can be, when an arena copy of each is complete: no function
    // field, and every heap field deep-copied whole.
    private List<ConstructorSymbol>? ArenaCopyableKeptConstructors(TypeRef.TNamedType named)
    {
        List<WrappedResultConstructor> kept = WrappedOwnFieldKeptConstructors(named);
        if (kept.Count == 0)
        {
            kept = [.. HandedOverSeveralHeapFieldConstructors(named)];
        }

        if (kept.Count == 0 || kept.Exists(wrapper => wrapper.Tagless))
        {
            return null;
        }

        List<ConstructorSymbol> constructors = [];
        foreach (WrappedResultConstructor wrapper in kept)
        {
            ConstructorSymbol? constructor = named.Symbol.Constructors.FirstOrDefault(candidate => GetConstructorTag(candidate) == wrapper.Tag);
            if (constructor is null
                || IsTaglessConstructor(constructor)
                || !Enumerable.Range(0, constructor.Arity).All(index => IsArenaCopyableKeptField(InstantiateConstructorParameterType(constructor, index, named))))
            {
                return null;
            }

            constructors.Add(constructor);
        }

        return constructors;
    }

    private bool IsArenaCopyableKeptField(TypeRef fieldType)
    {
        TypeRef pruned = Prune(fieldType);
        return CanArenaReset(pruned)
            || (!MayHoldHiddenReference(pruned, new HashSet<string>(StringComparer.Ordinal)) && EmitDeepCopyIsComplete(pruned));
    }

    private void EmitKeptHandOverArenaCopy(GeneralRcOwnedSlot owned, TypeRef.TNamedType named, List<ConstructorSymbol> constructors, KeptResultNames names, HashSet<int> copyTemps)
    {
        string doneLabel = NewLabel("consed_hand_over_not_kept");
        string releaseLabel = NewLabel("consed_hand_over_copied");
        int cellTemp = NewTemp();
        Emit(new IrInst.LoadLocal(cellTemp, owned.Slot));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int presentTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(presentTemp, cellTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, doneLabel));
        EmitSkipUnlessNamesHoldKeptCell(cellTemp, names, doneLabel);
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, cellTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, doneLabel));
        EmitSkipUnlessSoleOwner(cellTemp, named, doneLabel);
        int tagTemp = NewTemp();
        Emit(new IrInst.GetAdtTag(tagTemp, cellTemp));
        List<string> labels = [];
        foreach (ConstructorSymbol constructor in constructors)
        {
            string label = NewLabel("consed_hand_over_constructor");
            labels.Add(label);
            int expectedTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(expectedTemp, GetConstructorTag(constructor)));
            int differsTemp = NewTemp();
            Emit(new IrInst.CmpIntNe(differsTemp, tagTemp, expectedTemp));
            Emit(new IrInst.JumpIfFalse(differsTemp, label));
        }

        Emit(new IrInst.Jump(doneLabel));
        for (int i = 0; i < constructors.Count; i++)
        {
            Emit(new IrInst.Label(labels[i]));
            EmitArenaCopyOfKeptCell(cellTemp, named, constructors[i], names, copyTemps);
            Emit(new IrInst.Jump(releaseLabel));
        }

        Emit(new IrInst.Label(releaseLabel));
        EmitBuiltNamesOverCopy(names, copyTemps);
        EmitGeneralRcOwnedSlotDrops([owned]);
        Emit(new IrInst.Label(doneLabel));
    }

    // The arena copy of a cell of this constructor, stored into every slot holding the cell, and
    // its copied fields into the slots holding a field. A field binder in scope belongs to the
    // constructor the cell is, so the stores under another constructor never run.
    private void EmitArenaCopyOfKeptCell(int cellTemp, TypeRef.TNamedType named, ConstructorSymbol constructor, KeptResultNames names, HashSet<int> copyTemps)
    {
        int copyTemp = NewTemp();
        Emit(new IrInst.AllocAdt(copyTemp, GetConstructorTag(constructor), constructor.Arity));
        copyTemps.Add(copyTemp);
        for (int index = 0; index < constructor.Arity; index++)
        {
            TypeRef fieldType = Prune(InstantiateConstructorParameterType(constructor, index, named));
            int fieldTemp = NewTemp();
            Emit(new IrInst.GetAdtField(fieldTemp, cellTemp, index));
            int copiedTemp = CanArenaReset(fieldType)
                ? fieldTemp
                : EmitDeepCopyBehindRelease(fieldTemp, fieldType, IrInst.CopyOutPurpose.ArenaResultBoundary);
            Emit(new IrInst.SetAdtField(copyTemp, index, copiedTemp));
            copyTemps.Add(copiedTemp);
            foreach ((int slot, int field, List<IrInst> reads) in names.PartSlots)
            {
                if (field == index && (reads.Count == 0 || IsKeptField(fieldType)))
                {
                    int partTemp = EmitReadsBelowCopiedField(copiedTemp, reads);
                    copyTemps.Add(partTemp);
                    Emit(new IrInst.StoreLocal(slot, partTemp));
                }
            }
        }

        foreach (int slot in names.WholeSlots)
        {
            Emit(new IrInst.StoreLocal(slot, copyTemp));
        }
    }

    // A field read through further is a heap field; under a constructor where it is a scalar the
    // binder is out of scope and the reads are left out.
    private bool IsKeptField(TypeRef fieldType) => !CanArenaReset(fieldType);

    // The same reads, made from the field's copy.
    private int EmitReadsBelowCopiedField(int copiedFieldTemp, List<IrInst> reads)
    {
        int temp = copiedFieldTemp;
        foreach (IrInst read in reads)
        {
            int next = NewTemp();
            Emit(read switch
            {
                IrInst.GetAdtField field => field with { Target = next, Ptr = temp },
                IrInst.LoadMemOffset load => load with { Target = next, BasePtr = temp },
                _ => throw new InvalidOperationException("Unexpected read below a kept cell's field."),
            });
            temp = next;
        }

        return temp;
    }
}
