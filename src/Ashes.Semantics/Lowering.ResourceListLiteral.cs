using Ashes.Frontend;

namespace Ashes.Semantics;

// A resource stored by name in a list literal (`let files = [f] in ..`) moves into the list, as it
// does into a tuple or a cons cell. The literal moved nothing: the binding closed the resource at its
// scope's end beside the list's owner, and a function returning `[f]` handed on a closed one.
//
// A literal written as the argument of a function that only reads the resources in its parameter
// (`head([f])`) is borrowed with the call, so the binding stays the owner and may be used again
// (GRC_NO_RESOURCELISTLITERAL).
public sealed partial class Lowering
{
    // The list literals passed to a function that only reads the resources inside, by reference.
    private readonly HashSet<Expr> _readResourceLists = new(ReferenceEqualityComparer.Instance);

    private void NoteResourceListOfReadingCallee(Expr rootExpr, Expr argument, int argumentIndex)
    {
        if (argument is Expr.ListLit && CalleeOnlyReadsResourcesInside(rootExpr, argumentIndex))
        {
            _readResourceLists.Add(argument);
        }
    }

    private (int, TypeRef) MovingListedResources(Expr.ListLit list, (int, TypeRef) lowered)
    {
        if (!_readResourceLists.Contains(list) && Environment.GetEnvironmentVariable("GRC_NO_RESOURCELISTLITERAL") is null)
        {
            foreach (Expr element in list.Elements)
            {
                MarkResourceStored(element);
            }
        }

        return lowered;
    }
}
