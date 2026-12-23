namespace Ashes.Semantics;

/// <summary>
/// A reference-counted cell never points at an arena one. In <c>Name(fromInt(n)) :: Name("jj") ::
/// two(n - 1)</c> the inner cell stays in the arena, since its constant head is an arena value of a
/// type with a function field, and the outer one, whose head was built counted, was allocated on the
/// counted heap over it: the arena took the inner cell back while the list was still held. The
/// request of a cell whose tail is such a cell is dropped before the owners of its parts are
/// decided, so the outer cell stays in the arena with it (<c>GRC_NO_CELLOVERARENATAIL</c>).
/// </summary>
public sealed partial class Lowering
{
    private LoweredValueRequest WithoutCountedCellOverArenaTail(LoweredValueRequest request, int tailTemp)
        => Environment.GetEnvironmentVariable("GRC_NO_CELLOVERARENATAIL") is null
            && request.EmitsRuntime(LoweredValueRuntimeRepresentation.List)
            && !IsRuntimeManagedResultTemp(tailTemp)
            && DefinitionOf(tailTemp) is IrInst.Alloc { RuntimeManaged: false }
                ? request with { RuntimeRepresentation = request.RuntimeRepresentation & ~LoweredValueRuntimeRepresentation.List }
                : request;
}

// The other way round: a list a producer's cell holds as its head, built in the arena because one of
// its own cells could not be counted (`(t :: "m" :: ts) :: built(n - 1)`: a literal is no counted
// head, and the cell over it follows it into the arena). The producer's cell would follow too, and
// the copy that closes the function's result moves the heads of such cells as they are: the result
// pointed at arena cells. The head is copied onto the counted heap like a tuple or a string head
// (GRC_NO_PRODUCERARENALISTHEAD); the copy shares the counted lists the arena cells were built over.
public sealed partial class Lowering
{
    private bool IsArenaListHeadOfProducerCell(TypeRef headType, int headTemp)
        => Environment.GetEnvironmentVariable("GRC_NO_PRODUCERARENALISTHEAD") is null
            && headType is TypeRef.TList
            && IsArenaCellBuiltHere(headTemp, 0);
}
