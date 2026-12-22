using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A cell of a chain consed onto a loop's list parameter
/// (`loop(rest)(Slot(annotation = fixed) :: Slot(annotation = fixed) :: reversed)`) is
/// reference-counted, and a head the arena holds is copied onto the reference-counted heap as the
/// cell is built (OwnChainHeadOverReferenceCountedTail). The copy takes a reference of its own to
/// every part, and the arena head releases nothing, so the retain its construction made of a
/// loop-parameter read stayed: one reference too many per cell. The heads are recorded by cell
/// and their retains withdrawn at the back edge the chain is a successor of, as the retains of a
/// head the back edge itself copies are.
/// </summary>
public sealed partial class Lowering
{
    private static bool ChainHeadHeldRetainsEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CHAINHEADHELDRETAINS") is null;

    // The arena head each chain cell copied onto the reference-counted heap, by loop.
    private readonly Dictionary<TcoContext, Dictionary<Expr, int>> _copiedChainHeadsByLoop = new(ReferenceEqualityComparer.Instance);

    private void NoteCopiedChainHead(Expr.Cons cons, int headTemp)
    {
        if (!ChainHeadHeldRetainsEnabled || _tcoCtx is not { } loop)
        {
            return;
        }

        if (!_copiedChainHeadsByLoop.TryGetValue(loop, out Dictionary<Expr, int>? heads))
        {
            heads = new Dictionary<Expr, int>(ReferenceEqualityComparer.Instance);
            _copiedChainHeadsByLoop[loop] = heads;
        }

        heads[cons] = headTemp;
    }

    // The chain is walked from the successor expression itself: a chain bound by a `let` or joined
    // by a `match` is not one the back edge is known to be the only reader of.
    private void WithdrawLoopParameterRetainsOfCopiedChainHeads(PendingTcoReset info, int index)
    {
        if (!_copiedChainHeadsByLoop.TryGetValue(info.Tco, out Dictionary<Expr, int>? heads))
        {
            return;
        }

        List<(int Slot, int ActiveSlot)> parameters = BackEdgeLoopParameters(info);
        HashSet<int> parameterSlots = [.. parameters.Select(parameter => parameter.Slot)];
        HashSet<int> heldSlots = ParametersHeldToTheEnd(parameters);
        HashSet<int> copiedReads = CopiedChainHeadReads(heads);
        var visited = new HashSet<int>();
        _consHeadWithdrawLoop = info.Tco;
        for (Expr cell = info.ArgExpressions[index]; cell is Expr.Cons cons; cell = cons.Tail)
        {
            if (heads.TryGetValue(cons, out int headTemp)
                && (IsArenaCell(headTemp) ? (int?)headTemp : LetBoundConsHeadCell(headTemp, parameterSlots, copiedReads)) is int headCell)
            {
                WithdrawLoopParameterRetainsOfCell(headCell, heldSlots, visited, keepPendingRetains: true);
            }
        }

        _consHeadWithdrawLoop = null;
    }

    private static bool CopiedChainHeadReadsEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_COPIEDCHAINHEADREADS") is null;

    // The reads of a local each copied chain head of the loop was loaded by (through its borrows):
    // a let-bound head read only by such cells (`slot :: slot :: reversed`) is copied at every
    // read, each copy holding its own references, so the arena cell's retains are read by none.
    private HashSet<int> CopiedChainHeadReads(Dictionary<Expr, int> heads)
    {
        HashSet<int> reads = [];
        if (!CopiedChainHeadReadsEnabled || _splicedBody is not { } body)
        {
            return reads;
        }

        foreach (int head in heads.Values)
        {
            int root = head;
            for (int depth = 0; depth < 8 && BorrowSourceIn(body, root) is int source; depth++)
            {
                root = source;
            }

            reads.Add(root);
        }

        return reads;
    }

    private static bool BackEdgeCopiedHeadReadsEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_BACKEDGECOPIEDHEADREADS") is null;

    // The reads a head the back edge in hand copies may share its binding with: the loop's copied
    // chain heads, and this head's own read. A binding read by one arm's successor cell and by
    // another arm's chain (`slot :: reversed` beside `Slot(..) :: slot :: reversed`) is copied at
    // every read, so the arena cell's retains go to none of them.
    private HashSet<int>? BackEdgeCopiedHeadReads(int headTemp)
    {
        if (!BackEdgeCopiedHeadReadsEnabled
            || _consHeadWithdrawLoop is not { } loop
            || _splicedBody is not { } body
            || !_copiedChainHeadsByLoop.TryGetValue(loop, out Dictionary<Expr, int>? heads))
        {
            return null;
        }

        HashSet<int> reads = CopiedChainHeadReads(heads);
        int root = headTemp;
        for (int depth = 0; depth < 8 && BorrowSourceIn(body, root) is int source; depth++)
        {
            root = source;
        }

        reads.Add(root);
        return reads;
    }

    private static int? BorrowSourceIn(IReadOnlyList<IrInst> body, int temp)
    {
        foreach (IrInst instruction in body)
        {
            if (instruction is IrInst.Borrow borrow && borrow.Target == temp)
            {
                return borrow.SourceTemp;
            }
        }

        return null;
    }

    private static bool LetBoundConsHeadEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_LETBOUNDCONSHEADRETAINS") is null;

    // The function body whose deferred back edges are being emitted: the instructions behind the
    // back edge in hand are in it and not yet in the emitted list.
    private IReadOnlyList<IrInst>? _splicedBody;

    // The arena cell a `let` bound for the head of the successor cell alone
    // (`let slot = Slot(annotation = fixed) in loop(rest)(slot :: reversed)`): the binding is stored
    // once and read once in the whole body, by the cell, so the back edge's copy is its only reader
    // as it is of a head written in place. Read more than once, every read must be a copied chain
    // head's (CopiedChainHeadReads).
    private int? LetBoundConsHeadCell(int headTemp, HashSet<int> parameterSlots, HashSet<int>? copiedReads = null)
    {
        while (FindLastInstruction(instruction => instruction is IrInst.Borrow borrow && borrow.Target == headTemp) is >= 0 and int borrowIndex)
        {
            headTemp = ((IrInst.Borrow)_inst[borrowIndex]).SourceTemp;
        }

        if (!LetBoundConsHeadEnabled
            || _splicedBody is not { } body
            || FindLastInstruction(instruction => instruction is IrInst.LoadLocal load && load.Target == headTemp) is not (>= 0 and int loadIndex)
            || _inst[loadIndex] is not IrInst.LoadLocal read
            || parameterSlots.Contains(read.Slot))
        {
            return null;
        }

        int reads = 0;
        int copied = 0;
        int cell = -1;
        int stores = 0;
        for (int index = 0; index < body.Count; index++)
        {
            switch (body[index])
            {
                // The binding's own release at the end of its scope reads it too, and releases
                // nothing of an arena cell.
                case IrInst.LoadLocal load when load.Slot == read.Slot
                    && !(index + 1 < body.Count && body[index + 1] is IrInst.RcDrop { RuntimeManaged: false } drop && drop.SourceTemp == load.Target):
                    reads++;
                    copied += copiedReads is not null && copiedReads.Contains(load.Target) ? 1 : 0;
                    break;
                case IrInst.StoreLocal store when store.Slot == read.Slot:
                    stores++;
                    cell = store.Source;
                    break;
            }
        }

        return (reads == 1 || (reads > 1 && copied == reads)) && stores == 1 && IsArenaCell(cell) ? cell : null;
    }
}
