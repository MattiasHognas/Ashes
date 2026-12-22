using Ashes.Frontend;

namespace Ashes.Semantics;

// An instance's trait method lambda is lowered bound to the name that ties the instance's methods
// together, so it was taken for a self-recursive function and had no arena twin. A default method
// calling another one (`less` through the instance's `compare`) captures that method and not the
// tie: its closure is a plain one. Without a twin it had no arena copy, and neither had any
// constrained function capturing it from its dictionary, so an entry over Ord, and one reading Eq
// through Ord, kept its counted stage. A lambda that names neither the tie nor an alias of it has a
// twin as any other (GRC_NO_SHAREDTRAITMETHODARENATWIN).
public sealed partial class Lowering
{
    // Whether the label's lambda is excluded from having a twin, and the name its twin binds to itself.
    private (string? SelfName, bool Excluded) ArenaTwinSelfReference(
        Expr.Lambda lambda,
        string? selfName,
        IReadOnlyList<string>? selfAliases,
        bool inRecursiveGroup)
    {
        if (inRecursiveGroup || _elementSpecializationDepth > 0)
        {
            return (null, true);
        }

        if (_claimedSharedTraitMethodLambda)
        {
            return (null, !IsTraitMethodWithoutTie(lambda, selfName, selfAliases));
        }

        string? twinSelfName = TwinSelfName(lambda, selfName, selfAliases);
        return (twinSelfName, !string.Equals(selfName, twinSelfName, StringComparison.Ordinal));
    }

    private bool IsTraitMethodWithoutTie(Expr.Lambda lambda, string? selfName, IReadOnlyList<string>? selfAliases)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_SHAREDTRAITMETHODARENATWIN") is not null)
        {
            return false;
        }

        HashSet<string> free = FreeVars(lambda, new HashSet<string>(StringComparer.Ordinal));
        return (selfName is null || !free.Contains(selfName))
            && (selfAliases is null || !selfAliases.Any(free.Contains));
    }
}
