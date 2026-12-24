namespace Ashes.Semantics;

/// <summary>
/// A function returning a record of its string parameter beside a closure over it (`let box h =
/// Box(name = h, run = (given (n) -> n + length(h)))`), where the closure's type is admitted to
/// reference-counted data. The record is an arena literal the return copies out, counted. The
/// arena copies the field and the closure's environment took of the string (which is what a record
/// that stays in the arena needs, <see cref="TryStoreStringParameterCopies"/>) were each copied out
/// once more: two texts a record. The literal holds the parameter itself, in the field and in the
/// environment, the copy-out takes a reference for each, and the parameter is released behind it
/// (GRC_NO_STRINGSHAREDBYRECORDANDCLOSURE).
/// </summary>
public sealed partial class Lowering
{
    // Whether the return copies the result out into a counted record, whose every closure owns what
    // it captured, once the parameter is kept beside it (KeepStringParameterBehindClosureRecord).
    private bool ReturnsCountedCopyOfStringRecord(TypeRef parameterType, TypeRef resultType, int bodyTemp)
        => Environment.GetEnvironmentVariable("GRC_NO_STRINGSHAREDBYRECORDANDCLOSURE") is null
            && GeneralRcEnabled
            && !_inCoroutineBody
            && AdmittedClosureResultCopyEnabled
            && Prune(parameterType) is TypeRef.TStr
            && IsRecordHoldingClosure(resultType)
            && !IsGeneralRcValueType(resultType)
            && IsAdmittedClosureResultType(resultType)
            && ArenaLiteralTemp(bodyTemp, 0) is not null;

    // Each arena copy of the parameter made for an environment of a closure that is only a field of
    // the returned literal is taken out: the environment holds the parameter, which outlives the
    // literal's copy.
    private void ShareStringParameterWithRecordClosures(int argumentSlot, int bodyTemp)
    {
        if (ArenaLiteralTemp(bodyTemp, 0) is not int literalTemp)
        {
            return;
        }

        HashSet<int> literals = [];
        CollectNestedArenaLiterals(literalTemp, literals, 0);
        foreach (int slot in ArenaDemotedSlots())
        {
            List<IrInst.StoreLocal> stores = [.. _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == slot)];
            if (stores.Count == 2
                && DefinitionOf(stores[0].Source) is IrInst.LoadLocal { Slot: int source }
                && source == argumentSlot
                && DefinitionOf(stores[1].Source) is IrInst.CopyOutArena { RuntimeManaged: false } copy
                && copy.SrcTemp == stores[0].Source
                && _inst.OfType<IrInst.LoadLocal>().Where(load => load.Slot == slot)
                    .All(load => IsReadOnlyIntoFieldClosures(load.Target, literals)))
            {
                _inst.Remove(stores[1]);
                _inst.Remove(copy);
            }
        }
    }

    private void CollectNestedArenaLiterals(int literalTemp, HashSet<int> literals, int depth)
    {
        if (depth > 32 || !literals.Add(literalTemp))
        {
            return;
        }

        foreach (int source in _inst.Select(instruction => FieldStoreSource(instruction, literalTemp)).OfType<int>().ToList())
        {
            if (ArenaLiteralTemp(source, 0) is int nested)
            {
                CollectNestedArenaLiterals(nested, literals, depth + 1);
            }
        }
    }

    private static int? FieldStoreSource(IrInst instruction, int literalTemp)
        => instruction switch
        {
            IrInst.SetAdtField set when set.Ptr == literalTemp => set.Source,
            IrInst.StoreMemOffset store when store.BasePtr == literalTemp => store.Source,
            _ => null,
        };

    // Every use of the temp is a store into the environment of a closure whose every use is a store
    // into one of the literals.
    private bool IsReadOnlyIntoFieldClosures(int temp, HashSet<int> literals)
        => UsesOfTemp(temp).All(use => use is IrInst.StoreMemOffset store
            && store.Source == temp
            && store.BasePtr != temp
            && _inst.OfType<IrInst.MakeClosure>().Where(make => make.EnvPtrTemp == store.BasePtr).ToList() is [{ } closure]
            && UsesOfTemp(closure.Target).All(field => literals.Any(literal => FieldStoreSource(field, literal) == closure.Target)));

    private List<IrInst> UsesOfTemp(int temp)
        => [.. _inst.Where(instruction => StateMachineTransform.GetUsedTemps(instruction).Contains(temp))];
}
