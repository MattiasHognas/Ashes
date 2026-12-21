namespace Ashes.Semantics;

// The duplicate a pattern owner takes for an arena cell of a loop's result is a marker until the
// owners are placed: a retain when the owner's root parameter ends up on the reference-counted heap,
// an identity copy of the borrowed part otherwise. The owned slot the duplicate is kept in is
// released behind the result's copy, so it may hold the duplicate only once that is a retain: a
// marker left an identity took no reference, and releasing the slot would give up one the
// parameter's own list still holds (`then Some(span)`, the span matched out of a list of tuples
// that stays in the arena, freed the span under the list on every hit).
public sealed partial class Lowering
{
    private static bool LoopResultOwnerMarkerSettleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_LOOPRESULTOWNERMARKERSETTLE") is null;

    // The owned slots storing a duplicate that is still a marker, by the function they are in.
    private readonly List<(object Function, int MarkerTemp, int OwnedSlot)> _loopResultOwnerMarkerSlots = [];

    private void NoteLoopResultOwnerDuplicateMarker(int duplicatedTemp, int ownedSlot)
    {
        if (LoopResultOwnerMarkerSettleEnabled
            && DefinitionOf(duplicatedTemp) is IrInst.RcDup { RuntimeManaged: false })
        {
            _loopResultOwnerMarkerSlots.Add((_tempOwnershipFacts, duplicatedTemp, ownedSlot));
        }
    }

    // Once the function's pattern owners are placed: the store of a marker that stayed an identity
    // becomes a dead constant, so its slot stays empty and its release is skipped.
    private void SettleLoopResultOwnerDuplicateMarkers()
    {
        for (int index = _loopResultOwnerMarkerSlots.Count - 1; index >= 0; index--)
        {
            (object function, int markerTemp, int ownedSlot) = _loopResultOwnerMarkerSlots[index];
            if (!ReferenceEquals(function, _tempOwnershipFacts))
            {
                continue;
            }

            _loopResultOwnerMarkerSlots.RemoveAt(index);
            if (_inst.Exists(instruction => instruction is IrInst.RcDup { RuntimeManaged: true } duplicate && duplicate.Target == markerTemp))
            {
                continue;
            }

            int storeIndex = _inst.FindIndex(instruction => instruction is IrInst.StoreLocal store && store.Slot == ownedSlot && store.Source == markerTemp);
            if (storeIndex >= 0)
            {
                _inst[storeIndex] = new IrInst.LoadConstInt(NewTemp(), 0);
            }
        }
    }
}
