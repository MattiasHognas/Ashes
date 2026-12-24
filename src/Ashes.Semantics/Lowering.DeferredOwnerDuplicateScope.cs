namespace Ashes.Semantics;

// The pattern-owner duplicate sets are kept per function, keyed by the function's temp ownership
// table. Splicing a function's deferred back-edge placeholders (ResolveDeferredTcoResetsInFunction)
// runs with a fresh table, so the back edge's copy of a cons successor saw none of the duplicates
// the body had recorded: a pattern owner's duplicate an arena cell stored stayed a retain that no
// release balanced, though the copy took a reference of its own. The splice therefore reads the
// sets under the key the function's body lowering used (`GRC_NO_DEFERREDOWNERDUPSCOPE`).
public sealed partial class Lowering
{
    private readonly Dictionary<string, object> _patternOwnerDuplicateScopeByLabel = new(StringComparer.Ordinal);

    private object? _patternOwnerDuplicateScope;

    private static bool DeferredOwnerDuplicateScopeEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_DEFERREDOWNERDUPSCOPE") is null;

    private object PatternOwnerDuplicateScopeKey => _patternOwnerDuplicateScope ?? _tempOwnershipFacts;

    // Called as a function is added, while its body's temp ownership table is still current.
    private void RecordPatternOwnerDuplicateScope(string label)
    {
        if (DeferredOwnerDuplicateScopeEnabled
            && (_patternOwnerAggregateDuplicatesByFunction.ContainsKey(_tempOwnershipFacts)
                || _releasedPatternOwnerDuplicatesByFunction.ContainsKey(_tempOwnershipFacts)
                || _patternOwnerDuplicateHolderSlotsByFunction.ContainsKey(_tempOwnershipFacts)
                || BodyNotedSlotOwnedHeads(_tempOwnershipFacts)
                || BodyNotedDemotedCountedJoinArms(_tempOwnershipFacts)))
        {
            _patternOwnerDuplicateScopeByLabel[label] = _tempOwnershipFacts;
        }
    }

    // A head tuple's duplicate the back edge's copy has already withdrawn (its retain made an
    // identity) holds no reference for the late release after the copy to give back.
    private bool WithdrawnByBackEdgeCopy(int temp)
    {
        if (!DeferredOwnerDuplicateScopeEnabled)
        {
            return false;
        }

        int index = FindLastInstruction(instruction => instruction is IrInst.RcDup duplicate && duplicate.Target == temp);
        return index >= 0 && _inst[index] is IrInst.RcDup { RuntimeManaged: false };
    }

    private object? EnterPatternOwnerDuplicateScope(string label)
    {
        object? saved = _patternOwnerDuplicateScope;
        if (DeferredOwnerDuplicateScopeEnabled && _patternOwnerDuplicateScopeByLabel.TryGetValue(label, out object? scope))
        {
            _patternOwnerDuplicateScope = scope;
        }

        return saved;
    }
}
