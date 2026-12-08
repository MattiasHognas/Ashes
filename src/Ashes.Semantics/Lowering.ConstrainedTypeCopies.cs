namespace Ashes.Semantics;

/// <summary>
/// Type copies of trait-constrained generic functions. A dictionary-passing body is compiled once with
/// its evidence and every value of a constrained type variable abstract, so what it allocates around
/// those values (the closure an evidence application returns, an option holding an abstract element)
/// stays outside the reference-counting contract. Every dictionary-passing top-level function is
/// therefore a constrained specialization candidate, whether or not its generic body declined
/// anything: a call that settles its parameter types runs a copy where each trait goal resolves to its
/// instance and no dictionary is passed.
/// </summary>
public sealed partial class Lowering
{
    // GRC_NO_CONSTRAINEDTYPECOPIES: register every dictionary-passing top-level function.
    private static bool ConstrainedTypeCopiesEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CONSTRAINEDTYPECOPIES") is null;
}
