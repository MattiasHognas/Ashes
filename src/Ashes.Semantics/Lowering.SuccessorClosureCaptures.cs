namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A closure literal handed to the next iteration through a parameter rebuilt as a fresh closure
    // on every self-call: that parameter's slot holds a counted closure, and the closure is returned
    // by the loop as counted. A closure left in the arena there (one capturing an arena `let` value
    // or a `let` closure) was stored raw into the counted slot, and the caller of the loop reclaimed
    // its arena while it still held the returned closure. Such a capture is taken by a counted
    // closure as a closure escaping its scope takes it: an arena value of a type the environment can
    // copy is copied onto the counted heap (NormalizedArenaCaptureType), a counted `let` closure of
    // an admitted type is taken over (GRC_NO_SUCCESSORCLOSURETAKESCAPTURE).
    private bool SuccessorClosureTakesCapture(OwnershipInfo owned)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORCLOSURETAKESCAPTURE") is not null
            || !SuccessorClosureOwnsLetCapturesEnabled
            || owned.IsResource
            || owned.IsResourceBearing
            || owned.Type is not { } type)
        {
            return false;
        }

        if (IsFunctionOwnership(owned))
        {
            return EscapingClosureTakesClosureOwner(owned);
        }

        TypeRef captureType = Prune(type);
        return !owned.RuntimeManaged
            && !CanArenaReset(captureType)
            && CanRuntimeNormalizeClosureCapture(captureType);
    }
}
