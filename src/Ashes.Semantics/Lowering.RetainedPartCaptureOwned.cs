namespace Ashes.Semantics;

/// <summary>
/// A counted closure an arm built over a part of the value it matched (<c>match mks(i) with
/// | (x, _) -> given (u) -> x</c>, CountedClosurePartCaptureType) holds a reference of its own
/// to the part, which its dropper releases: the environment owns that capture as it owns one it
/// retained from an outer frame. Taken for a borrowed capture, it kept the closure from counting
/// as one that owns all it holds, and a join returning it beside an arena closure gave its caller
/// no answer (<c>GRC_NO_RETAINEDPARTCAPTUREOWNED</c>).
/// </summary>
public sealed partial class Lowering
{
    private bool IsMatchedPartRetainedByEnvironment(string capture, LoweredValueRequest request)
        => Environment.GetEnvironmentVariable("GRC_NO_RETAINEDPARTCAPTUREOWNED") is null
            && CountedClosurePartCaptureType(capture, request) is { } partType
            && IsRetainableClosurePart(partType);
}
