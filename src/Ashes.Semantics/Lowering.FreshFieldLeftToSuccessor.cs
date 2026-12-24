namespace Ashes.Semantics;

/// <summary>
/// A fresh counted value written into an arena cell inside a loop (<c>match Jobs(churn(k)([])) with
/// | Jobs(js) -> loop(i + 1)(n)(Jobs(js) :: acc)</c>, <c>let w = Two(h)(append(churn(1)([]))(t)) in
/// loop(i + 1)(n)(w)</c>) waits in an owned slot holding one turn's value. The back edge releases
/// it and clears the slot where no successor can hold it. Where one may (a part matched out of the
/// cell and put into another, a tail the next turn reads), the value stayed in the slot and the
/// next turn's store lost it: one value a turn. What the slot still holds when it is stored again
/// is moved onto a list beside the loop, one cell a turn, released when the function returns or
/// handed on with a result reaching the value. A slot with a predecessor of its own (the field of
/// a cell that replaces its parameter) is left to that rule
/// (<c>GRC_NO_FRESHFIELDLEFTTOSUCCESSOR</c>).
/// </summary>
public sealed partial class Lowering
{
    // The body of a task has no list to keep the value on, unless it is the loop of an async
    // `let recursive` helper under the contract (`match await sleep(0) with | Ok(_) -> let r =
    // Rec(tx(i))([]) in go(i - 1)(r)(given (j) -> j + size(r))`): the list is an owned slot of the
    // coroutine, saved across the await as a word of its frame, released behind the loop's result
    // or by the frame's dropper (GRC_NO_SUSPENDINGLOOPFIELDKEPT).
    private bool TaskBodyKeepsNoOwnerList
        => _inCoroutineBody
            && !(_asyncBodyContract
                && _tcoCtx is { CoroutineLoopFollowsContract: true }
                && Environment.GetEnvironmentVariable("GRC_NO_SUSPENDINGLOOPFIELDKEPT") is null);

    private void KeepFreshFieldLeftToSuccessor(int ownedSlot, int predecessorSlot, TypeRef fieldType, int valueTemp, TypeRef? cellType = null)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_FRESHFIELDLEFTTOSUCCESSOR") is not null
            || !GeneralRcEnabled
            || TaskBodyKeepsNoOwnerList
            || predecessorSlot >= 0
            || (_tcoCtx ?? _generalRcBackEdgeLoop) is null
            || fieldType is TypeRef.TFun
            || ReachesNonRegularType(fieldType))
        {
            return;
        }

        int heldTemp = NewTemp();
        Emit(new IrInst.LoadLocal(heldTemp, ownedSlot));
        KeepOwnerBehindArenaValue(heldTemp, fieldType, valueTemp);
        // Of a cell of closure and counted fields the slot goes to a caller that asks, with the result
        // that may be the cell (NoteLoopExitCellFieldSlot), and the list of what earlier turns left
        // stayed behind (`let q = Run(name = tx(i), go = st.go, jobs = []) in let recursive inner j a = ..
        // q .. in loop(i + 1)(n)(inner(0)(st))` beside a declining thunk): the list goes with it
        // (GRC_NO_LEFTFIELDLISTHANDED).
        if (cellType is not null
            && RequestsClosureHolderResult(cellType)
            && Environment.GetEnvironmentVariable("GRC_NO_LEFTFIELDLISTHANDED") is null)
        {
            _ = _parkedSuccessorLists.Add((_inst, _generalRcOwnedSlots[^1].Slot));
        }
    }

    // A fresh value written as an element of an arena list literal (<c>match [Name(tx(i)), Other(i)]
    // with | x :: _ -> let a = x in pong(i + 1)(n)(a)(acc)</c>) waits in an owned slot the same way,
    // and the next turn stored over the element a successor was still reading
    // (<c>GRC_NO_LITERALHEADLEFTTOSUCCESSOR</c>).
    private void KeepLiteralHeadLeftToSuccessor(int ownedSlot, TypeRef headType, int headTemp)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_LITERALHEADLEFTTOSUCCESSOR") is null)
        {
            int registered = _generalRcOwnedSlots.Count;
            KeepFreshFieldLeftToSuccessor(ownedSlot, -1, headType, headTemp);

            // The list of what earlier turns left goes to a caller that asks for the owners behind a
            // result of closure and counted fields: `let t = join("-")([f(Unit), "r"]) in
            // loop(i - 1)(Bx(wrapOf(i))([t]))`, the loop returning its arena state, released it nowhere
            // (GRC_NO_LEFTLITERALHEADLISTHANDED).
            if (_generalRcOwnedSlots.Count > registered
                && Environment.GetEnvironmentVariable("GRC_NO_LEFTLITERALHEADLISTHANDED") is null)
            {
                _ = _parkedSuccessorLists.Add((_inst, _generalRcOwnedSlots[^1].Slot));
            }
        }
    }

    // A name matched out of the loop's parameter and written into the cell that replaces it
    // (<c>| Jobs(h :: t) -> loop(i + 1)(n)(Name(h))</c>) is retained for the arena cell, and that
    // reference waits in an owned slot the same way. No back edge releases it, since the successor
    // holds it, so the next turn through the arm stored over it; it is kept as a fresh field is
    // (<c>GRC_NO_PROMOTEDMARKERLEFTTOSUCCESSOR</c>).
    private void KeepPromotedMarkerLeftToSuccessor(int ownedSlot, TypeRef fieldType, int markerTemp)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_PROMOTEDMARKERLEFTTOSUCCESSOR") is null)
        {
            KeepFreshFieldLeftToSuccessor(ownedSlot, -1, fieldType, markerTemp);
        }
    }
}
