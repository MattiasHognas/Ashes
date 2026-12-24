namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // The release before `Ashes.IO.exit` (GRC_NO_PROCESSEXITRELEASE). The call does not return, so the
    // releases its scopes would run on the way out are dead code after it and the leak check at the
    // exit saw every value the current function still owned. Once the exit code is evaluated, the
    // function releases each value its ownership scopes still own, exactly as the scope exits would,
    // innermost first; the entry function's scopes include the top-level bindings, so an exit there
    // ends the program as its normal end does. In a loop body the parameters the loop owns follow, as
    // at the loop's return. The release state belongs to this path only: the other paths of an
    // enclosing match or if keep their own releases. A coroutine body keeps its values: its frame is
    // split at each await, and the task, not the body, owns what crosses one.
    private static bool ProcessExitReleaseEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_PROCESSEXITRELEASE") is null;

    private void EmitProcessExitReleases()
    {
        if (!ProcessExitReleaseEnabled || _collectInferredTraitElaboration || _inCoroutineBody)
        {
            return;
        }

        List<(OwnershipInfo Info, ResourceReleaseKind ReleaseKind)> snapshot = SnapshotOwnershipReleaseKinds();
        foreach (Dictionary<string, OwnershipInfo> scope in _ownershipScopes)
        {
            foreach (OwnershipInfo info in scope.Values)
            {
                EmitDropWhereStillOwned(info);
                if (ReleasedBeforeProcessExit(info))
                {
                    EmitOwnedValueDrop(info);
                    info.ReleaseKind = ResourceReleaseKind.AutoDropped;
                }
            }
        }

        RestoreOwnershipReleaseKinds(snapshot);
        EmitProcessExitOwnedSlotReleases();
        if (_tcoCtx is { } tco)
        {
            string label = NewLabel("process_exit_loop_parameters");
            Emit(new IrInst.Label(label));
            tco.ProcessExitLabels.Add(label);
        }
    }

    // The owned slots of a function outside any loop (a fresh child of an arena cell, an owned call
    // result) are released before the exit as a return whose result holds none of them releases
    // them: each read, skipped when empty or not counted, released and emptied. A loop's slots and
    // predecessors are left alone: they may still hold a value an earlier iteration handed to a
    // loop parameter, which the loop parameter release owns (GRC_NO_PROCESSEXITOWNEDSLOTS).
    private void EmitProcessExitOwnedSlotReleases()
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_PROCESSEXITOWNEDSLOTS") is not null
            || !GeneralRcEnabled
            || (_tcoCtx ?? _generalRcBackEdgeLoop) is not null)
        {
            return;
        }

        EmitGeneralRcOwnedSlotDrops([.. _generalRcOwnedSlots.Where(owned => owned.Loop is null && !owned.Predecessor)]);
    }

    // An owner of the current frame its scope exit would release: a value a closure captured is left
    // to the closure, as the scope exit leaves it.
    private bool ReleasedBeforeProcessExit(OwnershipInfo info)
        => !info.IsDropped
            && info.FrameDepth == _lambdaDepth
            && !info.CapturedByClosure
            && (info.RuntimeManaged
                || info.PerceusPatternOwner
                || info.IsResource
                || info.IsResourceBearing
                || IsFunctionOwnership(info));

    // Inserts, after each exit's label in the loop body, the release of every parameter the loop owns
    // and holds at that point (its active flag set), as the loop's return releases it. The exit hands
    // no result over, so none of them is kept back.
    private void InsertProcessExitLoopParameterReleases(TcoContext? tco)
    {
        if (tco is null || tco.ProcessExitLabels.Count == 0)
        {
            return;
        }

        foreach (string label in tco.ProcessExitLabels)
        {
            int labelIndex = _inst.FindIndex(instruction => instruction is IrInst.Label { Name: var name } && string.Equals(name, label, StringComparison.Ordinal));
            if (labelIndex < 0)
            {
                continue;
            }

            int generatedStart = _inst.Count;
            EmitSharedNormalizerTableRelease(tco);
            foreach (int slot in tco.RuntimeManagedSlotsInOrder)
            {
                if (tco.TryGetRuntimeManagedActiveSlot(slot, out int activeSlot))
                {
                    int sourceTemp = NewTemp();
                    Emit(new IrInst.LoadLocal(sourceTemp, slot));
                    EmitRuntimeManagedTcoExitParamDrop(tco, slot, sourceTemp, activeSlot);
                }
            }

            List<IrInst> generated = _inst.GetRange(generatedStart, _inst.Count - generatedStart);
            _inst.RemoveRange(generatedStart, generated.Count);
            _inst.InsertRange(labelIndex + 1, generated);
        }

        tco.ProcessExitLabels.Clear();
    }
}
