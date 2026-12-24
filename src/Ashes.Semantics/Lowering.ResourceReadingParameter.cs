using Ashes.Frontend;

namespace Ashes.Semantics;

// A function that only reads the resources inside its last parameter
// (`let use r = match r with | Ok(fh) -> read(fh) | Error(_e) -> 0`) borrows the value it is called
// with: the caller keeps the owner and closes the resource. Before, the call moved the value, the
// callee's arm had no owner for what it took out, and the file stayed open.
//
// The proof has two halves. The pass that discovers types records, for every match over a name the
// function has no owner for, the scrutinee's type as it settles there; the emitting pass keeps the
// ones whose type holds a resource. When the emitting pass lowers such a match it tests it with the
// scopes of that place: its arms only read what they take out, and no function of an arm captures
// any of it. A parameter reads only when every mention of it in the function's body is the
// scrutinee of such a match, outside any function literal, and the body awaits nothing.
//
// A named argument is then passed as a borrow and its binding is not marked moved. An argument
// written as a call (`use(Ashes.IO.File.open(path))`) is bound first, as if
// `let argument = Ashes.IO.File.open(path) in use(argument)` had been written, so it has an owner
// that closes it behind the call (GRC_NO_RESOURCEREADINGPARAMETER).
public sealed partial class Lowering
{
    private static bool ResourceReadingParameterEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_RESOURCEREADINGPARAMETER") is null;

    // The matches over unowned names the discovery pass lowered, with the scrutinee's type there.
    private readonly List<(string Key, TypeRef ValueType)> _unownedMatchValueTypes = [];

    // Those of them whose scrutinee holds a resource, as the discovery pass settled the type.
    private readonly HashSet<string> _resourceMatchSitesOfUnownedValues = new(StringComparer.Ordinal);

    // Those of them the emitting pass has lowered and found to only read.
    private readonly HashSet<string> _resourceReadingMatchSites = new(StringComparer.Ordinal);

    // The parameters proven to read; a function not lowered yet is asked again.
    private readonly HashSet<(FunctionOwnershipSummary Summary, int Parameter)> _resourceReadingParameters = [];

    private Dictionary<FunctionOwnershipSummary, FuncKey>? _functionKeysBySummary;

    private int _resourceArgumentLetCount;

    private static string? ReadingMatchSiteKey(Expr.Match match)
    {
        TextSpan span = GetSpan(match.Value);
        return span.Length == 0 || match.Value is not Expr.Var scrutinee ? null : $"{span.Start}:{span.End}:{scrutinee.Name}";
    }

    // Called for a match over a name this function has no owner for.
    private void NoteReadingMatchOfUnownedValue(Expr.Match match, TypeRef valueType)
    {
        if (match.Value is not Expr.Var scrutinee || ReadingMatchSiteKey(match) is not { } key)
        {
            return;
        }

        if (_collectInferredTraitElaboration)
        {
            _unownedMatchValueTypes.Add((key, valueType));
            return;
        }

        if (!_resourceMatchSitesOfUnownedValues.Contains(key))
        {
            return;
        }

        bool saved = _borrowReadThroughProvenCallees;
        _borrowReadThroughProvenCallees = true;
        try
        {
            if (match.Cases.All(matchCase => ArmOnlyReadsItsResources(matchCase, scrutinee.Name, valueType) == true))
            {
                _resourceReadingMatchSites.Add(key);
            }
        }
        finally
        {
            _borrowReadThroughProvenCallees = saved;
        }
    }

    private void CopyResourceReadingMatchSites(Lowering discovery)
    {
        foreach ((string key, TypeRef valueType) in discovery._unownedMatchValueTypes)
        {
            if (discovery.TypeHoldsResource(valueType, 0))
            {
                _resourceMatchSitesOfUnownedValues.Add(key);
                CopyUnownedResourceMatchType(key, discovery.PruneConstraintType(valueType));
            }
        }
    }

    // True when the callee's parameter at the index is its last and only reads the resources inside it.
    private bool CalleeOnlyReadsResourcesInside(Expr rootExpr, int argumentIndex)
    {
        if (!ResourceReadingParameterEnabled
            || _collectInferredTraitElaboration
            || _resourceReadingMatchSites.Count == 0
            || rootExpr is not Expr.Var
            || GetOwnershipSummaryForCallRoot(rootExpr) is not { } summary
            || argumentIndex != summary.Parameters.Count - 1)
        {
            return false;
        }

        if (_resourceReadingParameters.Contains((summary, argumentIndex)))
        {
            return true;
        }

        _functionKeysBySummary ??= _ownershipSummaries.ToDictionary(
            entry => entry.Value, entry => entry.Key, ReferenceEqualityComparer.Instance as IEqualityComparer<FunctionOwnershipSummary>);
        bool reads = _functionKeysBySummary.TryGetValue(summary, out FuncKey key)
            && _maFuncs.TryGetValue(key, out (List<string> Params, Expr Body) function)
            && function.Params.Count == summary.Parameters.Count
            && !ExprContainsAwait(function.Body)
            && CountNameOccurrences(function.Body, function.Params[argumentIndex]) is > 0 and int mentions
            && CountReadingMatchesOf(function.Body, function.Params[argumentIndex], 0) == mentions;
        if (reads)
        {
            _resourceReadingParameters.Add((summary, argumentIndex));
        }

        return reads;
    }

    // The proven matches over the name in the expression, outside any function literal.
    private int CountReadingMatchesOf(Expr expression, string name, int depth)
    {
        if (depth > 256 || expression is Expr.Lambda)
        {
            return 0;
        }

        int count = expression is Expr.Match { Value: Expr.Var scrutinee } match
            && string.Equals(scrutinee.Name, name, StringComparison.Ordinal)
            && ReadingMatchSiteKey(match) is { } key
            && _resourceReadingMatchSites.Contains(key)
                ? 1
                : 0;
        _ = MapChildExpressions(expression, child =>
        {
            count += CountReadingMatchesOf(child, name, depth + 1);
            return child;
        });
        return count;
    }

    // `use(open(path))` as `let argument = open(path) in use(argument)` when `use` only reads.
    private Expr.Let? ResourceArgumentLet(Expr.Call call)
    {
        if (call.Arg is not Expr.Call || _resourceReadingMatchSites.Count == 0)
        {
            return null;
        }

        var arguments = new List<Expr>();
        Expr rootExpr = CollectCallArgs(call, arguments);
        if (!CalleeOnlyReadsResourcesInside(rootExpr, arguments.Count - 1))
        {
            return null;
        }

        string name = $"__resource_argument_{_resourceArgumentLetCount++}";
        Expr.Var argument = new(name);
        AstSpans.Set(argument, AstSpans.GetOrDefault(call.Arg));
        Expr.Call applied = call with { Arg = argument };
        AstSpans.Set(applied, AstSpans.GetOrDefault(call));
        Expr.Let bound = new(name, call.Arg, applied);
        AstSpans.Set(bound, AstSpans.GetOrDefault(call));
        return bound;
    }
}
