namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // An arena owner a reference-counted closure captures is stored as a counted copy of its own
    // (NormalizedArenaCaptureType: the arena is reclaimed before the closure runs), released by the
    // closure's dropper, so the closure no more borrows it than one that retained a counted owner:
    // a closure whose other captures are retained or scalars still lets the let owners it read be
    // released behind a call returning it (GRC_NO_ARENACAPTURECOPYOWNS).
    private bool IsArenaCaptureCopiedIntoEnvironment(string capture, LoweredValueRequest request)
        => Environment.GetEnvironmentVariable("GRC_NO_ARENACAPTURECOPYOWNS") is null
            && NormalizedArenaCaptureType(capture, request) is not null;
}
