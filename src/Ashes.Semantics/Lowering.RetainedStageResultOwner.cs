namespace Ashes.Semantics;

// A let owner a local function kept in the arena reads (`let mk k = given (x) -> ... + tag`) stays
// unreleased when the let's value can hold a closure (ArenaClosureOwnerKept): the value might hold
// the local function or a closure borrowing the owner. A value that is a call of that local
// function returning a counted closure (`... in mk(1)`) holds neither when the returned closure
// retained every enclosing owner it captured and captures nothing else but scalars: the local
// function itself ends with the let, and the closure holds references of its own, so the owner is
// released at the let's end (GRC_NO_RETAINEDSTAGERESULTOWNER).
public sealed partial class Lowering
{
    private readonly HashSet<string> _retainsOrCopiesEveryCaptureLabels = new(StringComparer.Ordinal);
    private readonly HashSet<string> _sharesSomeCaptureLabels = new(StringComparer.Ordinal);

    private void NoteClosureRetainsOrCopiesEveryCapture(string label, bool everyCapture)
        => (everyCapture ? _retainsOrCopiesEveryCaptureLabels : _sharesSomeCaptureLabels).Add(label);

    private bool IsScalarCapture(string capture)
        => Lookup(capture)?.Type is { } type
            && Prune(type) is TypeRef.TInt or TypeRef.TUInt or TypeRef.TFloat or TypeRef.TBool or TypeRef.TRune;

    // An owner of the closure's own frame the closure took over (ClassifyLambdaClosureCaptures moved
    // it into the environment), of a type holding no closure.
    private bool IsTakenOverStringCapture(OwnershipInfo? owned)
        => owned is
        {
            RuntimeManaged: true,
            CapturedByClosure: true,
            ReleaseKind: ResourceReleaseKind.Moved,
            IsResource: false,
            IsResourceBearing: false,
            Type: { } type,
        }
            && owned.FrameDepth >= _lambdaDepth
            && Prune(type) is TypeRef.TStr or TypeRef.TBytes or TypeRef.TBigInt;

    private bool ResultIsRetainingClosureOfLocalCall(int resultTemp, TypeRef resultType)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_RETAINEDSTAGERESULTOWNER") is not null
            || Prune(resultType) is not TypeRef.TFun)
        {
            return false;
        }

        string? callee = DefinitionOf(ReturnedSingleStoreTemp(resultTemp)) switch
        {
            IrInst.CallKnown call => call.FuncLabel,
            IrInst.CallClosure call => KnownClosureLabelOf(call.ClosureTemp),
            _ => null,
        };
        return callee is not null
            && _functionReturnedClosureLabels.TryGetValue(callee, out string? returned)
            && _retainsOrCopiesEveryCaptureLabels.Contains(returned)
            && !_sharesSomeCaptureLabels.Contains(returned)
            && BuildsOnlyCountedClosuresOf(callee, returned);
    }

    // Every closure of the label the callee's compiled bodies build is a counted one.
    private bool BuildsOnlyCountedClosuresOf(string callee, string closureLabel)
    {
        bool counted = false;
        foreach (IrFunction function in _funcs)
        {
            if (!string.Equals(function.Label, callee, StringComparison.Ordinal))
            {
                continue;
            }

            foreach (IrInst instruction in function.Instructions)
            {
                if (instruction is IrInst.MakeClosureStack stack && string.Equals(stack.FuncLabel, closureLabel, StringComparison.Ordinal))
                {
                    return false;
                }

                if (instruction is IrInst.MakeClosure closure && string.Equals(closure.FuncLabel, closureLabel, StringComparison.Ordinal))
                {
                    if (!closure.RuntimeManaged)
                    {
                        return false;
                    }

                    counted = true;
                }
            }
        }

        return counted;
    }
}
