namespace Ashes.Semantics;

// A generic function made a partial-only type copy candidate is still lowered, and its stages make
// closures whose captures have quantified types. When every read of the function is the root of a
// call routed to a copy, the generic closure value is never applied: its stages never run, and the
// closures they would make are no closure values of the program the closure data gate has to judge.
public sealed partial class Lowering
{
    // Reads of a partial-only candidate's generic closure, by its label, and the routed ones among them.
    private readonly Dictionary<string, int> _partialCopyGenericReads = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _partialCopyGenericRoutedReads = new(StringComparer.Ordinal);
    private readonly HashSet<string> _partialCopyGenericLabels = new(StringComparer.Ordinal);

    private void NotePartialCopyCandidate(ElementSpecializationCandidate candidate)
    {
        if (candidate.PartialOnly)
        {
            _partialCopyGenericLabels.Add(candidate.GenericLabel);
        }
    }

    // A read of a variable outside a closure's capture fill: the capture fill moves the value into an
    // environment, and the body reading it there is the read that can apply it.
    private void NotePartialCopyGenericRead(string name)
    {
        if (_partialCopyGenericLabels.Count > 0
            && _elementSpecializationCaptureFillDepth == 0
            && TryResolveKnownFunctionLabel(name, out string label)
            && _partialCopyGenericLabels.Contains(label))
        {
            _partialCopyGenericReads[label] = _partialCopyGenericReads.GetValueOrDefault(label) + 1;
        }
    }

    private void NotePartialCopyRoutedRead(ElementSpecializationCandidate candidate)
    {
        if (candidate.PartialOnly)
        {
            _partialCopyGenericRoutedReads[candidate.GenericLabel] =
                _partialCopyGenericRoutedReads.GetValueOrDefault(candidate.GenericLabel) + 1;
        }
    }

    // The labels of functions that never run: the generic closures every read of which was routed,
    // and the closures only those functions make. Empty when one of them is called directly.
    private HashSet<string> CollectNeverAppliedGenericLabels(IrProgram program)
    {
        HashSet<string> never = new(StringComparer.Ordinal);
        foreach (string label in _partialCopyGenericLabels)
        {
            int reads = _partialCopyGenericReads.GetValueOrDefault(label);
            if (reads > 0 && reads == _partialCopyGenericRoutedReads.GetValueOrDefault(label))
            {
                never.Add(label);
            }
        }

        List<IrFunction> functions = [program.EntryFunction, .. program.Functions];
        AddNeverAppliedConstrainedLabels(never);
        if (never.Count == 0)
        {
            return never;
        }

        // A constrained function read only inside functions that never run is never applied either.
        do
        {
            while (AddClosuresMadeOnlyBy(functions, never))
            {
            }
        }
        while (AddNeverAppliedConstrainedLabels(never));

        return CalledFromOutside(functions, never) ? new HashSet<string>(StringComparer.Ordinal) : never;
    }

    private static bool AddClosuresMadeOnlyBy(List<IrFunction> functions, HashSet<string> never)
    {
        Dictionary<string, bool> madeOnlyInside = new(StringComparer.Ordinal);
        foreach (IrFunction function in functions)
        {
            bool inside = never.Contains(function.Label);
            foreach (IrInst instruction in function.Instructions)
            {
                string? label = instruction switch
                {
                    IrInst.MakeClosure make => make.FuncLabel,
                    IrInst.MakeClosureStack stack => stack.FuncLabel,
                    _ => null,
                };
                if (label is not null)
                {
                    madeOnlyInside[label] = madeOnlyInside.GetValueOrDefault(label, true) && inside;
                }
            }
        }

        bool added = false;
        foreach ((string label, bool onlyInside) in madeOnlyInside)
        {
            added |= onlyInside && never.Add(label);
        }

        return added;
    }

