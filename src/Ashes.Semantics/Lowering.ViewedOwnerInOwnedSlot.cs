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
        Emit(new IrInst.StoreLocal(ownedSlot, ownerTemp));
        RegisterGeneralRcOwnedSlot(ownedSlot, Prune(ownerType));
        GeneralRcOwnedSlot owned = _generalRcOwnedSlots[^1] with { AliasTemp = resultTemp };
        _generalRcOwnedSlots[^1] = leavesLoop ? owned : owned with { FreshSlot = -1 };
    }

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
