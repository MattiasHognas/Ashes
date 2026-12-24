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

        // The parameter's type is often settled only by the arms, which are lowered later. Judged by the
        // open type, an arm answering the other part (`| Error(m) -> m`) might have answered the
        // resource (GRC_NO_SETTLEDREADINGMATCHTYPE).
        if (Environment.GetEnvironmentVariable("GRC_NO_SETTLEDREADINGMATCHTYPE") is null
            && _unownedResourceMatchTypes.TryGetValue(key, out TypeRef? settled))
        {
            valueType = settled;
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

        bool reads = AnalyzedFunction(summary) is { } function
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

    // A resource itself, handed over as the call that makes it (`line(get(path))`,
    // `Ashes.IO.File.readLine(get(path))`), to a function or an operation that only reads it: nothing
    // closed it (GRC_NO_RESOURCEMADEINARGUMENT).
    private bool ReadsResourceMadeInArgument(Expr rootExpr, int argumentIndex, int argumentCount)
    {
        if (!ResourceReadingParameterEnabled || Environment.GetEnvironmentVariable("GRC_NO_RESOURCEMADEINARGUMENT") is not null)
        {
            return false;
        }

        if (rootExpr is Expr.QualifiedVar operation)
        {
            return argumentIndex == 0 && BorrowReadResourceOps.Contains($"{ResolveModuleAlias(operation.Module)}.{operation.Name}");
        }

        // A function applied to too few arguments keeps the resource.
        if (rootExpr is not Expr.Var callee
            || !CalleeParamBorrowsOnly(rootExpr, argumentIndex)
            || argumentCount < GetOwnershipSummaryForCallRoot(rootExpr)!.Parameters.Count
            || Lookup(callee.Name)?.Type is not { } type)
        {
            return false;
        }

        for (int index = 0; index < argumentIndex && Prune(type) is TypeRef.TFun stage; index++)
        {
            type = stage.Ret;
        }

        return Prune(type) is TypeRef.TFun function && GetResourceTypeName(Prune(function.Arg)) is not null;
    }

    // `use(open(path))` as `let argument = open(path) in use(argument)` when `use` only reads. The last
    // argument or the first one is bound: nothing of the call runs before the first.
    private Expr.Let? ResourceArgumentLet(Expr.Call call)
    {
        if (_collectInferredTraitElaboration)
        {
            return null;
        }

        var arguments = new List<Expr>();
        Expr rootExpr = CollectCallArgs(call, arguments);
        int last = arguments.Count - 1;
        int bindIndex = -1;
        if (IsMadeInArgument(arguments[last]) && CalleeOnlyReadsResourcesInside(rootExpr, last))
        {
            bindIndex = last;
        }
        else if (arguments[0] is Expr.Call first && ReadsResourceMadeInArgument(rootExpr, 0, arguments.Count) && AnswersOwnResource(first))
        {
            bindIndex = 0;
        }
        else if (arguments[last] is Expr.Call lastCall && ReadsResourceMadeInArgument(rootExpr, last, arguments.Count) && AnswersOwnResource(lastCall))
        {
            bindIndex = last;
        }

        if (bindIndex < 0)
        {
            return null;
        }

        string name = $"__resource_argument_{_resourceArgumentLetCount++}";
        Expr.Var argument = new(name);
        AstSpans.Set(argument, AstSpans.GetOrDefault(arguments[bindIndex]));
        Expr.Let bound = new(name, arguments[bindIndex], WithArgument(call, last - bindIndex, argument));
        AstSpans.Set(bound, AstSpans.GetOrDefault(call));
        return bound;
    }

    // Whether the call answers a resource that is nobody else's: a built-in operation, or a function
    // that reaches no resource from outside it (`let pick c = if c then f else g` answers one that `f`
    // or `g` closes). A function the compiler cannot name may have captured one.
    private bool AnswersOwnResource(Expr.Call call)
        => ReachesNoOuterResource(CollectCallArgs(call, []), new HashSet<string>(StringComparer.Ordinal));

    private bool ReachesNoOuterResource(Expr callee, HashSet<string> visited)
    {
        if (callee is not Expr.Var named)
        {
            return callee is Expr.QualifiedVar;
        }

        if (!visited.Add(named.Name))
        {
            return true;
        }

        return GetOwnershipSummaryForCallRoot(callee) is { } summary
            && AnalyzedFunction(summary) is { } function
            && FreeVars(function.Body, [.. function.Params]).All(name => Lookup(name)?.Type is not { } type
                || (!TypeHoldsResource(type, 0)
                    && (Prune(type) is not TypeRef.TFun reached
                        || !TypeHoldsResource(FinalResultType(reached), 0)
                        || ReachesNoOuterResource(new Expr.Var(name), visited))));
    }

    private TypeRef FinalResultType(TypeRef.TFun function)
    {
        TypeRef result = Prune(function.Ret);
        while (result is TypeRef.TFun stage)
        {
            result = Prune(stage.Ret);
        }

        return result;
    }

    // A call, or a tuple, a list cell or a record written as the argument.
    private static bool IsMadeInArgument(Expr argument)
        => argument is Expr.Call
            || (argument is Expr.TupleLit or Expr.Cons or Expr.RecordLit
                && Environment.GetEnvironmentVariable("GRC_NO_RESOURCEMADEINARGUMENT") is null);

    // The call with the argument the given number of applications inside it replaced.
    private static Expr.Call WithArgument(Expr.Call call, int applicationsInside, Expr argument)
    {
        Expr.Call replaced = applicationsInside == 0
            ? call with { Arg = argument }
            : call with { Func = WithArgument((Expr.Call)call.Func, applicationsInside - 1, argument) };
        AstSpans.Set(replaced, AstSpans.GetOrDefault(call));
        return replaced;
    }
}
