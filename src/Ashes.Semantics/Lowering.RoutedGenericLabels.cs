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

        if (never.Count == 0)
        {
            return never;
        }

        List<IrFunction> functions = [program.EntryFunction, .. program.Functions];
        while (AddClosuresMadeOnlyBy(functions, never))
        {
        }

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
    // owns without the closure data admission its type could never get.
    private bool IsStaticGenericFunctionCapture(string name, Binding binding, TypeRef type)
        => StaticGenericFunctionCaptureEnabled
            && type is TypeRef.TFun
            && binding is not Binding.Self
            && ValueTypeRemainsAbstract(type)
            && TryResolveKnownFunctionLabel(name, out string label)
            && _partialCopyGenericLabels.Contains(label)
            && _closureLayoutsByLabel.TryGetValue(label, out var layout)
            && layout.Captures.Count == 0
            && layout.Records == 0;
}
