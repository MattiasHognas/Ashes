using Ashes.Frontend;

namespace Ashes.Semantics;

// A function whose arm takes a resource out of its parameter and puts it into the closure it returns:
//
//     let hold r =
//         match r with
//             | Ok(file) -> given (n) -> read(file)(n)
//             | Error(_e) -> given (n) -> 0
//     hold(Ashes.IO.File.open(path))
//
// The closure is the resource's holder from then on, so the arm owns the resource and binds a keeper
// for it, but only where the function gets each value for good: called a second time with the same
// value, two keepers would each close the one resource, the first under the second closure. So the
// function's every use must be a complete call, its last parameter named once, as the scrutinee, and
// each call's argument a value just opened there, or a `let` of one named nowhere else. Over any other
// parameter no arm owns what it takes out, whatever its functions capture, and the resource stays open.
//
// The parameter's type is usually settled only behind the arm; the pass that discovers types records
// it, and the emitting pass gives it to the scrutinee of a proven match before the arms are lowered
// (GRC_NO_HANDEDOVERRESOURCEVALUE).
public sealed partial class Lowering
{
    private static bool HandedOverResourceValueEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_HANDEDOVERRESOURCEVALUE") is null;

    // The matches over a parameter, by site: whether each call hands the value over for good.
    private Dictionary<string, bool>? _parameterMatchSites;

    // The scrutinee types of the unowned matches over a resource, as the discovery pass settled them.
    private readonly Dictionary<string, TypeRef> _unownedResourceMatchTypes = new(StringComparer.Ordinal);

    private void CopyUnownedResourceMatchType(string key, TypeRef settledType)
        => _unownedResourceMatchTypes.TryAdd(key, settledType);

    private void SettleHandedOverScrutineeType(Expr.Match match, TypeRef valueType)
    {
        if (HandedOverResourceValueEnabled
            && !_collectInferredTraitElaboration
            && !_inCoroutineBody
            && !TypeHoldsResource(valueType, 0)
            && ReadingMatchSiteKey(match) is { } key
            && _unownedResourceMatchTypes.TryGetValue(key, out TypeRef? settled)
            && ParameterMatchSites().GetValueOrDefault(key)
            && TranslateProvenType(OpenSettledVariables(settled, [])) is { } translated)
        {
            Unify(valueType, translated);
        }
    }

    // The type with this pass's own variables where the discovery pass left some open.
    private TypeRef OpenSettledVariables(TypeRef type, Dictionary<int, TypeRef> opened)
    {
        switch (type)
        {
            case TypeRef.TVar variable:
                if (!opened.TryGetValue(variable.Id, out TypeRef? own))
                {
                    own = NewTypeVar();
                    opened[variable.Id] = own;
                }

                return own;
            case TypeRef.TList list:
                return new TypeRef.TList(OpenSettledVariables(list.Element, opened));
            case TypeRef.TTuple tuple:
                return new TypeRef.TTuple([.. tuple.Elements.Select(element => OpenSettledVariables(element, opened))]);
            case TypeRef.TNamedType named:
                return new TypeRef.TNamedType(named.Symbol, [.. named.TypeArgs.Select(argument => OpenSettledVariables(argument, opened))]);
            default:
                return type;
        }
    }

    // Whether a function an arm of the match builds may become the holder of what the arm takes out.
    private bool ArmFunctionsMayHoldResources(Expr matchValue)
        => !HandedOverResourceValueEnabled
            || matchValue is not Expr.Var scrutinee
            || LookupOwnedValue(scrutinee.Name) is not null
            || ScrutineeSiteKey(scrutinee) is not { } key
            || !ParameterMatchSites().TryGetValue(key, out bool handedOver)
            || handedOver;

    private Dictionary<string, bool> ParameterMatchSites()
    {
        if (_parameterMatchSites is null)
        {
            _parameterMatchSites = new Dictionary<string, bool>(StringComparer.Ordinal);
            if (_maBody is { } body)
            {
                CollectParameterMatchSites(body, []);
                foreach ((FuncKey function, (List<string> parameters, Expr functionBody)) in _maFuncs)
                {
                    if (parameters.Count > 0
                        && FindOnlyUseAsScrutinee(functionBody, parameters[^1]) is { } site
                        && _parameterMatchSites.ContainsKey(site)
                        && EveryCallHandsLastArgumentOver(function, parameters.Count))
                    {
                        _parameterMatchSites[site] = !_sharedParameterMatchSites.Contains(site);
                    }
                }
            }
        }

        return _parameterMatchSites;
    }

