using Ashes.Frontend;

namespace Ashes.Semantics;

// A function holding a resource that hands a parameter on without anyone ever reading it:
//
//     let recursive opened n =
//         match open(path) with
//             | Ok(file) -> given (x) -> if x > 0 then read(file) + opened(n)(x - 1) else read(file)
//             | Error(_e) -> given (x) -> 0
//
// `n` is given to nothing but the function's own next call, so its type is a variable the function is
// generic in, which its type names at that one parameter and nowhere else: no function that reads
// such a value can reach it, and no result can carry it out. What a call passes there may still be a
// value on the heap, so a counted closure capturing it could neither copy it nor hold it, and the
// literal stayed a region closure that kept the keeper and the open resource. Such a literal does not
// capture the value: it binds the name to a plain zero of an open type (GRC_NO_UNREADCAPTUREDVALUE).
public sealed partial class Lowering
{
    private const string UnreadValueIntrinsic = "$unreadValue";

    private static bool UnreadCapturedValueEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_UNREADCAPTUREDVALUE") is null;

    // The variables of generalized function types that stand for one whole parameter and nothing else.
    private readonly HashSet<int> _unreadParameterVariables = [];

    // The names beside a resource whose type is such a variable, by the match (HolderCaptureKey).
    private readonly HashSet<string> _unreadHolderCaptures = new(StringComparer.Ordinal);

    private void NoteUnreadParameterVariables(TypeScheme scheme)
    {
        List<TypeRef> parts = [];
        TypeRef stage = Prune(scheme.Body);
        while (stage is TypeRef.TFun function)
        {
            parts.Add(Prune(function.Arg));
            if (function.Row is not null)
            {
                parts.Add(function.Row);
            }

            stage = Prune(function.Ret);
        }

        parts.Add(stage);
        for (int index = 0; index < parts.Count; index++)
        {
            if (parts[index] is not TypeRef.TVar parameter || !scheme.Quantified.Any(variable => variable.Id == parameter.Id))
            {
                continue;
            }

            HashSet<int> elsewhere = [];
            for (int other = 0; other < parts.Count; other++)
            {
                if (other != index)
                {
                    FtvType(parts[other], elsewhere);
                }
            }

            foreach (TypeRef argument in scheme.Constraints.SelectMany(constraint => constraint.TypeArgs))
            {
                FtvType(argument, elsewhere);
            }

            if (!elsewhere.Contains(parameter.Id))
            {
                _unreadParameterVariables.Add(parameter.Id);
            }
        }
    }

    // The arm with each value no one reads bound inside the outermost function literals that name it.
    private Expr DropUnreadCaptures(Expr.Match match, Expr armBody, HashSet<string> binders, Expr body)
    {
        if (_unreadHolderCaptures.Count == 0 || !UnreadCapturedValueEnabled)
        {
            return body;
        }

        foreach ((string name, TypeRef type) in ValuesReadBeside(armBody, binders))
        {
            if (Prune(type) is TypeRef.TVar && _unreadHolderCaptures.Contains(HolderCaptureKey(match, name)))
            {
                body = BindUnreadValueInLambdas(body, name);
            }
        }

        return body;
    }

    private Expr BindUnreadValueInLambdas(Expr expression, string name)
    {
        if (expression is Expr.Lambda lambda)
        {
            return FreeVars(lambda, new HashSet<string>(StringComparer.Ordinal)).Contains(name)
                ? CopyLambdaSpans(lambda, lambda with
                {
                    Body = new Expr.Let(name, new Expr.Call(new Expr.Var(UnreadValueIntrinsic), new Expr.IntLit(0)), lambda.Body),
                })
                : expression;
        }

        return SomeLambdaMentions(expression, name, 0)
            ? MapChildExpressions(expression, child => BindUnreadValueInLambdas(child, name))
            : expression;
    }

    private (int Temp, TypeRef Type)? TryLowerUnreadValue(Expr rootExpr)
    {
        if (rootExpr is not Expr.Var { Name: UnreadValueIntrinsic })
        {
            return null;
        }

        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        return (zeroTemp, NewTypeVar());
    }
}
