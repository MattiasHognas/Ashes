using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// The pattern-owner duplicates of an arena cell that is an element of an arena tuple
/// (`(candidate, target :: temps) :: rest`, an upsert's replacing arm). The tuple's own duplicates
/// are settled with the tuple: handed to an owned slot when a join copies the result cell the tuple
/// heads, released behind a normalizing copy of the tuple, or turned into arena copies when the
/// tuple is a loop's result. The cell inside it took the owner's duplicate of its tail too, and the
/// copy of the tuple copies that cell with references of its own, but nothing settled the cell's
/// duplicate: one reference per call was left behind.
///
/// The cell's duplicates are counted among the tuple's, so whatever settles the tuple's settles
/// them. Only a cell no other rule owns the duplicates of: built outside a loop's tail position, a
/// back edge's successor, a call's argument and a constructor's field.
/// </summary>
public sealed partial class Lowering
{
    private static bool TupleNestedCellDuplicatesEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_TUPLENESTEDCELLDUPS") is null;

    private readonly Dictionary<List<IrInst>, Dictionary<int, List<(int Temp, TypeRef Type)>>> _nestedCellOwnerDuplicatesByBody =
        new(ReferenceEqualityComparer.Instance);

    // At the cons: an arena cell's own duplicates, kept for the tuple that may store it.
    private void RecordNestedCellOwnerDuplicates(Expr.Cons cons, int cellTemp, bool tailPosition, (int Temp, TypeRef Type) head, (int Temp, TypeRef Type) tail)
    {
        if (!TupleNestedCellDuplicatesEnabled
            || !GeneralRcEnabled
            || tailPosition
            || (head.Temp < 0 && tail.Temp < 0)
            || _backEdgeArgumentPosition is not null
            || _tcoArgumentDestination is not null
            || _callArgumentRetainFrame is not null
            || _constructorFieldArgument is not null
            || IsBackEdgeCopiedCell(cons)
            || _backEdgeLateCopiedCells.Contains(cons)
            || _backEdgeRecordFieldCells.Contains(cons)
            || DefinitionOf(cellTemp) is not IrInst.Alloc { RuntimeManaged: false })
        {
            return;
        }

        if (!_nestedCellOwnerDuplicatesByBody.TryGetValue(_inst, out Dictionary<int, List<(int Temp, TypeRef Type)>>? byCell))
        {
            byCell = [];
            _nestedCellOwnerDuplicatesByBody[_inst] = byCell;
        }

        List<(int Temp, TypeRef Type)> duplicates = [];
        if (head.Temp >= 0)
        {
            duplicates.Add(head);
        }
        if (tail.Temp >= 0)
        {
            duplicates.Add(tail);
        }

        byCell[cellTemp] = duplicates;
    }

    // An arena tuple's duplicates with those of the arena cells it stores, each cell's taken once.
    private List<(int Temp, TypeRef Type)> WithNestedCellOwnerDuplicates(List<(int Temp, TypeRef Type)> duplicates, int[] elementTemps, bool runtimeManaged)
    {
        if (runtimeManaged
            || !_nestedCellOwnerDuplicatesByBody.TryGetValue(_inst, out Dictionary<int, List<(int Temp, TypeRef Type)>>? byCell))
        {
            return duplicates;
        }

        List<(int Temp, TypeRef Type)> combined = duplicates;
        foreach (int elementTemp in elementTemps)
        {
            if (byCell.Remove(elementTemp, out List<(int Temp, TypeRef Type)>? nested))
            {
                combined = combined == duplicates ? [.. duplicates] : combined;
                combined.AddRange(nested);
            }
        }

        return combined;
    }

    // The tuple's duplicates, its cells' among them, recorded for the rules that settle them.
    private void SettleArenaTupleOwnerDuplicates(
        int tupleTemp,
        (Expr.TupleLit Tuple, List<LoweredValue> Elements) literal,
        List<(int Temp, TypeRef Type)> duplicates,
        int[] elementTemps,
        bool runtimeManaged,
        (bool TailPosition, bool CopiedSuccessor) placement)
    {
        List<(int Temp, TypeRef Type)> ownerDuplicates = WithNestedCellOwnerDuplicates(duplicates, elementTemps, runtimeManaged);
        RecordArenaTupleOwnerDuplicates(tupleTemp, ownerDuplicates, runtimeManaged);
        DeferArenaCopiesOfLoopResultTupleParts(
            literal.Tuple,
            literal.Elements,
            ownerDuplicates,
            (runtimeManaged, placement.TailPosition, placement.CopiedSuccessor));
        KeepMatchedClosuresOfLoopResultTuple(duplicates, runtimeManaged, placement.TailPosition, placement.CopiedSuccessor);
    }
}
