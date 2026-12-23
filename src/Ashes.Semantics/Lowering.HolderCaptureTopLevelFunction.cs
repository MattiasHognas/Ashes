using Ashes.Frontend;

namespace Ashes.Semantics;

// A closure over a handed-over closure holder that also captures a top-level function whose own
// environment is not empty (`let r = viaCapture(n) in Fn(given (x) -> x + weight(r))`, `weight`
// calling another function). The function's closure lives as long as the program and no dropper
// releases it, so the counted copy of the capturing closure shares it as it is: it needs no
// reference, and copying it would copy the functions it captures on every call
// (`GRC_NO_HOLDERCAPTURETOPLEVELFUNCTION`).
public sealed partial class Lowering
{
    private static bool HolderCaptureTopLevelFunctionEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_HOLDERCAPTURETOPLEVELFUNCTION") is null;

    private bool IsSharedTopLevelFunctionCapture(string name, Binding binding, TypeRef type)
        => HolderCaptureTopLevelFunctionEnabled
            && type is TypeRef.TFun
            && LookupOwnedValue(name) is null or { RuntimeManaged: false, IsResource: false, IsResourceBearing: false }
            && binding.DefinitionSpan is { } definition
            && definition != default
            && _topLevelFunctionDefinitionSpans.Contains(definition)
            && !IsStaticFunctionCapture(name, binding, type)
            && !IsResultCopyOnlyCapture(name, binding, type);
}
