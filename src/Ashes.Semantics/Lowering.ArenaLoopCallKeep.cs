using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool ArenaLoopCallKeepRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_ARENALOOPCALLKEEP") is null;

    // A loop body's match on a call's result whose arm hands a binder of that result, or a name
    // let-bound from one, to a successor the loop keeps in the arena: the arena successor borrows
    // the part, so the owned slot keeping the result could never be released at the back edge. Such
    // a result is kept until the function returns instead (KeepGeneralRcCallResultUntilExit).
    // Returns the ordinals of the arena-kept parameters such a successor is passed at, or null.
    private List<int>? ArenaSuccessorParametersNamingCallResult(Expr.Call call)
    {
        if (!ArenaLoopCallKeepRuleEnabled || _tcoCtx is not { Body: { } body } tco)
        {
            return null;
        }

        List<int> ordinals = [];
        _keptScrutineeUnbound = false;
        if (FindMatchOnScrutinee(body, call) is { } match)
        {
            _keptScrutineeUnbound = !match.Cases.Any(matchCase => BindsWholeValue(matchCase.Pattern));
            foreach (MatchCase matchCase in match.Cases)
            {
                HashSet<string> binders = PatternBinderNames(matchCase.Pattern);
                if (binders.Count > 0)
                {
                    AddLetBoundNamesReachingBinders(matchCase.Body, binders);
                    CollectArenaSuccessorsNamingBinder(matchCase.Body, binders, tco, ordinals);
                }
            }

            if (LetBoundCallKeepRuleEnabled && ArmsNameTheirBinders(match) && FindLetBoundTo(body, match) is { } matchLet)
            {
                CollectArenaSuccessorsNamingLetValue(matchLet, tco, ordinals);
            }
        }
        else
        {
            CollectArenaSuccessorsNamingLetBoundCall(body, call, tco, ordinals);
        }

        return ordinals.Count > 0 ? ordinals : null;
    }

    // A nullary constructor written bare (`None`) is a variable pattern that binds nothing.
    private bool BindsWholeValue(Pattern pattern) => pattern switch
    {
        Pattern.Var variable => !(TryResolveConstructorSymbol(variable.Name, GetSpan(variable), out ConstructorSymbol? constructor) && constructor.Arity == 0),
        Pattern.As => true,
        Pattern.Or alternatives => alternatives.Alternatives.Any(BindsWholeValue),
        _ => false,
    };

    private static bool LetBoundCallKeepRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_LETBOUNDCALLKEEP") is null;

    // A scrutinee whose match is a `let`'s value, with arms building that value from its binders
    // (`let lowered = match find(name)(fields) with | None -> unchanged(state) | Some(e) -> state
    // |> lowerWith(e) in match lowered with | Lowered { state = next } -> loop(...)(next)`): a name
    // bound from the let's value, or matched out of it, can carry a part of the scrutinee to a
    // successor in the let's body. Such a successor accumulates when it names its own parameter,
    // or when the let's value read it.
    private void CollectArenaSuccessorsNamingLetValue(Expr.Let let, TcoContext tco, List<int> ordinals)
    {
        HashSet<string> derived = new(StringComparer.Ordinal) { let.Name };
        AddNamesMatchedOrBoundFrom(let.Body, derived);
        HashSet<string> sources = FreeVars(let.Value, new HashSet<string>(StringComparer.Ordinal));
        CollectArenaSuccessorsNamingBinder(let.Body, derived, tco, ordinals, sources);
    }

    private bool ArmsNameTheirBinders(Expr.Match match)
    {
        foreach (MatchCase matchCase in match.Cases)
        {
            HashSet<string> binders = PatternBinderNames(matchCase.Pattern);
            AddLetBoundNamesReachingBinders(matchCase.Body, binders);
            if (FreeVars(matchCase.Body, new HashSet<string>(StringComparer.Ordinal)).Overlaps(binders))
            {
                return true;
            }
        }

        return false;
    }

    // The names let-bound to, or matched out of, a value naming one of the names, transitively.
    private void AddNamesMatchedOrBoundFrom(Expr body, HashSet<string> names)
    {
        bool grew = true;
        while (grew)
        {
            grew = false;
            Stack<Expr> pending = new();
            pending.Push(body);
            while (pending.Count > 0)
            {
                Expr expression = pending.Pop();
                if (expression is Expr.Lambda)
                {
                    continue;
                }

                if (expression is Expr.Let let && !names.Contains(let.Name) && FreeVars(let.Value, new HashSet<string>(StringComparer.Ordinal)).Overlaps(names))
                {
                    grew |= names.Add(let.Name);
                }

                if (expression is Expr.Match match && FreeVars(match.Value, new HashSet<string>(StringComparer.Ordinal)).Overlaps(names))
                {
                    foreach (MatchCase matchCase in match.Cases)
                    {
                        foreach (string binder in PatternBinderNames(matchCase.Pattern))
                        {
                            grew |= names.Add(binder);
                        }
                    }
                }

                foreach (Expr child in BinderScanChildren(expression))
                {
                    pending.Push(child);
                }
            }
        }
    }

    private static Expr.Let? FindLetBoundTo(Expr root, Expr value)
    {
        Stack<Expr> pending = new();
        pending.Push(root);
        while (pending.Count > 0)
        {
            Expr expression = pending.Pop();
            if (expression is Expr.Let let && ReferenceEquals(let.Value, value))
            {
                return let;
            }

            if (expression is Expr.Lambda && !ReferenceEquals(expression, root))
            {
                continue;
            }

            foreach (Expr child in BinderScanChildren(expression))
            {
                pending.Push(child);
            }
        }

        return null;
    }

    // A loop's parameter types are recorded by the parameter's position, not by the slot it lives in.
    // Asked by slot, a successor is judged by another parameter's type: a state record handed on
    // beside a list of integers counts as one that cannot hold a part of the result
    // (GRC_NO_KEEPRULEPARAMETERTYPE).
    private static int KeepRuleParameterTypeKey(TcoContext tco, int ordinal)
        => Environment.GetEnvironmentVariable("GRC_NO_KEEPRULEPARAMETERTYPE") is null ? ordinal : tco.ParamSlots[ordinal];

    // Whether one of those parameters is of a type that can hold a heap part of the result.
    private bool ArenaSuccessorKeepsPartOfCallResult(IReadOnlyList<int>? ordinals, TypeRef resultType)
    {
        if (ordinals is null || _tcoCtx is not { } tco)
        {
            return false;
        }

        List<TypeRef>? parts = HeapPartTypes(resultType);
        foreach (int ordinal in ordinals)
        {
            if (!tco.ParamTypes.TryGetValue(KeepRuleParameterTypeKey(tco, ordinal), out TypeRef? parameterType))
            {
                return true;
            }

            if (parts is null || parts.Exists(part => CallResultMayContainArgumentType(parameterType, part, new HashSet<string>(StringComparer.Ordinal))))
            {
                return true;
            }
        }

        return false;
    }

    // The names let-bound inside an arm to a value naming one of the binders, transitively: a
    // successor built from such a name can borrow the same part.
    private void AddLetBoundNamesReachingBinders(Expr armBody, HashSet<string> binders)
    {
        bool grew = true;
        while (grew)
        {
            grew = false;
            Stack<Expr> pending = new();
            pending.Push(armBody);
            while (pending.Count > 0)
            {
                Expr expression = pending.Pop();
                if (expression is Expr.Lambda)
                {
                    continue;
                }

                if (expression is Expr.Let let
                    && !binders.Contains(let.Name)
                    && FreeVars(let.Value, new HashSet<string>(StringComparer.Ordinal)).Overlaps(binders))
                {
                    grew |= binders.Add(let.Name);
                }

                foreach (Expr child in BinderScanChildren(expression))
                {
                    pending.Push(child);
                }
            }
        }
    }

    private static Expr.Match? FindMatchOnScrutinee(Expr root, Expr.Call call)
    {
        Stack<Expr> pending = new();
        pending.Push(root);
        while (pending.Count > 0)
        {
            Expr expression = pending.Pop();
            if (expression is Expr.Match match && ReferenceEquals(match.Value, call))
            {
                return match;
            }

            if (expression is Expr.Lambda && !ReferenceEquals(expression, root))
            {
                continue;
            }

            foreach (Expr child in BinderScanChildren(expression))
            {
                pending.Push(child);
            }
        }

        return null;
    }

    // The arena-kept parameters at which a tail self call in this arm passes an argument naming one
    // of the binders.
    private void CollectArenaSuccessorsNamingBinder(Expr armBody, HashSet<string> binders, TcoContext tco, List<int> ordinals, HashSet<string>? sources = null)
    {
        Stack<Expr> pending = new();
        pending.Push(armBody);
        while (pending.Count > 0)
        {
            Expr expression = pending.Pop();
            if (expression is Expr.Lambda)
            {
                continue;
            }

            if (expression is Expr.Call)
            {
                CollectSelfCallArenaArgumentsNamingBinder(expression, binders, tco, ordinals, sources);
            }

            foreach (Expr child in BinderScanChildren(expression))
            {
                pending.Push(child);
            }
        }
    }

    private void CollectSelfCallArenaArgumentsNamingBinder(Expr call, HashSet<string> binders, TcoContext tco, List<int> ordinals, HashSet<string>? sources)
    {
        List<Expr> arguments = [];
        Expr root = CollectCallArgs(call, arguments);
        if (arguments.Count != tco.ParamCount || !IsTcoSelfCallRoot(root, tco))
        {
            return;
        }

        for (int index = 0; index < arguments.Count && index < tco.ParamSlots.Count; index++)
        {
            int slot = tco.ParamSlots[index];
            if (ordinals.Contains(index)
                || tco.IsRuntimeManagedSlot(slot)
                || (tco.ParamTypes.TryGetValue(KeepRuleParameterTypeKey(tco, index), out TypeRef? parameterType) && CanArenaReset(Prune(parameterType))))
            {
                continue;
            }

            HashSet<string> named = FreeVars(arguments[index], new HashSet<string>(StringComparer.Ordinal));
            if (named.Overlaps(binders) && (AccumulatesOntoOwnParameter(NamedThroughLoopLets(named, tco), tco, index) || (sources is not null && AccumulatesOntoOwnParameter(sources, tco, index))))
            {
                ordinals.Add(index);
            }
        }
    }

    // A successor built from the parameter it replaces as well as the part (`(node, flow) :: flows`,
    // `append(items)(reversed)`) accumulates: every iteration's part stays reachable until the loop
    // ends, so no back edge can release the result holding it. A successor that does not name its
    // parameter (a worklist `root :: append(arguments)(rest)` over the matched tail) replaces the
    // part the next iteration consumes, and the back edge releases the predecessor's result.
    private static bool AccumulatesOntoOwnParameter(HashSet<string> named, TcoContext tco, int ordinal)
        => ordinal < tco.ParamNames.Count && named.Contains(tco.ParamNames[ordinal]);
}
