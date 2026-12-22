using Ashes.Frontend;

namespace Ashes.Semantics;

// A local name for a constrained function (`let c = double in (c, c)`) inside a constrained binding
// is generalized like any `let`, so each read of it can take a type, and evidence, of its own. The
// name was bound to the function applied to the one dictionary its definition chose, or, where no
// dictionary in force could be told apart, to the function itself with nothing recording that its
// reads still owe it a dictionary: a read at the other type called the wrong operator, and the caller
// ran a dictionary's stage as the value. When the discovery pass saw the reads at more than one type,
// the name is bound to the function as it is and registered as one, and every read applies its own
// evidence, as reads of a top-level name for it do (GRC_NO_CONSTRAINEDALIASREADS).
public sealed partial class Lowering
{
    private static bool ConstrainedAliasReadsEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CONSTRAINEDALIASREADS") is null;

    // The bindings of local names for constrained functions that are bound without evidence, by the
    // value as it was written, which the enclosing binding's rewrite may have applied to its evidence.
    private readonly Dictionary<Expr, Expr.Let> _unappliedConstrainedAliases = new(ReferenceEqualityComparer.Instance);

    // The function references those bindings' values are.
    private readonly HashSet<Expr> _unappliedConstrainedReferences = new(ReferenceEqualityComparer.Instance);

    private (int Temp, TypeRef Type)? TryLowerReadApplyingEvidence(Expr.Var reference, Binding binding, LoweredValueRequest request)
        => _unappliedConstrainedReferences.Contains(reference)
            ? null
            : TryLowerActiveTraitDictionaryReference(reference, binding, request)
                ?? TryLowerDictionaryValueRead(reference.Name, reference, binding, request);

    // The binding to lower: the function itself for a name whose reads differ in type.
    private Expr.Let ConstrainedAliasLet(Expr.Let let)
    {
        if (!ConstrainedAliasReadsEnabled
            || _collectInferredTraitElaboration
            || _activeTraitDictionaryParameters.Count == 0
            || let.TypeAnnotation is not null
            || EvidenceValueReadRoot(let.Value) is not Expr.Var function
            || !IsTraitDictionaryFunctionValue(function, out _))
        {
            return let;
        }

        if (_unappliedConstrainedAliases.TryGetValue(let.Value, out Expr.Let? unapplied))
        {
            return unapplied;
        }

        List<List<TypeRef>> types = [];
        CollectConstrainedAliasReadTypes(let.Body, let.Name, types);
        if (types.TrueForAll(read => read.Count == types[0].Count && read.Zip(types[0]).All(pair => TypesStructurallyEqual(pair.First, pair.Second))))
        {
            return let;
        }

        unapplied = let with { Value = function };
        AstSpans.Set(unapplied, GetSpan(let));
        AstSpans.SetLetName(unapplied, AstSpans.GetLetNameOrDefault(let));
        _unappliedConstrainedAliases[let.Value] = unapplied;
        _unappliedConstrainedReferences.Add(function);
        return unapplied;
    }

    // The value a binding's evidence registration reads: the function a name stands for unapplied.
    private Expr ConstrainedAliasValue(Expr.Let binding)
        => _unappliedConstrainedAliases.TryGetValue(binding.Value, out Expr.Let? unapplied) ? unapplied.Value : binding.Value;

    // The constraint types the discovery pass settled for every read and call of the name.
    private void CollectConstrainedAliasReadTypes(Expr expression, string name, List<List<TypeRef>> types)
    {
        if (expression is Expr.Var variable && string.Equals(variable.Name, name, StringComparison.Ordinal))
        {
            foreach (int siteCount in (ReadOnlySpan<int>)[DictionaryValueReadSiteCount, DictionaryCallConstraintSiteCount])
            {
                if (CallResultTypeKey(variable, siteCount) is { } key
                    && _discoveredAbstractEvidenceTypes.TryGetValue(key, out List<TypeRef>? discovered))
                {
                    types.Add(discovered);
                }
            }

            return;
        }

        _ = MapChildExpressions(expression, child =>
        {
            CollectConstrainedAliasReadTypes(child, name, types);
            return child;
        });
    }
}
