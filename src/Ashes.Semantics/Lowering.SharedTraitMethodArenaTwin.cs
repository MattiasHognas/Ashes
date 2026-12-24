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
    // While the twin of a label is lowered: the closures inside a twin have none of their own.
    private bool _inArenaClosureTwin;

    // A closure built by the copy of a generic function for known types (`cl(tx(i))` with `let cl s =
    // given (u: Unit) -> s`) is an ordinary closure of those types, defined in the copy's own scope. It
    // had no twin, so a counted one could not be copied into the arena, and what asked for the copy
    // kept the closure instead (GRC_NO_SPECIALIZEDCLOSURETWIN). The copy itself, named by its label,
    // and a function that names itself are left out.
    private bool IsClosureOfSpecialization(string? selfName, IReadOnlyList<string>? selfAliases)
        => _elementSpecializationDepth > 0
            && !_inArenaClosureTwin
            && selfName is null
            && selfAliases is not { Count: > 0 }
            && Environment.GetEnvironmentVariable("GRC_NO_SPECIALIZEDCLOSURETWIN") is null;

    private (string? SelfName, bool Excluded) ArenaTwinSelfReference(
        Expr.Lambda lambda,
        string? selfName,
        IReadOnlyList<string>? selfAliases,
        bool inRecursiveGroup)
    {
        if (inRecursiveGroup || (_elementSpecializationDepth > 0 && !IsClosureOfSpecialization(selfName, selfAliases)))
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
