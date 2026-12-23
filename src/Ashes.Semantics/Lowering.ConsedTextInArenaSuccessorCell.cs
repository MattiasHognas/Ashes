namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // An arena cell that replaces a loop parameter over a list consed in place from a matched text
    // (`| Two(s, js) -> loop(i + 1)(n)(Jobs(s :: js))`): the cons cell is an arena cell too, and
    // the reference it took to the text, real once the text's own owner is placed, was given back
    // by neither cell. The reference is put on a list kept beside the successor until the function
    // returns or hands it on with its result. Only a cell for a parameter the back edge does not
    // make counted is taken: that copy releases the reference
    // (GRC_NO_CONSEDTEXTINARENASUCCESSORCELL).
    private void KeepConsedTextsOfArenaSuccessorCells(TcoContext tco, (int[] Temps, TypeRef[] Types) successors)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_CONSEDTEXTINARENASUCCESSORCELL") is not null || !GeneralRcEnabled)
        {
            return;
        }

        for (int i = 0; i < successors.Temps.Length && i < successors.Types.Length; i++)
        {
            int cellTemp = successors.Temps[i];
            if (i >= tco.ParamSlots.Count
                || tco.RuntimeManagedSlotsInOrder.Contains(tco.ParamSlots[i])
                || DefinitionOf(cellTemp) is not IrInst.AllocAdt { RuntimeManaged: false } cell
                || Prune(successors.Types[i]) is not TypeRef.TNamedType named
                || !RequestsClosureHolderResult(named)
                || named.Symbol.Constructors.FirstOrDefault(candidate => GetConstructorTag(candidate) == cell.Tag) is not { } constructor)
            {
                continue;
            }

            List<IrInst.SetAdtField> fields = [.. _inst.OfType<IrInst.SetAdtField>().Where(field => field.Ptr == cellTemp && field.FieldIndex < constructor.Arity)];
            foreach (IrInst.SetAdtField field in fields)
            {
                if (Prune(InstantiateConstructorParameterType(constructor, field.FieldIndex, named)) is TypeRef.TList list
                    && IsFlatCountedType(list.Element)
                    && DefinitionOf(field.Source) is IrInst.Alloc { RuntimeManaged: false })
                {
                    KeepConsedTextOfArenaCell(field.Source, Prune(list.Element), cellTemp);
                }
            }
        }
    }

    private void KeepConsedTextOfArenaCell(int consTemp, TypeRef elementType, int cellTemp)
    {
        if (_inst.OfType<IrInst.StoreMemOffset>().FirstOrDefault(store => store.BasePtr == consTemp && store.OffsetBytes == 0) is not { } head
            || !PatternOwnerAggregateDuplicates.Contains(head.Source))
        {
            return;
        }

        int index = _inst.FindLastIndex(instruction => instruction is IrInst.RcDup duplicate && duplicate.Target == head.Source);
        if (index >= 0 && _inst[index] is IrInst.RcDup { RuntimeManaged: false } marker)
        {
            _inst[index] = marker with { RuntimeManaged = true };
            PatternOwnerAggregateDuplicates.Remove(marker.Target);
            KeepOwnerBehindArenaValue(marker.Target, elementType, cellTemp);
        }
    }
}
