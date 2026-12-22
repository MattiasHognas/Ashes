using Ashes.Frontend;

namespace Ashes.Semantics;

// A constrained function's result can hold another constrained function read raw
// (`let quad x = (pairUp, x + x)`, `let wrapIn x = Some(pairUp)`), whose type variable is one of
// the enclosing function's own. Its evidence is the enclosing function's dictionary parameter for
// that variable, told apart from the others of the same trait only by the type argument. The
// read's fresh instantiation met the binding's type only after the body was lowered, so the read
// found no exact parameter, and with two parameters of one trait no fallback either: it stored the
// dictionary-taking closure, a later call passed it a plain argument as its dictionary.
// When the binding's type is known before its body (an annotation or the discovery pass's
// signature, seeded into the hidden and source parameters), the innermost source lambda's result
// type is walked along the body's literal shape (tuples, lists, constructors, the bodies of `let`,
// `if` and `match`), and each constrained-function read reached is given its part of that type as
// the expected type its evidence is chosen with (GRC_NO_EVIDENCEREADRESULTTYPE).
public sealed partial class Lowering
{
    private static bool EvidenceReadResultTypeEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_EVIDENCEREADRESULTTYPE") is null;

    private (IReadOnlyList<TypeRef> Parameters, TypeRef Result)? _annotationResultSeed;

    private readonly Dictionary<Expr, TypeRef> _evidenceReadExpectedTypes = new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<string, TypeRef> _evidenceReadTypesByName = new(StringComparer.Ordinal);

    private int _evidenceReadArmDepth;

    // The result type left after the binding's source parameters, kept for the lambda that
    // consumes the last seeded parameter.
    private void SeedLetAnnotationResultType(TypeRef annotatedType, int sourceParameterCount, int hiddenParameterCount)
    {
        _annotationResultSeed = null;
        if (!EvidenceReadResultTypeEnabled || hiddenParameterCount == 0 || _annotationParamTypes is not { } parameters)
        {
            return;
        }

        TypeRef cursor = Prune(annotatedType);
        for (int index = 0; index < sourceParameterCount; index++)
        {
            if (cursor is not TypeRef.TFun function)
            {
                return;
            }

            cursor = Prune(function.Ret);
        }

        _annotationResultSeed = (parameters, cursor);
    }

    private void NoteSeededLambdaResultType(Expr.Lambda lambda, IReadOnlyList<TypeRef> parameters)
    {
        if (_annotationResultSeed is { } seed
            && ReferenceEquals(seed.Parameters, parameters)
            && _annotationParamCursor == parameters.Count)
        {
            _annotationResultSeed = null;
            _evidenceReadTypesByName.Clear();
            RecordEvidenceReadExpectedTypes(lambda.Body, seed.Result);
        }
    }

    private void RecordEvidenceReadExpectedTypes(Expr expression, TypeRef expected)
    {
        TypeRef pruned = Prune(expected);
        switch (expression)
        {
            // Names bound inside the body are not in scope yet; the expected type is only taken by
            // a read that turns out to be a constrained function's.
            case Expr.Var variable when pruned is TypeRef.TFun:
                _evidenceReadExpectedTypes[variable] = pruned;
                if (_evidenceReadArmDepth == 0)
                {
                    _evidenceReadTypesByName[variable.Name] = pruned;
                }

                break;
            case Expr.TupleLit tuple when pruned is TypeRef.TTuple tupleType && tupleType.Elements.Count == tuple.Elements.Count:
                for (int index = 0; index < tuple.Elements.Count; index++)
                {
                    RecordEvidenceReadExpectedTypes(tuple.Elements[index], tupleType.Elements[index]);
                }

                break;
            case Expr.ListLit list when pruned is TypeRef.TList listType:
                foreach (Expr element in list.Elements)
                {
                    RecordEvidenceReadExpectedTypes(element, listType.Element);
                }

                break;
            case Expr.Let let:
                RecordLetEvidenceReadExpectedTypes(let, pruned);
                break;
            case Expr.If conditional:
                RecordEvidenceReadExpectedTypes(conditional.Then, pruned);
                RecordEvidenceReadExpectedTypes(conditional.Else, pruned);
                break;
            case Expr.Match match:
                // A pattern can bind a name a `let` outside binds too: names read in an arm are
                // not taken as the let's.
                _evidenceReadArmDepth++;
                foreach (MatchCase arm in match.Cases)
                {
                    RecordEvidenceReadExpectedTypes(arm.Body, pruned);
                }

                _evidenceReadArmDepth--;
                break;
            default:
                RecordConstructorEvidenceReadExpectedTypes(expression, pruned);
                break;
        }
    }

    // `let p = pairUp in (p, x + x)`: the alias is read where the body reads its name, so the
    // aliased read takes the type the body expects of the name.
    private void RecordLetEvidenceReadExpectedTypes(Expr.Let let, TypeRef expected)
    {
        bool hadOuter = _evidenceReadTypesByName.Remove(let.Name, out TypeRef? outer);
        RecordEvidenceReadExpectedTypes(let.Body, expected);
        if (_evidenceReadTypesByName.Remove(let.Name, out TypeRef? aliased) && let.Value is Expr.Var)
        {
            RecordEvidenceReadExpectedTypes(let.Value, aliased);
        }

        if (hadOuter)
        {
            _evidenceReadTypesByName[let.Name] = outer!;
        }
    }

    private void RecordConstructorEvidenceReadExpectedTypes(Expr expression, TypeRef expected)
    {
        if (expected is not TypeRef.TNamedType expectedNamed
            || !TryDescribeConstructorExpression(expression, out ConstructorSymbol? constructor, out List<Expr>? arguments, out TypeRef.TNamedType? constructed)
            || constructor is null
            || arguments is null
            || constructed is null
            || !string.Equals(constructed.Symbol.Name, expectedNamed.Symbol.Name, StringComparison.Ordinal))
        {
            return;
        }

        using (SuppressUnificationDiagnostics())
        {
            Unify(constructed, expectedNamed);
        }

        for (int index = 0; index < arguments.Count; index++)
        {
            RecordEvidenceReadExpectedTypes(arguments[index], InstantiateConstructorParameterType(constructor, index, constructed));
        }
    }

    // A read the walk reached chooses its evidence with its part of the binding's type (a list
    // literal's element request expects a fresh variable for the element type).
    private LoweredValueRequest WithEvidenceReadExpectedType(Expr.Var reference, LoweredValueRequest request)
        => (request.ExpectedType is null || Prune(request.ExpectedType) is TypeRef.TVar)
            && _evidenceReadExpectedTypes.TryGetValue(reference, out TypeRef? expected)
            ? request.WithExpectedType(expected)
            : request;
}
