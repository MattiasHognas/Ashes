using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A chain of cells consed onto a recursive producer's call (`Load(i, 0) :: Load(i, 1) :: mk(i - 1)`).
/// The cell over the call is placed on the reference-counted heap, as a producer's cell is, but a
/// cell before it was placed by its own head and stayed in the arena; the function's result was
/// then that arena cell, so the counted cell after it pointed at the next level's arena result and
/// was released by nothing: every counted cell of the chain stayed behind.
///
/// Every cell of the chain takes the producer's request, so the chain is counted from its first
/// cell, as a single producer cell is.
/// </summary>
public sealed partial class Lowering
{
    private static bool ProducerChainCellEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_PRODUCERCHAINCELL") is null;

    private bool IsProducerChainCell(Expr.Cons cons)
        => ProducerChainCellEnabled
            && StripOrSelf(cons.Tail) is Expr.Cons inner
            && (IsRecursiveProducerTail(inner.Tail) || IsProducerChainCell(inner));
}
