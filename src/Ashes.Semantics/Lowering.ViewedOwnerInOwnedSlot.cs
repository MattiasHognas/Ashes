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
        if (owned.Loop is { } loop && (!leavesLoop || LoopExitViewedOwnerHandedOnEnabled))
        {
            _iterationViewedOwnerSlots.Add((loop, ownedSlot));
        }
    }

    // A scope a loop leaves through (<c>let names = .. in let z = Two("k")(names) in if i == 6 then z
    // else plain(i + 1)(n)(z)</c>) answers the cell over the list as the loop's result. The slot
    // holding the list is one of a loop, which the rule for a function that is none passed over: it
    // is offered at the return like the slot of a scope inside an iteration
    // (<c>GRC_NO_LOOPEXITVIEWEDOWNERHANDEDON</c>).
    private static bool LoopExitViewedOwnerHandedOnEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_LOOPEXITVIEWEDOWNERHANDEDON") is null;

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
