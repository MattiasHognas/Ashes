namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A captured top-level function with an empty environment is a code pointer no closure owns: a
    // successor closure reading one (`given (u) -> headLength(xs)`) is still built counted, taking
    // over the `let` owners it captures, instead of staying in the arena for the back edge to copy
    // with every capture (GRC_NO_SUCCESSOREMPTYENVFUNCTIONCAPTURE).
    private bool SuccessorClosureIgnoresFunctionCapture(string name, OwnershipInfo owned)
        => Environment.GetEnvironmentVariable("GRC_NO_SUCCESSOREMPTYENVFUNCTIONCAPTURE") is null
            && IsEmptyEnvironmentFunctionCapture(name, owned);
}
