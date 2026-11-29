using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool ArenaLoopCallCopyRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_ARENALOOPCALLCOPY") is null;

    // A loop body's match on a call's result whose arm hands a binder of that result to a successor
    // the loop keeps in the arena: the arena successor borrows the part, so an owned slot keeping the
    // result could never be released at the back edge. Such a result is copied into the arena
    // instead, where the successor's borrow stays valid, and its owned original is released at once.
    // Returns the ordinals of the arena-kept parameters such a successor is passed at, or null.
    private List<int>? ArenaSuccessorParametersNamingCallResult(Expr.Call call)
    {
        if (!ArenaLoopCallCopyRuleEnabled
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
            if (!ordinals.Contains(index)
                && !tco.IsRuntimeManagedSlot(slot)
                && !(tco.ParamTypes.TryGetValue(slot, out TypeRef? parameterType) && CanArenaReset(Prune(parameterType)))
                && FreeVars(arguments[index], new HashSet<string>(StringComparer.Ordinal)).Overlaps(binders))
            {
                ordinals.Add(index);
            }
        }
    }
}
