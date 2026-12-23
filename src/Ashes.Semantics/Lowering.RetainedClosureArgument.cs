namespace Ashes.Semantics;

// A counted closure the caller holds by name (a loop's list element, `box(head)`) is retained for a
// call whose result may keep it. A callee that builds an arena record over it (`Box(name = "b", run
// = f)`) adopts nothing, and whoever copies the record out takes a reference of its own, so the one
// taken for the call was left to nobody. A string or a list retained for a call waits in an owned
// slot until the function's result or the loop's successors hold references of their own; a closure
// of a type admitted to counted data, whose copies take such references too, waits there the same
// way (GRC_NO_RETAINEDCLOSUREARGUMENTSLOT).
public sealed partial class Lowering
{
    private static bool RetainedClosureArgumentSlotEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_RETAINEDCLOSUREARGUMENTSLOT") is null;

    // The references taken of a named argument for the callee's result.
    private readonly Dictionary<object, HashSet<int>> _argumentsRetainedForResult = NewFunctionTempNotes();

    private void NoteArgumentRetainedForResult(int temp, TypeRef type)
    {
        if (RetainedClosureArgumentSlotEnabled && Prune(type) is TypeRef.TFun)
        {
            NoteFunctionTemp(_argumentsRetainedForResult, temp);
        }
    }

    // A loop's own parameter, or an element of it, is retained before the loop's placement of the
    // parameter is settled. Its reference is recorded for release with the flag that says whether it
    // was taken after all; a closure's was taken and never recorded.
    private bool RecordsPendingArgumentRetain(TypeRef argumentType)
        => IsBorrowedRetainableParameterType(argumentType)
            || (RetainedClosureArgumentSlotEnabled && GeneralRcEnabled && !_inCoroutineBody && argumentType is TypeRef.TFun && IsClosureDataAdmissible(argumentType));

    private bool IsClosureRetainedForResult(int temp) => IsNotedFunctionTemp(_argumentsRetainedForResult, temp);
}
