using Ashes.Frontend;

namespace Ashes.Semantics;

// A type copy inherits its generic body's shape: a constructor builds its cell in the arena, and
// the result contract the copy settles on copies that cell onto the reference-counted heap at the
// return, normalizing every field. When the cell was built just before the copy and nothing else
// has read it, the copy is the only use of the arena cell: the cell is built counted instead and
// its fields normalized as the copy would, one allocation where there were two.
public sealed partial class Lowering
{
    private static bool CountedFreshResultCellEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_COUNTEDFRESHRESULTCELL") is null;

    // Rebuilds the arena cell that ends the instruction list as a counted one with normalized
    // fields, when the cell is the source about to be copied. Returns the cell, or -1.
    private int TryBuildFreshArenaCellCounted(int sourceTemp, TypeRef type)
    {
        if (!CountedFreshResultCellEnabled
            || _typeCopyPinScope.Length == 0
            || !CanTestRepresentation
            || Prune(type) is not TypeRef.TNamedType named
            || FindTrailingArenaCell(sourceTemp) is not { } allocation
            || ConstructorOfCell(named, allocation) is not { } constructor)
        {
            return -1;
        }

        int start = _inst.Count - allocation.FieldCount - 1;
        List<IrInst.SetAdtField> fields = [.. _inst.Skip(start + 1).Cast<IrInst.SetAdtField>()];
        _inst.RemoveRange(start, _inst.Count - start);
        Emit(allocation with { RuntimeManaged = true });
        foreach (IrInst.SetAdtField field in fields)
        {
            TypeRef fieldType = Prune(InstantiateConstructorParameterType(constructor, field.FieldIndex, named));
            int source = CanArenaReset(fieldType) ? field.Source : EmitRuntimeManagedTcoDeepCopy(field.Source, fieldType);
            Emit(field with { Source = source });
        }

        MarkRuntimeManagedTemp(sourceTemp);
        return sourceTemp;
    }

    // The arena cell allocated into the temp, when the instruction list ends with its allocation and
    // one field store per field, each storing a value this function did not retain for the cell.
    private IrInst.AllocAdt? FindTrailingArenaCell(int cellTemp)
    {
        for (int index = _inst.Count - 1; index >= 0; index--)
        {
            switch (_inst[index])
            {
                case IrInst.SetAdtField field when field.Ptr == cellTemp && DefinitionOf(field.Source) is not IrInst.RcDup:
                    continue;
                case IrInst.AllocAdt { RuntimeManaged: false, FieldCount: > 0 } allocation
                    when allocation.Target == cellTemp && _inst.Count - index - 1 == allocation.FieldCount:
                    return allocation;
                default:
                    return null;
            }
        }

        return null;
    }

    private ConstructorSymbol? ConstructorOfCell(TypeRef.TNamedType named, IrInst.AllocAdt allocation)
    {
        foreach (ConstructorSymbol constructor in named.Symbol.Constructors)
        {
            if (constructor.Arity == allocation.FieldCount
                && GetConstructorTag(constructor) == allocation.Tag
                && IsTaglessConstructor(constructor) == allocation.Tagless)
            {
                return constructor;
            }
        }

        return null;
    }
}
