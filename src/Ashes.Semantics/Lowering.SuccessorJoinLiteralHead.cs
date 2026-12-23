using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A list literal left in the arena keeps each fresh reference-counted head in an owned slot,
    // released at the function's return. Inside the value that becomes a loop parameter left in the
    // arena (`let x = [tx(i)] in if .. then y else x` beside the old state) the literal may be that
    // parameter for any number of rounds, so no back edge can release the head, and the next round
    // that builds the literal overwrites the slot: one head leaked a round. The cell holds an arena
    // copy of the head instead, as a cons cell onto an arena list does, and the head is released
    // behind the copy (GRC_NO_SUCCESSORJOINLITERALHEADCOPY).
    private bool TryCopyFreshHeadIntoSuccessorJoinLiteralCell(LoweredValue head, int cellTemp, int storedTemp)
    {
        TypeRef type = Prune(head.Type);
        if (Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORJOINLITERALHEADCOPY") is not null
            || _tcoCtx is null
            || _arenaSuccessorJoin is null
            || _inCoroutineBody
            || storedTemp != head.Temp
            || type is TypeRef.TFun
            || !EmitDeepCopyIsComplete(type))
        {
            return false;
        }

        int copiedTemp = EmitArenaCopyOfReferenceCounted(head.Temp, type, releasesSource: true);
        Emit(new IrInst.StoreMemOffset(cellTemp, 0, copiedTemp));
        return true;
    }

    // A cell consed onto that literal in the same value (`(tx(i + 7), i) :: x`) is in the same
    // position: its fresh head went to an owned slot of the iteration, which no back edge releases
    // while an arena successor may hold the cell, and the next round that builds the cell stores
    // over it. The cell takes an arena copy the same way and the head is released behind it
    // (GRC_NO_SUCCESSORJOINCELLHEADCOPY).
    private bool CopiesFreshHeadIntoSuccessorJoinCell(Expr cell, LoweredValue head, LoweredValueRequest request, bool lateDuplicate)
    {
        TypeRef type = Prune(head.Type);
        return GeneralRcEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORJOINCELLHEADCOPY") is null
            && _tcoCtx is not null
            && _arenaSuccessorJoin is not null
            && !_inCoroutineBody
            && !lateDuplicate
            && type is TypeRef.TTuple
            && IsNewlyProducedRcTemp(head.Temp)
            && !CollectsCallArgumentRetain(head.Temp)
            && !IsNotedFunctionTemp(_freshHeadsOwnedBySlot, head.Temp)
            && !ContainsUnresolvedLayoutType(type, [])
            && EmitDeepCopyIsComplete(type)
            && !IsBackEdgeCopiedCell(cell)
            && !(request.EmitsRuntime(LoweredValueRuntimeRepresentation.List)
                && IsRuntimeManageableListElement(head.Type, head.Temp));
    }

    private LoweredValue? TryCopyFreshHeadIntoSuccessorJoinCell(Expr cell, LoweredValue head, LoweredValueRequest request, bool lateDuplicate)
        => CopiesFreshHeadIntoSuccessorJoinCell(cell, head, request, lateDuplicate)
            || (!lateDuplicate && _namedHeadsCopiedIntoSuccessorJoinCells.Remove((_inst, head.Temp)))
                ? CreateLoweredValue(EmitArenaCopyOfReferenceCounted(head.Temp, Prune(head.Type), releasesSource: true), head.Type)
                : null;

    // The same cell heading a counted let (`let p = (tx(i + 7), i) in p :: x`, `Some(..)` bound the
    // same way) took a reference to it, since the let's own is released with its scope. An owned
    // slot of the iteration cannot hold that reference either: the cell may be the arena parameter
    // for any number of rounds, and the next round that builds the cell stores over the slot. The
    // cell takes an arena copy of the let's value and its reference is released behind the copy
    // (GRC_NO_SUCCESSORJOINCELLNAMEDHEADCOPY).
    private readonly HashSet<(List<IrInst> Body, int Temp)> _namedHeadsCopiedIntoSuccessorJoinCells = [];

    private bool CopiesNamedHeadIntoSuccessorJoinCell(LoweredValue head)
    {
        TypeRef type = Prune(head.Type);
        return Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORJOINCELLNAMEDHEADCOPY") is null
            && Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORJOINCELLHEADCOPY") is null
            && _tcoCtx is not null
            && _arenaSuccessorJoin is not null
            && !_inCoroutineBody
            && type is TypeRef.TTuple or TypeRef.TNamedType
            && !ContainsUnresolvedLayoutType(type, [])
            && EmitDeepCopyIsComplete(type)
            && _namedHeadsCopiedIntoSuccessorJoinCells.Add((_inst, head.Temp));
    }
}
