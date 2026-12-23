using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// The arena copy at a self call for a value a let built from parts of a counted one
/// (<c>let z = Jobs(s :: js) in if wanted(z) then loop(z :: acc) else loop(acc)</c>). Another branch
/// does not keep the value, so no copy is made before the let: the back edge of that branch
/// releases the counted value. At the self call that keeps it, the counted value is copied and
/// released, and the let's own cells, which point into it, are built again over the copy
/// (<c>GRC_NO_REBUILTSUCCESSORNAME</c>). Only what the let's expression itself allocated is built
/// again: a call's result that may hold a part declines the copy.
/// </summary>
public sealed partial class Lowering
{
    private static bool RebuiltSuccessorNameEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_REBUILTSUCCESSORNAME") is null;

    // Which reads give the copy instead of the counted value: the slots stored again with it, and
    // one temp standing for the value itself.
    private sealed record RebuildSource(HashSet<int> StoredAgain, List<int> ParameterSlots, int ValueTemp = -1, int CopyTemp = -1);

    // Self calls, by their last argument, whose kept result was copied before a let ahead of them.
    private readonly HashSet<(Expr LastArgument, int Slot)> _selfCallsBehindKeptCopy = [];

    // Whether the value can be had again over the copy: a read of a slot stored again (or a part of
    // one), a cell this function allocated in the arena from such values, or a value that holds
    // nothing of the counted one.
    private bool CanRebuild(int temp, RebuildSource source, int depth = 0)
    {
        if (temp == source.ValueTemp)
        {
            return true;
        }

        if (depth > 32)
        {
            return false;
        }

        switch (DefinitionOf(temp))
        {
            case IrInst.LoadConstInt or IrInst.LoadConstStr or IrInst.LoadConstFloat or IrInst.LoadConstBool
                or IrInst.ConcatStr or IrInst.TextFromInt or IrInst.LoadEnv:
                return true;
            case IrInst.LoadLocal load:
                return source.StoredAgain.Contains(load.Slot)
                    || source.ParameterSlots.Contains(load.Slot)
                    || HoldsFreshText(load.Slot);
            case IrInst.Borrow borrow:
                return CanRebuild(borrow.SourceTemp, source, depth + 1);
            case IrInst.GetAdtField field:
                return CanRebuild(field.Ptr, source, depth + 1);
            case IrInst.LoadMemOffset load:
                return CanRebuild(load.BasePtr, source, depth + 1);
            case IrInst.Alloc { RuntimeManaged: false } or IrInst.AllocAdt { RuntimeManaged: false }:
                return CellFieldStores(temp) is { } stores && stores.TrueForAll(store => CanRebuild(store.Source, source, depth + 1));
            default:
                return false;
        }
    }

    // A let of a text joined or written here, whatever it was made from: it points at nothing.
    private bool HoldsFreshText(int slot)
        => SoleStoredTemp(slot, []) is { } storedTemp
            && DefinitionOf(storedTemp) is IrInst.ConcatStr or IrInst.TextFromInt or IrInst.LoadConstStr;

    // The stores that filled an arena cell, one for each of its fields; null when they do not.
    private List<(int Index, int Source, IrInst Store)>? CellFieldStores(int cellTemp)
    {
        int fieldCount = DefinitionOf(cellTemp) switch
        {
            IrInst.Alloc cell => cell.SizeBytes / 8,
            IrInst.AllocAdt cell => cell.FieldCount,
            _ => -1,
        };
        List<(int Index, int Source, IrInst Store)> stores = [];
        foreach (IrInst instruction in _inst)
        {
            switch (instruction)
            {
                case IrInst.SetAdtField field when field.Ptr == cellTemp:
                    stores.Add((field.FieldIndex, field.Source, field));
                    break;
                case IrInst.StoreMemOffset store when store.BasePtr == cellTemp:
                    stores.Add((store.OffsetBytes / 8, store.Source, store));
                    break;
            }
        }

        return stores.Count == fieldCount && stores.Select(store => store.Index).Distinct().Count() == fieldCount ? stores : null;
    }

    private int EmitRebuilt(int temp, RebuildSource source)
    {
        if (temp == source.ValueTemp)
        {
            return source.CopyTemp;
        }

        switch (DefinitionOf(temp))
        {
            case IrInst.LoadLocal load when source.StoredAgain.Contains(load.Slot):
                int loadedTemp = NewTemp();
                Emit(load with { Target = loadedTemp });
                return loadedTemp;
            case IrInst.Borrow borrow:
                return EmitRebuilt(borrow.SourceTemp, source);
            case IrInst.GetAdtField field:
                int fieldPointerTemp = EmitRebuilt(field.Ptr, source);
                int fieldTemp = NewTemp();
                Emit(field with { Target = fieldTemp, Ptr = fieldPointerTemp });
                return fieldTemp;
            case IrInst.LoadMemOffset load:
                int basePointerTemp = EmitRebuilt(load.BasePtr, source);
                int partTemp = NewTemp();
                Emit(load with { Target = partTemp, BasePtr = basePointerTemp });
                return partTemp;
            case IrInst.Alloc or IrInst.AllocAdt:
                return EmitRebuiltCell(temp, source);
            default:
                return temp;
        }
    }

