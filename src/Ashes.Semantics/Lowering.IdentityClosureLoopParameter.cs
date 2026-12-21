using Ashes.Frontend;

namespace Ashes.Semantics;

// A closure parameter whose back edges hand on a closure that came back through a generic identity
// (`let next = same(mk(i))`, `same : a -> a`, so by parametricity the result is the argument: the
// counted closure a parked slot holds the reference to), or another closure parameter placed on
// the reference-counted heap for the same reason (`go2(i - 1)(next)(a)`), or a choice between such
// values and the parameter itself (`if odd then next else acc`): kept in an arena slot, the
// closure was referenced by no one once the parked slot let go of it, so the parked slot kept it,
// and every later one, for the whole loop. Placed on the reference-counted heap, each slot takes a
// reference of its own at the back edge, and the parked predecessor is released after the
// successors are normalized (GRC_NO_IDENTITYCLOSURELOOPPARAM).
public sealed partial class Lowering
{
    private static bool IdentityClosureLoopParameterEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_IDENTITYCLOSURELOOPPARAM") is null;

    private const int IdentityClosureSource = -1;

    // Resolved at the tail call, while the body's names are in scope: per argument, the values it
    // may be (IdentityClosureSource for an identity call's result, else a parameter ordinal), or
    // null for any other argument.
    private int[]?[] IdentityClosureArgumentSources(TcoContext tco, List<Expr> collectedArgs)
    {
        int[]?[] sources = new int[]?[collectedArgs.Count];
        if (!IdentityClosureLoopParameterEnabled)
        {
            return sources;
        }

        for (int index = 0; index < collectedArgs.Count; index++)
        {
            List<int> found = [];
            sources[index] = CollectIdentityClosureSources(tco, collectedArgs[index], found) ? [.. found] : null;
        }

        return sources;
    }

    private bool CollectIdentityClosureSources(TcoContext tco, Expr argument, List<int> found)
    {
        switch (argument)
        {
            case Expr.If choice:
                return CollectIdentityClosureSources(tco, choice.Then, found)
                    && CollectIdentityClosureSources(tco, choice.Else, found);
            case Expr.Var variable when LocalSlotOf(variable.Name) is int slot:
                int parameter = tco.ParamSlots.IndexOf(slot);
                if (parameter >= 0 && parameter < tco.ParamNames.Count
                    && string.Equals(variable.Name, tco.ParamNames[parameter], StringComparison.Ordinal))
                {
                    found.Add(parameter);
                    return true;
                }

                if (parameter < 0 && _letBindingValues.TryGetValue(slot, out Expr? value) && IsGenericIdentityCallOfCall(value))
                {
                    found.Add(IdentityClosureSource);
                    return true;
                }

                return false;
            default:
                return false;
        }
    }

    // After the body is lowered: an argument made only of identity results, the position's own
    // parameter and other accepted closure parameters (least fixpoint over `visiting`), with at
    // least one value that is not the position's own parameter.
    private bool IsIdentityClosureLoopArgument(PendingTcoReset reset, int ordinal, HashSet<int> visiting)
    {
        if (ordinal >= reset.IdentityClosureSources.Length
            || reset.IdentityClosureSources[ordinal] is not { } sources
            || ExitMayHoldClosureParameter(reset.Tco))
        {
            return false;
        }

        bool sawOther = false;
        foreach (int source in sources)
        {
            if (source == ordinal)
            {
                continue;
            }

            if (source != IdentityClosureSource
                && (visiting.Contains(source) || !IsClosureLoopPositionAccepted(reset.Tco, source, [.. visiting, source])))
            {
                return false;
            }

            sawOther = true;
        }

        return sawOther;
    }

    private int? LocalSlotOf(string name)
        => Lookup(name) switch
        {
            Binding.Local local => local.Slot,
            Binding.Scheme scheme => scheme.Slot,
            _ => null,
        };

