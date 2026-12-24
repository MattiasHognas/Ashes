using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A list successor a match, an if or a let answers (<c>inner(j + 1)(match a with | (s, js) :: _ ->
/// [(s, js)] | [] -> [])</c>). The back edge copies the list and the copy takes references of its own;
/// a list written in the call itself releases what its cells took through the literal, and one that
/// arrives through a join released nothing, so the text and the list matched out of the state were
/// left behind on every round. As for a tuple that arrives so, where every value reaching the
/// successor is an arena cell this function built and each part of it is a reference the construction
/// took and nothing else releases, the cells are walked behind the copy
/// (<c>GRC_NO_NAMEDLISTSUCCESSORCELLS</c>).
/// </summary>
public sealed partial class Lowering
{
    private void ReleaseNamedListSuccessorCells(int sourceTemp, TypeRef.TList list, Expr? sourceExpression)
    {
        TypeRef element = Prune(list.Element);
        if (Environment.GetEnvironmentVariable("GRC_NO_NAMEDLISTSUCCESSORCELLS") is not null
            || !GeneralRcEnabled
            || !CanTestRepresentation
            || sourceExpression is Expr.ListLit or Expr.Cons
            || CanArenaReset(element)
            || _resolvingBackEdgeLoop is not { } loop
            || _successorCopyParameterSlots is not { } parameterSlots
            || !ReferenceEquals(_successorCopyBody, _inst))
        {
            return;
        }

        // Read once on its way, the cell is no other successor's either.
        if (!ReachedOnlyByCellsOfOneHolder(sourceTemp, loop)
            || !TryCollectSuccessorCells(sourceTemp, parameterSlots, out List<int> cells))
        {
            return;
        }

        List<int> tuples = [];
        bool releasesTail = true;
        foreach (int cell in cells)
        {
            if (!ListCellsOwnTheirWords(cell, loop, parameterSlots, tuples, ref releasesTail))
            {
                return;
            }
        }

        EmitArenaListWordsRelease(sourceTemp, list, releasesTail, tuples);
    }

    // The cells of one chain, down to a counted tail or the empty list. The arena tuples among the
    // heads are collected: their parts are judged where they are released.
    private bool ListCellsOwnTheirWords(int cell, TcoContext loop, HashSet<int> parameterSlots, List<int> tuples, ref bool releasesTail)
    {
        for (int depth = 0; depth < 64; depth++)
        {
            if (!IsArenaListCellAllocation(cell)
                || !IsCellOfOneHolder(cell)
                || IsCopiedConsCellWithReleasedRetains(cell)
                || ConstructionWordSource(cell, HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListTailIndex)) is not int tail
                || ConstructionWordSource(cell, HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListHeadIndex)) is not int head)
            {
                return false;
            }

            if (DefinitionOf(head) is IrInst.Alloc { RuntimeManaged: false } && IsCellOfOneHolder(head))
            {
                tuples.Add(head);
            }
            else if (!IsReferenceOfOneCell(head, loop) && !IsArenaSettledText(head) && !IsStaticLiteralWord(head))
            {
                return false;
            }

            if (DefinitionOf(tail) is IrInst.LoadConstInt { Value: 0 }
                || (IsReferenceOfOneCell(tail, loop) && IsOwnedRetainOfParameterData(tail, parameterSlots))
                || IsOwnedJoinTail(tail))
            {
                return true;
            }

            if (IsJoinTailHeldBySlot(tail))
            {
                releasesTail = false;
                return true;
            }

            cell = tail;
        }

        return false;
    }

    // A retain made for the cell storing it: that store is its one reader, and no owned slot of the
    // loop releases it.
    private bool IsReferenceOfOneCell(int stored, TcoContext loop)
    {
        int definition = FindLastInstruction(instruction => instruction is IrInst.RcDup { RuntimeManaged: true } retain && retain.Target == stored);
        return definition >= 0
            && TempUseCount(stored, definition) == 1
            && !IsHeldByOwnedSlot(stored, loop);
    }

    // The head of an arena cell the walk passes: a counted value is released whole, and an arena tuple
    // part by part, each part where every tuple the head may be holds a reference to it.
    private void EmitArenaCellHeadRelease(int cellTemp, TypeRef element, List<int> tuples)
    {
        int headTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(headTemp, cellTemp, HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListHeadIndex)));
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, headTemp));
        string arenaLabel = NewLabel("rc_source_list_head_in_arena");
        Emit(new IrInst.JumpIfFalse(countedTemp, arenaLabel));
        EmitRuntimeManagedTcoSourceChildDrop(headTemp, element);
        if (element is not TypeRef.TTuple || tuples.Count == 0)
        {
            Emit(new IrInst.Label(arenaLabel));
            return;
        }

        string doneLabel = NewLabel("rc_source_list_head_done");
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(arenaLabel));
        (int Element, List<int> Stored)? outer = _releasedElementRead;
        _releasedElementRead = (headTemp, tuples);
        foreach (TypeRef part in TuplePartsApart(element))
        {
            TypeRef.TTuple tuple = (TypeRef.TTuple)Prune(part);
            if (IsSuccessorLetTupleType(tuple) && tuples.TrueForAll(built => ArenaTupleStoresOwnedElements(built, tuple)))
            {
                EmitArenaTupleElementsRelease(headTemp, tuple);
            }
        }

        _releasedElementRead = outer;
        Emit(new IrInst.Label(doneLabel));
    }
}
