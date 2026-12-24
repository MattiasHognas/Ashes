using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A builtin whose result views its argument's bytes (`Ashes.Text.uncons` and `unconsText`, whose
/// tail is a view of the text, `Ashes.Byte.subView` and `Ashes.Byte.fromText`, and
/// `Ashes.Internal.Regex.capturesFrom`, whose groups view the subject) cannot release a
/// newly produced argument behind itself, as a builtin that only reads its argument does
/// (`ReleaseConsumedOwnedOperand`): the views would point into freed bytes. Such an argument,
/// written in place (`match Ashes.Text.unconsText(trim(text)) with ...`), is bound by an anonymous
/// `let` around the expression that consumes the builtin's result, exactly as the let-bound form
/// (`let trimmed = trim(text) in match Ashes.Text.unconsText(trimmed) with ...`) binds it, so the
/// let's scope owns it: its result views are materialized before the release, and its tail-call
/// rules decide the release around a back edge.
///
/// The consuming expression is the match whose scrutinee is the builtin call, the `let` whose value
/// is the builtin call (the scope is the let's body), or the call one of whose arguments is the
/// builtin call (the scope is that call, a tail self-call included, which the let-bound tail-call
/// argument rules handle). Anywhere else (a function result, a field) the let binds the argument
/// around the builtin call itself, as `let s = trim(text) in Ashes.Byte.fromText(s)` does.
/// </summary>
public sealed partial class Lowering
{
    private int _viewedBuiltinArgumentCount;

    private static bool ViewedBuiltinArgumentRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_VIEWEDBUILTINARGUMENT") is null;

    // The builtins whose result views an argument's bytes: how many arguments a saturated call has
    // and which of them is viewed. The capture groups view the subject, behind the compiled pattern.
    private static (int Arity, int Viewed)? ViewingBuiltin(BuiltinRegistry.BuiltinValueKind kind)
        => kind switch
        {
            BuiltinRegistry.BuiltinValueKind.TextUncons
                or BuiltinRegistry.BuiltinValueKind.TextUnconsText
                or BuiltinRegistry.BuiltinValueKind.BytesFromText => (1, 0),
            BuiltinRegistry.BuiltinValueKind.BytesSubView => (3, 0),
            BuiltinRegistry.BuiltinValueKind.RegexCaptures when PerceusLifetimePlacement.CapturesViewSubjectEnabled => (3, 1),
            _ => null,
        };

    private static (int Arity, int Viewed)? ViewingIntrinsic(IntrinsicKind kind)
        => kind switch
        {
            IntrinsicKind.TextUncons or IntrinsicKind.TextUnconsText or IntrinsicKind.BytesFromText => (1, 0),
            IntrinsicKind.BytesSubView => (3, 0),
            IntrinsicKind.RegexCaptures when PerceusLifetimePlacement.CapturesViewSubjectEnabled => (3, 1),
            _ => null,
        };

    // Whether an argument may produce a value of its own (not a name or a literal, which have their
    // owners already).
    private static bool MayProduceArgumentValue(Expr argument)
        => argument is not (Expr.Var or Expr.QualifiedVar or Expr.StrLit or Expr.IntLit);

    // The viewed argument of a saturated call to a viewing builtin, when it may produce a value of
    // its own.
    private Expr? ViewedBuiltinArgument(Expr expression)
        => ViewingBuiltinCallArgument(expression) is { } argument && MayProduceArgumentValue(argument)
            ? argument
            : null;

    // A task body under the ownership contract treats a viewed value as a function does: a viewing
    // builtin's new argument is bound by a let of its own, and a scope copies a result that may view
    // a value before releasing the value. A body under the older rules, or with the switch set,
    // binds no such argument and keeps a viewed value for the program's life.
    private bool KeepsViewedBackingsOfTaskBody
        => _inCoroutineBody
            && !(_asyncBodyContract && Environment.GetEnvironmentVariable("GRC_NO_TASKBODYVIEWCOPY") is null);

    private static bool ViewingCallResultRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_VIEWINGCALLRESULT") is null;

    // Whether `expression` is a saturated call to a viewing builtin on the binding `ownerName`: its
    // result is a view of that binding's bytes.
    private bool IsViewingBuiltinCallOf(Expr expression, string ownerName)
        => ViewingCallResultRuleEnabled
            && GeneralRcEnabled
            && ViewingBuiltinCallArgument(expression) is Expr.Var variable
            && string.Equals(variable.Name, ownerName, StringComparison.Ordinal);

