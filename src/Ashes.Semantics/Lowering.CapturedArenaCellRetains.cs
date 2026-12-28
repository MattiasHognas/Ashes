namespace Ashes.Semantics;

// A let-bound arena cell over a loop parameter captured by a closure handed to the next iteration
// (`let context = Context(registry = registry, ..) in drive(fresh(i))(given (k) -> nameOf(context))`)
// keeps the references its constructor retained: the closure can outlive every drop of the let.
// When the closure is an arena closure whose only uses are its environment's own stores and the
// successor positions of the back edge, every such position is reference-counted and copies it
// through the label's normalizer, and the label's copy owns every capture (it has its own copy of
// the cell, with its own references), nothing reads the arena cell after the copy: the back edge
// releases the cell's retains after the successors are normalized. Any other capture (a closure in
// another body, an environment fill no closure creation matched, a call result that may hold a
// closure over the cell) keeps them, as before (GRC_NO_CAPTUREDARENACELLRETAIN).
public sealed partial class Lowering
{
    private static bool CapturedArenaCellRetainRuleEnabled =>
        LetArenaCellRetainRuleEnabled
        && RuleSwitches.CAPTUREDARENACELLRETAIN;

    // A closure's environment fill captured the binding: its retains wait for the closure's creation.
    private static void ParkArenaCellRetainsForClosureCapture(OwnershipInfo? owned)
    {
        ParkStoredLetArenaCellRetains(owned);
        if (!CapturedArenaCellRetainRuleEnabled)
        {
            KeepArenaCellRetainsWithCapture(owned);
            return;
        }

        if (owned is null || owned.ArenaCellRetainsKeptForever)
        {
            return;
        }

        ParkArenaCellRetains(owned);
        if (owned.ParkedArenaCellRetains is not null)
        {
            owned.PendingArenaCellCaptures++;
        }
    }

    // The closure capturing the binding is created: it is recorded with the body creating it.
    private void BindArenaCellRetainsToClosure(IReadOnlyList<string> captures, string label, int closureTemp)
    {
        foreach (OwnershipInfo? owned in WithStoredLetArenaCells(captures))
        {
            if (!CapturedArenaCellRetainRuleEnabled)
            {
                KeepArenaCellRetainsWithCapture(owned);
                continue;
            }

            if (owned is null || owned.ArenaCellRetainsKeptForever || KeepsCellRetainsBesideArenaCopy(owned))
            {
                continue;
            }

            ParkArenaCellRetains(owned);
            if (owned.ParkedArenaCellRetains is null)
            {
                continue;
            }

            NoteCapturedCellRetains(owned);
            if (owned.PendingArenaCellCaptures > 0)
            {
                owned.PendingArenaCellCaptures--;
            }

            (owned.ArenaCellCapturingClosures ??= []).Add((label, closureTemp, _inst));
        }
    }

    private static void ParkArenaCellRetains(OwnershipInfo owned)
    {
        if (owned.ArenaCellRetains is { } retains)
        {
            (owned.ParkedArenaCellRetains ??= []).AddRange(retains);
            owned.ArenaCellRetains = null;
        }
    }

    private bool IsParkedArenaCellRetainOwner(OwnershipInfo info)
        => CapturedArenaCellRetainRuleEnabled
            && info.ParkedArenaCellRetains is not null
            && info.ArenaCellRetains is null
            && !info.ArenaCellRetainsKeptForever
            && !info.RuntimeManaged
            && !info.IsResource
            && !info.IsResourceBearing
            && !info.PerceusPatternOwner
            && !IsFunctionOwnership(info);

    // At the tail call, while the loop body is the body being lowered: the parked owners whose every
    // capturing closure is an arena closure of this body used only by its environment stores and
    // the parameter stores of this back edge.
    private OwnershipInfo[] ReleasableCapturedArenaCellOwners(IReadOnlyList<OwnershipInfo> iterationOwnedDrops, int[] newArgTemps, TcoContext tco)
    {
        List<OwnershipInfo> releasable = [];
        _edgePathCache = null;
        foreach (OwnershipInfo owned in iterationOwnedDrops)
        {
            if (IsParkedArenaCellRetainOwner(owned)
                && owned.PendingArenaCellCaptures == 0
                && ArenaCellClosuresReachingBackEdge(owned) is { Count: > 0 } closures
                && closures.All(closure => IsSuccessorOnlyArenaClosure(closure.ClosureTemp, closure.Body, newArgTemps, tco)
                    || IsLetBoundSuccessorArenaClosure(closure.ClosureTemp, closure.Body, newArgTemps, tco)
                    || NoteCellClosureSettledInBody(closure.Label, closure.ClosureTemp, closure.Body)
                    || NoteStageOfCallOnlyClosure(closure.Label, closure.ClosureTemp, closure.Body, closures)
                    || SettleNestedCellClosure(closure.ClosureTemp, closure.Body, closures, newArgTemps, tco)
                    || NoteHostedCellClosure(closure.Label, closure.ClosureTemp, closure.Body, newArgTemps, tco)))
            {
                releasable.Add(owned);
            }
        }

        return [.. releasable];
    }

