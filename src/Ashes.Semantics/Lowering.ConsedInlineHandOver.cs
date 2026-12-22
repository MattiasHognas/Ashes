using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A handed-over closure-holder result consed onto a loop's arena accumulator where the call stands
/// (<c>loop(i + 1)(own(i) :: acc)</c>), or one arm of a join consed there or bound by a <c>let</c>
/// first (<c>(if c then own(i) else viaField(i)) :: acc</c>).
/// CopyKeptHandOversNamedByArenaSuccessors copies such a result into the arena when a <c>let</c>
/// names the call's own value; otherwise the back edge took the slot keeping it for one no
/// successor names and released the cell while the list still held it. An inline head has no other
/// reader, so the list cell stores the arena copy and the slot is released right away; the names
/// bound to a join are names of every slot an arm fills. Which arm ran is known only at run time,
/// so a slot is copied only when the value used is its cell (<c>GRC_NO_CONSEDINLINEHANDOVER</c>).
/// </summary>
public sealed partial class Lowering
{
    private static bool ConsedInlineHandOverEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_CONSEDINLINEHANDOVER") is null;

    private LoweredValue? TryCopyInlineHandOverIntoArenaCell(Expr.Cons cons, LoweredValue head, LoweredValueRequest request)
    {
        if (!ConsedInlineHandOverEnabled
            || !ConsedHandOverArenaCopyEnabled
            || !GeneralRcEnabled
            || cons.Head is Expr.Var or Expr.QualifiedVar
            || _tcoArgumentDestination is not { } destination
            || destination.Loop.TmcShapePresent
            || destination.Loop.IsRuntimeManagedSlot(destination.Slot)
            || IsBackEdgeCopiedCell(cons)
            || (request.EmitsRuntime(LoweredValueRuntimeRepresentation.List)
                && IsRuntimeManageableListElement(head.Type, head.Temp))
            || !_keptClosureHolderResults.TryGetValue(_inst, out KeptClosureHolderResults? kept))
        {
            return null;
        }

        List<GeneralRcOwnedSlot> held = [.. _generalRcOwnedSlots.Where(owned => !owned.Predecessor
            && kept.ResultTemps.TryGetValue(owned.Slot, out int resultTemp)
            && ReachesThroughJoins(head.Temp, resultTemp))];
        int headSlot = -1;
        foreach (GeneralRcOwnedSlot owned in held)
        {
            if (Prune(owned.Type) is not TypeRef.TNamedType named || ArenaCopyableKeptConstructors(named) is not { } constructors)
            {
                continue;
            }

            if (headSlot < 0)
            {
                headSlot = NewLocal();
                Emit(new IrInst.StoreLocal(headSlot, head.Temp));
            }

            EmitKeptHandOverArenaCopy(owned, named, constructors, new KeptResultNames([headSlot], [], []), kept.CopyTemps);
        }

        if (headSlot < 0)
        {
            return null;
        }

        int copiedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(copiedTemp, headSlot));
        return CreateLoweredValue(copiedTemp, head.Type);
    }

    // The names a let binds to a join, noted for every slot an arm of the join fills.
    private void NoteBindersOfJoinedHandOvers(int valueTemp, List<GeneralRcOwnedSlot> loopSlots, IEnumerable<string> names)
    {
        if (!ConsedInlineHandOverEnabled || !_keptClosureHolderResults.TryGetValue(_inst, out KeptClosureHolderResults? kept))
        {
            return;
        }

        foreach (GeneralRcOwnedSlot owned in loopSlots)
        {
            if (kept.ResultTemps.TryGetValue(owned.Slot, out int resultTemp) && ReachesThroughJoins(valueTemp, resultTemp))
            {
                owned.Binders?.UnionWith(names);
            }
        }
    }

    // Skips to the label when the names hold another value than the slot's cell: another arm's.
    private void EmitSkipUnlessNamesHoldKeptCell(int cellTemp, KeptResultNames names, string skipLabel)
    {
        if (!ConsedInlineHandOverEnabled || names.WholeSlots.Count == 0)
        {
            return;
        }

        int heldTemp = NewTemp();
        Emit(new IrInst.LoadLocal(heldTemp, names.WholeSlots.Min()));
        int sameTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(sameTemp, heldTemp, cellTemp));
        Emit(new IrInst.JumpIfFalse(sameTemp, skipLabel));
    }

    // Whether the temp may hold the call's result as it is: the result itself, or a read of a slot
    // some store of which may hold it, through borrows and joins.
    private bool ReachesThroughJoins(int temp, int resultTemp)
    {
        if (temp == resultTemp)
        {
            return true;
        }

        if (!ConsedInlineHandOverEnabled)
        {
            return false;
        }

        HashSet<int> visited = [];
        Stack<int> pending = new([temp]);
        while (pending.Count > 0)
        {
            int current = pending.Pop();
            if (current == resultTemp)
            {
                return true;
            }

            if (!visited.Add(current))
            {
                continue;
            }

            switch (DefinitionOf(current))
            {
                case IrInst.Borrow borrow:
                    pending.Push(borrow.SourceTemp);
                    break;
                case IrInst.LoadLocal load:
                    foreach (IrInst.StoreLocal store in _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == load.Slot))
                    {
                        pending.Push(store.Source);
                    }

                    break;
            }
        }

        return false;
    }
}
