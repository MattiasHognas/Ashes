namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A cell consed onto a loop's list parameter is reference-counted only when the parameter's own
    // list can be copied onto the counted heap: the loop's first one may be the caller's arena list.
    // An element holding a value with no counted copy (a record of a closure whose type is not
    // admitted to counted data, `boxes(rest)(box(head) :: acc)`) leaves the cell in the arena, as
    // any other accumulator of such elements is, whatever placement the head itself has
    // (GRC_NO_UNCOPYABLEACCUMULATORELEMENT).
    private LoweredValueRequest KeepCellOverUncopyableAccumulatorInArena(LoweredValue head, LoweredValueRequest request)
        => request.RuntimeTcoListTailSlot is null
            || Environment.GetEnvironmentVariable("GRC_NO_UNCOPYABLEACCUMULATORELEMENT") is not null
            || HasCountedListElementCopy(head.Type)
                ? request
                : request with { RuntimeRepresentation = request.RuntimeRepresentation & ~LoweredValueRuntimeRepresentation.List };

    // Whether EmitRuntimeManagedTcoDeepCopy can express the type; a named type it can express copies
    // its own fields.
    private bool HasCountedListElementCopy(TypeRef type)
        => Prune(type) switch
        {
            TypeRef.TList list => HasCountedListElementCopy(list.Element),
            TypeRef.TTuple tuple => tuple.Elements.All(HasCountedListElementCopy),
            TypeRef.TNamedType named => CanCopyOutAdt(named, out _)
                || CanRuntimeManageTcoAdt(named)
                || NeedsRuntimeManagedAdtNormalizer(named)
                || IsInlineCopiedContractRecord(named),
            _ => true,
        };
}
