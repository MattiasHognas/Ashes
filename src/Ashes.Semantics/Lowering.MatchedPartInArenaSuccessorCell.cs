namespace Ashes.Semantics;

/// <summary>
/// The parts of a counted tuple stored in the list cells that replace a loop parameter. A loop
/// matching two of its lists at once (<c>match (open, pending) with | (b :: bs, (n :: more) :: rest)
/// -> walk(b :: bs)(more :: rest)(order)</c>) builds the pair on the reference-counted heap, and every
/// name bound out of it takes a reference. The new cells are built before it is known where the
/// parameter is placed, in the arena, and an arena cell gives nothing back. The references of the
/// outermost cell belong to the back edge's copy when the parameter turns out counted. Those of a
/// parameter that stays in the arena (beside <c>order</c>, a list that only grows, no round resets)
/// and those of the cells behind the outermost one (<c>kids(n) :: more :: rest</c>) had no holder.
/// Each goes to an owned slot once the owners are placed: the back edge releases it where the
/// successors hold references of their own, and otherwise the next round moves it onto a list
/// released when the function returns or handed on with a result reaching the cell
/// (<c>GRC_NO_MATCHEDPARTINARENASUCCESSORCELL</c>).
/// </summary>
public sealed partial class Lowering
{
    private void KeepMatchedPartsOfArenaSuccessorCells(TcoContext tco, (int[] Temps, TypeRef[] Types) successors)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_MATCHEDPARTINARENASUCCESSORCELL") is not null
            || !GeneralRcEnabled
            || _inCoroutineBody)
        {
            return;
        }

        for (int i = 0; i < successors.Temps.Length && i < successors.Types.Length && i < tco.ParamSlots.Count; i++)
        {
            KeepMatchedPartsOfArenaSuccessorCell(successors.Temps[i], successors.Types[i], (tco, tco.ParamSlots[i]), depth: 0);
        }
    }

    // A list cell written in place is entered, with the cells it heads and the ones behind it. A
    // marker some slot already answers for is left to that slot.
    private void KeepMatchedPartsOfArenaSuccessorCell(int valueTemp, TypeRef type, (TcoContext Loop, int Slot) parameter, int depth)
    {
        type = Prune(type);
        if (depth > 8 || CanArenaReset(type) || ContainsUnresolvedLayoutType(type, []))
        {
            return;
        }

        switch (DefinitionOf(valueTemp))
        {
            case IrInst.Alloc { RuntimeManaged: false } when type is TypeRef.TList list:
                List<IrInst.StoreMemOffset> words = [.. _inst.OfType<IrInst.StoreMemOffset>().Where(store => store.BasePtr == valueTemp)];
                foreach (IrInst.StoreMemOffset word in words)
                {
                    bool isHead = word.OffsetBytes == HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListHeadIndex);
                    KeepMatchedPartsOfArenaSuccessorCell(word.Source, isHead ? list.Element : list, parameter, depth + 1);
                }

                break;
            case IrInst.RcDup { RuntimeManaged: false } when PatternOwnerAggregateDuplicates.Contains(valueTemp)
                && !_handedOverMarkerSlots.Exists(marker => marker.MarkerTemp == valueTemp && ReferenceEquals(marker.Body, _inst)):
                HandArenaCellMarkerToOwnedSlot(valueTemp, type);
                if (depth <= 1)
                {
                    _handedOverMarkerSlots[^1] = _handedOverMarkerSlots[^1] with { ArenaParameter = parameter };
                }

                break;
        }
    }
}
