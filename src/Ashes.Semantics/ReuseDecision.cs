namespace Ashes.Semantics;

/// <summary>The reuse decision made by semantic lowering.</summary>
internal enum ReuseDecisionKind
{
    /// <summary>A monomorphic in-place-reuse specialization was generated.</summary>
    SpecializationGeneration,
    /// <summary>A generated specialization was checked for loop-arena reset safety.</summary>
    ResetSafetyQualification,
    /// <summary>The one-time copy used to establish a unique reuse root was finalized.</summary>
    EntryCopy,
    /// <summary>A reuse candidate was classified as statically unique or requiring a runtime check.</summary>
    RuntimeUniquenessCheck,
    /// <summary>A saturated call was rejected as an in-place-reuse specialization candidate.</summary>
    SpecializationCandidateQualification,
    /// <summary>A live reuse token was compared with a constructor allocation layout.</summary>
    ConstructorLayoutCompatibility,
    /// <summary>A dead matched cell was converted into a reuse token.</summary>
    TokenProduction,
    /// <summary>A produced token was consumed, released, or discarded.</summary>
    TokenDisposition,
    /// <summary>A reuse path retained a compile-time or dynamic fresh-allocation fallback.</summary>
    FallbackAllocation,
}

/// <summary>The reuse mechanism whose decision is being described.</summary>
internal enum ReuseDecisionMechanism
{
    DirectInPlace,
    Specialization,
    ReuseToken,
}

/// <summary>The kind of source or IR value considered for reuse.</summary>
internal enum ReuseCandidateKind
{
    Parameter,
    Value,
    Token,
}

/// <summary>The stable outcome of a reuse decision.</summary>
internal enum ReuseDecisionOutcome
{
    Generated,
    Accepted,
    Rejected,
    Elided,
    Retained,
    Omitted,
    Required,
    Produced,
    Consumed,
    Released,
    Discarded,
    Allocated,
    Available,
}

/// <summary>
/// The concrete reason for a reuse decision. Values describe compiler facts rather than
/// human-facing prose so later reporting can format them without reverse-engineering generated IR.
/// </summary>
internal enum ReuseDecisionReason
{
    SpecializableCall,
    NoResetInvalidatingAllocation,
    RecursiveReuseFunctionMissing,
    FreshAdtAllocation,
    FreshStackAdtAllocation,
    FreshStackAllocation,
    StringConcatenationAllocation,
    ArenaCopyOut,
    ListCopyOut,
    ClosureCopyOut,
    TcoListCellCopyOut,
    RawAllocationMayEscape,
    ClosureMayEscape,
    StackClosureMayEscape,
    OwnershipMoveSafe,
    OwnershipMoveSafetyRejected,
    NoStructuralReuse,
    NoSpecializedCall,
    PathRebuildNotAmortized,
    RuntimeManagedReuseCandidate,
    StaticallyUniqueReuseCandidate,
    CalleeBindingUnavailable,
    ResultDoesNotRebuildAccumulator,
    AccumulatorNotProvenUnique,
    FreshResultNotProven,
    FreshAccumulatorLayoutUnsupported,
    AccumulatorLayoutNotPersistent,
    CompatibleConstructorLayout,
    ConstructorFieldCountMismatch,
    ConstructorCellKindMismatch,
    RuntimeManagedTokenNotAllowed,
    MatchedCellBecameDead,
    CompatibleTokenConsumed,
    UnconsumedRuntimeTokenReleased,
    UnconsumedArenaTokenDiscarded,
    NoCompatibleReuseToken,
    NoReuseTokenAvailable,
    RuntimeUniquenessFallback,
    HelperUnreachableFromSpecialization,
    CountedSpecializationDeclined,
}

/// <summary>A stable source name plus optional lowering identities for a reuse candidate.</summary>
/// <param name="Kind">Whether the candidate is a parameter, ordinary value, or reuse token.</param>
/// <param name="SourceName">The source-level parameter or value name when one exists.</param>
/// <param name="LocalSlot">The lowering local slot when the candidate is stored in one.</param>
/// <param name="Temp">The semantic IR temp when the decision is site-specific.</param>
internal sealed record ReuseDecisionCandidate(
    ReuseCandidateKind Kind,
    string? SourceName,
    int? LocalSlot = null,
    int? Temp = null);

