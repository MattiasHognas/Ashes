using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// The value an earlier iteration left in a call's owned slot, when a later call stores that slot
/// again. A loop whose closure parameter is made anew each round over a list a call returned
/// (`cl(i + 1)(n)(adder(churn(2)([]))(i))`) keeps the list in the call's slot, since the closure
/// may borrow it, and moves it to the predecessor slot when the call runs again. No back edge
/// released the predecessor, and the next call overwrote it: one list a round from the third
/// round on.
/// <para>
/// At a back edge every one of whose successors is made in this round out of nothing an earlier
/// round made, the predecessor is released (<c>GRC_NO_PREDECESSORBEHINDREPLACEDSUCCESSORS</c>). The
/// proof: what an earlier round made reaches this round only through the loop's parameters, which
/// are that round's successors. A successor that is not an inline value and reads no such parameter,
/// and no name bound from a value reading one, holds nothing of them, so after the edge nothing
/// names the predecessor's value. Not in a body that installs a handler or performs an operation.
/// </para>
/// <para>
/// Where that is not proven at some edge, the predecessor still holds its value when the call
/// stores the slot again, and the value goes onto a list the function keeps until it returns
/// (<c>GRC_NO_OVERWRITTENPREDECESSORKEPT</c>): memory linear in the rounds, as a loop that keeps a
/// closure of every round has.
/// </para>
/// </summary>
public sealed partial class Lowering
{
    private static bool PredecessorBehindReplacedSuccessorsEnabled =>
        RuleSwitches.PREDECESSORBEHINDREPLACEDSUCCESSORS;

    private static bool OverwrittenPredecessorKeptEnabled =>
        RuleSwitches.OVERWRITTENPREDECESSORKEPT;

    // Whether no successor of the back edge can hold anything an earlier round made.
    private bool SuccessorsHoldNothingOfEarlierRounds(PendingTcoReset info)
    {
        if (!PredecessorBehindReplacedSuccessorsEnabled
            || _inCoroutineBody
            || info.Tco.Body is not { } body
            || info.ArgExpressions.Length != info.ArgTypes.Length
            || InstallsHandlerOrPerforms(body))
        {
            return false;
        }

        HashSet<string> carried = NamesCarryingEarlierRounds(info, body);
        for (int index = 0; index < info.ArgTypes.Length; index++)
        {
            if (!CanArenaReset(Prune(info.ArgTypes[index])) && MentionsAnyName(info.ArgExpressions[index], carried))
            {
                return false;
            }
        }

        return true;
    }

    // The parameters that are not inline values, by the type of the successor the edge passes for
    // each, and every name bound from a value reading one of them or such a name, to a fixed point.
    private HashSet<string> NamesCarryingEarlierRounds(PendingTcoReset info, Expr body)
    {
        HashSet<string> carried = new(StringComparer.Ordinal);
        List<string> parameters = info.Tco.ParamNames;
        for (int ordinal = 0; ordinal < parameters.Count; ordinal++)
        {
            if (ordinal >= info.ArgTypes.Length || !CanArenaReset(Prune(info.ArgTypes[ordinal])))
            {
                carried.Add(parameters[ordinal]);
            }
        }

        List<Expr> nodes = AllNodesOf(body);
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (Expr node in nodes)
            {
                changed |= AddNamesBoundFromCarried(node, carried);
            }
        }

