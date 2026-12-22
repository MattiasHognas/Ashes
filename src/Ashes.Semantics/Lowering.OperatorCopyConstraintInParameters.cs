namespace Ashes.Semantics;

// A constrained function applied at concrete types is replaced by a copy lowered at the types of its
// parameters (Lowering.TraitEvidence.cs), which finds each operator's type in them. A constraint on a
// type variable no parameter names (`make (xs: List(Str)) = let pairUp x = (x + x, tag) in
// Some(pairUp)`, constrained over the type of the function it returns) is not fixed by them: inside
// the copy the inner function's evidence stayed abstract and its dictionary stage was stored
// unapplied, so the caller applied it to a value as if that were the dictionary, and the copies made
// at two evidence types shared one key. Such a call takes its dictionaries instead
// (GRC_NO_OPERATORCOPYCONSTRAINTINPARAMETERS).
public sealed partial class Lowering
{
    private static bool OperatorCopyConstraintInParametersEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_OPERATORCOPYCONSTRAINTINPARAMETERS") is null;

    // The schemes constrained functions were generalized to, by definition: a body lowered again in
    // an isolated scope (a function inlined into a loop) names a top-level function no scope binds.
    private readonly Dictionary<(string Name, string Path, int Offset), TypeScheme> _traitDictionarySchemeByDefinition = [];

    private TypeScheme? OperatorCopyScheme(string functionName)
    {
        Binding? binding = Lookup(functionName);
        return binding switch
        {
            Binding.Scheme local => local.S,
            Binding.EnvScheme environment => environment.S,
            null when TryGetTraitDictionaryInfo(functionName, binding, out TraitDictionaryFunctionInfo? info)
                => _traitDictionarySchemeByDefinition.GetValueOrDefault(EvidenceThunkKey(info!)),
            _ => null,
        };
    }

    // Whether every constraint of the function's scheme ranges over variables its applied parameters
    // name. A name bound without a known scheme has only the types of the call to compare.
    private bool ParametersFixOperatorCopyConstraints(string functionName, IReadOnlyList<TypeRef> concreteParameterTypes, IReadOnlyList<TraitConstraint> constraints)
    {
        if (!OperatorCopyConstraintInParametersEnabled)
        {
            return true;
        }

        TypeScheme? scheme = OperatorCopyScheme(functionName);
        if (scheme is null || scheme.Constraints.Count == 0)
        {
            TypeRef concrete = new TypeRef.TTuple([.. concreteParameterTypes.Select(ResolveTypeDeep)]);
            return constraints.All(constraint => constraint.TypeArgs.All(argument => ContainsType(concrete, ResolveTypeDeep(argument))));
        }

        HashSet<int> fixedVariables = [];
        foreach (TypeRef parameter in CollectAppliedParameterTypes(scheme.Body, concreteParameterTypes.Count))
        {
            fixedVariables.UnionWith(TraitTypeOperations.FreeVariables(new TypeScheme([], ResolveTypeDeep(parameter))));
        }

        return scheme.Constraints.All(constraint => constraint.TypeArgs.All(argument =>
            TraitTypeOperations.FreeVariables(new TypeScheme([], ResolveTypeDeep(argument))).All(fixedVariables.Contains)));
    }

    private bool ContainsType(TypeRef type, TypeRef part)
        => TypesStructurallyEqual(type, part) || type switch
        {
            TypeRef.TFun function => ContainsType(function.Arg, part) || ContainsType(function.Ret, part),
            TypeRef.TList list => ContainsType(list.Element, part),
            TypeRef.TTuple tuple => tuple.Elements.Any(element => ContainsType(element, part)),
            TypeRef.TNamedType named => named.TypeArgs.Any(argument => ContainsType(argument, part)),
            _ => false,
        };
}
