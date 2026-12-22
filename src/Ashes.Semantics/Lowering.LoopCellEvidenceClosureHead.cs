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

    private static bool LoopLetEvidenceClosureHeadEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_LOOPLETEVIDENCECLOSUREHEAD") is null;

    // The function a loop's let reads at its evidence when the let heads a cell (`let p = pairUp in
    // go(n - 1)(p :: acc)`).
    private Expr? _loopLetEvidenceRead;

    // A name bound to the applied closure and consed onto the accumulator keeps it from the back
    // edge's release as the direct head does. The let is bound to the arena copy itself, so every
    // use of the name reads an arena closure and the counted one is released at the binding. A
    // closure type admitted to counted data keeps its owned slot
    // (GRC_NO_LOOPLETEVIDENCECLOSUREHEAD).
    private (int Temp, TypeRef Type) LowerLoopLetValue(Expr.Let let, LoweredValueRequest request)
    {
        if (!LoopLetEvidenceClosureHeadEnabled
            || !GeneralRcEnabled
            || _inCoroutineBody
            || _tcoCtx is null
            || EvidenceValueReadRoot(let.Value) is not { } root
            || !HeadsCell(let.Name, let.Body))
        {
            return LowerLetValue(let, request);
        }

        Expr? outer = _loopLetEvidenceRead;
        _loopLetEvidenceRead = root;
        _elementEvidenceClosureResults.Clear();
        try
        {
            (int temp, TypeRef type) = LowerElementReadingEvidence(let.Value, () => LowerLetValue(let, request), arenaCell: true);
            return (CopyElementEvidenceClosureIntoArena(temp), type);
        }
        finally
        {
            _loopLetEvidenceRead = outer;
        }
    }

    private bool LoopLetKeepsCountedClosure(Expr root, TypeRef resultType)
        => ReferenceEquals(root, _loopLetEvidenceRead) && IsClosureDataAdmissible(Prune(resultType));

    private static bool HeadsCell(string name, Expr expression)
        => (expression is Expr.Cons { Head: Expr.Var head } && string.Equals(head.Name, name, StringComparison.Ordinal))
            || BinderScanChildren(expression).Any(child => HeadsCell(name, child));
}