        return carried;
    }

    private static bool AddNamesBoundFromCarried(Expr node, HashSet<string> carried)
    {
        if (!BindsCarriedValue(node, carried))
        {
            return false;
        }

        int before = carried.Count;
        carried.UnionWith(NamesBoundBy(node));
        return carried.Count != before;
    }

    // Whether the expression binds names to a value naming one of `carried`.
    private static bool BindsCarriedValue(Expr node, HashSet<string> carried)
        => node switch
        {
            Expr.Let let => MentionsAnyName(let.Value, carried),
            Expr.LetResult letResult => MentionsAnyName(letResult.Value, carried),
            Expr.LetRecursive letRecursive => MentionsAnyName(letRecursive.Value, carried),
            RecursiveGroupExpr group => group.Bindings.Any(binding => MentionsAnyName(binding.Value, carried)),
            Expr.Match match => MentionsAnyName(match.Value, carried),
            _ => false,
        };

    // The names the expression itself binds: a let's, or those of a match's patterns.
    private static HashSet<string> NamesBoundBy(Expr node)
    {
        HashSet<string> bound = new(StringComparer.Ordinal);
        switch (node)
        {
            case Expr.Let let:
                bound.Add(let.Name);
                break;
            case Expr.LetResult letResult:
                bound.Add(letResult.Name);
                break;
            case Expr.LetRecursive letRecursive:
                bound.Add(letRecursive.Name);
                break;
            case RecursiveGroupExpr group:
                bound.UnionWith(group.Bindings.Select(binding => binding.Name));
                break;
            case Expr.Match match:
                foreach (MatchCase matchCase in match.Cases)
                {
                    CollectPatternBinders(matchCase.Pattern, bound);
                }

                break;
        }

        return bound;
    }

    private static List<Expr> AllNodesOf(Expr root)
    {
        List<Expr> nodes = [];
        Stack<Expr> pending = new();
        pending.Push(root);
        while (pending.Count > 0)
        {
            Expr expression = pending.Pop();
            nodes.Add(expression);
            foreach (Expr child in BinderScanChildren(expression))
            {
                pending.Push(child);
            }
        }

        return nodes;
    }

    private static bool InstallsHandlerOrPerforms(Expr body)
        => AllNodesOf(body).Exists(node => node is Expr.Handle or Expr.Perform or Expr.Await);

    // The predecessor of an argument parked behind a stage's result: kept where that result reaches
    // a successor, since the earlier round's went the same way, and released all the same where
    // the edge's successors hold nothing of earlier rounds.
    private bool KeepsParkedStageArgumentPastTheEdge(PendingTcoReset info, GeneralRcOwnedSlot predecessor)
    {
        if (!KeepsParkedStageArgument(info, predecessor))
        {
            return false;
        }

        if (Prune(predecessor.Type) is not TypeRef.TFun && SuccessorsHoldNothingOfEarlierRounds(info))
        {
            EmitGeneralRcOwnedSlotDrops([predecessor]);
        }

        return true;
    }

    // Before the slot of an argument parked behind a stage's result is stored again in a loop: the
    // value its predecessor slot still holds is kept until the function returns.
    private void KeepOverwrittenPredecessor(int predecessorSlot, int ownedSlot, TypeRef type)
    {
        TypeRef pruned = Prune(type);
        if (!OverwrittenPredecessorKeptEnabled
            || !GeneralRcEnabled
            || _inCoroutineBody
            || pruned is TypeRef.TFun
            || CanArenaReset(pruned))
        {
            return;
        }

        int heldTemp = NewTemp();
        Emit(new IrInst.LoadLocal(heldTemp, predecessorSlot));
        KeepOwnerBehindArenaValue(heldTemp, pruned, heldTemp);
        _generalRcOwnedSlots[^1] = _generalRcOwnedSlots[^1] with { KeptOf = ownedSlot, HandedOwnersOf = -1 };
        _ = _overwrittenPredecessorLists.Add((_inst, _generalRcOwnedSlots[^1].Slot));
    }

    private readonly HashSet<(List<IrInst> Body, int Slot)> _overwrittenPredecessorLists = [];

    // A loop returning a closure of a declined type hands the caller that asks the slot of an
    // argument parked behind a stage's result and its predecessor (`let s = tx(i) in let q = cl(s) in
    // .. loop(i + 1)(n)(inner(0)(st))`, the answer reaching `q`), and kept the list of the values the
    // predecessor slot held before: every round's text but the last two was left behind on each
    // call. The list holds what those slots held in earlier rounds and nothing else, so it goes
    // with them (GRC_NO_OVERWRITTENPREDECESSORLISTHANDED).
    private bool IsOverwrittenPredecessorList(GeneralRcOwnedSlot owned)
        => RuleSwitches.OVERWRITTENPREDECESSORLISTHANDED
            && _overwrittenPredecessorLists.Contains((_inst, owned.Slot));

    // The same for the slot keeping the counted tail of an arena cell a loop hands on as its state
    // (`match box(i) with | Box(x, s) -> loop(i + 1)(s :: x)`, bare or bound by a let): no back edge
    // releases the tail, since the cell borrows it, and the next round's tail overwrote the slot.
    // The cells of a state kept in the arena live until the loop returns as well
    // (GRC_NO_OVERWRITTENCELLTAILKEPT).
    private void KeepOverwrittenCellTail(int ownedSlot, TypeRef type)
    {
        if (RuleSwitches.OVERWRITTENCELLTAILKEPT
            && (_tcoCtx ?? _generalRcBackEdgeLoop) is not null)
        {
            KeepOverwrittenPredecessor(ownedSlot, ownedSlot, type);
        }
    }
}
