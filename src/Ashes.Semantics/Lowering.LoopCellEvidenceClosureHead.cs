using Ashes.Frontend;

namespace Ashes.Semantics;

// A constrained function consed at its evidence onto a loop's arena accumulator (`go(n - 1)(pairUp ::
// acc)` in a body over Add, the element type keeping the body's variables). The evidence application
// gives a counted closure, kept in an owned slot of the loop: the back edge cannot release it, since
// the accumulator holds it, and the next iteration overwrites the slot. Each iteration left the
// closure, its environment and its captures behind. The cell stores the closure's arena copy instead,
// as an arena constructor or a list literal's cell does (Lowering.ArenaElementEvidenceClosure.cs), and
// the counted closure is released right there. The copy lives in the arena window of the cell itself.
// A cell the back edge copies, and one of a reference-counted accumulator, take their own references
// (GRC_NO_LOOPCELLEVIDENCECLOSUREHEAD).
public sealed partial class Lowering
{
    private static bool LoopCellEvidenceClosureHeadEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_LOOPCELLEVIDENCECLOSUREHEAD") is null;

    // The successor may be asked for as a reference-counted list even though the accumulator stays in
    // the arena; an arena head keeps its cell there.
    private bool ConsesEvidenceClosureOntoArenaAccumulator(Expr.Cons cons)
        => LoopCellEvidenceClosureHeadEnabled
            && GeneralRcEnabled
            && !_inCoroutineBody
            && _tcoCtx is { } tco
            && _tcoArgumentDestination is { } destination
            && ReferenceEquals(destination.Loop, tco)
            && !tco.IsRuntimeManagedSlot(destination.Slot)
            && !IsBackEdgeCopiedCell(cons)
            && EvidenceValueReadRoot(cons.Head) is not null;

    private LoweredValue LowerConsHead(Expr.Cons cons, LoweredValueRequest request, TypeRef? expectedElementType)
    {
        if (!ConsesEvidenceClosureOntoArenaAccumulator(cons))
        {
            return LowerSuccessorCellHead(cons, request, expectedElementType);
        }

        _elementEvidenceClosureResults.Clear();
        LoweredValue head = LowerElementReadingEvidence(cons.Head, () => LowerSuccessorCellHead(cons, request, expectedElementType), arenaCell: true);
        int stored = CopyElementEvidenceClosureIntoArena(head.Temp);
        return stored == head.Temp ? head : CreateLoweredValue(stored, head.Type);
    }
}
