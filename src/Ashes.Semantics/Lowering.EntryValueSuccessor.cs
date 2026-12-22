namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A successor that is a parameter every self call hands on unchanged, or its own consumed tail
    // (`make` in `drive(make)(i - 1)((insert(i)(make(i))(m), i :: acc))`): a part of the value the
    // loop was entered with, which holds nothing of a value an iteration produced, so naming it
    // bare keeps no earlier iteration's value.
    private static bool SuccessorIsEntryValue(PendingTcoReset info, int index)
        => Environment.GetEnvironmentVariable("GRC_NO_ENTRYVALUESUCCESSOR") is null
            && SuccessorPredatesTheLoop(info, index);
}
