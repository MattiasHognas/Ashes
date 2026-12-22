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

    private static bool AnnotatedEvidenceValueEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ANNOTATEDEVIDENCEVALUE") is null;

    // Such a let's value is the function applied to its evidence at the annotated type, as a call
    // argument is: the counted closure the application makes, kept in an owned slot, rather than an
    // arena closure over the dictionary-taking one, which its scope's owners had to outlive
    // (GRC_NO_ANNOTATEDEVIDENCEVALUE). The applied binding still marks the let for the alias rule.
    // A scope storing anything but constants in a literal (`[h, h]`, `(h, 1)`, `Some(h)`, a record
    // field, `[keep(h)]`, `[given (y) -> h(y)]`) keeps the wrapper: an arena literal returned with
    // the counted closure in it, directly or through an alias, a call or a capture, has no arena copy
    // of a constrained function's closure, whose code label is polymorphic, so the closure's slot
    // was left unreleased. Once the closure's type is admitted to counted data (a dictionary its
    // copy captures is judged at its open type, IsCapturedClosureTypeAdmitted), the literal holding
    // it is copied onto the counted heap like any admitted closure data, so only a closure literal
    // stored in a literal keeps the wrapper: the arena closure capturing the counted one still has
    // no arena copy of it (GRC_NO_ANNOTATEDEVIDENCELITERALSTORE keeps every literal store out).
    private (int Temp, TypeRef Type)? LowerAnnotatedEvidenceValue(Expr.Let let, Expr.Let valueLet, TypeRef? annotatedType)
        => AnnotatedEvidenceValueEnabled
            && !ReferenceEquals(let, valueLet)
            && annotatedType is not null
            && !StoresValueInLiteral(let.Body, Environment.GetEnvironmentVariable("GRC_NO_ANNOTATEDEVIDENCELITERALSTORE") is null)
                ? TryLowerTraitDictionaryFunctionValue(let.Value, annotatedType)
                : null;

    private static bool StoresValueInLiteral(Expr expression, bool closureLiteralsOnly)
    {
        Func<Expr, bool> stores = closureLiteralsOnly ? HoldsClosureLiteral : IsNotConstant;
        bool stored = expression switch
        {
            Expr.TupleLit tuple => tuple.Elements.Any(stores),
            Expr.ListLit list => list.Elements.Any(stores),
            Expr.Cons cons => stores(cons.Head) || stores(cons.Tail),
            Expr.RecordLit record => record.Fields.Any(field => stores(field.Value)),
            Expr.RecordUpdate update => update.Updates.Any(field => stores(field.Value)),
            Expr.Call { Func: Expr.Var { Name: [char first, ..] }, Arg: var argument } => char.IsUpper(first) && stores(argument),
            _ => false,
        };
        if (stored)
        {
            return true;
        }

        bool inChild = false;
        _ = MapChildExpressions(expression, child =>
        {
            inChild |= StoresValueInLiteral(child, closureLiteralsOnly);
            return child;
        });
        return inChild;
    }

    private static bool HoldsClosureLiteral(Expr expression)
    {
        if (expression is Expr.Lambda)
        {
            return true;
        }

        bool held = false;
        _ = MapChildExpressions(expression, child =>
        {
            held |= HoldsClosureLiteral(child);
            return child;
        });
        return held;
    }

    private static bool IsNotConstant(Expr expression)
        => expression is not (Expr.IntLit or Expr.BigIntLit or Expr.UIntLit or Expr.FloatLit or Expr.StrLit or Expr.RuneLit or Expr.BoolLit)
            && expression is not Expr.ListLit { Elements.Count: 0 };
}
