namespace Ashes.Semantics;

// A loop parameter that stays in the arena (a list a constructor of a type holding a declined
// closure stores: `loop(i + 1)(churn(2)([]))(Cell(prev))`) releases nothing, and the arena cell
// storing it takes no reference. A call result handed to it at the self call is reference counted
// and new, so nobody released it: one value leaked for each round. On a back edge that keeps the
// iteration's arena the parameter takes an arena copy of such a result, and the result is released
// behind the copy; the copy is of what the round itself produced
// (GRC_NO_FRESHCALLRESULTFORARENAPARAMETER).
public sealed partial class Lowering
{
    private void CopyFreshCallResultsIntoArena(PendingTcoReset info)
    {
        if (!GeneralRcEnabled || Environment.GetEnvironmentVariable("GRC_NO_FRESHCALLRESULTFORARENAPARAMETER") is not null)
        {
            return;
        }

        for (int i = 0; i < info.FreshCallResultArgs.Length && i < info.ParamSlots.Length && i < info.ArgTypes.Length; i++)
        {
            TypeRef type = Prune(info.ArgTypes[i]);
            if ((i < info.TransferRetainedArgs.Length && info.TransferRetainedArgs[i])
                || !info.FreshCallResultArgs[i]
                || info.ParamPlacements[i]?.Representation == TcoPlacementRepresentation.RuntimeRc
                || CanArenaReset(type)
                || type is TypeRef.TFun
                || ContainsUnresolvedLayoutType(type, [])
                || !IsGeneralRcAdmissible(type)
                || !EmitDeepCopyIsComplete(type))
            {
                continue;
            }

            int slot = info.ParamSlots[i];
            int successorTemp = NewTemp();
            Emit(new IrInst.LoadLocal(successorTemp, slot));
            Emit(new IrInst.StoreLocal(slot, EmitArenaCopyOfReferenceCounted(successorTemp, type, releasesSource: true)));
        }
    }

    private bool[] FreshCallResultSuccessors(int[] successorTemps)
        => [.. successorTemps.Select(IsFreshCallResultOfIteration)];

    // A reference-counted value a call of this iteration returned, which no owned slot holds.
    private bool IsFreshCallResultOfIteration(int temp)
        => IsNewlyProducedRcTemp(temp)
            && DefinitionOf(temp) is IrInst.CallKnown or IrInst.CallClosure
            && !StoredIntoOwnedSlot(temp);
}
