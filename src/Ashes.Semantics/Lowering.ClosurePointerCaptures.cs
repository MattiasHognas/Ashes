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
