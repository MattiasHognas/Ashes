namespace Ashes.Semantics;

// A function's own name read inside it is a closure rebuilt on the spot over the function's
// environment, an arena value of the window the function is running in. A counted closure the
// function returns that captures it (the stage a constrained recursive function returns once it has
// its dictionary: `let recursive levels n = .. levels(n - 1) ..` with an `x + x` of an open type
// inside) outlives that window: the function resets its arena behind the counted result, and the
// next allocation of its caller overwrote the rebuilt closure, whose environment pointer the stage
// then read. The counted closure takes a counted copy of it, released by its dropper
// (GRC_NO_COUNTEDCLOSURESELFCAPTURE).
public sealed partial class Lowering
{
    private static bool CountedClosureSelfCaptureEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_COUNTEDCLOSURESELFCAPTURE") is null;

    private TypeRef? CountedClosureSelfCaptureType(string capture, LoweredValueRequest request)
        => CountedClosureSelfCaptureEnabled
            && GeneralRcEnabled
            && request.EmitsRuntime(LoweredValueRuntimeRepresentation.Closure)
            && LookupOwnedValue(capture) is null
            && Lookup(capture) is { } binding
            && (binding is Binding.Self || IsStageHeldTopLevelSelf(capture, binding))
            && Prune(binding.Type) is TypeRef.TFun selfType
                ? selfType
                : null;

    // A later stage of a curried function (`let recursive opened a b = .. given (x) -> .. opened(a)(b) ..`)
    // reads the function's name out of its own environment, where the stage before it stored the same
    // rebuilt closure. Being the name of a top-level function it was taken to live as long as the
    // program, and the caller reset the arena it lies in behind the counted closure the stage
    // returned (GRC_NO_STAGEHELDSELFCAPTURE).
    private bool IsStageHeldTopLevelSelf(string capture, Binding binding)
        => Environment.GetEnvironmentVariable("GRC_NO_STAGEHELDSELFCAPTURE") is null
            && _selfCaptureLabels.ContainsKey(binding)
            && IsTopLevelFunctionCapture(capture);
}
