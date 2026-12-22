using Ashes.Frontend;

namespace Ashes.Semantics;

// A closure capture of a scalar type (`let total = length(render(cases)) in [f, given (p) -> p +
// fromInt(total)]`) holds no pointer, whatever its value was computed from. The walk for the owned
// slots a function's result reaches (LocalSlotsReachingTemps) followed the stored capture back
// through the call computing it into the owned slot it read, so the let owner `cases` was never
// released behind the result. The stored capture stops the walk as a scalar tuple element does
// (GRC_NO_SCALARCAPTUREREACH).
public sealed partial class Lowering
{
    private static bool ScalarCaptureReachEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_SCALARCAPTUREREACH") is null;

    private int NoteScalarCaptureTemp(int storedTemp, TypeRef captureType)
    {
        if (ScalarCaptureReachEnabled && ScalarTupleElementReachEnabled && IsScalarType(Prune(captureType)))
        {
            NoteScalarTupleElements([CreateLoweredValue(storedTemp, captureType)]);
        }

        return storedTemp;
    }
}
