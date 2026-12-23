namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // The entry-normalized parameter is owned once, and the reference-counted aggregate that reads it
    // takes that reference over. An arena closure capturing it held the same pointer without a
    // reference: when the aggregate was released (a constructor cell copied into the arena beside the
    // closure in a tuple and released behind the copy) the closure kept a freed string
    // (`(given (u: Str) -> name + u, EVar(name))`). The arena closure holds an arena copy of the
    // parameter instead, which lives as long as its environment; a type the deep copy does not copy
    // completely is retained for the environment (GRC_NO_NORMALIZEDPARAMARENACAPTURE).
    private bool TryCopyNormalizedParameterArenaCapture(string capture, int captureTemp, LoweredValueRequest request, out int storedTemp)
    {
        storedTemp = captureTemp;
        if (Environment.GetEnvironmentVariable("GRC_NO_NORMALIZEDPARAMARENACAPTURE") is not null
            || request.EmitsRuntime(LoweredValueRuntimeRepresentation.Closure)
            || _normalizedAlwaysReturnedParameter is not (string name, int slot, TypeRef type)
            || !string.Equals(capture, name, StringComparison.Ordinal)
            || Lookup(capture) is not Binding.Local { Slot: int readSlot }
            || readSlot != slot)
        {
            return false;
        }

        TypeRef parameterType = Prune(type);
        if (EmitDeepCopyIsComplete(parameterType))
        {
            storedTemp = EmitArenaCopyOfReferenceCounted(captureTemp, parameterType, releasesSource: false);
            return true;
        }

        if (MayUseEmptyListRepresentation(parameterType))
        {
            storedTemp = EmitRuntimeManagedNullableDup(captureTemp);
            return true;
        }

        storedTemp = NewTemp();
        Emit(new IrInst.RcDup(storedTemp, captureTemp, RuntimeManaged: true));
        return true;
    }
}

public sealed partial class Lowering
{
    // A fresh element a tuple copies into the arena beside an arena-only sibling is released behind
    // its copy, and the release walks the children it took over: the entry-normalized parameter a
    // constructor cell took without a retain. Another element reading the same parameter is copied
    // into the arena only after the demotion, so the release comes after every element's copy
    // (GRC_NO_DEMOTERELEASEAFTERCOPIES).
    private static List<(int Temp, TypeRef Type)>? NewDeferredDemotionReleases()
        => Environment.GetEnvironmentVariable("GRC_NO_DEMOTERELEASEAFTERCOPIES") is null ? [] : null;

    private void EmitDeferredDemotionReleases(List<(int Temp, TypeRef Type)>? releases)
    {
        if (releases is null)
        {
            return;
        }

        foreach ((int temp, TypeRef type) in releases)
        {
            int referenceCountedTemp = NewTemp();
            Emit(new IrInst.IsReferenceCounted(referenceCountedTemp, temp));
            string doneLabel = NewLabel("rc_arena_demote_release_done");
            Emit(new IrInst.JumpIfFalse(referenceCountedTemp, doneLabel));
            EmitRuntimeManagedChildDrop(temp, type);
            Emit(new IrInst.Label(doneLabel));
        }
    }
}

public sealed partial class Lowering
{
    // The elements an arena tuple copies, demoted beside an arena-only sibling or materialized, with
    // the demotion's releases behind every copy.
    private bool[] DemoteAndMaterializeTupleElements(
        Ashes.Frontend.Expr.TupleLit tuple,
        List<LoweredValue> elements,
        LoweredValueRequest request,
        bool runtimeManaged)
    {
        bool[] applied = AppliedEvidenceElements(elements);
        CopyElementEvidenceClosuresIntoArenaTuple(elements, runtimeManaged);
        List<(int Temp, TypeRef Type)>? deferredDemotionReleases = NewDeferredDemotionReleases();
        bool[] demoted = DemoteElementsBesideAbstractSibling(elements, runtimeManaged, deferredDemotionReleases, IsDestructuredScrutineeTuple(tuple), tuple);
        demoted = [.. demoted.Zip(applied, (first, second) => first || second)];
        MaterializeEscapingArenaTupleElements(tuple, elements, request, runtimeManaged);
        if (!runtimeManaged)
        {
            CopyFreshElementsIntoArenaTuple(elements, LoweredValueRequest.None);
            MoveMaterializedStringsIntoArenaTuple(elements);
        }

        EmitDeferredDemotionReleases(deferredDemotionReleases);
        return demoted;
    }
}
