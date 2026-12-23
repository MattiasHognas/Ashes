using Ashes.Frontend;

namespace Ashes.Semantics;

// A loop's successor cell built in the arena over a call's list result the caller owns on every
// path (`Name("k") :: append([Name("j")])(acc)` with a head type holding a closure, so the cell is
// no counted one; LowerCallDeepCopyOutListResult): the back edge copies the cell onto the heap and
// the copy takes a reference of its own to the tail, while the arena cell releases nothing. The
// result's own reference was left behind at every iteration, and the whole list with it. The result
// goes to an owned slot, released once the successor holds its reference, as a fresh head of such
// a cell does (GRC_NO_ARENACELLOWNEDCALLTAIL).
public sealed partial class Lowering
{
    private static bool ArenaCellOwnedCallTailEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ARENACELLOWNEDCALLTAIL") is null;

    // The list results a call's deep copy-out made owned on both of its paths.
    private readonly Dictionary<object, HashSet<int>> _deepCopiedOwnedListResults = NewFunctionTempNotes();

    private void NoteDeepCopiedOwnedListResult(int resultTemp)
        => NoteFunctionTemp(_deepCopiedOwnedListResults, resultTemp);

    // The cell is a tail self-call's argument itself, for a parameter the loop holds counted: the
    // back edge copies it.
    private bool IsSuccessorCellOfCountedLoopParameter(Expr.Cons cons)
        => IsBackEdgeCopiedCell(cons)
            || (_tcoArgumentExpression is { } argument
                && ReferenceEquals(StripOrSelf(argument), cons)
                && _tcoArgumentDestination is { } destination
                && destination.Loop.IsRuntimeManagedSlot(destination.Slot));

    private void KeepBackEdgeCellOwnedCallTailOwned(Expr.Cons cons, int tailTemp, TypeRef tailType)
    {
        if (!ArenaCellOwnedCallTailEnabled
            || !GeneralRcEnabled
            || !IsSuccessorCellOfCountedLoopParameter(cons)
            || StripOrSelf(cons.Tail) is not Expr.Call
            || !(IsNotedFunctionTemp(_deepCopiedOwnedListResults, tailTemp) || IsNewlyProducedRcTemp(tailTemp))
            || ContainsUnresolvedLayoutType(Prune(tailType), []))
        {
            return;
        }

        int ownedSlot = NewLocal();
        Emit(new IrInst.StoreLocal(ownedSlot, tailTemp));
        RegisterGeneralRcOwnedSlot(ownedSlot, Prune(tailType));
    }
}
