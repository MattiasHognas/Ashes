namespace Ashes.Semantics;

// A returned arena literal holding an owned closure beside a computed value (`(held(5), Some(held))`)
// kept the closure's slot: any field that was neither a constant nor an owned closure stopped the
// demote, as it might be a part of the closure. A scalar field is no part of anything. A string
// field may be a string the closure captured, handed back by its call, so it is copied into the
// arena with the closures, before their slots are released. A field of any other type still stops
// the demote (GRC_NO_RETURNEDAGGREGATESTRINGFIELD).
public sealed partial class Lowering
{
    private static bool ReturnedAggregateStringFieldEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_RETURNEDAGGREGATESTRINGFIELD") is null;

    // Takes the scalar and string fields out of the literal's fields; returns the string fields.
    private List<ArenaLiteralField> TakeScalarAndStringFields(int literalTemp, TypeRef resultType, List<ArenaLiteralField> fields)
    {
        if (!ReturnedAggregateStringFieldEnabled)
        {
            return [];
        }

        Dictionary<int, TypeRef> literalTypes = [];
        NoteArenaLiteralTypes(literalTemp, resultType, literalTypes, 0);
        List<ArenaLiteralField> strings = [];
        fields.RemoveAll(field =>
        {
            TypeRef? type = literalTypes.TryGetValue(field.BaseTemp, out TypeRef? literalType)
                ? ArenaLiteralFieldType(field, literalType)
                : null;
            if (type is TypeRef.TStr)
            {
                strings.Add(field);
            }

            return type is TypeRef.TStr or TypeRef.TInt or TypeRef.TUInt or TypeRef.TFloat or TypeRef.TBool or TypeRef.TRune;
        });
        return strings;
    }

    // The type of the literal and of each literal nested in it, by the temp each is allocated into.
    private void NoteArenaLiteralTypes(int literalTemp, TypeRef type, Dictionary<int, TypeRef> types, int depth)
    {
        if (depth > 32 || !types.TryAdd(literalTemp, Prune(type)))
        {
            return;
        }

        foreach (IrInst instruction in _inst.ToList())
        {
            (ArenaLiteralField Field, int Source)? store = instruction switch
            {
                IrInst.SetAdtField set when set.Ptr == literalTemp => (new ArenaLiteralField(literalTemp, true, set.FieldIndex, set.Tagless), set.Source),
                IrInst.StoreMemOffset memory when memory.BasePtr == literalTemp => (new ArenaLiteralField(literalTemp, false, memory.OffsetBytes, false), memory.Source),
                _ => null,
            };
            if (store is { } found
                && ArenaLiteralTemp(found.Source, 0) is int nested
                && ArenaLiteralFieldType(found.Field, types[literalTemp]) is { } nestedType)
            {
                NoteArenaLiteralTypes(nested, nestedType, types, depth + 1);
            }
        }
    }

    // The type of a tuple's element, a cons cell's head or tail, or a constructor's field.
    private TypeRef? ArenaLiteralFieldType(ArenaLiteralField field, TypeRef literalType)
        => literalType switch
        {
            TypeRef.TTuple tuple when !field.Adt && field.Index % 8 == 0 && field.Index / 8 < tuple.Elements.Count => Prune(tuple.Elements[field.Index / 8]),
            TypeRef.TList list when !field.Adt => field.Index == 0 ? Prune(list.Element) : list,
            TypeRef.TNamedType named when field.Adt
                && DefinitionOf(field.BaseTemp) is IrInst.AllocAdt cell
                && cell.Tag < named.Symbol.Constructors.Count
                && field.Index < named.Symbol.Constructors[cell.Tag].Arity
                    => Prune(InstantiateConstructorParameterType(named.Symbol.Constructors[cell.Tag], field.Index, named)),
            _ => null,
        };

    // The owned slots holding a string (a call's result, `Kept(label = held(6), run = held)`): with
    // every string of the returned aggregate copied into the arena and every closure too, the result
    // holds none of them, and they are released behind the copies as the closures' slots are. The
    // result reached them, so nothing else released them (GRC_NO_COPIEDSTRINGSLOTRELEASE).
    private List<GeneralRcOwnedSlot> CopiedStringSlots(List<GeneralRcOwnedSlot> owned)
        => Environment.GetEnvironmentVariable("GRC_NO_COPIEDSTRINGSLOTRELEASE") is null
            ? [.. owned.Where(slot => Prune(slot.Type) is TypeRef.TStr
                && slot is { Predecessor: false, Loop: null, PartDuplicate: false, HandedOverParts: false, AliasTemp: < 0, KeptOf: < 0, HandedOwnersOf: < 0 })]
            : [];

    // The string fields' arena copies, stored into the literal.
    private void CopyArenaLiteralStringFields(List<ArenaLiteralField> strings)
    {
        foreach (ArenaLiteralField field in strings)
        {
            int copyTemp = EmitDeepCopyBehindRelease(EmitLoadArenaLiteralField(field), new TypeRef.TStr());
            Emit(field.Adt
                ? new IrInst.SetAdtField(field.BaseTemp, field.Index, copyTemp, field.Tagless)
                : new IrInst.StoreMemOffset(field.BaseTemp, field.Index, copyTemp));
        }
    }
}
