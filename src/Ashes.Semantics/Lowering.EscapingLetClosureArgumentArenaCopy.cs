using Ashes.Frontend;

namespace Ashes.Semantics;

// A let whose value is a call returning a closure of a type the closure data gate declines, the
// let's binding being the chain's result (`let g = countOf(xs) in if c then f else g`), escapes with
// that closure, which stays in the arena. Built over a let owner of the caller passed as the
// argument (`xs`), the arena closure borrowed the owner, so the owner was kept for the rest of the
// program, and a retain the callee took for the closure was never released either. The call is
// handed an arena copy of the argument instead, as a call whose escaping result is requested with
// its children is (CopyBorrowedArgumentKeptByDeclinedClosureResult): the arena closure reads only
// the copy, and the owner is released at the end of its scope. A call the value's result may keep
// (an argument of such a call, `same(countOf(xs))`, or an arm of a conditional) counts as the
// value's call. A let whose value reaches the owner only through such copies views none of the
// owner's bytes, so it no longer keeps the owner alive for a view the result might hold
// (MaterializeScopeResultViews). Not in a loop body, where a copy per iteration would only grow the
// arena (GRC_NO_ESCAPINGLETCLOSUREARGUMENTARENACOPY).
public sealed partial class Lowering
{
    private static bool EscapingLetClosureArgumentArenaCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ESCAPINGLETCLOSUREARGUMENTARENACOPY") is null;

    private readonly HashSet<Expr.Call> _escapingLetValueCalls = new(ReferenceEqualityComparer.Instance);

    private List<Expr.Call> EnterEscapingLetValueCalls(Expr.Let let)
    {
        List<Expr.Call> added = [];
        if (EscapingLetClosureArgumentArenaCopyEnabled
            && GeneralRcEnabled
            && _tcoCtx is null
            && (TerminalReturnsBinding(let.Body, let.Name, 0) || TerminalHoldsBindingInAggregate(let.Body, let.Name, 0)))
        {
            CollectEscapingValueCalls(let.Value, added, 0);
        }

        NoteAggregateHeldClosureCalls(let, added);
        _escapingLetCopiedArguments.RemoveWhere(argument => added.Exists(call => ReferenceEquals(call.Arg, argument)));
        _viewFreeEscapingLets.RemoveWhere(entry => ReferenceEquals(entry.Let, let));
        return added;
    }

    // Leaving the let's value: a name every occurrence of which in the value was an argument handed
    // over as its arena copy no longer reaches the let's value, so the let views none of its bytes.
    private void LeaveEscapingLetValueCalls(Expr.Let let, List<Expr.Call> added)
    {
        foreach (Expr.Call call in added)
        {
            _escapingLetValueCalls.Remove(call);
            _aggregateHeldClosureCalls.Remove(call);
        }

        Dictionary<string, int> copied = TakeOwnedStringArgumentOccurrences(added);
        if (added.Count == 0 || (_escapingLetCopiedArguments.Count == 0 && copied.Count == 0))
        {
            return;
        }

        foreach (Expr.Var argument in _escapingLetCopiedArguments.Where(argument => added.Exists(call => ReferenceEquals(call.Arg, argument))))
        {
            copied[argument.Name] = copied.GetValueOrDefault(argument.Name) + 1;
        }

        Dictionary<string, int> occurrences = copied.Keys.ToDictionary(name => name, _ => 0, StringComparer.Ordinal);
        CountNameOccurrences(let.Value, occurrences);
        foreach ((string name, int count) in copied)
        {
            if (occurrences[name] == count)
            {
                _viewFreeEscapingLets.Add((let, name));
            }
        }
    }

    // The argument nodes handed over as their arena copies by an escaping let's value call.
    private readonly HashSet<Expr.Var> _escapingLetCopiedArguments = new(ReferenceEqualityComparer.Instance);

    // Lets whose value reaches the named owner only through arena copies of it.
    private readonly HashSet<(Expr.Let Let, string Name)> _viewFreeEscapingLets = new(ViewFreeLetComparer.Instance);

