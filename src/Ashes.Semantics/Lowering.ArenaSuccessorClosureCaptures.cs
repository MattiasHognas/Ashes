using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // An arena closure handed to the next iteration as it is (`go(i - 1)(given (u) -> joinAll("")(xs))`
    // where the closure stays in the arena, as one that also captures a closure does) borrows the
    // iteration's `let` owners it captures. Releasing them at the back edge frees what the next
    // iteration's call of the closure reads, so they are left unreleased: a leak instead of a use
    // after free (GRC_NO_ARENASUCCESSORCLOSURECAPTURE).
    private void KeepOwnersCapturedByArenaSuccessorClosures(List<Expr> arguments, int[] argumentTemps, List<OwnershipInfo> drops)
    {
        if (drops.Count == 0
            || Environment.GetEnvironmentVariable("GRC_NO_ARENASUCCESSORCLOSURECAPTURE") is not null)
        {
            return;
        }

        for (int i = 0; i < arguments.Count && i < argumentTemps.Length; i++)
        {
            if (IsRuntimeRcTemp(argumentTemps[i]))
            {
                continue;
            }

            foreach (string name in ClosureLiteralCaptures(arguments[i]))
            {
                if (LookupOwnedValue(name) is { } owner
                    && !IsCapturedArenaCellRetainSettled(owner)
                    && !_arenaSuccessorCopiedOwners.Contains(owner))
                {
                    NoteOwnerKeptAtBackEdge(owner);
                    if (drops.Remove(owner))
                    {
                        _ownersKeptForSuccessorClosures.Add(owner);
                    }
                }
            }
        }
    }

    // The owners the self call being lowered keeps so, for its back edge to release when the closure
    // turned out to be copied there (Lowering.SuccessorClosureOverRoundValue.cs).
    private readonly List<OwnershipInfo> _ownersKeptForSuccessorClosures = [];

    private OwnershipInfo[] TakeOwnersKeptForSuccessorClosures()
    {
        OwnershipInfo[] kept = [.. _ownersKeptForSuccessorClosures];
        _ownersKeptForSuccessorClosures.Clear();
        return kept;
    }

    // An owner one back edge keeps and another releases
    // (`if c then go(i - 1)(given (x) -> next(x)) else go(i - 1)(f)`): lifetime placement carried the
    // release onto the keeping edge too, where the successor still calls `next`. Its releases are
    // placed where they are (GRC_NO_KEPTBACKEDGEOWNERPINNED).
    private readonly HashSet<OwnershipInfo> _ownersKeptAtBackEdge = new(ReferenceEqualityComparer.Instance);

    private void NoteOwnerKeptAtBackEdge(OwnershipInfo owner)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_KEPTBACKEDGEOWNERPINNED") is null)
        {
            _ = _ownersKeptAtBackEdge.Add(owner);
        }
    }

    // A let-bound arena cell whose constructor retains were parked for its capturing closures: the
    // back edge releases them only once every capturing closure was copied into its successor by a
    // normalizer owning every capture, and keeps them otherwise, so its drop stays in the list for
    // that rule to decide (GRC_NO_SETTLEDCAPTUREDCELL).
    private bool IsCapturedArenaCellRetainSettled(OwnershipInfo owner)
        => Environment.GetEnvironmentVariable("GRC_NO_SETTLEDCAPTUREDCELL") is null
            && IsParkedArenaCellRetainOwner(owner);

    // A closure literal handed to the next iteration that stays in the arena (one capturing the
    // previous closure of a chain, whose position keeps the arena placement) stores an arena copy of
    // each counted `let` owner it captures: the copy lives as long as the closure's environment, the
    // chain with it, and the back edge releases the owner as any other
    // (GRC_NO_ARENASUCCESSORLETCOPY). A type whose deep copy would share the owner's cells keeps
    // the owner out of the back-edge drops, as before.
    private readonly HashSet<Expr.Lambda> _arenaSuccessorClosureLambdas = [];
    private readonly HashSet<OwnershipInfo> _arenaSuccessorCopiedOwners = [];

    private static bool ArenaSuccessorLetCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ARENASUCCESSORLETCOPY") is null
            && Environment.GetEnvironmentVariable("GRC_NO_ARENASUCCESSORCLOSURECAPTURE") is null;

    private bool NoteArenaSuccessorClosureLambdas(Expr argument, bool freshClosure)
    {
        if (freshClosure || !ArenaSuccessorLetCopyEnabled)
        {
            return freshClosure;
        }

        switch (argument)
        {
            case Expr.Lambda lambda:
                _arenaSuccessorClosureLambdas.Add(lambda);
                return freshClosure;
            case Expr.If conditional:
                _ = NoteArenaSuccessorClosureLambdas(conditional.Then, freshClosure);
                _ = NoteArenaSuccessorClosureLambdas(conditional.Else, freshClosure);
                return freshClosure;
            default:
                return freshClosure;
        }
    }

    private bool TryCopyArenaSuccessorLetCapture(Expr.Lambda lambda, string capture, int captureTemp, LoweredValueRequest request, out int copyTemp)
    {
        copyTemp = -1;
        if (!ArenaSuccessorLetCopyEnabled
            || request.EmitsRuntime(LoweredValueRuntimeRepresentation.Closure)
            || !_arenaSuccessorClosureLambdas.Contains(lambda)
            || LookupOwnedValue(capture) is not
            {
                RuntimeManaged: true,
                IsResource: false,
                IsResourceBearing: false,
                IsDropped: false,
                PerceusPatternOwner: false,
                Type: { } type,
            } owner
            || IsFunctionOwnership(owner)
            || !CanNormalizeRuntimeManagedResultIntoArena(Prune(type))
            || !EmitDeepCopyIsComplete(Prune(type))
            || !ArenaSuccessorLetCopyIsBounded(lambda, capture, Prune(type)))
        {
            return TryKeepArenaSuccessorLetHolderCapture(lambda, capture, captureTemp, request, out copyTemp);
        }

        copyTemp = EmitDeepCopyBehindRelease(captureTemp, Prune(type));
        _arenaSuccessorCopiedOwners.Add(owner);
        HideArenaCopiedCapture(lambda, owner);
        return true;
    }

    private bool IsRuntimeRcTemp(int temp)
        => _tempOwnershipFacts.TryGetValue(temp, out LoweredTempOwnershipFact? fact)
            && fact.Representation == LoweredTempRepresentation.RuntimeRc;

    // The free names of a closure literal (or of each closure an `if` chooses between).
    private HashSet<string> ClosureLiteralCaptures(Expr expression)
    {
        switch (expression)
        {
            case Expr.Lambda lambda:
                return FreeVars(lambda.Body, new HashSet<string>(StringComparer.Ordinal) { lambda.ParamName });
            case Expr.If conditional:
                HashSet<string> names = ClosureLiteralCaptures(conditional.Then);
                names.UnionWith(ClosureLiteralCaptures(conditional.Else));
                return names;
            default:
                return [];
        }
    }
}