    // The viewed argument of a saturated call to a viewing builtin.
    private Expr? ViewingBuiltinCallArgument(Expr expression)
    {
        if (expression is not Expr.Call)
        {
            return null;
        }

        List<Expr> arguments = [];
        Expr root = CollectCallArgs(expression, arguments);
        (int Arity, int Viewed)? viewing = root switch
        {
            Expr.QualifiedVar qualified when Lookup(qualified.Module) is null
                && BuiltinRegistry.TryGetModule(ResolveModuleAlias(qualified.Module), out var module)
                && module.Members.TryGetValue(qualified.Name, out var member)
                && member.IsCallable => ViewingBuiltin(member.Kind),
            Expr.Var variable when Lookup(variable.Name) is Binding.Intrinsic intrinsic => ViewingIntrinsic(intrinsic.Kind),
            _ => null,
        };
        return viewing is { } builtin && arguments.Count == builtin.Arity ? arguments[builtin.Viewed] : null;
    }

    // The builtin call with its viewed argument replaced by the anonymous binding's name.
    private static Expr ReplaceViewedArgument(Expr call, Expr viewed, string name)
    {
        if (call is Expr.Call application)
        {
            Expr arg = ReferenceEquals(application.Arg, viewed)
                ? CopySpan(viewed, new Expr.Var(name))
                : application.Arg;
            return CopySpan(call, new Expr.Call(ReplaceViewedArgument(application.Func, viewed, name), arg));
        }

        return call;
    }

    // `expression` with the viewed argument of the builtin call `builtin` (one of its parts) bound
    // by an anonymous let around the whole expression. An argument in front of the viewed one that
    // may produce a value is bound first, so the arguments are still evaluated in order.
    private Expr BindViewedArgument(Expr expression, Expr builtin, Expr viewed, Func<Expr, Expr> rebuild)
    {
        List<Expr> arguments = [];
        CollectCallArgs(builtin, arguments);
        int viewedIndex = arguments.FindIndex(argument => ReferenceEquals(argument, viewed));
        var bindings = new List<(string Name, Expr Value)>();
        Expr call = builtin;
        foreach (Expr argument in arguments.Take(viewedIndex + 1).Where(MayProduceArgumentValue))
        {
            string name = $"$viewed{_viewedBuiltinArgumentCount++}";
            bindings.Add((name, argument));
            call = ReplaceViewedArgument(call, argument, name);
        }

        Expr result = rebuild(call);
        CopySpan(expression, result);
        for (int index = bindings.Count - 1; index >= 0; index--)
        {
            result = new Expr.Let(bindings[index].Name, bindings[index].Value, result);
            AstSpans.Set(result, AstSpans.GetOrDefault(expression));
        }

        return result;
    }

    // The consuming expression rewritten so a viewing builtin's newly produced argument is bound by
    // an anonymous let of that expression's scope, or null when there is none.
    private Expr? BindViewedBuiltinArgument(Expr expression)
    {
        if (!ViewedBuiltinArgumentRuleEnabled || !GeneralRcEnabled || KeepsViewedBackingsOfTaskBody)
        {
            return null;
        }

        switch (expression)
        {
            case Expr.Match match when ViewedBuiltinArgument(match.Value) is { } viewed:
                return BindViewedArgument(match, match.Value, viewed, scrutinee => match with { Value = scrutinee });
            case Expr.Let let when ViewedBuiltinArgument(let.Value) is { } viewed:
                return BindViewedArgument(let, let.Value, viewed, value => CopyLetSpans(let, let with { Value = value }));
            case Expr.Call call when ViewedBuiltinArgument(call) is null:
                List<Expr> arguments = [];
                CollectCallArgs(call, arguments);
                foreach (Expr argument in arguments)
                {
                    if (ViewedBuiltinArgument(argument) is { } viewed)
                    {
                        return BindViewedArgument(call, argument, viewed, replaced => ReplaceCallArgument(call, argument, replaced));
                    }
                }

                return null;
            case Expr.Call call when ViewedBuiltinArgument(call) is { } viewed:
                return BindViewedArgument(call, call, viewed, static replaced => replaced);
            default:
                return null;
        }
    }

    private static Expr ReplaceCallArgument(Expr call, Expr argument, Expr replacement)
    {
        if (call is Expr.Call application)
        {
            Expr arg = ReferenceEquals(application.Arg, argument) ? replacement : application.Arg;
            return CopySpan(call, new Expr.Call(ReplaceCallArgument(application.Func, argument, replacement), arg));
        }

        return call;
    }
}
