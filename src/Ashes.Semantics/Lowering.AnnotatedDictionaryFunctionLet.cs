using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A `let` whose value names a trait-constrained function and whose annotation is a closed function
/// type (`let h: Int -> (Int, Str) = pairUp`). The binding generalizes to the annotation, a scheme
/// with no constraint, yet the value was stored as the function itself, which still takes its
/// hidden dictionary parameters: a call of `h` passed its argument where the dictionary belongs,
/// and `h` returned out of its scope was called the same way. The value is lowered as the function
/// applied to its argument (`given (x) -> pairUp(x)`), where the call resolves the evidence at the
/// annotated types (GRC_NO_ANNOTATEDDICTIONARYFUNCTIONLET).
/// </summary>
public sealed partial class Lowering
{
    private const string AnnotatedDictionaryFunctionParameter = "$annotated_evidence_argument";

    // The binding with its value applied, made once so every lowering pass sees the same nodes.
    private readonly Dictionary<Expr.Let, Expr.Let> _annotatedDictionaryFunctionLets =
        new(ReferenceEqualityComparer.Instance);

    private static bool AnnotatedDictionaryFunctionLetEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ANNOTATEDDICTIONARYFUNCTIONLET") is null;

    private Expr.Let AnnotatedDictionaryFunctionLet(Expr.Let let, TypeRef? annotatedType, int requirementCount)
    {
        if (!AnnotatedDictionaryFunctionLetEnabled
            || annotatedType is null
            || requirementCount > 0
            || Prune(annotatedType) is not TypeRef.TFun
            || HasFreeTypeVariables(annotatedType)
            || !IsTraitDictionaryFunctionValue(let.Value, out _))
        {
            return let;
        }

        if (!_annotatedDictionaryFunctionLets.TryGetValue(let, out Expr.Let? applied))
        {
            TextSpan span = GetSpan(let.Value);
            Expr.Var argument = new(AnnotatedDictionaryFunctionParameter);
            Expr.Call call = new(let.Value, argument);
            Expr.Lambda lambda = new(AnnotatedDictionaryFunctionParameter, call);
            AstSpans.Set(argument, span);
            AstSpans.Set(call, span);
            AstSpans.Set(lambda, span);
            applied = let with { Value = lambda };
            AstSpans.Set(applied, GetSpan(let));
            AstSpans.SetLetName(applied, AstSpans.GetLetNameOrDefault(let));
            _annotatedDictionaryFunctionLets[let] = applied;
        }

        return applied;
    }
}
