namespace Ashes.Semantics;

// A let owner read by the arena closure a local function's call returns
// (`let tag = ... in let h = given (y) -> tag + y in let mk k = given (x) -> h(...) in mk(2)`) was
// kept for the rest of the program: the closure borrows the owner, here through another local
// closure it captured. When the callee builds that closure only in the arena and the label's
// normalizer copies every capture into a value the copy owns, the let's result is copied onto the
// reference-counted heap as a known curry stage's closure is: the copy holds references of its
// own, so the owner is released at the let's end (GRC_NO_LOCALCALLARENACLOSURECOPY).
public sealed partial class Lowering
{
    private bool IsCopyableArenaClosureOfLocalCall(int resultTemp)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_LOCALCALLARENACLOSURECOPY") is not null
            || DefinitionOf(ReturnedSingleStoreTemp(resultTemp)) is not IrInst.CallClosure call
            || KnownClosureLabelOf(call.ClosureTemp) is not { } callee)
        {
            return false;
        }

        return _functionReturnedClosureLabels.TryGetValue(callee, out string? returned)
            && BuildsOnlyArenaClosuresOf(callee, returned)
            && HasSoundClosureNormalizer(returned)
            && IsEnvironmentOwnedWhenCopiedLabel(returned);
    }

    // Every closure of the label the callee's compiled body builds is an arena one.
    private bool BuildsOnlyArenaClosuresOf(string callee, string closureLabel)
    {
        bool built = false;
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
                    if (closure.RuntimeManaged)
                    {
                        return false;
                    }

                    built = true;
                }
            }
        }

        return built;
    }
}
