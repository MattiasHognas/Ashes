using Ashes.Frontend;

namespace Ashes.Semantics;

// A let bound to a closure built over a fresh argument and returned inside an aggregate (`let r =
// shout(joinAll(..)) in (r, n)`, `let g = countOf(build(n)) in if c then f else g` one let further
// in), the closure's type being one the closure data gate declines. The arena closure captured the
// argument, the aggregate holds the closure, and neither releases anything, so the argument waited in
// an owned slot the result keeps from being released: the whole argument was left behind at every
// call. A let's owner passed to such a call is handed over as its arena copy
// (Lowering.EscapingLetClosureArgumentArenaCopy.cs); a fresh argument is too, and is released
// right there. The copy costs what producing the argument did; a cell consed onto a longer list is
// not copied. A closure that is the function's own result has its argument released behind the
// result's copy and keeps it (GRC_NO_ESCAPINGLETFRESHCLOSUREARGUMENT).
public sealed partial class Lowering
{
    private static bool EscapingLetFreshClosureArgumentEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ESCAPINGLETFRESHCLOSUREARGUMENT") is null;

    // The calls whose closure an aggregate returned by the function may hold.
    private readonly HashSet<Expr.Call> _aggregateHeldClosureCalls = new(ReferenceEqualityComparer.Instance);

    // The lets on the way to such a call's value (`let r = (let g = .. in g) in (r, n)`): their
    // binding escapes with the aggregate as well.
    private readonly HashSet<Expr.Let> _aggregateHeldLets = new(ReferenceEqualityComparer.Instance);

    private void NoteAggregateHeldClosureCalls(Expr.Let let, List<Expr.Call> calls)
    {
        bool chained = _aggregateHeldLets.Remove(let);
        if (!EscapingLetFreshClosureArgumentEnabled
            || !(chained ? TerminalReturnsBinding(let.Body, let.Name, 0) : TerminalHoldsBindingInAggregate(let.Body, let.Name, 0)))
        {
            return;
        }

        _aggregateHeldClosureCalls.UnionWith(calls);
        CollectTerminalLets(let.Value, 0);
    }

    private void CollectTerminalLets(Expr expression, int depth)
    {
        if (depth > 16)
        {
            return;
        }

        switch (expression)
        {
            case Expr.Let let:
                _aggregateHeldLets.Add(let);
                CollectTerminalLets(let.Body, depth + 1);
                break;
            case Expr.If conditional:
                CollectTerminalLets(conditional.Then, depth + 1);
                CollectTerminalLets(conditional.Else, depth + 1);
                break;
            case Expr.Match match:
                foreach (MatchCase matchCase in match.Cases)
                {
                    CollectTerminalLets(matchCase.Body, depth + 1);
                }

                break;
        }
    }

    // A constructor applied to the closure (`Some(r)`, `Held(r)(n)`) returns it as a tuple does, alone or
    // inside another aggregate (GRC_NO_CONSTRUCTORHELDCLOSUREARGUMENT).
    private static bool ConstructorHeldClosureArgumentEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CONSTRUCTORHELDCLOSUREARGUMENT") is null;

    private bool ConstructorHoldsBinding(Expr expression, string name, int depth)
    {
        if (!ConstructorHeldClosureArgumentEnabled || depth > 16)
        {
            return false;
        }

        IEnumerable<Expr> parts = expression switch
        {
            Expr.Call call when IsConstructorApplication(call, out List<Expr> arguments) => arguments,
            Expr.Cons or Expr.ListLit or Expr.TupleLit or Expr.RecordLit => EnumerateChildren(expression),
            _ => [],
        };
        bool constructor = expression is Expr.Call;
        return parts.Any(part => (constructor && TerminalReturnsBinding(part, name, depth + 1)) || ConstructorHoldsBinding(part, name, depth + 1));
    }

    private bool TerminalHoldsBindingInAggregate(Expr expression, string name, int depth)
        => depth <= 16 && expression switch
        {
            Expr.Let let => !string.Equals(let.Name, name, StringComparison.Ordinal) && TerminalHoldsBindingInAggregate(let.Body, name, depth + 1),
            Expr.If conditional => TerminalHoldsBindingInAggregate(conditional.Then, name, depth + 1) || TerminalHoldsBindingInAggregate(conditional.Else, name, depth + 1),
            Expr.Match match => match.Cases.Any(matchCase => TerminalHoldsBindingInAggregate(matchCase.Body, name, depth + 1)),
            Expr.Cons or Expr.ListLit or Expr.TupleLit or Expr.RecordLit => TerminalReturnsBinding(expression, name, depth) || ConstructorHoldsBinding(expression, name, depth),
            Expr.Call => ConstructorHoldsBinding(expression, name, depth),
            _ => false,
        };

    // The element of a tuple, list literal or constructor being lowered.
    private Expr? _aggregateElement;

    private T AsAggregateElement<T>(Expr element, Func<T> lower)
    {
        Expr? outer = _aggregateElement;
        _aggregateElement = element;
        try
        {
            return lower();
        }
        finally
        {
            _aggregateElement = outer;
        }
    }

