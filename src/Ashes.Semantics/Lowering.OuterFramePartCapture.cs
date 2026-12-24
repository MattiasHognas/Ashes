namespace Ashes.Semantics;

/// <summary>
/// A counted closure built inside a nested function that captures a part of an enclosing function's
/// owner (<c>match mks(i) with | q :: _ -> let recursive inner j a = .. q .. in ..</c>, whose stage
/// over <c>a</c> reads <c>q</c>). The name leads to the owner of the whole value, the list, so the
/// environment retained and released the part as a value of the owner's type: a string as the list
/// holding it. The environment takes its reference to the part, by the part's own type, and the
/// owner stays with the enclosing function (<c>GRC_NO_OUTERFRAMEPARTCAPTURE</c>).
/// </summary>
public sealed partial class Lowering
{
    private static bool OuterFramePartCaptureEnabled =>
        System.Environment.GetEnvironmentVariable("GRC_NO_OUTERFRAMEPARTCAPTURE") is null;

    // The type of a captured name that is bound to a part of the enclosing function's owner; null for
    // the owner itself and for a part of the owner's type, which is retained as the owner is.
    private TypeRef? OuterFramePartType(string capture, OwnershipInfo? owned)
        => OuterFramePartCaptureEnabled
            && owned is { RuntimeManaged: true, IsResource: false, IsResourceBearing: false, PerceusPatternOwner: false, Type: { } ownerType }
            && owned.FrameDepth < _lambdaDepth
            && Lookup(capture) is { } binding and (Binding.Env or Binding.EnvScheme)
            && !string.Equals(Pretty(Prune(binding.Type)), Pretty(Prune(ownerType)), StringComparison.Ordinal)
                ? Prune(binding.Type)
                : null;

    // A part holding closures has no complete copy; a counted one is retained and an arena one is
    // stored as it is, so its release asks first.
    private bool IsRetainedByReferenceOnly(TypeRef type)
        => type is not TypeRef.TFun && !CanArenaReset(type) && !DeepCopyIsComplete(type) && IsRetainableClosurePart(type);

    private bool RetainsOuterFramePart(TypeRef type)
        => type is TypeRef.TFun function
            ? RetainsOuterFrameClosure(function)
            : IsRetainedByReferenceOnly(type) || (!CanArenaReset(type) && !ContainsUnresolvedLayoutType(type, []) && DeepCopyIsComplete(type));

    // What the environment of a closure stores for a value or a part of a value an enclosing function
    // owns; false when the capture is not one of these and another rule decides.
    private bool TryStoreOuterFrameCapture(string capture, int captureTemp, LoweredValueRequest request, out int storedTemp)
    {
        storedTemp = captureTemp;
        OwnershipInfo? owned = LookupOwnedValue(capture);
        TypeRef? partType = OuterFramePartType(capture, owned);
        if (RetainsOuterFrameCapture(owned, partType, request))
        {
            storedTemp = RetainOuterFrameCapture(captureTemp, partType ?? owned!.Type!);
            return true;
        }

        return partType is not null && request.EmitsRuntime(LoweredValueRuntimeRepresentation.Closure);
    }

    // A scalar part needs no reference. A part of a type that cannot be retained is read from the
    // owner, which is then kept unreleased for it.
    private void ClassifyCountedOwnerCapture(string capture, OwnershipInfo owned, int envOffset, LoweredValueRequest request, List<(int EnvOffset, TypeRef Type)> runtimeManagedCaptures)
    {
        if (OuterFramePartType(capture, owned) is not { } type)
        {
            TakeOverOrRetainOwnedCapture(owned, envOffset, request);
            runtimeManagedCaptures.Add((envOffset, owned.Type!));
        }
        else if (RetainsOuterFrameCapture(owned, type, request))
        {
            runtimeManagedCaptures.Add((envOffset, type));
            if (type is TypeRef.TFun || IsRetainedByReferenceOnly(type))
            {
                _guardedCaptureOffsets.Add(envOffset);
            }
        }
        else if (!CanArenaReset(type))
        {
            owned.ReleaseKind = ResourceReleaseKind.Moved;
        }
    }
}
