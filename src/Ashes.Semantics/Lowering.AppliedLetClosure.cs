using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A lambda under a `let`, applied where it is written (`(let s = f(x) in given (u) -> s)(y)`), is
    // lowered as the `let` around the application (`let s = f(x) in (given (u) -> s)(y)`). The value
    // is evaluated first either way. As the callee of the call the lambda left its `let`, so it was
    // made on the reference-counted heap with a reference to the bound value, and nothing released it
    // behind the call; inside the `let` it is a lambda applied in place, whose closure is on the
    // stack, and the `let` releases its value at its end (GRC_NO_APPLIEDLETCLOSURE). A `let` whose
    // name an argument reads of the scope around it is given a name of its own.
    private static bool AppliedLetClosureRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_APPLIEDLETCLOSURE") is null;

    private (int, TypeRef)? TryLowerAppliedLetClosure(
        Expr.Call call,
        Expr rootExpr,
        List<Expr> collectedArgs,
        LoweredValueRequest request)
    {
        bool applies = AppliedLetClosureRuleEnabled
            && (rootExpr is Expr.Let binding ? EndsInOwnLambda(binding) : ReturnsItsNextStage(rootExpr, collectedArgs));
        return applies
            ? LowerExpr(ApplyInsideLets(rootExpr, call, collectedArgs, 0), request).AsPair()
            : null;
    }

    // The source's names of the `let`s given another one: a hover shows the name that is written.
    private readonly Dictionary<string, string> _sourceNamesOfRenamedLets = new(StringComparer.Ordinal);

    // The name as the source writes it, for a variable or for a field read of one (`r.name`).
    private string? SourceNameOfRenamedLet(string? name)
    {
        if (name is null || _sourceNamesOfRenamedLets.Count == 0)
        {
            return name;
        }

        int dot = name.IndexOf('.', StringComparison.Ordinal);
        string variable = dot < 0 ? name : name[..dot];
        return _sourceNamesOfRenamedLets.TryGetValue(variable, out string? written) ? written + name[variable.Length..] : name;
    }

    // `(given (u) -> given (v) -> s + u + v)(x)(y)`: the first application answers a closure that owns
    // what it captured. A call through a name releases such a stage behind the result, so the lambda is
    // named by a `let` around the application.
    private static bool ReturnsItsNextStage(Expr callee, List<Expr> arguments)
        => callee is Expr.Lambda { Body: Expr.Lambda } && arguments.Count > 1;

    private const string AppliedLambdaPrefix = "__applied_lambda_";

    private static bool NamesAppliedLambda(Expr.Let binding)
        => binding.Name.StartsWith(AppliedLambdaPrefix, StringComparison.Ordinal);

    // The name is read once, by the application, and the source has no binding: the lambda's type is
    // the application's own, not one for every use, and its arguments fix what the body leaves open
    // (`(given (left) -> given (right) -> left >= right)("b")("a")`). So nothing is generalized, and
    // the requirements are the enclosing binding's.
    private TypeScheme AppliedLambdaScheme(TypeRef type, IReadOnlyList<TraitConstraint> requirements)
    {
        RequireTraitConstraints(requirements);
        return new TypeScheme([], Prune(type));
    }

    // `let g = given (u) -> s in g` names the lambda first; the call then goes through the name.
    private static bool EndsInOwnLambda(Expr.Let outermost)
    {
        var lambdaByName = new Dictionary<string, bool>(StringComparer.Ordinal);
        Expr body = outermost;
        while (body is Expr.Let { IsAwaitBinding: false } binding)
        {
            lambdaByName[binding.Name] = binding.Value is Expr.Lambda;
            body = binding.Body;
        }

        return body is Expr.Lambda || (body is Expr.Var named && lambdaByName.GetValueOrDefault(named.Name));
    }

    private Expr ApplyInsideLets(Expr callee, Expr.Call call, List<Expr> arguments, int depth)
    {
        TextSpan span = GetSpan(call);
        if (callee is Expr.Let binding)
        {
            string name = binding.Name;
            Expr body = binding.Body;
            if (arguments.Exists(argument => ExprMentionsName(argument, binding.Name, 0)))
            {
                name = $"__applied_{binding.Name}_{span.Start}_{depth}";
                body = RenameVariable(body, binding.Name, name);
                _sourceNamesOfRenamedLets[name] = binding.Name;
            }

            return CopyLetSpans(binding, binding with { Name = name, Body = ApplyInsideLets(body, call, arguments, depth + 1) });
        }

        if (!ReturnsItsNextStage(callee, arguments))
        {
            return ApplyAsWritten(callee, call);
        }

        Expr stage = new Expr.Var($"{AppliedLambdaPrefix}{span.Start}");
        AstSpans.Set(stage, GetSpan(callee));
        Expr named = new Expr.Let(((Expr.Var)stage).Name, callee, ApplyAsWritten(stage, call));
        AstSpans.Set(named, span);
        return named;
    }

    // The call with another callee, each application where the source has it.
    private static Expr.Call ApplyAsWritten(Expr callee, Expr.Call call)
    {
        Expr.Call applied = call with { Func = call.Func is Expr.Call inner ? ApplyAsWritten(callee, inner) : callee };
        AstSpans.Set(applied, AstSpans.GetOrDefault(call));
        return applied;
    }

    // The expression with every read of one variable naming another instead, which no binding of the
    // expression may have as its name. A part without such a read stays the same node.
    private static Expr RenameVariable(Expr expression, string from, string to)
    {
        if (!ExprMentionsName(expression, from, 0))
        {
            return expression;
        }

        Expr Rename(Expr part) => RenameVariable(part, from, to);
        Expr renamed;
        switch (expression)
        {
            case Expr.Var:
                renamed = IsVariableNamed(expression, from) ? new Expr.Var(to) : expression;
                break;
            case Expr.QualifiedVar field:
                renamed = string.Equals(field.Module, from, StringComparison.Ordinal) ? new Expr.QualifiedVar(to, field.Name) : expression;
                break;
            case Expr.Lambda lambda when string.Equals(lambda.ParamName, from, StringComparison.Ordinal):
            case Expr.LetRecursive recursive when string.Equals(recursive.Name, from, StringComparison.Ordinal):
            case RecursiveGroupExpr shadowing when shadowing.Bindings.Any(member => string.Equals(member.Name, from, StringComparison.Ordinal)):
                return expression;
            case Expr.Let let when string.Equals(let.Name, from, StringComparison.Ordinal):
                return CopyLetSpans(let, let with { Value = Rename(let.Value) });
            case Expr.LetResult let when string.Equals(let.Name, from, StringComparison.Ordinal):
                return CopyLetResultSpans(let, let with { Value = Rename(let.Value) });
            case RecursiveGroupExpr group:
                renamed = group with
                {
                    Bindings = [.. group.Bindings.Select(member => (member.Name, Rename(member.Value)))],
                    Body = Rename(group.Body),
                };
                break;
            case Expr.Match match:
                renamed = new Expr.Match(
                    Rename(match.Value),
                    [.. match.Cases.Select(arm => PatternBinderNames(arm.Pattern).Contains(from)
                        ? arm
                        : new MatchCase(arm.Pattern, Rename(arm.Body), arm.Guard is null ? null : Rename(arm.Guard)))],
                    match.Pos);
                break;
            case Expr.Handle handle:
                renamed = new Expr.Handle(
                    Rename(handle.Body),
                    [.. handle.Arms.Select(arm => string.Equals(from, "resume", StringComparison.Ordinal)
                            || arm.Parameters.Any(parameter => PatternBinderNames(parameter).Contains(from))
                        ? arm
                        : arm with { Body = Rename(arm.Body) })]);
                break;
            default:
                return MapChildExpressions(expression, Rename);
        }

        AstSpans.Set(renamed, AstSpans.GetOrDefault(expression));
        return renamed;
    }
}
