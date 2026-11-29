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
        if (!ArenaLoopCallKeepRuleEnabled
            || _tcoCtx is not { Body: { } body } tco
            || FindMatchOnScrutinee(body, call) is not { } match)
        {
            return null;
        }

        List<int> ordinals = [];
        foreach (MatchCase matchCase in match.Cases)
        {
            HashSet<string> binders = PatternBinderNames(matchCase.Pattern);
            if (binders.Count > 0)
            {
                AddLetBoundNamesReachingBinders(matchCase.Body, binders);
                CollectArenaSuccessorsNamingBinder(matchCase.Body, binders, tco, ordinals);
            }
        }

        return ordinals.Count > 0 ? ordinals : null;
    }

    // Whether one of those parameters is of a type that can hold a heap part of the result.
    private bool ArenaSuccessorKeepsPartOfCallResult(IReadOnlyList<int>? ordinals, TypeRef resultType)
    {
        if (ordinals is null || _tcoCtx is not { } tco)
        {
            return false;
        }

        List<TypeRef> parts = HeapPartTypes(resultType);
        foreach (int ordinal in ordinals)
        {
            if (!tco.ParamTypes.TryGetValue(tco.ParamSlots[ordinal], out TypeRef? parameterType))
            {
                return true;
            }

            if (parts.Exists(part => CallResultMayContainArgumentType(parameterType, part, new HashSet<string>(StringComparer.Ordinal))))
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
    private void CollectArenaSuccessorsNamingBinder(Expr armBody, HashSet<string> binders, TcoContext tco, List<int> ordinals)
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
                CollectSelfCallArenaArgumentsNamingBinder(expression, binders, tco, ordinals);
            }

            foreach (Expr child in BinderScanChildren(expression))
            {
                pending.Push(child);
            }
        }
    }

    private void CollectSelfCallArenaArgumentsNamingBinder(Expr call, HashSet<string> binders, TcoContext tco, List<int> ordinals)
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
                || (tco.ParamTypes.TryGetValue(slot, out TypeRef? parameterType) && CanArenaReset(Prune(parameterType))))
            {
                continue;
            }

            HashSet<string> named = FreeVars(arguments[index], new HashSet<string>(StringComparer.Ordinal));
            if (named.Overlaps(binders) && AccumulatesOntoOwnParameter(named, tco, index))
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