    // Sites two matches of the program share (the spans of two modules can coincide): proven for neither.
    private readonly HashSet<string> _sharedParameterMatchSites = new(StringComparer.Ordinal);

    private void CollectParameterMatchSites(Expr expression, HashSet<string> parameters)
    {
        if (expression is Expr.Lambda lambda)
        {
            parameters = [.. parameters, lambda.ParamName];
        }
        else if (expression is Expr.Match { Value: Expr.Var scrutinee }
            && parameters.Contains(scrutinee.Name)
            && ScrutineeSiteKey(scrutinee) is { } key
            && !_parameterMatchSites!.TryAdd(key, false))
        {
            _sharedParameterMatchSites.Add(key);
        }

        foreach (Expr child in ChildrenOrGroupMembers(expression))
        {
            CollectParameterMatchSites(child, parameters);
        }
    }

    // The mapper reaches every child of every source form, but not the members of a recursive group.
    private static List<Expr> ChildrenOrGroupMembers(Expr expression)
    {
        if (expression is RecursiveGroupExpr group)
        {
            return [.. group.Bindings.Select(binding => binding.Value), group.Body];
        }

        List<Expr> children = [];
        _ = MapChildExpressions(expression, child =>
        {
            children.Add(child);
            return child;
        });
        return children;
    }

    private static string? ScrutineeSiteKey(Expr.Var scrutinee)
    {
        TextSpan span = GetSpan(scrutinee);
        return span.Length == 0 ? null : $"{span.Start}:{span.End}:{scrutinee.Name}";
    }

    // The match over the name outside any function literal, when that is the name's only mention.
    private static string? FindOnlyUseAsScrutinee(Expr body, string name)
    {
        return CountNameOccurrences(body, name) == 1 ? Find(body) : null;

        string? Find(Expr expression)
        {
            if (expression is Expr.Lambda)
            {
                return null;
            }

            if (expression is Expr.Match { Value: Expr.Var scrutinee } && string.Equals(scrutinee.Name, name, StringComparison.Ordinal))
            {
                return ScrutineeSiteKey(scrutinee);
            }

            return ChildrenOrGroupMembers(expression).Select(Find).FirstOrDefault(found => found is not null);
        }
    }

    private bool EveryCallHandsLastArgumentOver(FuncKey function, int parameterCount)
        => !_maEscaped.Contains(function)
            && _maCallCensusCauses.GetValueOrDefault(function) == FunctionCallCensusCause.None
            && _maCallSites.TryGetValue(function, out List<MoveCallSite>? sites)
            && sites.TrueForAll(site => site.Args.Count == parameterCount && IsHandedOverResourceValue(site.Args[^1], site.Enclosing));

    // A value just opened, or a `let` of one in the enclosing function named nowhere else.
    private bool IsHandedOverResourceValue(Expr argument, FuncKey? enclosing)
    {
        if (argument is not Expr.Var variable)
        {
            return IsNewResourceValue(argument);
        }

        Expr? enclosingBody = enclosing is { } key ? _maFuncs.GetValueOrDefault(key).Body : _maBody;
        return enclosingBody is not null
            && TryFindLocalLet(variable.Name, enclosingBody) is ({ } value, { } scope)
            && IsNewResourceValue(value)
            && MaxPathOccurrences(variable.Name, scope) <= 1
            && NodeOccurrences(variable, scope, underBinders: false) == 1;
    }

    // A call of a built-in that opens a resource, or a tuple, a list or a constructor written there
    // around such calls and literals.
    private bool IsNewResourceValue(Expr expression)
    {
        switch (expression)
        {
            case Expr.IntLit or Expr.StrLit or Expr.BoolLit or Expr.RuneLit or Expr.FloatLit:
                return true;
            case Expr.TupleLit tuple:
                return tuple.Elements.All(IsNewResourceValue);
            case Expr.ListLit list:
                return list.Elements.All(IsNewResourceValue);
            case Expr.Call call:
                List<Expr> arguments = [];
                return CollectCallArgs(call, arguments) switch
                {
                    Expr.QualifiedVar member => IsResourceOpeningBuiltin(member),
                    Expr.Var constructor => _constructorSymbols.ContainsKey(constructor.Name) && arguments.TrueForAll(IsNewResourceValue),
                    _ => false,
                };
            default:
                return false;
        }
    }

    private bool IsResourceOpeningBuiltin(Expr.QualifiedVar member)
        => (ResolveModuleAlias(member.Module), member.Name) is ("Ashes.IO.File", "open") or ("Ashes.IO.Process", "spawn");
}
