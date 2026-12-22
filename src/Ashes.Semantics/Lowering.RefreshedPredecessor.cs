using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool RefreshedPredecessorRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_REFRESHEDPREDECESSOR") is null;

    // The `let` whose value a loop body's call result becomes (an arm of the match that is the let's
    // value), noted while the call is lowered and taken by the owned slot keeping its result.
    private Expr.Let? _pendingRefreshLet;
    private Expr.Call? _pendingRefreshCall;

    // Per loop and owned call-result slot, that `let`. It is read when the deferred back edges are
    // resolved, after every function is lowered, so a slot number alone would name the let of the
    // last loop using it.
    private readonly Dictionary<(object? Function, int Slot), (TcoContext? Loop, Expr.Let Let)> _refreshLetsByOwnedSlot = [];

    private static object? RefreshLetKey(TcoContext? loop) => FunctionScopedStateEnabled ? loop : null;

    // Per back edge, the names in scope at its self call.
    private readonly Dictionary<int, System.Collections.Immutable.ImmutableSortedDictionary<string, Binding>> _backEdgeScopes = [];

    private void NoteBackEdgeScope(int pendingId)
    {
        if ((RefreshedPredecessorRuleEnabled || SuccessorPartTypesRuleEnabled) && _scopes.Count > 0)
        {
            _backEdgeScopes[pendingId] = _scopes.Peek();
        }
    }

    private IReadOnlyList<int>? WithRefreshLetNoted(Expr.Call call, IReadOnlyList<int>? arenaSuccessorParameters)
    {
        _pendingRefreshCall = call;
        _pendingRefreshLet = RefreshedPredecessorRuleEnabled && _tcoCtx is { Body: { } body }
            ? FindLetWithResult(body, call)
            : null;
        return arenaSuccessorParameters;
    }

    private void TakeRefreshLet(int ownedSlot)
    {
        if (_pendingRefreshLet is { } let)
        {
            _refreshLetsByOwnedSlot[(RefreshLetKey(_tcoCtx), ownedSlot)] = (_tcoCtx, let);
            NoteRefreshCall(let, _pendingRefreshCall);
            _pendingRefreshLet = null;
        }
    }

    // The `let` whose value is the call, or the result of one of its arms or branches.
    private static Expr.Let? FindLetWithResult(Expr root, Expr.Call call)
    {
        Stack<Expr> pending = new();
        pending.Push(root);
        while (pending.Count > 0)
        {
            Expr expression = pending.Pop();
            if (expression is Expr.Let let && IsResultOf(let.Value, call))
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

    private static bool IsResultOf(Expr expression, Expr target) => expression switch
    {
        _ when ReferenceEquals(expression, target) => true,
        Expr.Match match => match.Cases.Any(matchCase => IsResultOf(matchCase.Body, target)),
        Expr.If conditional => IsResultOf(conditional.Then, target) || IsResultOf(conditional.Else, target),
        Expr.Let let => IsResultOf(let.Body, target),
        _ => false,
    };

    // A loop's call result, kept in an owned slot, whose earlier value moved to the predecessor slot
    // when the call ran again (`let lowered = match find(name)(fields) with | None -> unchanged(state)
    // | Some(e) -> ... in match lowered with | Lowered { state = next } -> loop(...)(next)`): the
    // earlier value is the one the successors of that earlier iteration held parts of. At a back edge
    // in the let's body whose successors are each inline, a parameter that predates the loop or only
    // ever walks the parts of its entry value, or a name only ever bound as the let's value or a part
    // matched out of it, the let's value being the slot's own reference-counted value means every
    // successor holds a part of that value, which holds a reference of its own to everything it
    // keeps: nothing reaches the earlier value any more, and its slot releases it.
    private void TryEmitRefreshedPredecessorDrop(PendingTcoReset info, GeneralRcOwnedSlot predecessor)
    {
        if (!RefreshedPredecessorRuleEnabled
            || !_refreshLetsByOwnedSlot.TryGetValue((RefreshLetKey(info.Tco), predecessor.Origin), out (TcoContext? Loop, Expr.Let Let) noted)
            || !ReferenceEquals(noted.Loop, info.Tco)
            || info.ArgExpressions.Length == 0
            || info.Tco.Body is not { } body
            || noted.Let is not { } let
            || !ContainsNode(let.Body, info.ArgExpressions[0])
            || ProjectionNamesOf(let, body, info.Tco.ParamNames) is not { } projections
            || !_backEdgeScopes.TryGetValue(_generalRcBackEdgeId, out System.Collections.Immutable.ImmutableSortedDictionary<string, Binding>? scope)
            || !scope.TryGetValue(let.Name, out Binding? binding)
            || LetSlotOf(binding) is not int letSlot)
        {
            return;
        }

        // A successor that is a part of the let's value needs no kept reference: the drop does not
        // wait on the kept successor's flag for it (GRC_NO_PROJECTIONBEFOREKEPTFLAG). A flag set
        // for good by an arena value on an earlier iteration otherwise kept every later
        // predecessor, and the predecessor slot was overwritten from the third call on.
        bool projectionFirst = Environment.GetEnvironmentVariable("GRC_NO_PROJECTIONBEFOREKEPTFLAG") is null;
        List<int> keptFlagSlots = [];
        for (int index = 0; index < info.ArgTypes.Length; index++)
        {
            bool projected = info.ArgExpressions[index] is Expr.Var variable && projections.Contains(variable.Name);
            if (!CanArenaReset(Prune(info.ArgTypes[index]))
                && !SuccessorPredatesTheLoop(info, index)
                && !SuccessorWalksItsParameter(info, index)
                && !(projectionFirst && projected)
                && !IsKeptNamedSuccessor(info.Tco, index, keptFlagSlots)
                && !projected)
            {
                return;
            }
        }

        string skipLabel = NewLabel("general_rc_refreshed_kept");
        int ownedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(ownedTemp, predecessor.Origin));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int presentTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(presentTemp, ownedTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, skipLabel));
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, ownedTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, skipLabel));
        int letTemp = NewTemp();
        Emit(new IrInst.LoadLocal(letTemp, letSlot));
        int sameTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(sameTemp, letTemp, ownedTemp));
        Emit(new IrInst.JumpIfFalse(sameTemp, skipLabel));
        EmitJumpWhenNamedSuccessorUnkept(keptFlagSlots, skipLabel);
        EmitGeneralRcOwnedSlotDrops([predecessor]);
        Emit(new IrInst.Label(skipLabel));
    }

    private void NoteRefreshCall(Expr.Let let, Expr.Call? call)
    {
        if (call is null)
        {
            return;
        }

        if (!_refreshCallsByLet.TryGetValue(let, out List<Expr.Call>? calls))
        {
            calls = [];
            _refreshCallsByLet[let] = calls;
        }

        calls.Add(call);
    }

    private bool IsKeptNamedSuccessor(TcoContext tco, int index, List<int> flagSlots)
    {
        if (KeptNamedSuccessorOf(tco, index) is not { } kept)
        {
            return false;
        }

        flagSlots.Add(kept.FlagSlot);
        return true;
    }

    private void EmitJumpWhenNamedSuccessorUnkept(List<int> flagSlots, string target)
    {
        foreach (int flagSlot in flagSlots)
        {
            int flagTemp = NewTemp();
            Emit(new IrInst.LoadLocal(flagTemp, flagSlot));
            int zeroTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(zeroTemp, 0));
            int clearTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(clearTemp, flagTemp, zeroTemp));
            Emit(new IrInst.JumpIfFalse(clearTemp, target));
        }
    }

    // The let's name and the names matched or let-bound out of it, transitively, as plain reads
    // (`match lowered with | Lowered { state = next } -> ...`, `let same = lowered`): each a part
    // of the let's value. Null when one of them is also bound anywhere else in the loop's body, or
    // names a parameter, so a read of the name could be another value.
    private HashSet<string>? ProjectionNamesOf(Expr.Let let, Expr body, List<string> parameters)
    {
        HashSet<string> names = new(StringComparer.Ordinal) { let.Name };
        bool grew = true;
        while (grew)
        {
            grew = false;
            foreach (Expr expression in WalkWithoutLambdas(let.Body))
            {
                if (expression is Expr.Let inner && inner.Value is Expr.Var source && names.Contains(source.Name))
                {
                    grew |= names.Add(inner.Name);
                }
                else if (expression is Expr.Match match && match.Value is Expr.Var scrutinee && names.Contains(scrutinee.Name))
                {
                    foreach (MatchCase matchCase in match.Cases)
                    {
                        foreach (string binder in ValueBinderNames(matchCase.Pattern))
                        {
                            grew |= names.Add(binder);
                        }
                    }
                }
            }
        }

        Dictionary<string, int> bindings = new(StringComparer.Ordinal);
        foreach (string parameter in parameters)
        {
            bindings[parameter] = bindings.GetValueOrDefault(parameter) + 1;
        }

        CountBindings(body, bindings);
        return names.All(name => bindings.GetValueOrDefault(name) == 1) && !names.Overlaps(parameters) ? names : null;
    }

    private void CountBindings(Expr body, Dictionary<string, int> bindings)
    {
        Stack<Expr> pending = new();
        pending.Push(body);
        while (pending.Count > 0)
        {
            Expr expression = pending.Pop();
            foreach (string name in BoundNames(expression))
            {
                bindings[name] = bindings.GetValueOrDefault(name) + 1;
            }

            foreach (Expr child in BinderScanChildren(expression))
            {
                pending.Push(child);
            }
        }
    }

    private IEnumerable<string> BoundNames(Expr expression) => expression switch
    {
        Expr.Let let => [let.Name],
        Expr.LetRecursive letRecursive => [letRecursive.Name],
        Expr.LetResult letResult => [letResult.Name],
        Expr.Lambda lambda => [lambda.ParamName],
        RecursiveGroupExpr group => group.Bindings.Select(binding => binding.Name),
        Expr.Match match => match.Cases.SelectMany(matchCase => ValueBinderNames(matchCase.Pattern)),
        Expr.Handle handle => handle.Arms.SelectMany(arm => arm.Parameters.SelectMany(ValueBinderNames)),
        _ => [],
    };

    private static int? LetSlotOf(Binding binding) => binding switch
    {
        Binding.Local local => local.Slot,
        Binding.Scheme scheme => scheme.Slot,
        _ => null,
    };

    // A pattern's binders, without the nullary constructors it names bare (`None`).
    private IEnumerable<string> ValueBinderNames(Pattern pattern)
        => PatternBinderNames(pattern).Where(name => !TryResolveConstructorSymbol(name, GetSpan(pattern), out _));

    private static IEnumerable<Expr> WalkWithoutLambdas(Expr root)
    {
        Stack<Expr> pending = new();
        pending.Push(root);
        while (pending.Count > 0)
        {
            Expr expression = pending.Pop();
            yield return expression;
            if (expression is Expr.Lambda)
            {
                continue;
            }

            foreach (Expr child in BinderScanChildren(expression))
            {
                pending.Push(child);
            }
        }
    }

    private static bool ContainsNode(Expr root, Expr target)
    {
        Stack<Expr> pending = new();
        pending.Push(root);
        while (pending.Count > 0)
        {
            Expr expression = pending.Pop();
            if (ReferenceEquals(expression, target))
            {
                return true;
            }

            foreach (Expr child in BinderScanChildren(expression))
            {
                pending.Push(child);
            }
        }

        return false;
    }
}
