using Ashes.Frontend;

namespace Ashes.Semantics;

// Which captures of a closure the compiler gave no environment normalizer are pointers to values that
// may die before a counted copy of the closure does. A build with ASHES_RC_POISON checks them where
// such a closure is copied onto the counted heap: the copy takes the words as they are.
public sealed partial class Lowering
{
    private static readonly bool ChecksUncopiedClosureCaptures =
        Environment.GetEnvironmentVariable("ASHES_RC_POISON") is "1" or "2";

    private readonly Dictionary<string, List<(int Offset, TypeRef Type)>> _closurePointerCaptures = new(StringComparer.Ordinal);

    private void RecordClosurePointerCaptures(string closureLabel, IReadOnlyList<string> captures)
    {
        if (!ChecksUncopiedClosureCaptures)
        {
            return;
        }

        List<(int, TypeRef)> pointers = [];
        for (int index = 0; index < captures.Count; index++)
        {
            string capture = captures[index];
            if (Lookup(capture) is { } binding
                && !IsTopLevelFunctionCapture(capture)
                && !IsTopLevelValueCapture(capture, binding)
                && !_topLevelPartialStages.Contains(capture)
                && !capture.StartsWith("__trait_", StringComparison.Ordinal)
                && !_traitDictionaryParameterMetadata.ContainsKey(capture)
                && !_borrowedTraitDictionaryBindings.Contains(capture)
                && !_selectedTraitMethodBindings.Contains(capture))
            {
                pointers.Add((index * 8, binding.Type));
            }
        }

        _closurePointerCaptures[closureLabel] = pointers;
    }

    // A value a top-level declaration names lives as long as the program.
    private bool IsTopLevelValueCapture(string capture, Binding binding)
        => binding.DefinitionSpan is { } definition
            && definition != default
            && _topLevelScopeStack.Any(scope => scope.TryGetValue(capture, out Binding? top) && top.DefinitionSpan == definition);

    // The declarations a top-level function split at a strict prefix gets beside it (DescribeStrictStage)
    // live as long as the program like any other, but have no place in the source to be known by. The
    // names are unique in a program, and a function split inside an expression or another function is not
    // noted: its closures go with that region.
    private readonly HashSet<string> _topLevelPartialStages = new(StringComparer.Ordinal);

    private void NoteTopLevelPartialStage(TopLevelItem item)
    {
        if (ChecksUncopiedClosureCaptures
            && item is TopLevelItem.LetDecl declaration
            && declaration.Name.StartsWith("$partial_", StringComparison.Ordinal))
        {
            _topLevelPartialStages.Add(declaration.Name);
        }
    }

    // By closure label, the environment offsets to check; a type still unresolved says nothing.
    private Dictionary<string, IReadOnlyList<int>> UncopiedClosurePointerCaptures()
    {
        Dictionary<string, IReadOnlyList<int>> uncopied = new(StringComparer.Ordinal);
        foreach ((string label, List<(int Offset, TypeRef Type)> captures) in _closurePointerCaptures)
        {
            List<int> offsets = [.. captures
                .Where(capture => ResolveTypeDeep(capture.Type) is not (TypeRef.TVar or TypeRef.TTypeParam) and { } type && !CanArenaReset(type))
                .Select(capture => capture.Offset)];
            if (offsets.Count > 0 && !_runtimeManagedClosureNormalizerLabels.ContainsKey(label))
            {
                uncopied[label] = offsets;
            }
        }

        return uncopied;
    }

    // The counted copy of a static-evidence chain's closure result, kept in an owned slot
    // (NormalizeStaticEvidenceResult): the value read from the slot is not taken for a counted one, so
    // the function, its callers and a loop holding it keep the region the result was made in, as they do
    // for the arena closure itself, and whatever the copy or a closure in it captured from that region
    // lives as long as the copy does. The slot only releases the cells of the copy.
    private IrInst.CopyOutClosure EvidenceResultCopy(int copyTemp, int resultTemp)
        => new(copyTemp, resultTemp, RuntimeManaged: true, IrInst.CopyOutPurpose.RcNormalization)
        {
            SourceRegionKept = ChecksUncopiedClosureCaptures
                && (GeneralRcEnabled ? StaticEvidenceClosureSlotEnabled : EvidenceCopyRegionKeptOutsideContractEnabled),
        };

    // The counted copy of a closure result a caller asked for whole. Where the closure's type is kept
    // out of counted data, the function, its callers and a loop holding the copy keep the region the
    // result was made in, as they do for an arena closure of that type: `let f = mk(n) in given (u) ->
    // f(u) + "!"`, where `mk`'s closure captured a local function with a trait requirement, is copied
    // with a copy of `f` that still names that function's own closure.
    private IrInst.CopyOutClosure ClosureResultCopy(int copyTemp, int resultTemp, TypeRef resultType)
        => new(copyTemp, resultTemp, RuntimeManaged: true, IrInst.CopyOutPurpose.RcNormalization)
        {
            SourceRegionKept = ChecksUncopiedClosureCaptures
                && Prune(resultType) is TypeRef.TFun function
                && !IsClosureTypeAdmitted(function),
        };

    // A function outside the general contract (one a parallel worker may run, say) makes the same copy
    // and has no owned slot for it. Its region is kept there too: a scope, a function exit and a back
    // edge reset by the type of their value, never because a closure in it is counted, and a closure
    // never crosses a fork (a thunk yielding one runs on the forking thread)
    // (GRC_NO_EVIDENCECOPYREGIONKEPTOUTSIDECONTRACT).
    private static bool EvidenceCopyRegionKeptOutsideContractEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_EVIDENCECOPYREGIONKEPTOUTSIDECONTRACT") is null;

    // A copy the lowering drops again when it shares what the original captured is not checked for it.
    private void NoteSharedCaptureCopyDeclined(int copyTemp)
    {
        if (!ChecksUncopiedClosureCaptures)
        {
            return;
        }

        int index = _inst.FindLastIndex(instruction => instruction is IrInst.CopyOutClosure copy && copy.DestTemp == copyTemp);
        if (index >= 0)
        {
            _inst[index] = (IrInst.CopyOutClosure)_inst[index] with { DeclinedWhenShared = true };
        }
    }
}
