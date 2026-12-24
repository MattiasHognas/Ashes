using Ashes.Frontend;

namespace Ashes.Semantics;

// A successor `let` whose value is a tuple (`let next = match last with | (s, k) -> (s, k + 1) ..
// in loop(n - 1)(next)`) binds an arena tuple that owns the references its string elements hold,
// exactly as a successor `let`'s variant cell owns its children. The back edge's copy of the tuple
// took references of its own and released nothing, so each iteration's retain survived. The copy of
// a tuple successor handed on by name is followed by the release of the dying tuple's string
// elements, and the tuple is released on every other way out of the `let` as a variant cell is,
// when every value reaching it is an arena tuple this function built that stores a retain or a
// fresh concatenation for each string (GRC_NO_SUCCESSORLETTUPLE).
public sealed partial class Lowering
{
    private static bool SuccessorLetTupleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORLETTUPLE") is null;

    // A tuple with a heap element, all of whose heap elements a release can walk.
    private bool IsSuccessorLetTupleType(TypeRef type)
    {
        if (!SuccessorLetTupleEnabled || Prune(type) is not TypeRef.TTuple tuple)
        {
            return false;
        }

        bool found = false;
        foreach (TypeRef element in tuple.Elements)
        {
            TypeRef pruned = Prune(element);
            if (CanArenaReset(pruned))
            {
                continue;
            }

            if (!IsReleasableTupleElement(pruned))
            {
                return false;
            }

            found = true;
        }

        return found;
    }

    private bool SuccessorTuplesOwnTheirElements(int tupleTemp, TypeRef.TTuple tuple, HashSet<int> parameterSlots)
    {
        if (!TryCollectSuccessorCells(tupleTemp, parameterSlots, out List<int> cells, countedTuples: true))
        {
            return false;
        }

        foreach (int cell in cells)
        {
            if (FindLastInstruction(instruction => instruction is IrInst.Alloc { RuntimeManaged: false } built && built.Target == cell) < 0
                || !ArenaTupleStoresOwnedElements(cell, tuple))
            {
                return false;
            }
        }

        return true;
    }

    private int EmitTupleSuccessorCopy(int sourceTemp, TypeRef.TTuple tuple, Expr? sourceExpression)
    {
        if (ArenaTupleLiteralSuccessor(sourceTemp, tuple, sourceExpression) is { } literal)
        {
            int literalCopyTemp = EmitRuntimeManagedTcoTupleSuccessorCopy(sourceTemp, tuple, literal);
            NameCellsBorrowingInTupleSuccessor(sourceTemp, tuple, literal);
            return literalCopyTemp;
        }

        int copiedTemp = EmitRuntimeManagedTcoDeepCopy(sourceTemp, tuple);
        if (sourceExpression is not Expr.TupleLit)
        {
            foreach (TypeRef part in TuplePartsApart(tuple))
            {
                ReleaseNamedTupleSuccessorElements(sourceTemp, (TypeRef.TTuple)Prune(part));
            }

            ReleaseCellsInAnsweredTuple(sourceTemp, tuple);
            NameCellsBorrowingInTupleSuccessor(sourceTemp, tuple, literal: null);
        }

        return copiedTemp;
    }

    // After the back edge's copy of a tuple successor that is not written as a literal there.
    private void ReleaseNamedTupleSuccessorElements(int sourceTemp, TypeRef.TTuple tuple)
    {
        if (!IsSuccessorLetTupleType(tuple)
            || !CanTestRepresentation
            || _successorCopyParameterSlots is not { } parameterSlots
            || !ReferenceEquals(_successorCopyBody, _inst)
            || !SuccessorTuplesOwnTheirElements(sourceTemp, tuple, parameterSlots))
        {
            return;
        }

        string doneLabel = NewLabel("rc_source_tuple_kept");
        if (_earlierSuccessorSources is { } earlier)
        {
            foreach (int other in earlier)
            {
                int differsTemp = NewTemp();
                Emit(new IrInst.CmpIntNe(differsTemp, sourceTemp, other));
                Emit(new IrInst.JumpIfFalse(differsTemp, doneLabel));
            }
        }

        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, sourceTemp));
        string arenaLabel = NewLabel("rc_source_tuple_in_arena");
        Emit(new IrInst.JumpIfFalse(countedTemp, arenaLabel));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(arenaLabel));
        EmitArenaTupleElementsRelease(sourceTemp, tuple);
        Emit(new IrInst.Label(doneLabel));
    }
}
