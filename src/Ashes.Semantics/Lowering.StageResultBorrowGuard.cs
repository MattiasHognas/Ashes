namespace Ashes.Semantics;

// A closure copied onto the reference-counted heap is owned and released like any counted value.
// When applying it builds a closure that reads one of its captures without a reference of its own
// (`let mk h k y = given (x) -> h(...)`: the stage `mk(h)(1)` holds the captured closure, and the
// closure `mk(h)(1)(2)` builds reads it through a pointer into that stage's environment), releasing
// the copied stage frees what its result still reads. Such a label has no sound counted copy: the
// stage keeps its arena lifetime, as it does for a capture no normalizer copies. A label qualifies
// when its result type holds no closure, or when the label it returns is known, owns every capture
// it reads, and qualifies itself (GRC_NO_STAGERESULTBORROWGUARD).
public sealed partial class Lowering
{
    private static bool StageResultBorrowGuardEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_STAGERESULTBORROWGUARD") is null;

    private bool AppliedResultMayBorrowEnvironment(string label, int depth = 0)
    {
        if (!StageResultBorrowGuardEnabled)
        {
            return false;
        }

        if (!_closureLabelTypes.TryGetValue(label, out TypeRef? type) || Prune(type) is not TypeRef.TFun function)
        {
            return true;
        }

        if (ResultCopyHoldsNoClosure(function.Ret, []))
        {
            return false;
        }

        return depth > 8
            || !TryGetStageReturnedClosureLabel(label, out string returned)
            || !_ownsEveryCaptureLabels.Contains(returned)
            || _borrowsSomeCaptureLabels.Contains(returned)
            || AppliedResultMayBorrowEnvironment(returned, depth + 1);
    }
}
