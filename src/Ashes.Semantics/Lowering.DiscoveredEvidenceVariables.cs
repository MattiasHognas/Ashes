using Ashes.Frontend;

namespace Ashes.Semantics;

// A read of a constrained value inside a function constrained over the same trait more than once
// (`let run (k: Int) = let p = (dbl, dbl) in p`, over Add(a) and Add(b)) is supplied by the
// enclosing function's dictionary parameters, told apart by the type each constrains. The read's own
// instantiation meets the enclosing result's type only once the body is lowered, or through the parts
// a pattern takes, so no parameter matched it: the read went on as the closure still waiting for its
// dictionaries, and the caller ran it as the value. The discovery pass, whose substitution is
// complete, records which of the enclosing binding's generalized variables each read's constraint
// ended at; the emitting pass gives the read the type its own parameter for that constraint has
// (GRC_NO_DISCOVEREDEVIDENCEVARIABLES).
public sealed partial class Lowering
{
    private static bool DiscoveredEvidenceVariablesEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_DISCOVEREDEVIDENCEVARIABLES") is null;

    // Discovery pass: the constraints of each inferred binding's scheme, by the binding, in the order
    // its elaborated `requires` clause lists them.
    private readonly Dictionary<(string Name, int Position), IReadOnlyList<TraitConstraint>> _discoveredBindingConstraints = [];

    // The constraint types of each read the discovery pass left at variables, by the read's site.
    private readonly Dictionary<string, List<TypeRef>> _discoveredAbstractEvidenceTypes = new(StringComparer.Ordinal);

    // Emitting pass: the type a variable the discovery pass generalized has in the binding being lowered.
    private readonly Dictionary<int, TypeRef> _discoveredVariableTypes = [];

    private void CopyDiscoveredEvidenceVariables(Lowering discovery)
    {
        foreach (((string Name, int Position) key, IReadOnlyList<TraitConstraint> constraints) in discovery._discoveredBindingConstraints)
        {
            _discoveredBindingConstraints[key] = constraints;
        }

        HashSet<string> conflicting = new(StringComparer.Ordinal);
        foreach ((string key, List<TypeRef> types) in discovery._pendingConstrainedCallTypes)
        {
            List<TypeRef> resolved = [.. types.Select(discovery.PruneConstraintType)];
            if (_discoveredAbstractEvidenceTypes.TryGetValue(key, out List<TypeRef>? earlier)
                && (earlier.Count != resolved.Count || !earlier.Zip(resolved).All(pair => TypesStructurallyEqual(pair.First, pair.Second))))
            {
                conflicting.Add(key);
            }

            _discoveredAbstractEvidenceTypes[key] = resolved;
        }

        foreach (string key in conflicting)
        {
            _discoveredAbstractEvidenceTypes.Remove(key);
        }
    }

    // A binding's dictionary parameters are about to be bound to these requirements, resolved from
    // the clause the discovery pass's constraints were written to.
    private void NoteDiscoveredBindingVariables((string Name, int Position) binding, IReadOnlyList<TraitConstraint> requirements)
    {
        if (!_discoveredBindingConstraints.TryGetValue(binding, out IReadOnlyList<TraitConstraint>? discovered)
            || discovered.Count != requirements.Count)
        {
            return;
        }

        for (int index = 0; index < discovered.Count; index++)
        {
            foreach ((TypeRef variable, TypeRef type) in discovered[index].TypeArgs.Zip(requirements[index].TypeArgs))
            {
                if (variable is TypeRef.TVar discoveredVariable)
                {
                    _discoveredVariableTypes[discoveredVariable.Id] = type;
                }
            }
        }
    }

    private void PinDiscoveredEvidenceVariables(string siteKey, IReadOnlyList<TraitConstraint> constraints)
    {
        if (!DiscoveredEvidenceVariablesEnabled
            || !_discoveredAbstractEvidenceTypes.TryGetValue(siteKey, out List<TypeRef>? discovered)
            || discovered.Count != constraints.Sum(constraint => constraint.TypeArgs.Count))
        {
            return;
        }

        int offset = 0;
        foreach (TraitConstraint constraint in constraints)
        {
            PinDiscoveredConstraintVariables(constraint, discovered.GetRange(offset, constraint.TypeArgs.Count));
            offset += constraint.TypeArgs.Count;
        }
    }