    private int EmitRebuiltCell(int temp, RebuildSource source)
    {
        IrInst allocation = DefinitionOf(temp)!;
        List<(int Temp, IrInst Store)> fields = [.. CellFieldStores(temp)!.Select(store => (EmitRebuilt(store.Source, source), store.Store))];
        int cellTemp = NewTemp();
        Emit(allocation switch
        {
            IrInst.Alloc cell => cell with { Target = cellTemp },
            IrInst.AllocAdt cell => cell with { Target = cellTemp },
            _ => throw new InvalidOperationException("Unexpected cell to build again."),
        });
        foreach ((int fieldTemp, IrInst store) in fields)
        {
            Emit(store switch
            {
                IrInst.SetAdtField field => field with { Ptr = cellTemp, Source = fieldTemp },
                IrInst.StoreMemOffset field => field with { BasePtr = cellTemp, Source = fieldTemp },
                _ => throw new InvalidOperationException("Unexpected store into a cell to build again."),
            });
        }

        return cellTemp;
    }

    // Adds to the kept result's names the ones a let built from it, each after the names it reads,
    // leaving out those neither the self call nor another of them reads.
    private void ResolveBuiltNames(KeptResultNames names, Dictionary<string, int> storedTemps, Dictionary<string, int> slots, Func<string, bool> isRead)
    {
        if (!RebuiltSuccessorNameEnabled || _tcoCtx is not { } tco)
        {
            return;
        }

        RebuildSource source = new([.. names.WholeSlots, .. names.PartSlots.Select(part => part.Slot)], tco.ParamSlots);
        List<(string Name, int Slot, int Temp)> built = [];
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach ((string name, int storedTemp) in storedTemps)
            {
                if (!source.StoredAgain.Contains(slots[name]) && CanRebuild(storedTemp, source))
                {
                    source.StoredAgain.Add(slots[name]);
                    built.Add((name, slots[name], storedTemp));
                    changed = true;
                }
            }
        }

