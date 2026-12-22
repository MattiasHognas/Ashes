using Ashes.Frontend;

namespace Ashes.Semantics;

// A type copy (a function lowered again at a call's types) reading a constrained value whose evidence
// a use lowered after the read settles (`match p with | (f, d) -> f(1)`, `p = (given (y) -> y + y, x)`):
// the types the discovery pass settled for the read are recorded for the shared body, and the copy
// looked them up under a key of its own, found none and read the value as the closure still waiting
// for its dictionary, which the copy then ran as the value. A copy is an instance of the shared body,
// so a part settled there is the same in the copy, which takes it. In the shared body too, a settled
// part is taken beside one at the function's own type (`(f(1), g(x))` with `p = (double, double)`).
// A read a copy cannot supply all the same (that second requirement, settled later in the body)
// reports it, and the copy is abandoned with its reports for the shared body
// (GRC_NO_TYPECOPYEVIDENCEREADS).
public sealed partial class Lowering
{
    private static bool TypeCopyEvidenceReadsEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_TYPECOPYEVIDENCEREADS") is null;

    // A copy that is abandoned when its lowering reports anything.
    private bool InAbandonableCopy
        => !_collectInferredTraitElaboration && (_elementSpecializationDepth > 0 || _inTraitOperatorSpecialization);

    // The value of the `let` being lowered when it is a name for another binding: read without
    // evidence, that name is registered as the constrained function it stands for.
    private Expr? _aliasLetValue;

    private T WithAliasLetValue<T>(Expr.Let let, Func<T> lower)
    {
        Expr? saved = _aliasLetValue;
        _aliasLetValue = let.Value is Expr.Var ? let.Value : null;
        try
        {
            return lower();
        }
        finally
        {
            _aliasLetValue = saved;
        }
    }

    // The settled parts of the shared body's types for the read, whatever its other parts are.
    private void PinSharedBodyEvidenceTypes(Expr reference, int siteCount, IReadOnlyList<TraitConstraint> constraints, TypeRef siteType)
    {
        TextSpan span = AstSpans.GetOrDefault(reference);
        if (!TypeCopyEvidenceReadsEnabled
            || span.Length == 0
            || AlignedDiscoveredEvidenceTypes($"{span.Start}:{span.End}:{siteCount}", constraints, siteType) is not { } shared)
        {
            return;
        }

        List<TypeRef> types = [.. constraints.SelectMany(constraint => constraint.TypeArgs)];
        for (int index = 0; index < types.Count; index++)
        {
            if (shared[index] is { } settled)
            {
                PinSettledParts(types[index], settled);
            }
        }
    }

    // A requirement a later use settles at a known type is no dictionary parameter's: the enclosing
    // function's one parameter of the trait stood in for it, and `f(1)` added with the operator of
    // that function's own type. The read then resolves each requirement by itself.
    private bool HasRequirementSettledElsewhere(Expr reference, InstantiatedTypeScheme instantiated)
    {
        if (!TypeCopyEvidenceReadsEnabled)
        {
            return false;
        }

        PinDictionaryEvidenceTypes(reference, DictionaryValueReadSiteCount, instantiated.Constraints, instantiated.Body);
        return instantiated.Constraints.Any(constraint => !PruneTraitConstraint(constraint).TypeArgs.Any(ValueTypeRemainsAbstract));
    }

    private void ReportUnsuppliedReadInTypeCopy(Expr reference, IReadOnlyList<TraitConstraint> constraints)
    {
        if (TypeCopyEvidenceReadsEnabled
            && InAbandonableCopy
            && !ReferenceEquals(reference, _aliasLetValue)
            && constraints.FirstOrDefault(constraint => !EvidenceResolvesHere(constraint)) is { } unsupplied)
        {
            ReportAmbiguousTraitRequirement(PruneTraitConstraint(unsupplied), GetSpan(reference));
        }
    }
}
