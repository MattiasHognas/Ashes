namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A closure whose body reads none of its captures through the environment
    // (`given (j) -> tx(j)`, the top-level `tx` called by its label) has them taken out after the
    // body is lowered. On the reference-counted heap a cell without a word stayed: the release of a
    // closure frees no environment of size zero, so each such closure left its own behind. It gets
    // the null environment of a closure that captures nothing (GRC_NO_EMPTIEDCLOSUREENVIRONMENT).
    private void DropEmptiedCountedEnvironment(int allocIndex, int wordCount)
    {
        if (wordCount == 0
            && allocIndex >= 0
            && _inst[allocIndex] is IrInst.Alloc { RuntimeManaged: true, SizeBytes: 0 } allocation
            && Environment.GetEnvironmentVariable("GRC_NO_EMPTIEDCLOSUREENVIRONMENT") is null)
        {
            _inst[allocIndex] = new IrInst.LoadConstInt(allocation.Target, 0) { Location = allocation.Location };
        }
    }
}
