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
