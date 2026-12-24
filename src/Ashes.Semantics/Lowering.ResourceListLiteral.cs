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
        if (!StoresListedAsLowered(list) && MovesListedResources(list))
        {
            foreach (Expr element in list.Elements)
            {
                MarkResourceStored(element);
            }
        }

        return lowered;
    }

    private bool MovesListedResources(Expr.ListLit list)
        => !_readResourceLists.Contains(list) && Environment.GetEnvironmentVariable("GRC_NO_RESOURCELISTLITERAL") is null;

    // An element that may be the resource of another one (`[f, k]`, `k` chosen between `f` and `g`) is
    // read behind the store of that one, so that it is an invalid handle when it is the same
    // (GRC_NO_LISTEDCHOICE).
    private bool StoresListedAsLowered(Expr list)
    {
        if (_borrowedResourceBindings.Count == 0)
        {
            return false;
        }

        List<Expr> elements = ListedElements(list);
        return elements.Count > 1
            && elements.OfType<Expr.Var>().Any(element => BorrowedChoiceBoundTo(element.Name) is not null)
            && Environment.GetEnvironmentVariable("GRC_NO_LISTEDCHOICE") is null;
    }

    private static List<Expr> ListedElements(Expr list)
    {
        var elements = new List<Expr>();
        while (list is Expr.Cons cons)
        {
            elements.Add(cons.Head);
            list = cons.Tail;
        }

        elements.AddRange(list is Expr.ListLit literal ? literal.Elements : [list]);
        return elements;
    }

    // Called behind the lowering of an element and in front of the next one's.
    private Expr StoringListedElement(Expr list, Expr element)
    {
        if (StoresListedAsLowered(list) && (list is not Expr.ListLit literal || MovesListedResources(literal)))
        {
            MarkResourceStored(element);
        }

        return element;
    }

    private void StoreConsHeadBehindTail(Expr.Cons cons)
    {
        if (!StoresListedAsLowered(cons))
        {
            MarkResourceStored(cons.Head);
        }
    }
}
