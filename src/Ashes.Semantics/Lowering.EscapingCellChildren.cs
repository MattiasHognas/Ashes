namespace Ashes.Semantics;

// A constructor or record returned from a function and built in the arena takes a reference to each
// owned value it stores, since the let owning the value releases it on the way out. The return
// boundary says so in its request, unless the result holds a tuple literal: it then asks for that
// tuple on the reference-counted heap instead (`let tag = tagOf(n) in One(tag)((f, 1))`). The cell
// around the tuple, its type open, stayed in the arena with the let's string stored as it was, and
// the caller read a freed string. A cell asked for with such a tuple escapes the same way and takes
// the references too (GRC_NO_ESCAPINGCELLCHILDREN).
public sealed partial class Lowering
{
    private static bool EscapingCellChildrenEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_ESCAPINGCELLCHILDREN") is null;

    private static LoweredValueRequest ConstructorArgumentsRequest(LoweredValueRequest request, bool runtimeManagedCandidate)
        => !runtimeManagedCandidate && EscapingCellChildrenEnabled && EscapesArenaParent(request)
            ? request with { TransfersRuntimeManagedChildren = true }
            : request;
}
