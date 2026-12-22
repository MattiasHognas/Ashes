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
        var visited = new HashSet<int>();
        _consHeadWithdrawLoop = info.Tco;
        for (Expr cell = info.ArgExpressions[index]; cell is Expr.Cons cons; cell = cons.Tail)
        {
            if (heads.TryGetValue(cons, out int headTemp)
                && (IsArenaCell(headTemp) ? (int?)headTemp : LetBoundConsHeadCell(headTemp, parameterSlots)) is int headCell)
            {
                WithdrawLoopParameterRetainsOfCell(headCell, heldSlots, visited, keepPendingRetains: true);
            }
        }

        _consHeadWithdrawLoop = null;
    }

    private static bool LetBoundConsHeadEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_LETBOUNDCONSHEADRETAINS") is null;

    // The function body whose deferred back edges are being emitted: the instructions behind the
    // back edge in hand are in it and not yet in the emitted list.
    private IReadOnlyList<IrInst>? _splicedBody;

    // The arena cell a `let` bound for the head of the successor cell alone
    // (`let slot = Slot(annotation = fixed) in loop(rest)(slot :: reversed)`): the binding is stored
    // once and read once in the whole body, by the cell, so the back edge's copy is its only reader
    // as it is of a head written in place.
    private int? LetBoundConsHeadCell(int headTemp, HashSet<int> parameterSlots)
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
                    break;
                case IrInst.StoreLocal store when store.Slot == read.Slot:
                    stores++;
                    cell = store.Source;
                    break;
            }
        }

        return reads == 1 && stores == 1 && IsArenaCell(cell) ? cell : null;
    }
}
