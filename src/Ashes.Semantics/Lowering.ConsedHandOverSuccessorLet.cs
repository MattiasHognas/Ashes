using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// The arena copy of a kept closure-holder result (<see cref="ConsedHandOverArenaCopyEnabled"/>)
/// when a let on the way to the self call builds a value from the result's parts
/// (<c>let z = Jobs(s :: js) in loop(z :: x :: acc)</c>). At the self call that value already
/// points into the kept cell, and no read of the cell gives it again, so the copy made there was
/// declined and the cell leaked. Here the copy is made before the first such let, when every self
/// call that ends the let's body puts the result into an arena successor: the cell is copied only
/// in an iteration that takes one of them, as it is at the self call
/// (<c>GRC_NO_CONSEDHANDOVERSUCCESSORLET</c>).
/// </summary>
public sealed partial class Lowering
{
    private static bool ConsedHandOverSuccessorLetEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_CONSEDHANDOVERSUCCESSORLET") is null;

    // The later lets of a chain whose kept result was copied at an earlier one.
    private readonly HashSet<(Expr.Let Let, int Slot)> _successorLetsBehindKeptCopy = [];

    private void CopyKeptHandOversReadBySuccessorLet(Expr.Let let)
    {
        if (!ConsedHandOverSuccessorLetEnabled
            || !ConsedHandOverArenaCopyEnabled
            || _tcoCtx is not { InTailPosition: true, TmcShapePresent: false, Body: { } body } tco
            || !_keptClosureHolderResults.TryGetValue(_inst, out KeptClosureHolderResults? kept)
            || SuccessorLetChain(let, tco) is not { } chain)
        {
            return;
        }

        // What the let and everything after it reads as it is bound here; a name bound again on the
        // way is not among them from there on.
        HashSet<string> readBeforeRebinding = FreeVars(let, new HashSet<string>(StringComparer.Ordinal));
        foreach (GeneralRcOwnedSlot owned in _generalRcOwnedSlots.ToList())
        {
            if (owned.Predecessor
                || !ReferenceEquals(owned.Loop, tco)
                || owned.Binders is not { Count: > 0 } binders
                || !kept.ResultTemps.TryGetValue(owned.Slot, out int resultTemp)
                || _successorLetsBehindKeptCopy.Contains((let, owned.Slot))
                || Prune(owned.Type) is not TypeRef.TNamedType named)
            {
                continue;
            }

            HashSet<string> derived = CollectDerivedNames(body, binders, tco.ParamNames, tco.FlowPolicy);
            if (derived.Any(name => ExprMentionsName(let.Value, name, 0))
                && chain.SelfCalls.TrueForAll(arguments => HeapSuccessorNamesTheResult(tco, arguments, derived)
                    && ArenaSuccessorsNameTheResult(tco, arguments, derived))
                && ResolveKeptResultNames(readBeforeRebinding.Contains, derived, resultTemp, kept.CopyTemps) is { } names
                && ArenaCopyableKeptConstructors(named) is { } constructors)
            {
                EmitKeptHandOverArenaCopy(owned, named, constructors, names, kept.CopyTemps);
                foreach (Expr.Let later in chain.Lets.Skip(1))
                {
                    _successorLetsBehindKeptCopy.Add((later, owned.Slot));
                }

                foreach (List<Expr> arguments in chain.SelfCalls)
                {
                    _selfCallsBehindKeptCopy.Add((arguments[^1], owned.Slot));
                }
            }
        }
    }

    // The lets after the first on the way to the loop's self calls, and each self call's arguments.
    private readonly record struct SuccessorLets(List<Expr.Let> Lets, List<List<Expr>> SelfCalls);

    // The lets from this one to the full self calls that end its body: through lets, and through the
    // branches of an if or a match that ends it (GRC_NO_BRANCHINGSUCCESSORLET leaves only a straight
    // line). Null when no branch is a self call. A branch that is none ends the loop, so what is done
    // before the first let for the others is done for it once.
    private SuccessorLets? SuccessorLetChain(Expr.Let first, TcoContext tco)
    {
        SuccessorLets chain = new([], []);
        return CollectSuccessorLets(first, tco, chain, 0) && chain.SelfCalls.Count > 0 ? chain : null;
    }

    private static bool BranchingSuccessorLetEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_BRANCHINGSUCCESSORLET") is null;

    private bool CollectSuccessorLets(Expr expression, TcoContext tco, SuccessorLets chain, int depth)
    {
        Expr current = expression;
        while (current is Expr.Let let)
        {
            if (string.Equals(let.Name, tco.SelfName, StringComparison.Ordinal))
            {
                return false;
            }

            chain.Lets.Add(let);
            current = let.Body;
        }

        if (TryUnwindSelfCall(current, tco.SelfName, tco.ParamCount, out List<Expr> arguments))
        {
            chain.SelfCalls.Add(arguments);
            return true;
        }

        return BranchingSuccessorLetEnabled
            && depth < 32
            && current switch
            {
                Expr.If conditional => CollectSuccessorLets(conditional.Then, tco, chain, depth + 1)
                    && CollectSuccessorLets(conditional.Else, tco, chain, depth + 1),
                Expr.Match match => match.Cases.All(matchCase => CollectSuccessorLets(matchCase.Body, tco, chain, depth + 1)),
                _ => depth > 0 && !FreeVars(current, new HashSet<string>(StringComparer.Ordinal)).Contains(tco.SelfName),
            };
    }

    // Some successor of a heap type names the result: a scalar worked out from it holds none of it,
    // and the back edge releases the slot.
    private bool HeapSuccessorNamesTheResult(TcoContext tco, List<Expr> arguments, HashSet<string> derived)
        => Enumerable.Range(0, arguments.Count).Any(position =>
            !(tco.ParamTypes.TryGetValue(position, out TypeRef? type) && CanArenaReset(Prune(type)))
            && derived.Any(name => FlowMentionsName(arguments[position], name, tco.ParamNames, tco.FlowPolicy, 0)));
}
