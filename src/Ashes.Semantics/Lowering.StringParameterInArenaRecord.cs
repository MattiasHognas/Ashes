namespace Ashes.Semantics;

/// <summary>
/// A function returning an arena record that stores its string parameter beside a closure over it
/// (`let box h = Box(name = h, run = (given (n) -> n + length(h)))`). Its entry normalization owns
/// the parameter, the closure's environment holds an arena copy of it, and the record, which cannot
/// be counted, stored the owned string itself: the caller copies the record out with a reference of
/// its own to the string, and the function's reference was released by nobody. The record stores an
/// arena copy too, made right before the return, and the parameter is released.
/// </summary>
public sealed partial class Lowering
{
    private static bool StringParameterInArenaRecordEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_STRINGPARAMETERINARENARECORD") is null;

    // True when the record now holds nothing of the parameter, which the caller of this then
    // releases. Only a result that is one arena literal, built here, qualifies, with every field
    // either the parameter as it was read or a value the parameter does not reach.
    private bool TryStoreStringParameterCopies(int argumentSlot, TypeRef parameterType, int bodyTemp)
    {
        if (!StringParameterInArenaRecordEnabled
            || !GeneralRcEnabled
            || Prune(parameterType) is not TypeRef.TStr
            || ArenaLiteralTemp(bodyTemp, 0) is not int literalTemp)
        {
            return false;
        }

        List<ArenaLiteralField> parameterFields = [];
        if (!CollectStringParameterFields(literalTemp, argumentSlot, parameterFields, 0) || parameterFields.Count == 0)
        {
            return false;
        }

        int ownedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(ownedTemp, argumentSlot));
        int copyTemp = NewTemp();
        Emit(new IrInst.CopyOutArena(copyTemp, ownedTemp, -1, RuntimeManaged: false, IrInst.CopyOutPurpose.IndependentClone));
        foreach (ArenaLiteralField field in parameterFields)
        {
            Emit(field.Adt
                ? new IrInst.SetAdtField(field.BaseTemp, field.Index, copyTemp, field.Tagless)
                : new IrInst.StoreMemOffset(field.BaseTemp, field.Index, copyTemp));
        }

        return true;
    }

    // The fields of the literal, and of the literals nested in it, that hold the parameter itself;
    // false when another field may hold it or a view of its bytes.
    private bool CollectStringParameterFields(int literalTemp, int argumentSlot, List<ArenaLiteralField> parameterFields, int depth)
    {
        if (depth > 32)
        {
            return false;
        }

        foreach (IrInst instruction in _inst.ToList())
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

            if (DefinitionOf(found.Source) is IrInst.LoadLocal { Slot: int slot } && slot == argumentSlot)
            {
                parameterFields.Add(found.Field);
            }
            else if (ArenaLiteralTemp(found.Source, 0) is int nested)
            {
                if (!CollectStringParameterFields(nested, argumentSlot, parameterFields, depth + 1))
                {
                    return false;
                }
            }
            else if (LocalSlotsReachingTemp(found.Source).Contains(argumentSlot))
            {
                return false;
            }
        }

        return true;
    }
}