        HashSet<int> readSlots = [];
        for (int index = built.Count - 1; index >= 0; index--)
        {
            if (isRead(built[index].Name) || readSlots.Contains(built[index].Slot))
            {
                CollectRebuildReads(built[index].Temp, readSlots);
                names.BuiltSlots.Insert(0, (built[index].Slot, built[index].Temp));
            }
        }
    }

    private void CollectRebuildReads(int temp, HashSet<int> slots)
    {
        switch (DefinitionOf(temp))
        {
            case IrInst.LoadLocal load:
                slots.Add(load.Slot);
                break;
            case IrInst.Borrow borrow:
                CollectRebuildReads(borrow.SourceTemp, slots);
                break;
            case IrInst.GetAdtField field:
                CollectRebuildReads(field.Ptr, slots);
                break;
            case IrInst.LoadMemOffset load:
                CollectRebuildReads(load.BasePtr, slots);
                break;
            case IrInst.Alloc or IrInst.AllocAdt:
                foreach ((_, int source, _) in CellFieldStores(temp) ?? [])
                {
                    CollectRebuildReads(source, slots);
                }

                break;
        }
    }

    // Run once the kept cell's copy is stored into the slots of its names.
    private void EmitBuiltNamesOverCopy(KeptResultNames names, HashSet<int> copyTemps)
    {
        if (names.BuiltSlots.Count == 0 || _tcoCtx is not { } tco)
        {
            return;
        }

        RebuildSource source = new([.. names.WholeSlots, .. names.PartSlots.Select(part => part.Slot), .. names.BuiltSlots.Select(built => built.Slot)], tco.ParamSlots);
        foreach ((int slot, int temp) in names.BuiltSlots)
        {
            int rebuiltTemp = EmitRebuilt(temp, source);
            copyTemps.Add(rebuiltTemp);
            Emit(new IrInst.StoreLocal(slot, rebuiltTemp));
        }
    }

    // The arena copies stored again in place of a name built over a fresh field.
    private readonly Dictionary<List<IrInst>, HashSet<int>> _rebuiltFreshFieldNameTemps = new(ReferenceEqualityComparer.Instance);

    // The same for a fresh value the let's constructor stored (`let w = Jobs(churn(3)([])) in if
    // wanted(w) then loop(w :: acc) else loop(acc)`): its owned slot is released by the back edge of
    // the branch that does not keep it, and here the names built over it are built again over an
    // arena copy.
    private void CopyFreshFieldsNamedByArenaSuccessors(TcoContext tco, List<Expr> arguments)
    {
        if (!RebuiltSuccessorNameEnabled
            || !AccumulatedCellFreshFieldEnabled
            || !GeneralRcEnabled
            || tco.TmcShapePresent
            || _inCoroutineBody
            || tco.Body is not { } body
            || !_freshFieldHandOverSlots.TryGetValue(_inst, out HashSet<int>? freshSlots))
        {
            return;
        }

        if (!_rebuiltFreshFieldNameTemps.TryGetValue(_inst, out HashSet<int>? copyTemps))
        {
            copyTemps = [];
            _rebuiltFreshFieldNameTemps[_inst] = copyTemps;
        }

        HashSet<string> read = [];
        foreach (Expr argument in arguments)
        {
            read.UnionWith(FreeVars(argument, new HashSet<string>(StringComparer.Ordinal)));
        }

        foreach (GeneralRcOwnedSlot owned in _generalRcOwnedSlots.ToList())
        {
            if (owned.Predecessor
                || !ReferenceEquals(owned.Loop, tco)
                || !freshSlots.Contains(owned.Slot)
                || !IsArenaCopyableFreshField(Prune(owned.Type))
                || SoleStoredTemp(owned.Slot, copyTemps) is not { } valueTemp)
            {
                continue;
            }

            Dictionary<string, (int Slot, int Temp)> built = NamesBuiltOver(valueTemp, read, tco, copyTemps);
            if (built.Count == 0)
            {
                continue;
            }

            HashSet<string> derived = CollectDerivedNames(body, built.Keys, tco.ParamNames, tco.FlowPolicy);
            if (derived.Overlaps(read.Except(built.Keys)) || !AccumulatesNamedValue(arguments, derived, tco))
            {
                continue;
            }

            EmitFreshFieldCopyUnderNames(owned, valueTemp, [.. built.Values], tco, copyTemps);
        }
    }

    private bool IsArenaCopyableFreshField(TypeRef type)
        => !CanArenaReset(type)
            && !ContainsUnresolvedLayoutType(type, [])
            && (IsWrappedOwnFieldType(type) || IsGeneralRcValueType(type))
            && !MayHoldHiddenReference(type, new HashSet<string>(StringComparer.Ordinal))
            && EmitDeepCopyIsComplete(type);

    // The names among those read, of a type with a function field, whose cells hold the value.
    private Dictionary<string, (int Slot, int Temp)> NamesBuiltOver(int valueTemp, HashSet<string> read, TcoContext tco, HashSet<int> copyTemps)
    {
        Dictionary<string, (int Slot, int Temp)> built = new(StringComparer.Ordinal);
        RebuildSource source = new([], tco.ParamSlots, valueTemp);
        foreach (string name in read.Order(StringComparer.Ordinal))
        {
            (int slot, TypeRef? type) = Lookup(name) switch
            {
                Binding.Local local => (local.Slot, local.Type),
                Binding.Scheme { S.Quantified.Count: 0 } scheme => (scheme.Slot, scheme.Type),
                _ => (-1, (TypeRef?)null),
            };
            if (slot >= 0
                && type is not null
                && RequestsClosureHolderResult(type)
                && SoleStoredTemp(slot, copyTemps) is { } storedTemp
                && CellHoldsValue(storedTemp, valueTemp, 0)
                && CanRebuild(storedTemp, source))
            {
                built[name] = (slot, storedTemp);
            }
        }

        return built;
    }

    private bool CellHoldsValue(int temp, int valueTemp, int depth)
        => temp == valueTemp
            || (depth <= 32
                && DefinitionOf(temp) is IrInst.Alloc or IrInst.AllocAdt
                && (CellFieldStores(temp)?.Exists(store => CellHoldsValue(store.Source, valueTemp, depth + 1)) ?? false));

    private void EmitFreshFieldCopyUnderNames(GeneralRcOwnedSlot owned, int valueTemp, List<(int Slot, int Temp)> built, TcoContext tco, HashSet<int> copyTemps)
    {
        string doneLabel = NewLabel("fresh_field_not_kept");
        int heldTemp = NewTemp();
        Emit(new IrInst.LoadLocal(heldTemp, owned.Slot));
        EmitSkipUnlessReferenceCounted(heldTemp, doneLabel);
        string sharedLabel = UnifiedKeptOwnersEnabled ? NewLabel("fresh_field_shared") : doneLabel;
        EmitSkipUnlessSoleOwner(heldTemp, owned.Type, sharedLabel);
        int copyTemp = EmitDeepCopyBehindRelease(heldTemp, Prune(owned.Type));
        RebuildSource source = new([], tco.ParamSlots, valueTemp, copyTemp);
        foreach ((int slot, int temp) in built)
        {
            int rebuiltTemp = EmitRebuilt(temp, source);
            copyTemps.Add(rebuiltTemp);
            Emit(new IrInst.StoreLocal(slot, rebuiltTemp));
        }

        EmitGeneralRcOwnedSlotDrops([owned]);
        MoveSharedSlotValueBehindAccumulator(owned, heldTemp, sharedLabel, doneLabel);
        Emit(new IrInst.Label(doneLabel));
    }
}