/// <summary>The concrete producer and consumer layouts compared for a reuse token.</summary>
/// <param name="ProducedFieldCount">The number of payload fields in the dead cell.</param>
/// <param name="RequestedFieldCount">The number of payload fields required by the new cell.</param>
/// <param name="ProducedListCell">Whether the dead cell uses the list-cell layout.</param>
/// <param name="RequestedListCell">Whether the new cell requires the list-cell layout.</param>
/// <param name="RuntimeManagedToken">Whether the token may name an RC allocation at runtime.</param>
/// <param name="RuntimeManagedAllowed">Whether this allocation site can consume such a token.</param>
/// <param name="TargetConstructor">The source constructor or list-cell name being allocated.</param>
internal sealed record ReuseLayoutCompatibility(
    int ProducedFieldCount,
    int RequestedFieldCount,
    bool ProducedListCell,
    bool RequestedListCell,
    bool RuntimeManagedToken,
    bool RuntimeManagedAllowed,
    string TargetConstructor);

/// <summary>The physical fresh-allocation path retained by a reuse decision.</summary>
internal enum ReuseFallbackAllocationKind
{
    Arena,
    RuntimeRc,
    ToSpace,
}

/// <summary>Stable semantic IR identities that correlate a reuse token's lifecycle.</summary>
/// <param name="TokenTemp">The temp defined by <c>DropReuse</c>, when a token exists.</param>
/// <param name="SourceValueTemp">The matched value consumed by <c>DropReuse</c>.</param>
/// <param name="AllocationTemp">The result of the reuse or fallback allocation.</param>
/// <param name="FieldCount">The dead cell's payload field count.</param>
/// <param name="ListCell">Whether the token names an untagged list cell.</param>
/// <param name="RuntimeManaged">Whether runtime uniqueness can produce a null token.</param>
/// <param name="TargetConstructor">The constructor or list cell requested by the consumer.</param>
/// <param name="FallbackKind">The physical representation of a retained fresh-allocation path.</param>
internal sealed record ReuseTokenLifecycle(
    int? TokenTemp,
    int? SourceValueTemp,
    int? AllocationTemp,
    int? FieldCount,
    bool? ListCell,
    bool? RuntimeManaged,
    string? TargetConstructor,
    ReuseFallbackAllocationKind? FallbackKind = null);

/// <summary>
/// One immutable reuse decision retained by lowering. <paramref name="Function"/> identifies the
/// generated function and its source lineage; <paramref name="RelatedGeneratedLabel"/> identifies a
/// nested generated function inspected by the decision when it differs from that function.
/// </summary>
/// <param name="Function">The function whose reuse behavior the decision describes.</param>
/// <param name="Decision">The kind of reuse decision.</param>
/// <param name="Mechanism">The direct, specialization, or reuse-token path.</param>
/// <param name="Outcome">The stable decision outcome.</param>
/// <param name="Reason">The concrete fact that produced the outcome.</param>
/// <param name="Candidate">The parameter, value, or token considered for reuse.</param>
/// <param name="RelatedGeneratedLabel">A nested generated function inspected by the decision.</param>
/// <param name="Location">The call site or rejecting instruction location when available.</param>
/// <param name="MoveSafetyCauses">The ownership proof's conservative causes for entry-copy decisions.</param>
/// <param name="TargetFunction">The registered source/compiler function considered at a rejected call site.</param>
/// <param name="Layout">The concrete token and allocation layouts compared at a constructor site.</param>
/// <param name="TokenLifecycle">The semantic IR identities for token production, disposition, or fallback.</param>
internal sealed record ReuseDecision(
    IrFunctionOrigin Function,
    ReuseDecisionKind Decision,
    ReuseDecisionMechanism Mechanism,
    ReuseDecisionOutcome Outcome,
    ReuseDecisionReason Reason,
    ReuseDecisionCandidate? Candidate,
    string? RelatedGeneratedLabel,
    SourceLocation? Location,
    ParameterMoveSafetyCause MoveSafetyCauses = ParameterMoveSafetyCause.None,
    string? TargetFunction = null,
    ReuseLayoutCompatibility? Layout = null,
    ReuseTokenLifecycle? TokenLifecycle = null);
