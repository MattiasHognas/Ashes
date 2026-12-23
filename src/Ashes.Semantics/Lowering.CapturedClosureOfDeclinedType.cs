namespace Ashes.Semantics;

/// <summary>
/// A closure capturing a closure of a type the closure data gate declines
/// (<c>wrap f suffix = given (x) -> f(x) + suffix</c>, <c>f</c> any <c>Int -> Str</c>). No rule
/// normalizes such a capture, since some closure of the type borrows what it captured, so the
/// closure has no counted copy: a function returning <c>wrap(g)("w")</c> over a counted closure
/// <c>g</c> it owns could hand nothing over, and <c>g</c> was never released. The captured closure
/// is nearly always counted, though, and a counted closure holds references of its own. The
/// environment normalizer tests it when the copy is made: counted, the copy takes a reference of
/// it and of its other captures and releases them through its dropper; in the arena, the copy
/// shares the captures as they are and has no dropper, which declines the hand-over as before
/// (<c>GRC_NO_CAPTUREDCLOSUREOFDECLINEDTYPE</c>).
/// </summary>
public sealed partial class Lowering
{
    private static bool CapturedClosureOfDeclinedTypeEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_CAPTUREDCLOSUREOFDECLINEDTYPE") is null;

    private void NoteCapturedClosureOfDeclinedTypePlan(string closureLabel, IReadOnlyList<string> captures, List<Binding> bindings, bool capturesSelfOrEvidence)
    {
        if (!CapturedClosureOfDeclinedTypeEnabled
            || !HolderCaptureResultEnabled
            || !GeneralRcEnabled
            || _inCoroutineBody
            || capturesSelfOrEvidence
            || _holderClosurePlans.ContainsKey(closureLabel)
            || bindings.Exists(binding => binding is Binding.Self))
        {
            return;
        }

        List<HolderClosureCapture> heapCaptures = [];
        bool capturesClosure = false;
        for (int index = 0; index < bindings.Count; index++)
        {
            TypeRef type = Prune(bindings[index].Type);
            if (CanArenaReset(type) || IsSharedTopLevelFunctionCapture(captures[index], bindings[index], type))
            {
                continue;
            }

            if (CapturedHeapValueMustBeCounted(captures[index], bindings[index], type) is not { } mustBeCounted)
            {
                return;
            }

            capturesClosure |= type is TypeRef.TFun && mustBeCounted;
            heapCaptures.Add(new HolderClosureCapture(index * 8, type, mustBeCounted));
        }

        if (capturesClosure)
        {
            SynthesizeHolderClosureNormalizer(closureLabel, new HolderClosurePlan(heapCaptures, bindings.Count));
        }
    }

    // A captured closure is retained when it is counted; a string is copied, whatever holds it.
    // Null for a capture no copy can own.
    private bool? CapturedHeapValueMustBeCounted(string name, Binding binding, TypeRef type)
        => type switch
        {
            TypeRef.TFun function => IsStaticFunctionCapture(name, binding, type) || IsResultCopyOnlyCapture(name, binding, type)
                ? false
                : HasFreeTypeVariables(function) ? null : true,
            TypeRef.TStr => false,
            _ => HolderCaptureMustBeCounted(name, binding, type, holder: false),
        };
}
