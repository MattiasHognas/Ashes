namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool LoopResultFieldHandOverEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_LOOPRESULTFIELDHANDOVER") is null;

    // The exit arm of a loop that builds its result cell in the arena around a reference-counted
    // loop parameter (`then Ok(found)`): the cell takes a retain of the parameter, kept in an owned
    // slot, and the exit releases the parameter's own reference. When the function's result type is
    // not resolved in its body (the error type of `Ok`), the return keeps the slot, since the result
    // reaches it, and nothing released the cell's reference. The slot is one the wrapped own-field
    // hand-over may give a caller asking for the whole result: the cell is copied onto the
    // reference-counted heap with the slot's reference moved into it. An unasked return leaves the
    // cell as it was.
    private void NoteLoopResultFieldHandOverSlot(GeneralRcOwnedSlot owned)
    {
        if (LoopResultFieldHandOverEnabled)
        {
            NoteFreshFieldHandOverSlot(owned);
        }
    }
}