    private sealed class ViewFreeLetComparer : IEqualityComparer<(Expr.Let Let, string Name)>
    {
        public static readonly ViewFreeLetComparer Instance = new();

        public bool Equals((Expr.Let Let, string Name) x, (Expr.Let Let, string Name) y)
            => ReferenceEquals(x.Let, y.Let) && string.Equals(x.Name, y.Name, StringComparison.Ordinal);

        public int GetHashCode((Expr.Let Let, string Name) obj)
            => HashCode.Combine(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj.Let), StringComparer.Ordinal.GetHashCode(obj.Name));
    }

    private bool IsViewFreeEscapingLet(Expr.Let let, string ownerName)
        => _viewFreeEscapingLets.Contains((let, ownerName));

    // The scope bodies of owners the result may view, by owner: asked again at the scope's end,
    // when the lets reaching the owner only through arena copies are known.
    private readonly Dictionary<OwnershipInfo, (string Name, Expr Body)> _viewedOwnerBodies = new(ReferenceEqualityComparer.Instance);

    private void NoteViewedOwnerBody(OwnershipInfo owner, string name, Expr body)
    {
        if (EscapingLetClosureArgumentArenaCopyEnabled)
        {
            _viewedOwnerBodies[owner] = (name, body);
        }
    }

    // At the scope's end: an owner whose every viewing let reaches it only through arena copies is
    // viewed by no result.
    private void ClearViewsOfEscapingLetCopies()
    {
        if ((_viewFreeEscapingLets.Count == 0 && _bytelessLetValues.Count == 0) || _ownershipScopes.Count == 0)
        {
            return;
        }

        foreach (var (_, info) in _ownershipScopes.Peek())
        {
            if (info is { IsDropped: false, ResultMayViewValue: true }
                && _viewedOwnerBodies.TryGetValue(info, out (string Name, Expr Body) viewed)
                && !ResultMayViewCallArgument(viewed.Body, viewed.Name))
            {
                info.ResultMayViewValue = false;
            }
        }
    }

    private void CollectEscapingValueCalls(Expr expression, List<Expr.Call> added, int depth)
    {
        if (depth > 16)
        {
            return;
        }

        switch (expression)
        {
            case Expr.Call call:
                if (_escapingLetValueCalls.Add(call))
                {
                    added.Add(call);
                }

                CollectEscapingValueCalls(call.Func, added, depth + 1);
                CollectEscapingValueCalls(call.Arg, added, depth + 1);
                break;
            case Expr.If conditional:
                CollectEscapingValueCalls(conditional.Then, added, depth + 1);
                CollectEscapingValueCalls(conditional.Else, added, depth + 1);
                break;
            case Expr.Match match:
                foreach (MatchCase matchCase in match.Cases)
                {
                    CollectEscapingValueCalls(matchCase.Body, added, depth + 1);
                }

                break;
            case Expr.Let let:
                CollectEscapingValueCalls(let.Body, added, depth + 1);
                break;
        }
    }

    private int CopyEscapingLetArgument(Expr.Var argument, int argumentTemp, TypeRef argumentType)
    {
        int copyTemp = CopyBorrowedArgumentKeptByDeclinedClosureResult(argument, argumentTemp, argumentType);
        if (copyTemp != argumentTemp || _referencesBehindCalls.Exists(entry => ReferenceEquals(entry.Argument, argument)))
        {
            _escapingLetCopiedArguments.Add(argument);
        }

        return copyTemp;
    }

    private bool IsEscapingLetDeclinedClosureCall(Expr.Call call, Expr argument, int argumentTemp, TypeRef argumentType, TypeRef finalResultType)
        => _escapingLetValueCalls.Contains(call)
            && argument is Expr.Var
            && DeclinedClosureArgumentArenaCopyEnabled
            && _tcoCtx is null
            && IsDeclinedClosureResult(finalResultType)
            && ArgumentArenaCopySharesNothing(Prune(argumentType))
            && !IsFreshRuntimeArgument(argument, argumentTemp);
}
