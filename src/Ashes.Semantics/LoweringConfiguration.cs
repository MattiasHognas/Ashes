namespace Ashes.Semantics;

/// <summary>Internal compiler-analysis controls used by deterministic differential testing.</summary>
public sealed record LoweringConfiguration(
    bool EnableReuse = true,
    bool EnableTraitOperatorSpecialization = true,
    bool CollectHoverTypes = true,
    bool EnableElementSpecialization = true,
    bool EnableGenericVariantLoopRc = true,
    bool AllowFlattenedQualifiedValues = true,
    bool EnableCountedReuseSpecialization = true,
    bool EnableWorkerGeneralRc = true)
{
    /// <summary>The normal production lowering configuration.</summary>
    public static LoweringConfiguration Default { get; } = new();
}
