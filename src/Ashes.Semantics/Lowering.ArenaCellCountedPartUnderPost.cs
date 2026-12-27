namespace Ashes.Semantics;

// An arena cell built in a function that may run under a pending arena post. Such a function keeps
// its values in the arena the post captures, and an arena cell there releases nothing, while a
// call's result is still normalized onto the reference-counted heap: the caller's copy-out copies
// the cell's parts and nothing drops the originals. A list literal's head produced on the
// reference-counted heap right there is copied into the arena and released, as a coroutine body's
// literal cell and a cons cell's head are; so is the reference a literal's cell or a constructor's
// field took on a binding's string (GRC_NO_ARENACELLCOUNTEDPARTUNDERPOST).
public sealed partial class Lowering
{
    private bool BuildsArenaCellsUnderPendingArenaPost
        => RuleSwitches.ARENACELLCOUNTEDPARTUNDERPOST
            && !_inCoroutineBody
            && !_ownedPostsLowering
            && !GeneralRcEnabled
            && AllowsAsyncIndependentRcPlacement
            && (!AllowsOrdinaryRcPlacement || ProgramMayRunUnderLiveHandlerPost);

    private int CopyArenaCellFreshHeadUnderPendingPost(LoweredValue head, LoweredValueRequest request)
    {
        TypeRef headType = Prune(head.Type);
        if (!BuildsArenaCellsUnderPendingArenaPost
            || request.EmitsRuntime(LoweredValueRuntimeRepresentation.List))
        {
            return head.Temp;
        }

        if (!IsNewlyProducedRcTemp(head.Temp))
        {
            return CopyRetainedStringIntoArenaCellUnderPendingPost(head.Temp, headType);
        }

        if (CanArenaReset(headType)
            || ContainsUnresolvedLayoutType(headType, [])
            || !TypeCarriesTextBytes(headType, [])
            || !CanNormalizeRuntimeManagedResultIntoArena(headType))
        {
            return head.Temp;
        }

        return EmitArenaCopyOfReferenceCounted(head.Temp, headType, releasesSource: true);
    }

    private void CopyRetainedStringFieldsIntoArenaCellUnderPendingPost(List<int> argumentTemps, IReadOnlyList<TypeRef> argumentTypes)
    {
        if (!BuildsArenaCellsUnderPendingArenaPost)
        {
            return;
        }

        for (int i = 0; i < argumentTemps.Count; i++)
        {
            if (!IsNewlyProducedRcTemp(argumentTemps[i]))
            {
                argumentTemps[i] = CopyRetainedStringIntoArenaCellUnderPendingPost(argumentTemps[i], Prune(argumentTypes[i]));
            }
        }
    }

    // The part is the reference the cell took on a string some binding owns: the cell stores an
    // arena copy and the reference is given back.
    private int CopyRetainedStringIntoArenaCellUnderPendingPost(int partTemp, TypeRef partType)
    {
        if (partType is not TypeRef.TStr
            || DefinitionOf(partTemp) is not IrInst.RcDup { RuntimeManaged: true })
        {
            return partTemp;
        }

        int copiedTemp = NewTemp();
        Emit(new IrInst.CopyOutArena(copiedTemp, partTemp, -1, RuntimeManaged: false, IrInst.CopyOutPurpose.IndependentClone));
        Emit(new IrInst.RcDrop(partTemp, "String", RuntimeManaged: true));
        ForgetCallArgumentArenaRetain(partTemp);
        return copiedTemp;
    }
}
