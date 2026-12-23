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
            TypeRef.TList list => SuccessorTupleElementRuleEnabled && Prune(list.Element) is not TypeRef.TFun && CanRuntimeManageTcoListElement(list.Element),
            TypeRef.TNamedType named => SuccessorTupleElementRuleEnabled && CanRuntimeManageTcoAdt(named),
            _ => false,
        };

    // The release tests whether the element is reference counted: an empty list has nothing to
    // release, and neither has a cell built in the arena.
    private bool TupleStoresOwnedNonTextElement(int stored)
        => !((_resolvingBackEdgeLoop ?? _emittingSuccessorLetCellRelease?.Tco ?? _tcoCtx) is { } loop && IsHeldByOwnedSlot(stored, loop))
            && (IsDefinedByRealizedRetain(stored)
                || IsPendingRetainOfExitRelease(stored)
                || DefinitionOf(stored) is IrInst.LoadConstInt or IrInst.Alloc { RuntimeManaged: false } or IrInst.AllocAdt { RuntimeManaged: false });
}
