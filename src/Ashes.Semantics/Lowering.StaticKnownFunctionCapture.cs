namespace Ashes.Semantics;

// A captured known function of a concrete type whose closure has an empty environment (a top-level
// `nameOf` read inside a loop's closure): every value of the binding is that closure, so a copy of
// the capturing closure owns its own copy of it, as for a partial-only generic candidate, without
// the closure data admission of its type. The capturing label's normalizer then covers the capture
// (GRC_NO_STATICKNOWNFUNCTIONCAPTURE).
public sealed partial class Lowering
{
    private static bool StaticKnownFunctionCaptureEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_STATICKNOWNFUNCTIONCAPTURE") is null;

    private bool IsStaticFunctionCapture(string name, Binding binding, TypeRef type)
        => IsStaticGenericFunctionCapture(name, binding, type) || IsStaticKnownFunctionCapture(name, binding, type);

    private bool IsStaticKnownFunctionCapture(string name, Binding binding, TypeRef type)
        => StaticKnownFunctionCaptureEnabled
            && type is TypeRef.TFun
            && binding is not Binding.Self
            && !ValueTypeRemainsAbstract(type)
            && TryResolveKnownFunctionLabel(name, out string label)
            && _closureLayoutsByLabel.TryGetValue(label, out (IReadOnlyList<string> Captures, int Records) layout)
            && layout.Captures.Count == 0
            && layout.Records == 0;
}