    // The call is written in the aggregate itself (`Some(countOf(build(n)))`, no let). Only for an
    // argument made from scalars and literals, which shares nothing with a longer value
    // (GRC_NO_AGGREGATEELEMENTCLOSUREARGUMENT).
    private bool IsAggregateElementCall(Expr.Call call)
    {
        Expr? element = Environment.GetEnvironmentVariable("GRC_NO_AGGREGATEELEMENTCLOSUREARGUMENT") is null && _aggregateElement is { } current
            ? StripOrSelf(current)
            : null;
        while (element is Expr.Call application)
        {
            if (ReferenceEquals(application, call))
            {
                return true;
            }

            element = application.Func;
        }

        return false;
    }

    // A function written `shout (s) = given (u) -> ..` counts as declaring both parameters, so the call
    // is a partial application of it as well: its closure keeps the argument all the same.
    private bool TryCopyFreshArgumentOfAggregateHeldClosure(Expr.Call call, Expr argument, int argumentTemp, TypeRef argumentType, TypeRef finalResultType, out int copyTemp)
    {
        NoteOwnedStringArgumentOfEscapingLet(call, argument, argumentTemp, argumentType, finalResultType);
        copyTemp = argumentTemp;
        TypeRef type = Prune(argumentType);
        if (!(_tcoCtx is null
                ? _aggregateHeldClosureCalls.Contains(call) || (IsAggregateElementCall(call) && IsBuiltThisIteration(argument, 0))
                : LoopKeepsClosureOf(call) && IsBuiltThisIteration(argument, 0))
            || !DeclinedClosureArgumentArenaCopyEnabled
            || _inCoroutineBody
            || argument is Expr.Var or Expr.Cons
            || !IsDeclinedClosureResult(finalResultType, admitsOpenType: true)
            || !ArgumentArenaCopySharesNothing(type))
        {
            return false;
        }

        GeneralRcOwnedSlot? ownedSlot = OwnedSlotOfCallArgument(argument, argumentTemp);
        if (ownedSlot is null && !IsFreshRuntimeArgument(argument, argumentTemp))
        {
            return false;
        }

        copyTemp = EmitSoleOwnerArgumentCopy(argumentTemp, type, ownedSlot);
        return true;
    }

    // An argument that alone owns its cells is copied and released: the copy costs what building it
    // did. One sharing a cell with another value (`push("q")(big)`, one new cell over a list the
    // caller keeps) was built for less, and copied at every call it used memory quadratic in the
    // number of calls: it is passed as it is, its reference unreleased (GRC_NO_SOLEOWNERCOPY).
    private int EmitSoleOwnerArgumentCopy(int argumentTemp, TypeRef type, GeneralRcOwnedSlot? ownedSlot)
    {
        int passedSlot = NewLocal();
        Emit(new IrInst.StoreLocal(passedSlot, argumentTemp));
        string doneLabel = NewLabel("closure_argument_passed");
        EmitSkipUnlessReferenceCounted(argumentTemp, doneLabel);
        EmitSkipUnlessSoleOwner(argumentTemp, type, doneLabel);
        Emit(new IrInst.StoreLocal(passedSlot, EmitSharesNothingArenaCopy(argumentTemp, type)));
        EmitRuntimeManagedChildDrop(argumentTemp, type);
        if (ownedSlot is not null)
        {
            int zeroTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(zeroTemp, 0));
            Emit(new IrInst.StoreLocal(ownedSlot.Slot, zeroTemp));
        }

        Emit(new IrInst.Label(doneLabel));
        int passedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(passedTemp, passedSlot));
        return passedTemp;
    }

    // A program none of whose function types is admitted was given back as first lowered, before any
    // type was known to be declined, so the rules for declined types never reached it. A lowering in
    // which one of them applied is kept as one relying on an admission is; it admits nothing, so
    // no label can disagree with it (GRC_NO_DECLINEDONLYLOWERINGKEPT).
    private bool _reliedOnDeclinedClosureType;

    // A closure that never reads its argument has an open type (`(n, delayList(churn(4)([])))`), which no
    // counted data holds either. Only a fresh argument that alone owns its cells is copied for one: a
    // named owner may be one new cell over a list the caller keeps, copied whole at every call
    // (GRC_NO_OPENDECLINEDCLOSURERESULT).
    private static bool OpenDeclinedClosureResultEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_OPENDECLINEDCLOSURERESULT") is null;

    private bool IsDeclinedClosureResult(TypeRef finalResultType, bool admitsOpenType = false)
    {
        if (_closureLabelFacts is null
            || ResolveTypeDeep(finalResultType) is not TypeRef.TFun function
            || (HasFreeTypeVariables(function) && !(admitsOpenType && OpenDeclinedClosureResultEnabled))
            || ContainsUnresolvedLayoutType(function, [])
            || IsClosureTypeAdmitted(function))
        {
            return false;
        }

        _reliedOnDeclinedClosureType |= Environment.GetEnvironmentVariable("GRC_NO_DECLINEDONLYLOWERINGKEPT") is null;
        return true;
    }
}
