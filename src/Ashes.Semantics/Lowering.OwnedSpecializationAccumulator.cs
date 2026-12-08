using Ashes.Frontend;

namespace Ashes.Semantics;

// The counted reuse specialization under general reference counting. A loop parameter the loop
// hands to a specializable rewriter (`go` of a trie upsert, `Map.set`) is placed on the counted heap
// like any other loop parameter: the loop's entry owns a reference to it (adopting a transferred
// one, retaining or copying a borrowed one), and the slot holds an owned reference ever after. A
// tail self-call whose argument is the rewriter's call on that parameter hands the reference over
// to the specialization, which consumes it: a unique cell is rewritten in place, a shared one is
// released after its used children are retained for a counted copy. The call's result is an owned
// counted value, the successor, and the back edge releases no predecessor: the specialization
// already did. Without this the ordinary call runs, which takes the parameter borrowed and copies
// the path it rebuilds, and the back edge releases the old version
// (`GRC_NO_OWNEDSPECACCUMULATOR`).
//
// The shape is checked before the body is lowered: the parameter is read by the rewriter only as
// the tail self-call's argument at its own position, and every tail self-call passes either the
// parameter itself or that call there. Any other shape keeps the ordinary call.
public sealed partial class Lowering
{
    private static bool OwnedSpecializationAccumulatorRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_OWNEDSPECACCUMULATOR") is null;

    // The results of specialization calls that consumed the owned loop parameter they were given.
    private readonly Dictionary<TcoContext, HashSet<int>> _ownedAccumulatorSpecializationResults =
        new(ReferenceEqualityComparer.Instance);

    private bool IsOwnedAccumulatorSpecializationResult(TcoContext tco, int temp)
        => _ownedAccumulatorSpecializationResults.TryGetValue(tco, out HashSet<int>? results)
            && results.Contains(temp);

    private bool OwnedSpecializationAccumulatorsActive =>
        GeneralRcEnabled && CountedReuseSpecializationEnabled && OwnedSpecializationAccumulatorRuleEnabled;

    /// <summary>
    /// Whether loop parameter <paramref name="accumulator"/> has the shape whose specialization call
    /// can consume its owned reference: every call of <paramref name="rewriter"/> on it is the tail
    /// self-call's argument at the parameter's own position, and every tail self-call passes the
    /// parameter there, or such a call.
    /// </summary>
    private bool HasOwnedSpecializationAccumulatorShape(Expr.Lambda lambda, TcoContext tco, string accumulator, string rewriter)
    {
        int ordinal = tco.ParamNames.IndexOf(accumulator);
        if (ordinal < 0 || tco.SelfName is not { Length: > 0 } selfName)
        {
            return false;
        }

        int rewriterCalls = 0;
        int consumingSelfCalls = 0;
        foreach (Expr? node in EnumerateFlowNodes(GetInnermostBody(lambda)))
        {
            if (node is null)
            {
                return false;
            }

            if (node is not Expr.Call call)
            {
                continue;
            }

            List<Expr> arguments = [];
            Expr root = CollectCallArgs(call, arguments);
            if (IsRewriterCallOn(root, arguments, rewriter, accumulator))
            {
                rewriterCalls++;
                continue;
            }

            if (root is not Expr.Var self
                || !string.Equals(self.Name, selfName, StringComparison.Ordinal)
                || arguments.Count != tco.ParamNames.Count)
            {
                continue;
            }

            Expr passed = arguments[ordinal];
            if (passed is Expr.Var same && string.Equals(same.Name, accumulator, StringComparison.Ordinal))
            {
                continue;
            }

            List<Expr> passedArguments = [];
            if (passed is not Expr.Call passedCall
                || !IsRewriterCallOn(CollectCallArgs(passedCall, passedArguments), passedArguments, rewriter, accumulator))
            {
                return false;
            }

            consumingSelfCalls++;
        }

        return rewriterCalls == consumingSelfCalls;
    }

    private bool IsRewriterCallOn(Expr root, List<Expr> arguments, string rewriter, string accumulator)
        => arguments.Count > 0
            && arguments[^1] is Expr.Var argument
            && string.Equals(argument.Name, accumulator, StringComparison.Ordinal)
            && ResolveSpecializableCalleeName(root) is { } name
            && string.Equals(name, rewriter, StringComparison.Ordinal);

    // Under general reference counting a specialization call is taken only when it can consume an
    // owned reference: the accumulator is a loop parameter placed on the counted heap.
    private bool CanHandOwnedAccumulatorToSpecialization(Expr accumulator)
        => OwnedSpecializationAccumulatorsActive
            && accumulator is Expr.Var variable
            && _linearSpecializationAccumulators.Contains(variable.Name)
            && _tcoCtx is { } tco
            && Lookup(variable.Name) is Binding.Local local
            && tco.IsRuntimeManagedSlot(local.Slot);

    // The call consumed the accumulator's reference and returns an owned counted value.
    private void RecordOwnedAccumulatorSpecializationResult(Expr accumulator, int resultTemp, TypeRef resultType)
    {
        if (!CanHandOwnedAccumulatorToSpecialization(accumulator))
        {
            return;
        }

        if (_tcoCtx is not { } tco)
        {
            return;
        }

        if (!_ownedAccumulatorSpecializationResults.TryGetValue(tco, out HashSet<int>? results))
        {
            results = [];
            _ownedAccumulatorSpecializationResults[tco] = results;
        }

        results.Add(resultTemp);
        RecordCallResultTempOwnership(resultTemp, Prune(resultType), runtimeManagedResult: true, normalizedRuntimeManagedResult: false, BuiltinRegistry.BytesOwnershipProvenance.Unknown);
    }

    // An accumulator of the checked shape placed on the counted heap needs no entry copy: the
    // loop's entry already owns a reference to it.
    private bool TryAdmitOwnedSpecializationAccumulator(Expr.Lambda lambda, TcoContext tco, string accumulator, string rewriter)
    {
        if (!OwnedSpecializationAccumulatorsActive
            || !_scopes.Peek().TryGetValue(accumulator, out Binding? binding)
            || binding is not Binding.Local local
            || !tco.IsRuntimeManagedSlot(local.Slot)
            || Lookup(rewriter) is not { } rewriterBinding
            || !_specializableFunctions.TryGetValue(rewriter, out (Expr.Lambda Lambda, string LinearParam, int ArgCount) specialization)
            || NthCurriedArgType(Prune(rewriterBinding.Type), specialization.ArgCount - 1) is not { } accumulatorType
            || !IsSpecializationAccumulatorShape(accumulatorType)
            || !HasOwnedSpecializationAccumulatorShape(lambda, tco, accumulator, rewriter))
        {
            return false;
        }

        _linearSpecializationAccumulators.Add(accumulator);
        return true;
    }
}
