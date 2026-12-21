using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool ConsHeadHeldRetainsEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CONSHEADHELDRETAINS") is null;

    /// <summary>
    /// The cons-head counterpart of RetainsHeldPastTheCopy: a successor consing a freshly built
    /// record onto a list (`Slot(annotation = annotation, owners = []) :: reversed`) whose arena head
    /// stores a retain of a value that is not a loop parameter read (a name matched out of one). The
    /// back edge's list copy copies the arena head, taking a reference of its own to each child, and
    /// the arena head never releases anything, so its retain is released right after that copy. Each
    /// entry carries the head cell, checked at run time: a head on the reference-counted heap is
    /// shared by the copy, and keeps its retain.
    /// </summary>
    private List<(int Cell, int Temp, TypeRef Type)> ConsHeadRetainsHeldPastTheCopy(int valueTemp, TypeRef argType, Expr successor, IReadOnlyCollection<(int Slot, int ActiveSlot)> parameters)
    {
        List<(int Cell, int Temp, TypeRef Type)> held = [];
        if (!ConsHeadHeldRetainsEnabled
            || successor is not Expr.Cons { Head: var head }
            || !(head is Expr.RecordLit || IsConstructorExpression(head))
            || Prune(argType) is not TypeRef.TList { Element: var element }
            || Prune(element) is not TypeRef.TNamedType named)
        {
            return held;
        }

        HashSet<int> parameterSlots = [.. parameters.Select(parameter => parameter.Slot)];
        int headOffset = HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListHeadIndex);
        var visited = new HashSet<int>();
        foreach (int cell in ArenaCellsCarrying(valueTemp, parameterSlots))
        {
            foreach (IrInst.StoreMemOffset store in _inst.OfType<IrInst.StoreMemOffset>().Where(store => store.BasePtr == cell && store.OffsetBytes == headOffset).ToList())
            {
                if (!IsArenaCell(store.Source) || !StoredOnlyAsTheHead(store.Source))
                {
                    continue;
                }

                List<(int Temp, TypeRef Type)> retains = [];
                CollectRetainsHeldByCell(store.Source, named, retains, visited);
                held.AddRange(retains.Select(retain => (store.Source, retain.Temp, retain.Type)));
            }
        }

        return held;
    }

    private void ReleaseConsHeadRetainsHeldPastTheCopy(List<(int Cell, int Temp, TypeRef Type)> held)
    {
        foreach ((int cell, int temp, TypeRef type) in held)
        {
            string keptLabel = NewLabel("cons_head_retain_kept");
            int countedTemp = NewTemp();
            Emit(new IrInst.IsReferenceCounted(countedTemp, cell));
            int arenaTemp = NewTemp();
            int zeroTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(zeroTemp, 0));
            Emit(new IrInst.CmpIntEq(arenaTemp, countedTemp, zeroTemp));
            Emit(new IrInst.JumpIfFalse(arenaTemp, keptLabel));
            EmitRuntimeManagedChildDrop(temp, type);
            Emit(new IrInst.Label(keptLabel));
        }
    }

    // The head cell is read only by its own field stores and the one store that makes it the head:
    // nothing else, an arena successor included, still borrows its children once the copy is made.
    private bool StoredOnlyAsTheHead(int cell)
    {
        int allocation = FindLastInstruction(instruction => instruction is IrInst.AllocAdt adt && adt.Target == cell);
        int fieldStores = _inst.Count(instruction => instruction is IrInst.SetAdtField field && field.Ptr == cell);
        return allocation >= 0 && TempUseCount(cell, allocation) == fieldStores + 1;
    }
}
