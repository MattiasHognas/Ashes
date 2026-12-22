using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// The arena copy of a kept closure-holder result (<see cref="ConsedHandOverArenaCopyEnabled"/>)
/// when a let on the way to the self call builds a value from the result's parts
/// (<c>let z = Jobs(s :: js) in loop(z :: x :: acc)</c>). At the self call that value already
/// points into the kept cell, and no read of the cell gives it again, so the copy made there was
/// declined and the cell leaked. Here the copy is made before the first such let: every binding
/// from it to the self call follows in a straight line, so the cell is copied only in an iteration
/// that takes this path, as it is at the self call (<c>GRC_NO_CONSEDHANDOVERSUCCESSORLET</c>).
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
                && HeapSuccessorNamesTheResult(tco, chain.Arguments, derived)
                && ArenaSuccessorsNameTheResult(tco, chain.Arguments, derived)
                && ResolveKeptResultNames(name => ReadersBeforeRebinding(chain, name), derived, resultTemp, kept.CopyTemps) is { } names
                && ArenaCopyableKeptConstructors(named) is { } constructors)
            {
                EmitKeptHandOverArenaCopy(owned, named, constructors, names, kept.CopyTemps);
                foreach (Expr.Let later in chain.Lets.Skip(1))
                {
                    _successorLetsBehindKeptCopy.Add((later, owned.Slot));
                }
            }
        }
    }

    private readonly record struct SuccessorLets(List<Expr.Let> Lets, List<Expr> Arguments);

    // The lets from this one to the full self call the last one's body is; null when anything else
    // follows them.
    private static SuccessorLets? SuccessorLetChain(Expr.Let first, TcoContext tco)
    {
        List<Expr.Let> lets = [];
        Expr current = first;
        while (current is Expr.Let let)
        {
            if (string.Equals(let.Name, tco.SelfName, StringComparison.Ordinal))
            {
                return null;
            }

            lets.Add(let);
            current = let.Body;
        }

        return TryUnwindSelfCall(current, tco.SelfName, tco.ParamCount, out List<Expr> arguments)
            ? new SuccessorLets(lets, arguments)
            : null;
    }

    // What reads the name as it is bound before the chain: the values up to the let that binds the
    // name again, that one's own value included, and the self call's arguments when none does.
    private static List<Expr> ReadersBeforeRebinding(SuccessorLets chain, string name)
    {
        List<Expr> readers = [];
        foreach (Expr.Let let in chain.Lets)
        {
            readers.Add(let.Value);
            if (string.Equals(let.Name, name, StringComparison.Ordinal))
            {
                return readers;
            }
        }

        readers.AddRange(chain.Arguments);
        return readers;
    }

    // Some successor of a heap type names the result: a scalar worked out from it holds none of it,
    // and the back edge releases the slot.
    private bool HeapSuccessorNamesTheResult(TcoContext tco, List<Expr> arguments, HashSet<string> derived)
        => Enumerable.Range(0, arguments.Count).Any(position =>
            !(tco.ParamTypes.TryGetValue(position, out TypeRef? type) && CanArenaReset(Prune(type)))
            && derived.Any(name => FlowMentionsName(arguments[position], name, tco.ParamNames, tco.FlowPolicy, 0)));
}
