using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A let owner KeepOwnerBorrowedByEscapingArenaClosure keeps for the rest of the program, because
    // an arena closure borrowing it may live on in the let's value, is released behind the
    // function's admitted result copy instead (OwnAdmittedClosureResult): every closure the copy
    // holds was copied with its environment normalizer, which took a reference of its own to the
    // owner, and nothing else the function built outlives its return. Declined inside a loop (the
    // slot would hold an earlier iteration's value), in a function that may run as a coroutine, under
    // a live handler or as a worker, and for an owner of an enclosing frame. A let on one branch
    // leaves the slot zero on the others: locals start zeroed and each let has a slot of its own
    // (GRC_NO_KEPTOWNERBEHINDRESULTCOPY).
    private static bool KeptOwnerBehindResultCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_KEPTOWNERBEHINDRESULTCOPY") is null;

    private sealed record KeptOwnerAwaitingResultCopy(OwnershipInfo Owner, TypeRef Type, List<IrInst> Body);

    private readonly List<KeptOwnerAwaitingResultCopy> _keptOwnersAwaitingResultCopy = [];

    private void NoteKeptOwnerAwaitingResultCopy(OwnershipInfo owner)
    {
        if (KeptOwnerBehindResultCopyEnabled
            && GeneralRcEnabled
            && _tcoCtx is null
            && _generalRcBackEdgeLoop is null
            && AllowsOrdinaryRcPlacement
            && AllowsAsyncIndependentRcPlacement
            && AllowsParallelWorkerIndependentRcPlacement
            && _lambdaDepth > 0
            && owner.FrameDepth == _lambdaDepth
            && owner is
            {
                RuntimeManaged: true,
                IsResource: false,
                IsResourceBearing: false,
                PerceusPatternOwner: false,
                PlacedPatternOwnerRelease: null,
                ArenaCellRetains: null,
                ParkedArenaCellRetains: null,
                Type: { } type,
            }
            && (IsKeptOwnerReleasableType(type) || IsKeeperReleasedBehindResultCopy(type)))
        {
            _keptOwnersAwaitingResultCopy.Add(new KeptOwnerAwaitingResultCopy(owner, type, _inst));
        }
    }

    private bool IsKeptOwnerReleasableType(TypeRef type)
        => Prune(type) switch
        {
            TypeRef.TList or TypeRef.TTuple or TypeRef.TStr or TypeRef.TBytes or TypeRef.TBigInt => !ContainsUnresolvedLayoutType(type, []),
            TypeRef.TNamedType named => !BuiltinRegistry.IsResourceTypeName(named.Symbol.Name)
                && !IsNonRegularRecursiveType(named)
                && !ContainsUnresolvedLayoutType(named, []),
            _ => false,
        };

    // Set by OwnAdmittedClosureResult for the function being finished.
    private bool _admittedClosureResultCopied;

    private bool HasKeptOwnersAwaitingResultCopy
        => _keptOwnersAwaitingResultCopy.Exists(entry => ReferenceEquals(entry.Body, _inst));

    // A result a join made counted already (`if c then rest else (given (u) -> .. rest ..) :: rest`), or
    // one the return copied for the function's other owned values (`(given (u) -> .. rest ..) ::
    // rest`, for the tail's reference), is as good as the admitted copy: its closures were copied
    // with it, each with references of its own (GRC_NO_KEPTOWNERBEHINDCOUNTEDRESULT).
    private bool IsCountedAggregateOwningItsClosures(int returnedTemp, TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_KEPTOWNERBEHINDCOUNTEDRESULT") is null
            && HasKeptOwnersAwaitingResultCopy
            && IsRuntimeManagedResultTemp(returnedTemp)
            && Prune(resultType) is not TypeRef.TFun
            && CountedResultOwnsItsClosures(resultType, new HashSet<string>(StringComparer.Ordinal));

    // At the function's return, once its result is settled: releases the owners kept for this
    // body when the result is the admitted copy, and forgets them either way.
    private void ReleaseKeptOwnersBehindResultCopy(int copyTemp, int bodyTemp, TypeRef resultType)
    {
        bool admittedCopy = (_admittedClosureResultCopied && copyTemp >= 0) || IsCountedAggregateOwningItsClosures(copyTemp >= 0 ? copyTemp : bodyTemp, resultType);
        _admittedClosureResultCopied = false;
        List<KeptOwnerAwaitingResultCopy> mine = _keptOwnersAwaitingResultCopy.FindAll(entry => ReferenceEquals(entry.Body, _inst));
        _ = _keptOwnersAwaitingResultCopy.RemoveAll(entry => ReferenceEquals(entry.Body, _inst));
        if (!admittedCopy)
        {
            List<KeptOwnerAwaitingResultCopy> behindClosure = mine.FindAll(entry => IsViewedOwnerBehindCountedClosure(entry, copyTemp >= 0 ? copyTemp : bodyTemp, resultType));
            _ = mine.RemoveAll(behindClosure.Contains);
            EmitKeptOwnerDrops(behindClosure);
            _ownersBehindIndependentCopy = mine.Count > 0 ? (_inst, mine) : null;
            return;
        }

        EmitKeptOwnerDrops(mine);
    }

    private void EmitKeptOwnerDrops(List<KeptOwnerAwaitingResultCopy> owners)
    {
        foreach (KeptOwnerAwaitingResultCopy entry in owners)
        {
            int valueTemp = NewTemp();
            Emit(new IrInst.LoadLocal(valueTemp, entry.Owner.Slot));
            int zeroTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(zeroTemp, 0));
            int presentTemp = NewTemp();
            Emit(new IrInst.CmpIntNe(presentTemp, valueTemp, zeroTemp));
            string skipLabel = NewLabel("kept_owner_absent");
            Emit(new IrInst.JumpIfFalse(presentTemp, skipLabel));
            int countedTemp = NewTemp();
            Emit(new IrInst.IsReferenceCounted(countedTemp, valueTemp));
            Emit(new IrInst.JumpIfFalse(countedTemp, skipLabel));
            EmitRuntimeManagedChildDrop(valueTemp, entry.Type);
            Emit(new IrInst.Label(skipLabel));
        }
    }
}
