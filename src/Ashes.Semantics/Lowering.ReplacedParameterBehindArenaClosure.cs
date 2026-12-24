namespace Ashes.Semantics;

/// <summary>
/// The old value of a counted loop parameter the back edge replaces, kept for a successor that is
/// an arena closure over a part of it (<c>loop(i - 1)(["a", "x"])(given (j) -> j + size(f))</c>
/// where <c>f :: _</c> was matched out of the replaced list, and <c>size</c> is a function with
/// captures of its own whose closure no copy can own). The closure stays in the arena and holds
/// <c>f</c> without a reference; the back edge released the old list, and the next round's call of
/// the closure read freed memory. A closure whose environment a copy owns is copied before that
/// release instead (Lowering.SuccessorClosureBesideReplacedParameter.cs). Where none was made, told
/// at run time by the successor not being counted, the old value takes a reference that goes onto a
/// list. The list is cut at the back edge where the rounds that may reach the closure are bounded,
/// and released when the function returns or handed on with a result that holds the closure
/// (<c>GRC_NO_REPLACEDPARAMETERBEHINDARENACLOSURE</c>). In a loop that suspends no closure parameter
/// has an owned slot, so no such closure is copied and each keeps the old value; the list is a word
/// of the frame, released with a task dropped while it waits.
/// </summary>
public sealed partial class Lowering
{
    // One list per back edge, closure position and replaced parameter.
    private readonly record struct ReplacedParameterKeep(int ClosureOrdinal, int ParameterOrdinal, int KeptSlot);

    // Asked at the self-call, with the successors lowered and before any exit is: the lists, one for
    // each parameter a successor that may be an arena closure may name a part of.
    private ReplacedParameterKeep[] PlaceReplacedParameterKeeps(TcoContext tco, int[] successorTemps, TypeRef[] successorTypes)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_REPLACEDPARAMETERBEHINDARENACLOSURE") is not null
            || !GeneralRcEnabled
            || successorTemps.Length != tco.ParamSlots.Count)
        {
            return [];
        }

        List<ReplacedParameterKeep> keeps = [];
        for (int closure = 0; closure < successorTemps.Length; closure++)
        {
            if (Prune(successorTypes[closure]) is not TypeRef.TFun
                || IsRuntimeRcTemp(successorTemps[closure])
                || DefinitionOf(successorTemps[closure]) is IrInst.LoadLocal { Slot: int handed } && tco.ParamSlots.Contains(handed))
            {
                continue;
            }

            HashSet<int> reached = LocalSlotsReachingTemps([successorTemps[closure]]);
            for (int parameter = 0; parameter < tco.ParamSlots.Count; parameter++)
            {
                TypeRef type = Prune(successorTypes[parameter]);
                if (type is TypeRef.TFun || CanArenaReset(type) || !reached.Contains(tco.ParamSlots[parameter]))
                {
                    continue;
                }

                int keptSlot = NewLocal();
                _generalRcOwnedSlots.Add(new GeneralRcOwnedSlot(
                    keptSlot, new TypeRef.TList(type), Loop: null, Branches: [], HandedOwnersOf: successorTemps[closure]));
                NoteRoundParkList(keptSlot, type);
                keeps.Add(new ReplacedParameterKeep(closure, parameter, keptSlot));
            }
        }

        return [.. keeps];
    }

    // At the back edge, its placements final and the successors that can own their captures copied.
    private void KeepReplacedParametersBehindArenaClosures(PendingTcoReset info)
    {
        foreach (ReplacedParameterKeep keep in info.ReplacedParameterKeeps)
        {
            TypeRef type = Prune(info.ArgTypes[keep.ParameterOrdinal]);
            if (BackEdgeHasCountedClosureSlot(info, keep.ClosureOrdinal)
                || info.ParamPlacements[keep.ParameterOrdinal]?.Representation != TcoPlacementRepresentation.RuntimeRc
                || BackEdgeLeavesSlot(info, keep.ParameterOrdinal)
                || !IsGeneralRcAdmissible(type))
            {
                continue;
            }

            string doneLabel = NewLabel("replaced_parameter_behind_arena_closure_none");
            int oldTemp = info.OldRuntimeParamTemps[keep.ParameterOrdinal];
            EmitSkipUnlessReferenceCounted(oldTemp, doneLabel);
            int countedTemp = NewTemp();
            Emit(new IrInst.IsReferenceCounted(countedTemp, info.ArgTemps[keep.ClosureOrdinal]));
            int zeroTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(zeroTemp, 0));
            int arenaTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(arenaTemp, countedTemp, zeroTemp));
            Emit(new IrInst.JumpIfFalse(arenaTemp, doneLabel));
            int retainedTemp = NewTemp();
            Emit(new IrInst.RcDup(retainedTemp, oldTemp, RuntimeManaged: true));
            EmitParkClosureReference(retainedTemp, keep.KeptSlot);
            Emit(new IrInst.Label(doneLabel));
        }
    }
}
