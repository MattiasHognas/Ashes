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

    // With more cells in front (`a :: b :: append(xs)(acc)`) the call is the tail of the last one,
    // which the back edge copies with the first: every arena cell of the chain, down to the counted
    // list it takes a reference to (GRC_NO_ARENACELLOWNEDCALLINNERTAIL).
    private bool IsInnerCellOfCountedLoopParameterSuccessor(Expr.Cons cons)
        => Environment.GetEnvironmentVariable("GRC_NO_ARENACELLOWNEDCALLINNERTAIL") is null
            && ((_backEdgeCopiedCell is { } copied && IsOnTailChainOf(copied, cons))
                || _backEdgeCopiedArmCells.Any(arm => IsOnTailChainOf(arm, cons))
                || (_tcoArgumentExpression is { } argument
                    && _tcoArgumentDestination is { } destination
                    && destination.Loop.IsRuntimeManagedSlot(destination.Slot)
                    && IsOnTailChainOf(argument, cons)));

    private bool IsOnTailChainOf(Expr outer, Expr.Cons inner)
    {
        Expr current = StripOrSelf(outer);
        while (current is Expr.Cons cell)
        {
            if (ReferenceEquals(cell, inner))
            {
                return true;
            }

            current = StripOrSelf(cell.Tail);
        }

        // Cells in front of a call inside a branch chosen as the tail (`a :: (if c then b ::
        // append(xs)(acc) else acc)`) are copied with the rest of the chain.
        return ArenaCellOwnedTailSlotEnabled && current switch
        {
            Expr.If conditional => IsOnTailChainOf(conditional.Then, inner) || IsOnTailChainOf(conditional.Else, inner),
            Expr.Match match => match.Cases.Any(matchCase => IsOnTailChainOf(matchCase.Body, inner)),
            _ => false,
        };
    }

    private void KeepBackEdgeCellOwnedCallTailOwned(Expr.Cons cons, int tailTemp, TypeRef tailType)
    {
        if (!ArenaCellOwnedCallTailEnabled
            || !GeneralRcEnabled
            || !(IsNotedFunctionTemp(_deepCopiedOwnedListResults, tailTemp) || IsNewlyProducedRcTemp(tailTemp) || IsOwnedChoiceTail(cons, tailTemp))
            || ContainsUnresolvedLayoutType(Prune(tailType), [])
            || AnOwnedSlotAnswersFor(tailTemp))
        {
            return;
        }

        bool copiedAtBackEdge = IsSuccessorCellOfCountedLoopParameter(cons) || IsInnerCellOfCountedLoopParameterSuccessor(cons);
        if (!(copiedAtBackEdge && (StripOrSelf(cons.Tail) is Expr.Call || ArenaCellOwnedTailSlotEnabled))
            && !KeepsOwnedTailUnderAnotherName(cons, tailTemp))
        {
            return;
        }

        int ownedSlot = NewLocal();
        Emit(new IrInst.StoreLocal(ownedSlot, tailTemp));
        RegisterGeneralRcOwnedSlot(ownedSlot, Prune(tailType));
        if (!copiedAtBackEdge)
        {
            _generalRcOwnedSlots[^1] = _generalRcOwnedSlots[^1] with { AliasTemp = tailTemp, FreshSlot = -1 };
        }
    }

    // One slot answers for the list. The copy that moves a chain's tail instead of retaining it (a
    // cell in front of the function's own recursive result) takes the reference out of that slot
    // (ConsChainTailOwnedSlot), so there must not be a second.
    private bool AnOwnedSlotAnswersFor(int temp)
    {
        HashSet<int> slots = [.. _generalRcOwnedSlots.Select(owned => owned.Slot)];
        return (DefinitionOf(temp) is IrInst.LoadLocal load && slots.Contains(load.Slot))
            || _inst.Exists(instruction => instruction is IrInst.StoreLocal store && store.Source == temp && slots.Contains(store.Slot));
    }

    private static bool ArenaCellOwnedTailSlotEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ARENACELLOWNEDTAILSLOT") is null;

    // The cell is, or is a tail of, what the loop answers from an exit (`if i == n then a ::
    // append(xs)(acc) else ..`): the return copies the answer and releases the slot behind it.
    private bool IsExitResultCell(Expr expression, Expr.Cons cons)
        => expression switch
        {
            Expr.Let let => IsExitResultCell(let.Body, cons),
            Expr.If conditional => IsExitResultCell(conditional.Then, cons) || IsExitResultCell(conditional.Else, cons),
            Expr.Match match => match.Cases.Any(matchCase => IsExitResultCell(matchCase.Body, cons)),
            Expr.Cons cell => IsOnTailChainOf(cell, cons),
            _ => false,
        };

    // A cell with a constant head stays in the arena in front of one whose head was built counted
    // (`let more = Name("b") :: Name(fromInt(n)) :: two(n - 1) in more`): the counted cell's one
    // reference is held by the arena cell alone (GRC_NO_COUNTEDCELLUNDERARENACELL).
    private bool IsCountedCellWrittenAsTail(Expr.Cons cons, int tailTemp)
        => Environment.GetEnvironmentVariable("GRC_NO_COUNTEDCELLUNDERARENACELL") is null
            && StripOrSelf(cons.Tail) is Expr.Cons
            && DefinitionOf(tailTemp) is IrInst.Alloc { RuntimeManaged: true };

    // The tail a branch chooses (`a :: (if c then append(xs)(acc) else acc)`) is owned when the
    // join was made to hold a reference of its own on every arm.
    private bool IsOwnedChoiceTail(Expr.Cons cons, int tailTemp)
        => ArenaCellOwnedTailSlotEnabled
            && StripOrSelf(cons.Tail) is Expr.If or Expr.Match
            && IsRuntimeManagedResultTemp(tailTemp)
            && (IsNormalizedJoinTemp(tailTemp) || EveryArmStoresItsOwnReference(tailTemp));

    // A read of the slot a normalization settled: a retain where the value was counted, a counted copy
    // where it was not.
    private bool IsNormalizationResult(int temp)
        => DefinitionOf(temp) is IrInst.LoadLocal { Slot: int slot }
            && _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == slot).Select(store => DefinitionOf(store.Source)).ToList() is { Count: 2 } sources
            && sources.TrueForAll(source => source is IrInst.RcDup { RuntimeManaged: true }
                or IrInst.CopyOutList { RuntimeManaged: true }
                or IrInst.CopyOutArena { RuntimeManaged: true });

    // Beside a call's result, an arm answering a matched name (`else rest`) stores the reference
    // taken for it, so the join needed no normalization.
    private bool EveryArmStoresItsOwnReference(int joinTemp, bool settledRetains = false)
        => DefinitionOf(joinTemp) is IrInst.LoadLocal { Slot: int slot }
            && _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == slot).Select(store => store.Source).ToList() is { Count: > 0 } sources
            && sources.TrueForAll(source => IsNormalizedJoinTemp(source)
                || IsOwnedScopeJoinTemp(source)
                || IsNewlyProducedRcTemp(source)
                || IsRuntimeRetainTemp(source)
                || (settledRetains && (IsOwnedWordRetain(source) || IsNormalizationResult(source)))
                || IsNotedFunctionTemp(_deepCopiedOwnedListResults, source)
                || (_retainedPatternOwnerArmTempsByBody.TryGetValue(_inst, out HashSet<int>? retained) && retained.Contains(source))
                || DefinitionOf(source) is IrInst.LoadConstInt { Value: 0 });

    // The reference taken for a matched name an inner cell of the chain heads (`a :: x :: append(xs)
    // (rest)`, `x` out of the list the loop walks) has no holder that releases it, as the same name
    // in a constructor's cell has none: the slot takes it once the function's owners are placed
    // (GRC_NO_INNERCELLMATCHEDHEAD).
    private void KeepInnerCellMatchedHeadOwned(Expr.Cons cons, LoweredValue head)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_INNERCELLMATCHEDHEAD") is null
            && GeneralRcEnabled
            && !IsSuccessorCellOfCountedLoopParameter(cons)
            && IsInnerCellOfCountedLoopParameterSuccessor(cons)
            && IsArenaCellPatternOwnerMarker(head.Temp)
            && IsBorrowedRetainableParameterType(Prune(head.Type)))
        {
            HandArenaCellMarkerToOwnedSlot(head.Temp, Prune(head.Type));
        }
    }

    // A cell a `let` in tail position of a loop binds (`let more = a :: append(xs)(acc) in
    // loop(more)`), or one a call is handed (`append(a :: append(xs)([]))(acc)`), holds the same
    // reference and goes by another name at the back edge, which therefore releases the tail only
    // when every successor holds references of its own. So does the cell a loop answers from an exit,
    // and any cell of a function that is no loop, which builds it once a call. The slot is tied to
    // the tail, so a result that reaches the cell reaches it (GRC_NO_ARENACELLOWNEDTAILSLOT).
    private bool KeepsOwnedTailUnderAnotherName(Expr.Cons cons, int tailTemp)
        => ArenaCellOwnedTailSlotEnabled
            && (StripOrSelf(cons.Tail) is Expr.Call or Expr.If or Expr.Match || IsCountedCellWrittenAsTail(cons, tailTemp))
            && ((_loopCellLet is { } let && IsOnTailChainOf(let.Value, cons))
                || (_tcoCtx?.Body is { } body && _tcoArgumentDestination is null && IsExitResultCell(body, cons))
                || (_tcoCtx ?? _generalRcBackEdgeLoop) is null
                || IsLoopCellOutsideSuccessors
                || IsCellHandedToCall
                || IsCellHandedToConstrainedCall(cons));

    private bool IsCellHandedToCall
        => _callArgumentRetainFrame is { } frame
            && ReferenceEquals(frame.Body, _inst)
            && (frame.Collecting || CellHandedToReadingCallEnabled);

    // A call whose result cannot reach its argument (`acc + total(a :: append(xs)([]))` in a loop's
    // successor) collects no retains, and a call of a constrained function (`said(a :: append(xs)
    // ([]))("")`, `said` adding with an operator) opens no frame at all: the cell either is handed
    // holds the tail's only reference just the same (GRC_NO_CELLHANDEDTOREADINGCALL).
    private static bool CellHandedToReadingCallEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CELLHANDEDTOREADINGCALL") is null;

    // The argument of a constrained function's call being lowered.
    private Expr? _constrainedCallArgument;

    private bool IsCellHandedToConstrainedCall(Expr.Cons cons)
        => _constrainedCallArgument is { } argument
            && CellHandedToReadingCallEnabled
            && IsOnTailChainOf(argument, cons);

    private LoweredValue LowerConstrainedCallArgument(Expr argument, LoweredValueRequest request)
    {
        Expr? outer = _constrainedCallArgument;
        _constrainedCallArgument = argument;
        LoweredValue lowered = LowerExpr(argument, request);
        _constrainedCallArgument = outer;
        return lowered;
    }

    // A cell a loop builds outside every successor (the element of the list it produces, `(t :: "m"
    // :: (if c then ts else us)) :: built(n - 1)`) is copied by whatever holds it, like a cell of a
    // function that is no loop (GRC_NO_LOOPCELLOWNEDTAILSLOT).
    private bool IsLoopCellOutsideSuccessors
        => Environment.GetEnvironmentVariable("GRC_NO_LOOPCELLOWNEDTAILSLOT") is null
            && _tcoCtx is not null
            && _tcoArgumentDestination is null
            && _tcoArgumentExpression is null;
}