    // A loop whose exit may hand on one of its closure parameters (`then a`): the result's hand-over
    // from such a slot beside a parked slot holding the same closure is not proven, so it declines.
    private bool ExitMayHoldClosureParameter(TcoContext tco)
    {
        if (tco.Body is not { } body)
        {
            return true;
        }

        List<Expr> exits = [];
        CollectLoopExitLeaves(body, tco.SelfName, exits, 0);
        List<string> closureParameters = [.. tco.ParamNames
            .Where((_, index) => !tco.ParamTypes.TryGetValue(index, out TypeRef? type) || Prune(type) is TypeRef.TFun or TypeRef.TVar)];
        return exits.Any(exit => closureParameters.Any(name => FlowMentionsName(exit, name, tco.ParamNames, tco.FlowPolicy, 0)));
    }

    private static void CollectLoopExitLeaves(Expr expression, string selfName, List<Expr> exits, int depth)
    {
        switch (expression)
        {
            case Expr.If choice when depth < 256:
                CollectLoopExitLeaves(choice.Then, selfName, exits, depth + 1);
                CollectLoopExitLeaves(choice.Else, selfName, exits, depth + 1);
                break;
            case Expr.Let let when depth < 256:
                CollectLoopExitLeaves(let.Body, selfName, exits, depth + 1);
                break;
            case Expr.Match match when depth < 256:
                foreach (MatchCase matchCase in match.Cases)
                {
                    CollectLoopExitLeaves(matchCase.Body, selfName, exits, depth + 1);
                }

                break;
            case Expr.Call call when IsSelfCall(call, selfName):
                break;
            default:
                exits.Add(expression);
                break;
        }
    }

    private static bool IsSelfCall(Expr.Call call, string selfName)
    {
        Expr head = call;
        while (head is Expr.Call inner)
        {
            head = inner.Func;
        }

        return head is Expr.Var { Name: var name } && string.Equals(name, selfName, StringComparison.Ordinal);
    }

    // `f(g(..))` with `f` a function of the scheme `forall a. a -> a`, unconstrained: its result is
    // its argument.
    private bool IsGenericIdentityCallOfCall(Expr value)
        => value is Expr.Call { Func: Expr.Var { Name: var name }, Arg: Expr.Call }
            && Lookup(name) switch
            {
                Binding.Scheme scheme => IsIdentityScheme(scheme.S),
                Binding.EnvScheme scheme => IsIdentityScheme(scheme.S),
                _ => false,
            };

    private static bool IsIdentityScheme(TypeScheme scheme)
        => scheme.Constraints.Count == 0
            && scheme.Body is TypeRef.TFun { Arg: TypeRef.TVar argument, Ret: TypeRef.TVar result }
            && argument.Id == result.Id
            && scheme.Quantified.Any(variable => variable.Id == argument.Id);

    // An identity successor (the parked closure, or a closure parameter) that is already counted is
    // retained rather than copied: the parked slot and the predecessor are released right after the
    // successors are normalized, and a copy of a closure whose label has no environment normalizer
    // (one mapping its captured list, say) shares the original's captures without a reference of
    // its own, so the original's dropper freed what the copy still read.
    private bool IsIdentityClosureSuccessorReference(PendingTcoReset info, int index, TypeRef argType)
        => IdentityClosureLoopParameterEnabled
            && argType is TypeRef.TFun
            && !info.RuntimeManagedArgResults[index]
            && info.ParamPlacements[index]?.Representation == TcoPlacementRepresentation.RuntimeRc
            && IsIdentityClosureLoopArgument(info, index, [index]);

    // At the back edge, once the successors are normalized: a function successor in a
    // reference-counted position holds a reference of its own, whatever closure it is.
    private static bool SuccessorHoldsOwnClosureReference(PendingTcoReset info, int index, bool successorsNormalized)
        => IdentityClosureLoopParameterEnabled
            && successorsNormalized
            && !info.PassThrough[index]
            && info.ParamPlacements[index]?.Representation == TcoPlacementRepresentation.RuntimeRc;
}