    // Only a constraint one of the parameters in force supplies takes its types: anywhere else (a copy
    // lowered at concrete types) the variables are the generic binding's and none of this read's.
    private void PinDiscoveredConstraintVariables(TraitConstraint constraint, List<TypeRef> discovered)
    {
        TypeRef[] types = new TypeRef[discovered.Count];
        for (int index = 0; index < types.Length; index++)
        {
            if (discovered[index] is not TypeRef.TVar variable || !_discoveredVariableTypes.TryGetValue(variable.Id, out TypeRef? type))
            {
                return;
            }

            types[index] = type;
        }

        TraitConstraint supplied = PruneTraitConstraint(new TraitConstraint(constraint.Trait, types));
        if (FindActiveTraitDictionaryParameter(supplied, exactOnly: true) is null)
        {
            return;
        }

        for (int index = 0; index < types.Length; index++)
        {
            if (Prune(constraint.TypeArgs[index]) is TypeRef.TVar open)
            {
                Unify(open, supplied.TypeArgs[index]);
            }
        }
    }

    // A reference the enclosing binding's rewrite applied to that binding's evidence, met again when
    // a constrained binding nested in it is rewritten: the evidence names are the nested binding's
    // now, so the reference is mapped to it anew. Mapped on top of the first, it passed the
    // dictionary twice and typed the reference's argument as a dictionary
    // (GRC_NO_RETHREADEDEVIDENCEREFERENCE).
    private Expr WithoutThreadedEvidence(Expr current, TraitDictionaryFunctionInfo enclosing)
        => Environment.GetEnvironmentVariable("GRC_NO_RETHREADEDEVIDENCEREFERENCE") is null
            && current is Expr.Call
            && EvidenceValueReadRoot(current) is { } root
            && ResolveSpecializableCalleeName(root) is { } name
            && Lookup(name) is null or Binding.Scheme or Binding.EnvScheme
            && _traitDictionaryFunctions.TryGetValue(name, out TraitDictionaryFunctionInfo? callee)
            && callee.Dictionaries.Any(needed => enclosing.Dictionaries.Any(shape =>
                string.Equals(shape.Trait.QualifiedName, needed.Trait.QualifiedName, StringComparison.Ordinal)))
                ? root
                : current;

    private const string RootEvidencePath = "root";

    // A nested constrained binding's dictionary parameter, and the names its methods are bound to,
    // took the names of the enclosing binding's, so an operator the enclosing function's parameter
    // supplies (`x + x` in `let run x = let addBoth y = (y + y, x + x) in addBoth`) read the nested
    // binding's dictionary under that name. A nested binding's names carry its position
    // (GRC_NO_NESTEDEVIDENCENAMES).
    private static string NestedEvidencePath(TextSpan span)
        => Environment.GetEnvironmentVariable("GRC_NO_NESTEDEVIDENCENAMES") is null
            ? $"{RootEvidencePath}{span.Start}"
            : RootEvidencePath;

    private static string TraitEvidenceParameterName(TraitDictionaryFunctionInfo info, int index)
        => string.Equals(info.Dictionaries[index].Path, RootEvidencePath, StringComparison.Ordinal)
            ? StaticEvidenceParameterName("trait", index)
            : $"{StaticEvidenceParameterName("trait", index)}_{info.Dictionaries[index].Path}";

    // The parameter a threaded reference's requirement belongs to, when it is another than the one
    // the trait's name alone chose: the enclosing function's, for a reference at that function's type.
    private Expr.Var? ExactlySuppliedThreadedEvidence(Expr threadedEvidence, TraitConstraint constraint)
        => Environment.GetEnvironmentVariable("GRC_NO_NESTEDEVIDENCENAMES") is null
            && FindActiveTraitDictionaryParameter(constraint, exactOnly: true) is { } supplied
            && threadedEvidence is Expr.Var threaded
            && !string.Equals(supplied.ParameterName, threaded.Name, StringComparison.Ordinal)
                ? new Expr.Var(supplied.ParameterName)
                : null;
}
