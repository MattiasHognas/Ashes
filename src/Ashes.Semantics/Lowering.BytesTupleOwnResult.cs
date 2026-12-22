namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A `Bytes` element of a tuple result is copied whole by the owning copy that is made before
    // the consumed arguments are released (OwnResultBeforeArgumentRelease), like a string element.
    // Declined, a tuple holding one (`(bytes, offsets)` from a loop that consumed a fresh list of
    // names) left the list to the spine-only release, which strands every head the result copied
    // instead of keeping (`GRC_NO_BYTESTUPLEOWNRESULT`).
    private bool IsOwnableBytesTupleElement(TypeRef element)
        => Environment.GetEnvironmentVariable("GRC_NO_BYTESTUPLEOWNRESULT") is null
            && Prune(element) is TypeRef.TBytes;
}
