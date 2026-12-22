using Ashes.Frontend;

namespace Ashes.Semantics;

// A loop that keeps the closures it builds (`let r = shout(text(i)) in keep(i - 1)(r :: acc)`), their
// type one the closure data gate declines. The arena closure in the accumulator captured the fresh
// argument, so the back edge must keep the argument (Lowering.ParkedStageArgumentReach.cs), and the
// next iteration forgot it: one string or list was left behind each time. The closure is built over
// the argument's arena copy instead, which lives as long as the closure does, and the argument is
// released at the call, as outside a loop (Lowering.EscapingLetFreshClosureArgument.cs)
// (GRC_NO_LOOPKEPTCLOSUREARGUMENT).
//
// The copy must not cost more than the iteration's own work, so only an argument this iteration built
// is copied: a string or a call of functions from outside the loop on scalars and literals alone. It
// shares nothing with the accumulator or a value threaded through the loop. A closure used within the
// iteration only is left as it is: its argument is released at the back edge.
public sealed partial class Lowering
{
    private static bool LoopKeptClosureArgumentEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_LOOPKEPTCLOSUREARGUMENT") is null;

    // The calls whose closure the loop being lowered hands to a parameter that may hold it.
    private readonly HashSet<Expr.Call> _loopKeptClosureCalls = new(ReferenceEqualityComparer.Instance);

    private List<Expr.Call> EnterLoopKeptLetCalls(Expr.Let let)
    {
        List<Expr.Call> added = [];
        if (LoopKeptClosureArgumentEnabled
            && GeneralRcEnabled
            && _tcoCtx is { Body: { } body } tco
            && let.Value is Expr.Call
            && CollectSelfCallPositionsMentioning(
                tco.SelfName,
                tco.ParamNames,
                body,
                CollectDerivedNames(body, [let.Name], tco.ParamNames, tco.FlowPolicy),
                tco.FlowPolicy).Any(position => LoopParameterMayHoldClosure(tco, position)))
        {
            CollectEscapingValueCalls(let.Value, added, 0);
            _escapingLetValueCalls.ExceptWith(added);
            _loopKeptClosureCalls.UnionWith(added);
        }

        return added;
    }

    private bool LoopParameterMayHoldClosure(TcoContext tco, int position)
        => !tco.ParamTypes.TryGetValue(position, out TypeRef? type)
            || ContainsUnresolvedLayoutType(Prune(type), [])
            || ResultTypeMayHoldClosure(type, new HashSet<string>(StringComparer.Ordinal));

    // The call's closure is bound by such a let, or built inside the successor argument itself.
    private bool LoopKeepsClosureOf(Expr.Call call)
        => LoopKeptClosureArgumentEnabled
            && _tcoCtx is { } tco
            && (_loopKeptClosureCalls.Contains(call)
                || (_tcoArgumentDestination is { } destination
                    && ReferenceEquals(destination.Loop, tco)
                    && LoopParameterMayHoldClosure(tco, tco.ParamSlots.IndexOf(destination.Slot))));

    private bool IsBuiltThisIteration(Expr expression, int depth)
    {
        if (depth > 64)
        {
            return false;
        }

        switch (expression)
        {
            case Expr.StrLit:
                return true;
            case Expr.ListLit list:
                return list.Elements.All(element => IsBuiltThisIteration(element, depth + 1));
            case Expr.Add add:
                return IsBuiltThisIteration(add.Left, depth + 1) && IsBuiltThisIteration(add.Right, depth + 1);
            case Expr.Call:
                List<Expr> arguments = [];
                return IsCalleeFromOutsideLoop(CollectCallArgs(expression, arguments))
                    && arguments.TrueForAll(argument => IsBuiltThisIteration(argument, depth + 1));
            default:
                return IsScalarExpression(expression, depth);
        }
    }

    // A function the loop reads from its environment or by its module: whatever it captured was there
    // before the loop and is the same in every iteration, where a function bound in the loop's body
    // may have captured the accumulator.
    private bool IsCalleeFromOutsideLoop(Expr callee)
        => callee is Expr.QualifiedVar
            || (callee is Expr.Var variable
                && (Lookup(variable.Name) is Binding.Env or Binding.EnvScheme
                    || (TryResolveKnownFunctionLabel(variable, out string label)
                        && _topLevelFunctionRefs.TryGetValue(variable.Name, out (string Label, TypeScheme Scheme) topLevel)
                        && string.Equals(topLevel.Label, label, StringComparison.Ordinal))));
}
