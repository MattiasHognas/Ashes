namespace Ashes.Semantics;

// A successor handed to the back edge by name (`let again = match next with | Full(s) -> Full(s) ..
// in loop(n - 1)(again)`) is copied without a literal to tell which children its cell owns, and the
// copy released every reference-counted child of the dying cell. A child the cell stored as a bare
// read of another value's field (a binder matched out of a `let` bound cell, whose owner is that
// cell's own source) or through a retain left without effect was only borrowed: the copy's retain is
// the only reference the cell's child gained, and the release took the owner's. Such a child is not
// released when any cell reaching the successor stores it that way (GRC_NO_BORROWEDSUCCESSORCHILD).
public sealed partial class Lowering
{
    private static bool BorrowedSuccessorChildRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_BORROWEDSUCCESSORCHILD") is null;

    // An arena cell another function built (`loop(i + 1)(keep(last))`, `keep` answering
    // `Two("kept")(js)` over the list of the parameter it was given) points at values it took no
    // reference to: a callee that stores a fresh value in a cell answers a counted one. The copy
    // released the list as the cell's own, and so did the parameter the successor replaces
    // (GRC_NO_FOREIGNSUCCESSORCHILDREN).
    private static bool ForeignSuccessorBorrowsChildrenEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_FOREIGNSUCCESSORCHILDREN") is null;

    private bool NamedSuccessorBorrowsChild(int successorTemp, ConstructorSymbol constructor, int fieldIndex, TypeRef childType)
    {
        if (!BorrowedSuccessorChildRuleEnabled
            || _successorCopyParameterSlots is not { } parameterSlots
            || !ReferenceEquals(_successorCopyBody, _inst))
        {
            return false;
        }

        if (!TryCollectSuccessorCells(successorTemp, parameterSlots, out List<int> cells, countedCallResults: true)
            && !TryCollectCellsBesideParameterArms(successorTemp, parameterSlots, out cells, out _))
        {
            return ForeignSuccessorBorrowsChildrenEnabled;
        }

        foreach (int cell in cells)
        {
            int allocation = FindLastInstruction(instruction => instruction is IrInst.AllocAdt { RuntimeManaged: false } adt && adt.Target == cell);
            if (allocation >= 0
                && ((IrInst.AllocAdt)_inst[allocation]).Tag == GetConstructorTag(constructor)
                && ConstructionFieldSource(cell, fieldIndex) is int stored
                && (IsBareFieldRead(stored) || IsUnrealizedConstructionRetain(stored) || IsHeldByOwnedSlot(stored)))
            {
                return true;
            }

            if (allocation >= 0
                && ProvenSuccessorChildRuleEnabled
                && ((IrInst.AllocAdt)_inst[allocation]).Tag == GetConstructorTag(constructor)
                && !(ConstructionFieldSource(cell, fieldIndex) is int source && CellHoldsReferenceOfItsOwn(source, parameterSlots, [])))
            {
                // An arena tuple or list the cell points at is released through its elements, when
                // every one of them is known to be a reference the construction took.
                return !ArenaTupleChildOwnsElements(successorTemp, constructor, fieldIndex, childType, out _)
                    && !ArenaListChildOwnsWords(successorTemp, constructor, fieldIndex, childType);
            }
        }

        return false;
    }

    private static bool SlotHeldSuccessorChildRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_SLOTHELDSUCCESSORCHILD") is null;

    // The values an owned slot of a loop holds beside the arena cell storing them. Kept by loop:
    // the back edge is emitted into an instruction list of its own.
    private readonly HashSet<(TcoContext Loop, int Temp)> _slotHeldFieldValues = [];

    private void NoteSlotHeldFieldValue(int temp)
    {
        if ((_tcoCtx ?? _generalRcBackEdgeLoop) is { } loop)
        {
            _slotHeldFieldValues.Add((loop, temp));
        }
    }

    // A counted let read into an arena cell without a reference (`let names = churn(3)([]) in let w =
    // Jobs(names) in loop(i + 1)(w)`) keeps its own, which its scope or the back edge releases.
    private void NoteLetsBorrowedByArenaCell(IReadOnlyList<Ashes.Frontend.Expr> arguments, IReadOnlyList<int> argumentTemps, bool counted)
    {
        if (counted || !SlotHeldSuccessorChildRuleEnabled)
        {
            return;
        }

        for (int index = 0; index < arguments.Count; index++)
        {
            if (arguments[index] is Ashes.Frontend.Expr.Var variable && BorrowedCountedLet(arguments, variable.Name, argumentTemps[index]) is not null)
            {
                NoteSlotHeldFieldValue(argumentTemps[index]);
            }
        }
    }

    // A fresh list a let-bound cell stores (`let w = Jobs(churn(3)([])) in loop(i + 1)(w)`) belongs to
    // an owned slot, which the back edge releases. The copy the counted parameter takes of the named
    // cell released it a second time, as if the cell owned it; written in the call, the cell was
    // known not to (GRC_NO_SLOTHELDSUCCESSORCHILD).
    private bool IsHeldByOwnedSlot(int storedTemp)
        => _resolvingBackEdgeLoop is { } loop && IsHeldByOwnedSlot(storedTemp, loop);

    private bool IsHeldByOwnedSlot(int storedTemp, TcoContext loop)
        => SlotHeldSuccessorChildRuleEnabled
            && (_slotHeldFieldValues.Contains((loop, storedTemp)) || IsStoredIntoOwnedSlotOf(loop, storedTemp));

    // Whatever put the value there: a fresh field, a call's result, or the reference taken for a name
    // a pattern bound out of the parameter (`| Jobs(h :: t) -> let w = Name(h) in loop(i + 1)(w)`,
    // GRC_NO_SLOTSTOREDSUCCESSORCHILD).
    private bool IsStoredIntoOwnedSlotOf(TcoContext loop, int storedTemp)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_SLOTSTOREDSUCCESSORCHILD") is not null)
        {
            return false;
        }

        // The back edge is emitted into an instruction list of its own, which has no owned slots: the
        // ones it releases were recorded with the tail call.
        List<GeneralRcOwnedSlot> owners = _resolvingBackEdgeLoop is not null && _generalRcBackEdgeSlots.TryGetValue(_generalRcBackEdgeId, out List<GeneralRcOwnedSlot>? recorded)
            ? recorded
            : _generalRcOwnedSlots;
        HashSet<int> slots = [.. owners.Where(owned => !owned.Predecessor && ReferenceEquals(owned.Loop, loop)).Select(owned => owned.Slot)];

        // A pattern owner's reference reaches its slot only once the function's owners are placed:
        // until then the slot is listed with the reference it waits for.
        return _handedOverMarkerSlots.Exists(marker => marker.MarkerTemp == storedTemp && slots.Contains(marker.Slot))
            || FindLastInstruction(instruction => instruction is IrInst.StoreLocal store && store.Source == storedTemp && slots.Contains(store.Slot)) >= 0;
    }
}
