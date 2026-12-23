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
            && Lookup(capture) is Binding.Self self
            && Prune(self.Type) is TypeRef.TFun selfType
                ? selfType
                : null;
}
