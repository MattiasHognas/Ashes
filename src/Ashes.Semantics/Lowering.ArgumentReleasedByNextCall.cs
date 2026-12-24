using System.Collections.Immutable;
using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// An argument kept behind a call's uncopied arena result need not be kept until the function
/// returns when nothing of it outlives the loop iteration. The result is a tuple the loop body
/// matches (`match bump(range(50)([]))(state) with | (next, x :: _) -> drive(n - 1)(next)(acc + x)`),
/// the callee builds the elements the successors name from its other parameters, and no successor
/// names an element that can hold the argument. The next iteration's call then finds the argument
/// dead, and its slot releases the earlier one before it takes the next.
/// </summary>
public sealed partial class Lowering
{
    private static bool ArgumentReleasedByNextCallEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_ARGUMENTRELEASEDBYNEXTCALL") is null;

    private static readonly ImmutableDictionary<string, FuncKey> NoFunctionScope = ImmutableDictionary.Create<string, FuncKey>(StringComparer.Ordinal);

    private bool TryKeepArgumentUntilNextCall(int temp, TypeRef valueType)
    {
        if (!ArgumentReleasedByNextCallEnabled
            || _tcoCtx is not { Body: { } body } tco
            || _finishingCall is not { } call
            || !ArgumentDiesWithTheIteration(call, body, tco))
        {
            return false;
        }

        string doneLabel = NewLabel("argument_until_next_call_none");
        EmitSkipUnlessReferenceCounted(temp, doneLabel);
        GeneralRcOwnedSlot held = new(NewLocal(), new TypeRef.TList(valueType), Loop: null, Branches: [], HandedOwnersOf: _finishingCallResultTemp);
        EmitGeneralRcOwnedSlotDrops([held]);
        int emptyTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(emptyTemp, 0));
        int cellTemp = NewTemp();
        Emit(new IrInst.Alloc(cellTemp, 16, RuntimeManaged: true));
        Emit(new IrInst.StoreMemOffset(cellTemp, 0, temp));
        Emit(new IrInst.StoreMemOffset(cellTemp, 8, emptyTemp));
        Emit(new IrInst.StoreLocal(held.Slot, cellTemp));
        Emit(new IrInst.Label(doneLabel));
        _generalRcOwnedSlots.Add(held);
        return true;
    }

    // Whether no successor of the loop can hold a part of a fresh argument of the call. A fresh
    // argument is never a bare name, so every parameter given any other expression is followed.
    private bool ArgumentDiesWithTheIteration(Expr.Call call, Expr body, TcoContext tco)
    {
        List<Expr> arguments = [];
        Expr root = CollectCallArgs(call, arguments);
        if (FindMatchOnScrutinee(body, call) is not { } match
            || !TryResolveKnownFunctionLabel(root, out string label)
            || !_functionKeyByLabel.TryGetValue(label, out FuncKey function)
            || !_maFuncs.TryGetValue(function, out var callee)
            || arguments.Count != callee.Params.Count
            || _maNestedRecursive.ContainsKey(function))
        {
            return false;
        }

        HashSet<string> followed = new(StringComparer.Ordinal);
        for (int index = 0; index < arguments.Count; index++)
        {
            if (arguments[index] is not Expr.Var)
            {
                followed.Add(callee.Params[index]);
            }
        }

        IReadOnlyDictionary<string, FuncKey> scope = _maFunctionScopes.GetValueOrDefault(function) ?? NoFunctionScope;
        SuccessorWalk walk = new(match, tco, element => ElementMayHold(callee.Body, element, followed, scope, 0));
        return !SuccessorMayHold(body, new HashSet<string>(StringComparer.Ordinal), walk, 0) && walk.Reached;
    }

    private sealed record SuccessorWalk(Expr.Match Match, TcoContext Loop, Func<int, bool> ElementHolds)
    {
        public bool Reached { get; set; }
    }

    // Whether element `index` of the tuple an expression evaluates to may hold any of the names'
    // values or parts; a tuple not built in sight is asked as a whole.
    private bool ElementMayHold(Expr expression, int index, HashSet<string> tainted, IReadOnlyDictionary<string, FuncKey> scope, int depth)
    {
        if (depth > 200)
        {
            return true;
        }

        int next = depth + 1;
        switch (expression)
        {
            case Expr.TupleLit tuple when index < tuple.Elements.Count:
                return MayHold(tuple.Elements[index], tainted, scope, next);
            case Expr.Let let:
                return ElementMayHold(let.Body, index, WithBinders(tainted, [let.Name], MayHold(let.Value, tainted, scope, next)), RemoveFuncNames(scope, [let.Name]), next);
            case Expr.If conditional:
                return ElementMayHold(conditional.Then, index, tainted, scope, next) || ElementMayHold(conditional.Else, index, tainted, scope, next);
            case Expr.Match match:
                bool scrutineeHolds = MayHold(match.Value, tainted, scope, next);
                return match.Cases.Any(matchCase =>
                {
                    HashSet<string> binders = PatternBinderNames(matchCase.Pattern);
                    return ElementMayHold(matchCase.Body, index, WithBinders(tainted, binders, scrutineeHolds), RemoveFuncNames(scope, binders), next);
                });
            default:
                return MayHold(expression, tainted, scope, next);
        }
    }

    // Follows the loop body's tail positions to the match on the call, then the names its patterns
    // bind to elements that can hold the argument, to each self call's heap arguments.
    private bool SuccessorMayHold(Expr expression, HashSet<string> tainted, SuccessorWalk walk, int depth)
    {
        if (depth > 200)
        {
            return true;
        }

        int next = depth + 1;
        switch (expression)
        {
            case Expr.Let let:
                return ExprMentionsName(let.Value, walk.Loop.SelfName, 0)
                    || SuccessorMayHold(let.Body, WithBinders(tainted, [let.Name], MayHold(let.Value, tainted, NoFunctionScope, next)), walk, next);
            case Expr.If conditional:
                return SuccessorMayHold(conditional.Then, tainted, walk, next) || SuccessorMayHold(conditional.Else, tainted, walk, next);
            case Expr.Match match when ReferenceEquals(match, walk.Match):
                walk.Reached = true;
                return match.Cases.Any(matchCase => SuccessorMayHold(matchCase.Body, WithElementBinders(tainted, matchCase.Pattern, walk), walk, next));
            case Expr.Match match:
                bool scrutineeHolds = MayHold(match.Value, tainted, NoFunctionScope, next);
                return match.Cases.Any(matchCase => SuccessorMayHold(matchCase.Body, WithBinders(tainted, PatternBinderNames(matchCase.Pattern), scrutineeHolds), walk, next));
            case Expr.Call:
                return SelfCallMayHold(expression, tainted, walk, next);
            default:
                return ExprMentionsName(expression, walk.Loop.SelfName, 0);
        }
    }

    private HashSet<string> WithElementBinders(HashSet<string> tainted, Pattern pattern, SuccessorWalk walk)
    {
        if (pattern is not Pattern.Tuple tuple)
        {
            return WithBinders(tainted, PatternBinderNames(pattern), bindersHold: true);
        }

        HashSet<string> result = tainted;
        for (int index = 0; index < tuple.Elements.Count; index++)
        {
            result = WithBinders(result, PatternBinderNames(tuple.Elements[index]), walk.ElementHolds(index));
        }

        return result;
    }

    private bool SelfCallMayHold(Expr call, HashSet<string> tainted, SuccessorWalk walk, int depth)
    {
        List<Expr> arguments = [];
        Expr root = CollectCallArgs(call, arguments);
        if (arguments.Count != walk.Loop.ParamCount || !IsTcoSelfCallRoot(root, walk.Loop))
        {
            return ExprMentionsName(call, walk.Loop.SelfName, 0);
        }

        for (int index = 0; index < arguments.Count; index++)
        {
            bool scalar = walk.Loop.ParamTypes.TryGetValue(index, out TypeRef? type) && CanArenaReset(Prune(type));
            if (!scalar && MayHold(arguments[index], tainted, NoFunctionScope, depth))
            {
                return true;
            }
        }

        return false;
    }
}
