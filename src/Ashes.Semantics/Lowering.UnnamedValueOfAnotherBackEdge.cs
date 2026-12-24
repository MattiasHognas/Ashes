namespace Ashes.Semantics;

/// <summary>
/// A loop handing its state on as it is beside a back edge that hands on a call's answer a let binds
/// (<c>let made = wrapped(text(i))(s) in if i % 3 == 0 then go(i - 1)(s) else go(i - 1)(made)</c>,
/// a state kept in the arena, a list of closures say). The text no name was bound to is read by the
/// answer, and only the parameters it was handed to were looked for: as the argument of a self call,
/// or as the call's answer stored into a parameter at once. The answer behind the let was neither,
/// so the round handing <c>s</c> on released the text the round before had made, though a closure
/// in <c>s</c> reads it. Every parameter some back edge stores a value into that is made from the
/// text counts, whatever lies between; one on the counted heap or one that only ever takes owned
/// answers holds references of its own (<c>GRC_NO_UNNAMEDVALUEOFANOTHERBACKEDGE</c>).
/// </summary>
public sealed partial class Lowering
{
    // Per parameter of a loop, the slots its successors are made from, for the body being spliced.
    private readonly Dictionary<int, HashSet<int>> _slotsMadeIntoParameter = [];
    private IReadOnlyList<IrInst>? _bodyOfSlotsMadeIntoParameter;

    private void AddPositionsMadeFromSlot(PendingTcoReset info, int originSlot, bool successorsNormalized, HashSet<int> positions)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_UNNAMEDVALUEOFANOTHERBACKEDGE") is not null
            || _splicedBody is not List<IrInst> spliced
            || info.Tco.Body is not { } body)
        {
            return;
        }

        if (!ReferenceEquals(_bodyOfSlotsMadeIntoParameter, spliced))
        {
            _slotsMadeIntoParameter.Clear();
            _bodyOfSlotsMadeIntoParameter = spliced;
        }

        HashSet<int> ownReferences = PositionsHoldingOwnReferences(info.Tco, body);
        for (int position = 0; position < info.ParamSlots.Length && position < info.ArgTypes.Length; position++)
        {
            if (!positions.Contains(position)
                && !ownReferences.Contains(position)
                && !CanArenaReset(Prune(info.ArgTypes[position]))
                && !(successorsNormalized && info.ParamPlacements[position]?.Representation == TcoPlacementRepresentation.RuntimeRc)
                && SlotsMadeIntoParameter(info.ParamSlots, info.ParamSlots[position], spliced).Contains(originSlot))
            {
                positions.Add(position);
            }
        }
    }

    // What another parameter holds is not followed: the caller follows the parameters itself.
    private HashSet<int> SlotsMadeIntoParameter(int[] parameterSlots, int parameterSlot, List<IrInst> body)
    {
        if (_slotsMadeIntoParameter.TryGetValue(parameterSlot, out HashSet<int>? slots))
        {
            return slots;
        }

        List<IrInst> emitted = _inst;
        _inst = body;
        try
        {
            slots = LocalSlotsReachingTemps(
                body.OfType<IrInst.StoreLocal>().Where(store => store.Slot == parameterSlot).Select(store => store.Source),
                independentSlots: [.. parameterSlots]);
        }
        finally
        {
            _inst = emitted;
        }

        _slotsMadeIntoParameter[parameterSlot] = slots;
        return slots;
    }
}
