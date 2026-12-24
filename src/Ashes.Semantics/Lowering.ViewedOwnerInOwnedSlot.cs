using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// The value a scope keeps alive because its result may name it (<c>let names = churn(3)([]) in let
/// z = Two("k")(names) in .. then z</c>) lost its owner there, and lived for the rest of the
/// program. It goes to an owned slot of the function instead, tied to the scope's result: the
/// return releases it behind the copy it makes of a result reaching it, or hands it on with one it
/// answers as it is (<c>GRC_NO_VIEWEDOWNERSLOT</c>).
///
/// A scope inside an iteration (<c>let r = (let names = .. in let z = .. in z) in loop(i + 1)(sum +
/// weight(r))</c>, a helper written into the loop) has one such value a turn. The back edge releases
/// it when every successor holds references of its own. It is not judged by the names of the
/// successors, since the result holding it goes by another (<c>GRC_NO_ITERATIONVIEWEDOWNERSLOT</c>).
/// </summary>
public sealed partial class Lowering
{
    // A let a returned closure may read, by name or as a view (`let big = .. in let w = mk(big) in
    // wrapOut(n)(..)(w)(big)`): a closure of a type the data gate declines stays an arena value, and
    // the let kept for it had no owner at all. It is settled at the return as an owner an arena
    // closure borrows is: released behind a copy of the result, or handed to the caller that asks
    // (GRC_NO_VIEWEDOWNERBEHINDCLOSURE).
    private bool KeepsViewedOwnerBehindDeclinedClosure(OwnershipInfo owner, TypeRef resultType)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_VIEWEDOWNERBEHINDCLOSURE") is not null
            || !GeneralRcEnabled
            || _inCoroutineBody
            || !ReturnsDeclinedClosure(resultType))
        {
            return false;
        }

        NoteKeptOwnerAwaitingResultCopy(owner);
        if (_keptOwnersAwaitingResultCopy.Count > 0 && ReferenceEquals(_keptOwnersAwaitingResultCopy[^1].Owner, owner))
        {
            _ = _viewedOwnersBehindClosure.Add(owner);
        }

        return true;
    }

    private readonly HashSet<OwnershipInfo> _viewedOwnersBehindClosure = new(ReferenceEqualityComparer.Instance);

    // The closure returned is a counted one a call handed over (`in spin(n)(word(name)(big))(name)(big)`):
    // it owns what it captured, and the function's other owned slots are released behind it.
    private bool IsViewedOwnerBehindCountedClosure(KeptOwnerAwaitingResultCopy entry, int returnedTemp, TypeRef resultType)
        => Prune(resultType) is TypeRef.TFun
            && _viewedOwnersBehindClosure.Contains(entry.Owner)
            && IsRuntimeManagedResultTemp(returnedTemp);

    private void ParkViewedOwner(OwnershipInfo owner, int resultTemp, TypeRef resultType)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_VIEWEDOWNERSLOT") is not null
            || !GeneralRcEnabled
            || _inCoroutineBody
            || Prune(resultType) is TypeRef.TFun
            || owner is not { RuntimeManaged: true, PerceusPatternOwner: false, IsResource: false, IsResourceBearing: false, CapturedByClosure: false, Type: { } ownerType }
            || owner.FrameDepth != _lambdaDepth
            || CanArenaReset(Prune(ownerType))
            || ContainsUnresolvedLayoutType(Prune(ownerType), []))
        {
            return;
        }

        bool leavesLoop = LeavesLoopThroughScopeOf(owner);
        if (!leavesLoop && Environment.GetEnvironmentVariable("GRC_NO_ITERATIONVIEWEDOWNERSLOT") is not null)
        {
            return;
        }

        int ownerTemp = NewTemp();
        Emit(new IrInst.LoadLocal(ownerTemp, owner.Slot));
        int ownedSlot = NewLocal();
        if (!leavesLoop)
        {
            KeepViewedOwnerLeftToSuccessor(ownedSlot, Prune(ownerType), resultTemp);
        }

        Emit(new IrInst.StoreLocal(ownedSlot, ownerTemp));
        RegisterGeneralRcOwnedSlot(ownedSlot, Prune(ownerType));
        GeneralRcOwnedSlot owned = _generalRcOwnedSlots[^1] with { AliasTemp = resultTemp };
        _generalRcOwnedSlots[^1] = leavesLoop ? owned : owned with { FreshSlot = -1 };
        if (!leavesLoop && owned.Loop is { } loop)
        {
            _iterationViewedOwnerSlots.Add((loop, ownedSlot));
        }

        if (leavesLoop)
        {
            NoteViewedOwnerOfArenaHolder(ownedSlot, resultType);
        }
    }

    // `let names = .. in let w = Cell(names) in if i == 7 then w else loop(w)`, `Cell` of a type with a
    // function field: the result stays in the arena and reads the value through the name `w`, so the
    // slot is no plain one, and the return left it to nobody. It goes to the caller with the result as
    // the field of a cell written there does. So does the reference taken for each place the name is
    // stored in outside a loop (`[w, w]`), and the value itself beside the cell in a constructor a loop
    // returns (GRC_NO_VIEWEDOWNEROFHOLDER).
    private static bool ViewedOwnerOfHolderEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_VIEWEDOWNEROFHOLDER") is null;

    private void NoteViewedOwnerOfArenaHolder(int ownedSlot, TypeRef resultType)
    {
        if (ViewedOwnerOfHolderEnabled
            && !HasFreeTypeVariables(resultType)
            && (RequestsClosureHolderResult(resultType) || ResultHandsKeptOwnersOver(resultType) || IsRecordHoldingClosure(resultType)))
        {
            _ = _replacedCellFieldSlots.Add((_inst, ownedSlot));
        }
    }

    private readonly HashSet<(TcoContext Loop, int Slot)> _iterationViewedOwnerSlots = [];

    // The last turn's value of such a slot, when the back edge left it: at the return its mark has
    // done its work, and it is offered to the caller like the turns before it.
    private bool IsIterationViewedOwnerLeftToResult(GeneralRcOwnedSlot owned)
        => owned is { AliasTemp: >= 0, Loop: { } loop }
            && _iterationViewedOwnerSlots.Contains((loop, owned.Slot))
            && Environment.GetEnvironmentVariable("GRC_NO_VIEWEDOWNERLEFTTOSUCCESSOR") is null;

    // Before the slot is stored again: the back edge clears the slot when it releases the value, so
    // one still there was left to a successor that may point into it (<c>loop(i - 1)((let names = ..
    // in let z = Two("k")(names) in z) :: acc)</c> with the accumulator in the arena, a helper
    // written into the loop). The slot holds one turn's value, and the next store lost it. It is
    // moved onto a list beside the loop, released at the return or handed on with a result reaching
    // the scope's (<c>GRC_NO_VIEWEDOWNERLEFTTOSUCCESSOR</c>).
    private void KeepViewedOwnerLeftToSuccessor(int ownedSlot, TypeRef ownerType, int resultTemp)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_VIEWEDOWNERLEFTTOSUCCESSOR") is not null
            || ReachesNonRegularType(ownerType))
        {
            return;
        }

        int heldTemp = NewTemp();
        Emit(new IrInst.LoadLocal(heldTemp, ownedSlot));
        KeepOwnerBehindArenaValue(heldTemp, ownerType, resultTemp);
        _viewedOwnerListSlots.Add((_inst, _generalRcOwnedSlots[^1].Slot));
    }

    private readonly HashSet<(List<IrInst> Body, int Slot)> _viewedOwnerListSlots = [];

    // A function answering a value of a closure and counted fields itself (<c>latest(i + 1)(n)(r)</c>
    // with <c>r</c> the scope's cell) hands on only the slots that cannot hold the answer. These hold
    // the scopes' values, a list of texts and never the cell over it, so they go with an arena
    // answer and are released behind a counted one, which owns what it holds.
    private bool IsViewedOwnerBehindMixedHolder(GeneralRcOwnedSlot owned)
        => Environment.GetEnvironmentVariable("GRC_NO_VIEWEDOWNERLEFTTOSUCCESSOR") is null
            && !HoldsMixedHolder(owned.Type, 0)
            && (_viewedOwnerListSlots.Contains((_inst, owned.Slot))
                || (owned.Loop is { } loop && _iterationViewedOwnerSlots.Contains((loop, owned.Slot))));

    private bool LeavesLoopThroughScopeOf(OwnershipInfo owner)
        => (_tcoCtx ?? _generalRcBackEdgeLoop) is not { } loop
            || (loop.Body is { } body
                && _viewedOwnerBodies.TryGetValue(owner, out (string Name, Expr Body) viewed)
                && IsLetBodyInTailPosition(body, viewed.Body));

    private static bool IsLetBodyInTailPosition(Expr expression, Expr letBody)
        => expression switch
        {
            Expr.Let let => ReferenceEquals(let.Body, letBody) || IsLetBodyInTailPosition(let.Body, letBody),
            Expr.If conditional => IsLetBodyInTailPosition(conditional.Then, letBody) || IsLetBodyInTailPosition(conditional.Else, letBody),
            Expr.Match match => match.Cases.Any(matchCase => IsLetBodyInTailPosition(matchCase.Body, letBody)),
            _ => false,
        };
}
