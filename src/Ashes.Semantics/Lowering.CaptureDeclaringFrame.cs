using System.Runtime.CompilerServices;

namespace Ashes.Semantics;

// Owners are found by source name, and an owner of an enclosing function answers for a captured name.
// A name captured from a function in between is that function's own binding: in
// `given (x) -> given (o) -> Run(name = "w", go = x.go, jobs = x.name :: x.jobs)`, lowered inside a
// loop that binds a counted `x` (`let x = mk(i)`, `x :: _`), the inner function's `x` is the
// parameter of the outer one, whatever the caller passed. The loop's owner was taken for it, and the
// fields were retained as a counted value's: a retain written into an arena cell that has no count.
// Each function notes the captured names the function enclosing it finds no owner for: an owner of a
// frame further out does not answer for them (GRC_NO_CAPTUREDECLARINGFRAME).
public sealed partial class Lowering
{
    private static bool CaptureDeclaringFrameEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CAPTUREDECLARINGFRAME") is null;

    // By the function's instructions, the captured names its enclosing function finds no owner for.
    private readonly ConditionalWeakTable<List<IrInst>, HashSet<string>> _capturesWithoutOwner = [];

    // Asked in the enclosing function, before the new function's frame is entered.
    private HashSet<string> CapturesWithoutOwner(IReadOnlyList<string> captures)
    {
        HashSet<string> unowned = new(StringComparer.Ordinal);
        if (CaptureDeclaringFrameEnabled)
        {
            unowned.UnionWith(captures.Where(capture =>
                Lookup(capture) is Binding.Local or Binding.Scheme or Binding.Env or Binding.EnvScheme
                && LookupOwnedValue(capture) is null));
        }

        return unowned;
    }

    private bool IsOwnerOfAnotherBinding(string name, OwnershipInfo owner)
        => owner.FrameDepth < _lambdaDepth
            && _capturesWithoutOwner.TryGetValue(_inst, out HashSet<string>? unowned)
            && unowned.Contains(name)
            && Lookup(name) is Binding.Env or Binding.EnvScheme;
}
