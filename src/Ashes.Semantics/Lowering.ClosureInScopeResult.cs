using Ashes.Frontend;

namespace Ashes.Semantics;

// A closure over a resource closes it when the scope binding the closure ends
// (`let f = openReader(path) in f(4)`). When the scope's result may hold the closure
// (`let f = openReader(path) in Some(f)`), that closed the resource under the value returned, whose
// reads then failed or, once the descriptor was handed out again, reached another file. The scope
// leaves such a closure alone, and its resource stays open
// (GRC_NO_SCOPERESULTCLOSURECLEANUP).
public sealed partial class Lowering
{
    private static bool ScopeResultClosureRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_SCOPERESULTCLOSURECLEANUP") is null;

    // Remembers the expression the binding is in scope of.
    private void NoteClosureScopeBody(string name, Expr body)
    {
        if (_ownershipScopes.Peek().TryGetValue(name, out OwnershipInfo? info) && IsFunctionOwnership(info))
        {
            info.ScopeBody = body;
        }
    }

    // The same for a closure a match arm binds, which is also left alone when the matched value has a
    // name of its own: that value still holds the closure, and may be matched again.
    private void NoteClosureArmBody(string name, Expr matchValue, Expr body)
    {
        NoteClosureScopeBody(name, body);
        if (_ownershipScopes.Peek().TryGetValue(name, out OwnershipInfo? info) && IsFunctionOwnership(info))
        {
            info.HeldByNamedValue = ReadsNamedValue(matchValue);
        }
    }

    private bool ReadsNamedValue(Expr matchValue)
    {
        switch (matchValue)
        {
            case Expr.Var variable:
                return !_constructorSymbols.ContainsKey(variable.Name);
            case Expr.QualifiedVar:
                return true;
            case Expr.TupleLit or Expr.ListLit or Expr.Cons:
                return EnumerateChildren(matchValue).Any(ReadsNamedValue);
            case Expr.Call call:
                List<Expr> arguments = [];
                return CollectCallArgs(call, arguments) is Expr.Var root
                    && _constructorSymbols.ContainsKey(root.Name)
                    && arguments.Exists(ReadsNamedValue);
            default:
                return false;
        }
    }

    private bool ScopeResultMayHoldClosure(string name, OwnershipInfo info, TypeRef? resultType)
        => ScopeResultClosureRuleEnabled
            && info is { ScopeBody: { } body, Type: { } type, RuntimeManaged: false, PerceusPatternOwner: false }
            && (info.HeldByNamedValue
                || ((resultType is null || !ResultCopyHoldsNoClosure(resultType, [])) && ClosureMayLeaveScope(body, name, type)));

    // Whether the body uses the closure for anything but applying it to a result that holds no
    // closure: read as a value, captured, or applied to too few arguments to be done with it.
    private bool ClosureMayLeaveScope(Expr expression, string name, TypeRef type)
    {
        if (!ExprMentionsName(expression, name, 0))
        {
            return false;
        }

        switch (expression)
        {
            case Expr.Call call:
                List<Expr> arguments = [];
                Expr root = CollectCallArgs(call, arguments);
                bool rootLeaves = IsVariableNamed(root, name)
                    ? !ResultCopyHoldsNoClosure(AppliedResultType(type, arguments.Count), [])
                    : ClosureMayLeaveScope(root, name, type);
                return rootLeaves || arguments.Exists(argument => ClosureMayLeaveScope(argument, name, type));
            case Expr.Let let:
                return ClosureMayLeaveScope(let.Value, name, type)
                    || (!string.Equals(let.Name, name, StringComparison.Ordinal) && ClosureMayLeaveScope(let.Body, name, type));
            case Expr.If conditional:
                return ClosureMayLeaveScope(conditional.Cond, name, type)
                    || ClosureMayLeaveScope(conditional.Then, name, type)
                    || ClosureMayLeaveScope(conditional.Else, name, type);
            case Expr.Match match:
                return ClosureMayLeaveScope(match.Value, name, type)
                    || match.Cases.Any(matchCase => !PatternBinds(matchCase.Pattern, name)
                        && ((matchCase.Guard is { } guard && ClosureMayLeaveScope(guard, name, type))
                            || ClosureMayLeaveScope(matchCase.Body, name, type)));
            case Expr.Add or Expr.Subtract or Expr.Multiply or Expr.Divide or Expr.Modulo
                or Expr.GreaterThan or Expr.LessThan or Expr.GreaterOrEqual or Expr.LessOrEqual
                or Expr.Equal or Expr.NotEqual or Expr.LogicalAnd or Expr.LogicalOr or Expr.LogicalNot
                or Expr.TupleLit or Expr.ListLit or Expr.Cons:
                return EnumerateChildren(expression).Any(child => ClosureMayLeaveScope(child, name, type));
            default:
                return true;
        }
    }

    private TypeRef AppliedResultType(TypeRef type, int argumentCount)
    {
        TypeRef result = Prune(type);
        for (int index = 0; index < argumentCount && result is TypeRef.TFun function; index++)
        {
            result = Prune(function.Ret);
        }

        return result;
    }
}
