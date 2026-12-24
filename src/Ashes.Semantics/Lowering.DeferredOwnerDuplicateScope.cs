using System.Diagnostics;

namespace Ashes.Semantics;

// The pattern-owner duplicate sets and the notes lowering takes about a temp
// (Lowering.FunctionScopedTempNotes.cs) are kept per function, keyed by the function's temp ownership
// table. Splicing a function's deferred back-edge placeholders (ResolveDeferredTcoResetsInFunction)
// runs with a fresh table, so the back edge's copy of a cons successor saw none of the duplicates
// the body had recorded: a pattern owner's duplicate an arena cell stored stayed a retain that no
// release balanced, though the copy took a reference of its own. The splice therefore reads the
// sets and notes under the key the function's body lowering used (`GRC_NO_DEFERREDOWNERDUPSCOPE`).
// The key is recorded for every function with something to splice, whether or not a set holds
// anything under it: a rule reading a set the recording did not know of was told that nothing
// had been noted.
public sealed partial class Lowering
{
    private readonly Dictionary<string, object> _patternOwnerDuplicateScopeByLabel = new(StringComparer.Ordinal);

    private object? _patternOwnerDuplicateScope;

    private static bool DeferredOwnerDuplicateScopeEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_DEFERREDOWNERDUPSCOPE") is null;

    private object PatternOwnerDuplicateScopeKey => _patternOwnerDuplicateScope ?? _tempOwnershipFacts;

    // Called as a function is added, while its body's temp ownership table is still current. A
    // function without a placeholder is not spliced, and its table is not kept for it.
    private void RecordPatternOwnerDuplicateScope(IrFunction function)
    {
        if (DeferredOwnerDuplicateScopeEnabled
            && (function.Instructions.Exists(instruction => instruction is IrInst.TcoResetPending or IrInst.CallResultCopyOutPending)
                || HasTakenOverAnchor(function.Instructions)))
        {
            _patternOwnerDuplicateScopeByLabel[function.Label] = _tempOwnershipFacts;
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
        if (DeferredOwnerDuplicateScopeEnabled)
        {
            bool recorded = _patternOwnerDuplicateScopeByLabel.TryGetValue(label, out object? scope);
            Debug.Assert(recorded, $"The back edges of '{label}' are spliced without the notes its body took.");
            _patternOwnerDuplicateScope = scope ?? saved;
        }

        return saved;
    }
}
