namespace Ashes.Semantics;

/// <summary>
/// A constructor written as a tail self call's argument moves the reference of a counted `let` it
/// stores once (PrepareRuntimeManagedAdtChildArguments): the binding is then moved, and every
/// later store of it takes no reference, since a moved owner has none to share. A later argument
/// of the same call that reads the name again (`loop(Cell(more))(more)`,
/// `loop(Cell(more))(Cell(more) :: acc)`) stored the one reference a second time, and both holders
/// released it. Such a child is shared instead: the constructor takes a reference of its own, the
/// binding stays live for the later readers, and the back edge releases the binding's reference
/// (GRC_NO_SUCCESSORCHILDREADLATER).
/// </summary>
public sealed partial class Lowering
{
    private static bool SuccessorChildReadLaterEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORCHILDREADLATER") is null;

    // Whether an argument of the self call being lowered that follows the one at the index
    // mentions the name.
    private bool IsReadByLaterSuccessorArgument(string name, int index)
    {
        if (!SuccessorChildReadLaterEnabled || _loweringSelfCallArguments is not { } arguments)
        {
            return false;
        }

        for (int later = index + 1; later < arguments.Count; later++)
        {
            if (ExprMentionsName(arguments[later], name, 0))
            {
                return true;
            }
        }

        return false;
    }
}
