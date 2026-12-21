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
                if (LookupOwnedValue(name) is { } owner && !IsCapturedArenaCellRetainSettled(owner))
                {
                    _ = drops.Remove(owner);
                }
            }
        }
    }

    // A let-bound arena cell whose constructor retains were parked for its capturing closures: the
    // back edge releases them only once every capturing closure was copied into its successor by a
    // normalizer owning every capture, and keeps them otherwise, so its drop stays in the list for
    // that rule to decide (GRC_NO_SETTLEDCAPTUREDCELL).
    private bool IsCapturedArenaCellRetainSettled(OwnershipInfo owner)
        => Environment.GetEnvironmentVariable("GRC_NO_SETTLEDCAPTUREDCELL") is null
            && IsParkedArenaCellRetainOwner(owner);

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
