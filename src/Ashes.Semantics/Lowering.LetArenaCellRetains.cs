using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A let-bound arena cell built in a loop around a loop parameter (`let context = Context(registry =
    // registry, ..)` read by a call and then dead) holds a reference the constructor retained for it,
    // and nothing releases an arena cell: no call argument frame collects it, the cell is no loop
    // result or successor. The let's owner takes each such retain and releases it where the owner is
    // dropped (its scope's end, the back edge, an exit). An owner moved on (into a successor or the
    // result) hands the reference on with the cell, as before. A retain a back edge withdrew (made a
    // plain read) is not released (GRC_NO_LETARENACELLRETAIN).
    private static bool LetArenaCellRetainRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_LETARENACELLRETAIN") is null;

    // The retains of the constructor being prepared that nothing balances, while it is prepared.
    private List<(int Temp, TypeRef Type)>? _unbalancedArenaCellRetains;

    // By function and arena cell temp: the retains it holds that nothing balances.
    private readonly Dictionary<(object Function, int Temp), List<(int Temp, TypeRef Type)>> _arenaCellRetains = [];

    // Opened once a constructor's arguments are lowered, closed once its cell is allocated.
    private void BeginArenaCellRetains(bool runtimeManagedCandidate, IReadOnlyList<Expr> arguments)
    {
        _unbalancedArenaCellRetains = runtimeManagedCandidate || !LetArenaCellRetainRuleEnabled ? null : [];
        _storedLetArenaCells = runtimeManagedCandidate ? null : LetArenaCellsAmong(arguments);
    }

    // An arena cell stored into another arena cell (`Some(Mode(cuts = cuts, ..))`) hands its
    // unbalanced retains to the cell holding it.
    private void EndArenaCellRetains(int cellTemp, List<int> argumentTemps)
    {
        if (_unbalancedArenaCellRetains is { } inherited)
        {
            foreach (int argumentTemp in argumentTemps)
            {
                if (_arenaCellRetains.Remove((TempNoteScopeKey, argumentTemp), out List<(int Temp, TypeRef Type)>? childRetains))
                {
                    inherited.AddRange(childRetains);
                }
            }
        }

        if (_unbalancedArenaCellRetains is { Count: > 0 } retains)
        {
            _arenaCellRetains[(TempNoteScopeKey, cellTemp)] = retains;
        }

        NoteLetArenaCellsStoredIn(cellTemp);
        _unbalancedArenaCellRetains = null;
    }

    // A real retain of a loop parameter an arena cell stored, with no frame or owned slot behind it.
    private void NoteUnbalancedArenaCellRetain(int readTemp, int retainedTemp, TypeRef type)
    {
        if (_unbalancedArenaCellRetains is not { } retains
            || !GeneralRcEnabled
            || _backEdgeArgumentPosition is not null
            || _tcoArgumentDestination is not null
            || retainedTemp == readTemp
            || _inst.Count == 0
            || _inst[^1] is not IrInst.RcDup { RuntimeManaged: true } retain
            || retain.Target != retainedTemp
            || ContainsUnresolvedLayoutType(Prune(type), []))
        {
            return;
        }

        retains.Add((retainedTemp, Prune(type)));
    }

    // The let owner of an arena cell takes the cell's unbalanced retains.
    private void HandArenaCellRetainsToLetOwner(Expr.Let let, TypeRef type, int valueTemp, OwnershipInfo owner)
    {
        HandStoredLetArenaCellsToLetOwner(valueTemp, owner);
        if (_arenaCellRetains.Remove((TempNoteScopeKey, valueTemp), out List<(int Temp, TypeRef Type)>? retains))
        {
            owner.ArenaCellRetains = retains;
        }
        else if (!IsChosenCellHandedToBorrowingCopy(let, type) && TakeRetainsOfChosenLetCells(valueTemp) is { } chosen)
        {
            owner.ArenaCellRetains = chosen;
        }
    }

    // A closure capturing the cell (or a call result that may hold a closure over it) can outlive
    // every drop of the owner: the cell keeps its retains, as before.
    private static void KeepArenaCellRetainsWithCapture(OwnershipInfo? owned)
    {
        if (owned is not null)
        {
            owned.ArenaCellRetains = null;
            owned.ParkedArenaCellRetains = null;
            owned.ArenaCellCapturingClosures = null;
            owned.ArenaCellRetainsKeptForever = true;
            KeepStoredLetArenaCellRetains(owned);
        }
    }

    // An arena owner whose only release is that of the retains its cell holds.
    private bool IsArenaCellRetainOwner(OwnershipInfo info)
        => info.ArenaCellRetains is not null
            && !info.RuntimeManaged
            && !info.IsResource
            && !info.IsResourceBearing
            && !info.PerceusPatternOwner
            && !IsFunctionOwnership(info);

    // A back edge releases an iteration's arena cell owner by its retains alone: the arena reset
    // takes the cell itself.
    private void EmitIterationOwnedDrop(OwnershipInfo info)
    {
        if (IsArenaCellRetainOwner(info))
        {
            EmitArenaCellRetainReleases(info);
            return;
        }

        // A captured cell's retains are released only after the successors are normalized.
        if (IsParkedArenaCellRetainOwner(info))
        {
            return;
        }

        EmitIterationOwnedDropUnlessCleared(info);
    }

    // Releases the retains an arena cell's let owner took that are still real retains in this body.
    private void EmitArenaCellRetainReleases(OwnershipInfo info)
    {
        if (info.ArenaCellRetains is { } retains)
        {
            EmitRealRetainReleases(retains, "let_arena_cell_retain_absent");
        }
    }

    // Releases each retain that is still a real retain in this body (a back edge may have withdrawn
    // one, making it a plain read).
    private void EmitRealRetainReleases(List<(int Temp, TypeRef Type)> retains, string labelPrefix)
    {
        foreach ((int temp, TypeRef type) in retains)
        {
            int retained = CellRetainOf(temp);
            int index = _inst.FindLastIndex(instruction => instruction is IrInst.RcDup duplicate && duplicate.Target == retained);
            if (index < 0 || _inst[index] is not IrInst.RcDup { RuntimeManaged: true })
            {
                continue;
            }

            int zeroTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(zeroTemp, 0));
            int presentTemp = NewTemp();
            Emit(new IrInst.CmpIntNe(presentTemp, temp, zeroTemp));
            string skipLabel = NewLabel(labelPrefix);
            Emit(new IrInst.JumpIfFalse(presentTemp, skipLabel));
            EmitSkipRetainOfChosenCell(retained, skipLabel);
            EmitRuntimeManagedChildDrop(temp, type);
            Emit(new IrInst.Label(skipLabel));
        }
    }
}