    private bool IsSuccessorOnlyArenaClosure(int closureTemp, List<IrInst> body, int[] newArgTemps, TcoContext tco)
    {
        if (!ReferenceEquals(body, _inst)
            || _inst.Count(instruction => instruction is IrInst.MakeClosure { RuntimeManaged: false } make && make.Target == closureTemp) != 1
            || _inst.Any(instruction => instruction is IrInst.MakeClosure { RuntimeManaged: true } or IrInst.MakeClosureStack
                && StateMachineTransform.GetDefinedTemps(instruction).Contains(closureTemp)))
        {
            return false;
        }

        HashSet<int> successorSlots = [];
        for (int index = 0; index < newArgTemps.Length && index < tco.ParamSlots.Count; index++)
        {
            if (newArgTemps[index] == closureTemp)
            {
                successorSlots.Add(tco.ParamSlots[index]);
            }
        }

        return successorSlots.Count > 0 && ClosureUsesAreEnvironmentAndSuccessorStores(closureTemp, successorSlots);
    }

    private bool ClosureUsesAreEnvironmentAndSuccessorStores(int closureTemp, HashSet<int> successorSlots)
    {
        for (int index = 0; index < _inst.Count; index++)
        {
            IrInst instruction = _inst[index];
            if (instruction is IrInst.MakeClosure
                || !OnCurrentEdgePath(index)
                || !StateMachineTransform.GetUsedTemps(instruction).Contains(closureTemp))
            {
                continue;
            }

            bool allowed = instruction switch
            {
                IrInst.StoreMemOffset store => store.BasePtr == closureTemp && store.Source != closureTemp,
                IrInst.StoreLocal store => successorSlots.Contains(store.Slot) && !SlotReadAfter(store.Slot, index),
                _ => false,
            };
            if (!allowed)
            {
                return false;
            }
        }

        return true;
    }

    private bool SlotReadAfter(int slot, int index)
    {
        for (int later = index + 1; later < _inst.Count; later++)
        {
            if (_inst[later] is IrInst.LoadLocal load && load.Slot == slot)
            {
                return true;
            }
        }

        return false;
    }

    // At the back edge, once the successors are normalized: the parked retains are released when
    // each capturing closure was copied into its successor by a normalizer owning every capture.
    private void EmitParkedArenaCellRetainReleases(PendingTcoReset info, OwnershipInfo owned, bool successorsNormalized)
    {
        if (EmitUncapturedArenaCellRetainReleases(info, owned))
        {
            return;
        }

        if (!successorsNormalized
            || !info.ReleasableCapturedArenaCellOwners.Contains(owned)
            || owned.ParkedArenaCellRetains is not { } retains
            || (info.ArenaCellEdgeCaptures.Closures.GetValueOrDefault(owned) ?? owned.ArenaCellCapturingClosures) is not { } closures
            || !closures.All(closure => info.ArenaCellEdgeCaptures.Settled.Contains((closure.Body, closure.ClosureTemp))
                || HostedClosureCopiedOnEdge(info, closure)
                || IsEnvironmentOwnedWhenCopiedLabel(closure.Label)
                && SuccessorPositionsCopyClosure(info, closure.ClosureTemp, closure.Body)))
        {
            EmitSuccessorClosureCellOwnerPushes(info, owned);
            return;
        }

        NoteParkedCellRetainsReleased(info, retains);
        EmitRealRetainReleases(retains, "let_arena_cell_retain_absent");
    }

    private bool SuccessorPositionsCopyClosure(PendingTcoReset info, int closureTemp, List<IrInst> body)
    {
        HashSet<int> closureTemps = SuccessorClosureTemps(closureTemp, body);
        for (int index = 0; index < info.ArgTemps.Length; index++)
        {
            if (closureTemps.Contains(info.ArgTemps[index])
                && (info.ParamPlacements[index]?.Representation != TcoPlacementRepresentation.RuntimeRc
                    || info.PassThrough[index]
                    || Prune(info.ArgTypes[index]) is not TypeRef.TFun))
            {
                return false;
            }
        }

        return info.ArgTemps.Any(argTemp => IsStageCopiedSuccessorArgument(closureTemps, argTemp))
            || _inst.Any(instruction => instruction is IrInst.CopyOutClosure
            {
                Purpose: IrInst.CopyOutPurpose.RcNormalization,
                RuntimeManaged: true,
            } copy && (copy.SrcTemp == closureTemp || closureTemps.Contains(copy.SrcTemp) && info.ArgTemps.Contains(copy.SrcTemp)));
    }
}