    private static bool CalledFromOutside(List<IrFunction> functions, HashSet<string> never)
    {
        foreach (IrFunction function in functions)
        {
            if (never.Contains(function.Label))
            {
                continue;
            }

            foreach (IrInst instruction in function.Instructions)
            {
                if (instruction is IrInst.CallKnown call && never.Contains(call.FuncLabel)
                    || instruction is IrInst.LoadFuncAddr address && never.Contains(address.FuncLabel))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool StaticGenericFunctionCaptureEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_STATICGENERICFUNCTIONCAPTURE") is null;

    // A captured partial-only candidate, a top-level function of a still-quantified type whose
    // closure has an empty environment: every value of the binding is that closure, which a copy
    // owns without the closure data admission its type could never get. So is a generic local function
    // lifted to the top level (the `go` inside List.length).
    private bool IsStaticGenericFunctionCapture(string name, Binding binding, TypeRef type)
        => StaticGenericFunctionCaptureEnabled
            && type is TypeRef.TFun
            && binding is not Binding.Self
            && ValueTypeRemainsAbstract(type)
            && TryResolveKnownFunctionLabel(name, out string label)
            && (_partialCopyGenericLabels.Contains(label) || IsLiftedStaticFunction(name))
            && IsStaticClosureLabel(label);
}

// A constrained candidate's dictionary-taking closure is the generic function itself: when every read
// of it outside a routed call sits in a function that never runs (each call and each value use went
// to a copy), its stages never run either, like a partial-only type copy's generic closure, and the
// closures only they make are no values the closure data gate has to judge
// (GRC_NO_CONSTRAINEDNEVERAPPLIED).
public sealed partial class Lowering
{
    private readonly Dictionary<ConstrainedSpecializationCandidate, string> _constrainedDictionaryLabels =
        new(ReferenceEqualityComparer.Instance);

    // Per dictionary closure, the functions an unrouted read of it sits in ("" for the program entry).
    private readonly Dictionary<string, HashSet<string>> _constrainedGenericReadSites = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _constrainedRoutedReads = new(StringComparer.Ordinal);
    private readonly Stack<string> _loweringLambdaLabels = new();
    private int _constrainedRoutingDepth;

    private static bool ConstrainedNeverAppliedEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CONSTRAINEDNEVERAPPLIED") is null;

    // The dictionary-taking closure just lowered for the candidate's own declaration.
    private void NoteConstrainedDictionaryLabel(string name, ConstrainedSpecializationCandidate candidate)
    {
        if (ConstrainedNeverAppliedEnabled
            && _functionNameByLabel.TryGetValue(_lastLoweredLambdaLabel, out string? labelledName)
            && string.Equals(labelledName, name, StringComparison.Ordinal))
        {
            _constrainedDictionaryLabels[candidate] = _lastLoweredLambdaLabel;
        }
    }

    // A read of a candidate's dictionary closure that is no routed call's own root.
    private void NoteConstrainedGenericRead(string name)
    {
        if (_constrainedDictionaryLabels.Count > 0
            && _constrainedRoutingDepth == 0
            && _elementSpecializationCaptureFillDepth == 0
            && TryResolveKnownFunctionLabel(name, out string label)
            && _constrainedDictionaryLabels.ContainsValue(label))
        {
            if (!_constrainedGenericReadSites.TryGetValue(label, out HashSet<string>? sites))
            {
                sites = new HashSet<string>(StringComparer.Ordinal);
                _constrainedGenericReadSites[label] = sites;
            }

            sites.Add(_loweringLambdaLabels.TryPeek(out string? enclosing) ? enclosing : "");
        }
    }

    private void NoteConstrainedRoutedRead(ConstrainedSpecializationCandidate candidate)
    {
        if (_constrainedDictionaryLabels.TryGetValue(candidate, out string? label))
        {
            _constrainedRoutedReads[label] = _constrainedRoutedReads.GetValueOrDefault(label) + 1;
        }
    }

    // Adds the dictionary closures some call routed to a copy whose every other read sits in a
    // function that never runs; true when one was added.
    private bool AddNeverAppliedConstrainedLabels(HashSet<string> never)
    {
        bool added = false;
        foreach (string label in _constrainedDictionaryLabels.Values)
        {
            if (!never.Contains(label)
                && _constrainedRoutedReads.GetValueOrDefault(label) > 0
                && (!_constrainedGenericReadSites.TryGetValue(label, out HashSet<string>? sites) || sites.All(never.Contains)))
            {
                added |= never.Add(label);
            }
        }

        return added;
    }
}
