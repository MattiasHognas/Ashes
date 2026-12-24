using System.Collections.Immutable;
using Ashes.Frontend;

namespace Ashes.Semantics;

// A member of a recursive group calling one lowered after it, which returns a function holding a
// resource:
//
//     let recursive go n = ... let f = hold(File.open(path)) in f(1) + go(n - 1)
//     and hold r = match r with | Ok(file) -> given (x) -> read(file) + x | Error(_e) -> ...
//
// The returned closure is a counted one, since it releases the resource's keeper. A caller lowered
// behind `hold` knows that and owns what the call returns; this one knew neither that the result is a
// function nor that it could ask for it, so the closure, its environment, the keeper and the open
// resource were left behind on every call. The body of such a member shows that it returns a closure
// no one else holds and that it takes the resource out of a value, so the member has a function result
// type before any member is lowered, and a full call of it lowered before it asks for the closure as
// a call of a function the caller cannot name does (GRC_NO_CALLBEFOREHOLDERFUNCTION).
public sealed partial class Lowering
{
    private static bool CallBeforeHolderFunctionEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CALLBEFOREHOLDERFUNCTION") is null;

    // The matches whose arms hold a binder in a function literal, with the scrutinee's type.
    private readonly List<(string Key, TypeRef ValueType)> _pendingHolderMatches = [];

    // Those of them the discovery pass found to take a resource out of the scrutinee.
    private readonly HashSet<string> _resourceHolderMatches = new(StringComparer.Ordinal);

    // The group members not lowered yet that return such a function, by label, with their arity.
    private readonly Dictionary<string, int> _awaitedHolderMembers = new(StringComparer.Ordinal);

    private static string HolderMatchKey(Expr.Match match)
    {
        TextSpan span = GetSpan(match.Value);
        return $"{span.Start}:{span.End}";
    }

    private void CopyResourceHolderMatches(Lowering discovery)
    {
        foreach ((string key, TypeRef valueType) in discovery._pendingHolderMatches)
        {
            if (discovery.TypeHoldsResource(valueType, 0))
            {
                _resourceHolderMatches.Add(key);
            }
        }
    }

    // Called with the group's types and labels made and no member lowered.
    private void AwaitHolderMembers(
        IReadOnlyList<(string Name, Expr Value)> bindings,
        TypeRef[] memberTypes,
        string[] labels,
        IReadOnlyList<bool> usesTraitDictionary)
    {
        if (_resourceHolderMatches.Count == 0 || !CallBeforeHolderFunctionEnabled || !ResourceKeeperEnabled)
        {
            return;
        }

        ImmutableDictionary<string, bool> locals = WithUnprovenNames(
            ImmutableDictionary.Create<string, bool>(StringComparer.Ordinal),
            bindings.Select(binding => binding.Name));
        for (int index = 0; index < bindings.Count; index++)
        {
            List<string> parameters = [];
            Expr body = bindings[index].Value;
            while (body is Expr.Lambda stage)
            {
                parameters.Add(stage.ParamName);
                body = stage.Body;
            }

            if (parameters.Count > 0
                && !usesTraitDictionary[index]
                && TakesResourceIntoFunction(body)
                && IsFreshClosureExpr(body, WithUnprovenNames(locals, parameters)))
            {
                _awaitedHolderMembers[labels[index]] = parameters.Count;
                UnifyWithFunctionResult(memberTypes[index], parameters.Count);
            }
        }
    }

    private bool TakesResourceIntoFunction(Expr expression)
        => (expression is Expr.Match match && _resourceHolderMatches.Contains(HolderMatchKey(match)))
            || (expression is not Expr.Lambda && ChildrenOrGroupMembers(expression).Exists(TakesResourceIntoFunction));

    // The type's result behind the given number of parameters is a function.
    private void UnifyWithFunctionResult(TypeRef type, int parameterCount)
    {
        for (int stage = 0; stage <= parameterCount; stage++)
        {
            if (Prune(type) is not TypeRef.TFun)
            {
                Unify(type, new TypeRef.TFun(NewTypeVar(), NewTypeVar()) { Row = NewTypeVar() });
            }

            if (Prune(type) is not TypeRef.TFun function)
            {
                return;
            }

            type = function.Ret;
        }
    }

    private int[]? AwaitedHolderMemberParts(Expr rootExpr, int argumentCount, TypeRef resultType)
        => _awaitedHolderMembers.Count > 0
            && UnknownCalleeClosureResultRequestEnabled
            && TupleResultPartsSignalEnabled
            && RequestsWholeClosureResult(resultType)
            && TryResolveKnownFunctionLabel(rootExpr, out string label)
            && _awaitedHolderMembers.TryGetValue(label, out int arity)
            && arity == argumentCount
                ? UnknownCalleeClosureResultParts
                : null;
}
