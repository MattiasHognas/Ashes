namespace Ashes.Semantics;

// A successor tuple over names matched out of the parameter's list (`| (_, h :: t) -> let w = (h, t)
// in loop(i + 1)(w)`) holds a retain of the text and one of the list. Only a tuple whose heap
// elements are all texts was released, so every turn left both references behind. A list or a
// constructor's cell is an element like a text is, when the construction took a reference to it
// (GRC_NO_SUCCESSORTUPLEELEMENT).
public sealed partial class Lowering
{
    private static bool SuccessorTupleElementRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORTUPLEELEMENT") is null;

    // Asking about a list of functions would call for the lowering that admits closures as data, so
    // such a list is left out.
    private bool IsReleasableTupleElement(TypeRef element)
        => Prune(element) switch
        {
            TypeRef.TStr => true,
            TypeRef.TList list => SuccessorTupleElementRuleEnabled
                && (Prune(list.Element) is TypeRef.TFun function ? IsReleasableClosureElement(function) : CanRuntimeManageTcoListElement(list.Element)),
            TypeRef.TNamedType named => SuccessorTupleElementRuleEnabled && CanRuntimeManageTcoAdt(named),
            TypeRef.TFun function => IsReleasableClosureElement(function),
            _ => false,
        };

    // A closure matched out of the parameter is an element like a list is
    // (`| (f, i) :: rest -> let p = (f, i + 1) in loop(rest)(p :: acc)`), when its type is admitted to
    // counted data: the cell the pair is consed into then holds a copy with a reference of its own
    // (GRC_NO_LETTUPLECLOSUREELEMENT). The admission is read, which calls for no second lowering.
    private bool IsReleasableClosureElement(TypeRef.TFun function)
        => SuccessorTupleElementRuleEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_LETTUPLECLOSUREELEMENT") is null
            && IsClosureTypeAdmitted(function);

    // The parts of an arena tuple hold their references apart from each other: `(h, t)` over a
    // parameter handed on as it was takes one to the text `h` and only reads the list `t`. Judged as
    // one, the part that borrows kept the other's reference from being released. Each heap element
    // is judged, and released, through the tuple's type with every other element masked as a number
    // (GRC_NO_TUPLEPARTSAPART).
    private List<TypeRef> TuplePartsApart(TypeRef type)
    {
        if (Prune(type) is not TypeRef.TTuple tuple || Environment.GetEnvironmentVariable("GRC_NO_TUPLEPARTSAPART") is not null)
        {
            return [type];
        }

        List<int> heap = [.. Enumerable.Range(0, tuple.Elements.Count).Where(index => !CanArenaReset(Prune(tuple.Elements[index])))];
        return heap.Count < 2
            ? [type]
            : [.. heap.Select(part => new TypeRef.TTuple([.. tuple.Elements.Select((element, index) => index == part ? element : new TypeRef.TInt())]))];
    }

    // The release tests whether the element is reference counted: an empty list has nothing to
    // release, and neither has a cell built in the arena.
    private bool TupleStoresOwnedNonTextElement(int stored)
        => !((_resolvingBackEdgeLoop ?? _emittingSuccessorLetCellRelease?.Tco ?? _tcoCtx) is { } loop && IsHeldByOwnedSlot(stored, loop))
            && (IsDefinedByRealizedRetain(stored)
                || IsPendingRetainOfExitRelease(stored)
                || DefinitionOf(stored) is IrInst.LoadConstInt or IrInst.Alloc { RuntimeManaged: false } or IrInst.AllocAdt { RuntimeManaged: false }
                || IsArenaClosureElement(stored));

    // A closure made in the arena beside one another arm hands on (`if c then ((s, []), f) else ((s,
    // js), given (j) -> show(q))`): the release passes the new one by, and must not keep the
    // reference taken to `f` (GRC_NO_ARENACLOSURETUPLEELEMENT).
    private bool IsArenaClosureElement(int stored)
        => DefinitionOf(stored) is IrInst.MakeClosure { RuntimeManaged: false }
            && Environment.GetEnvironmentVariable("GRC_NO_ARENACLOSURETUPLEELEMENT") is null;
}
