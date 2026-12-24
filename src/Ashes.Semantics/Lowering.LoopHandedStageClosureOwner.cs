using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A closure a call built over a `let` owner of the iteration (`let f = emitAdd("p")(r)`) is an
    // arena closure reading the owner. Handed to the next iteration (`go(n - 1)(f)`,
    // `go(n - 1)(if c then f else best)`) in a position the back edge leaves in the arena, it outlives
    // the back edge, which released the owner: the next iteration's call of the closure read freed
    // memory. Such a back edge keeps every owner a call's arena closure borrowed: a leak instead of
    // a use after free. A position placed on the reference-counted heap copies its successor there
    // by the closure's normalizer, which takes references of its own, and releases as before
    // (GRC_NO_LOOPHANDEDSTAGECLOSUREOWNER).
    private static bool LoopHandedStageClosureOwnerEnabled
        => ArenaClosureOwnerKeptEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_LOOPHANDEDSTAGECLOSUREOWNER") is null;

    // Per argument: a value that can hold an arena closure, not a counted value already, naming a
    // value of the iteration (not a parameter) that can hold one.
    private bool[] HandedOnArenaClosureArguments(TcoContext tco, List<Expr> arguments, (int[] Temps, TypeRef[] Types) lowered)
    {
        var handed = new bool[arguments.Count];
        if (!LoopHandedStageClosureOwnerEnabled)
        {
            return handed;
        }

        for (int i = 0; i < arguments.Count && i < lowered.Temps.Length && i < lowered.Types.Length; i++)
        {
            handed[i] = !IsRuntimeRcTemp(lowered.Temps[i])
                && !HoldsNoArenaClosure(lowered.Types[i], new HashSet<string>(StringComparer.Ordinal))
                && NamesIterationArenaClosureValue(tco, arguments[i]);
        }

        return handed;
    }

    private bool NamesIterationArenaClosureValue(TcoContext tco, Expr argument)
    {
        foreach (string name in FreeVars(argument, new HashSet<string>(StringComparer.Ordinal)))
        {
            if (!tco.ParamNames.Contains(name, StringComparer.Ordinal)
                && LookupOwnedValue(name) is { Type: { } type }
                && !HoldsNoArenaClosure(type, new HashSet<string>(StringComparer.Ordinal)))
            {
                return true;
            }
        }

        return false;
    }

    // At a back edge resolved with its placements final: a position left in the arena hands the
    // closure on as it is.
    private static bool KeptForHandedOnArenaClosure(PendingTcoReset info, OwnershipInfo owned)
    {
        if (!owned.BorrowedByArenaClosure || !LoopHandedStageClosureOwnerEnabled
            || info.KeptOwnerEdge.Unreached.Contains(owned))
        {
            return false;
        }

        if (info.BorrowedByCallClosureHandedOn.TryGetValue(owned, out bool parked))
        {
            return !parked;
        }

        for (int i = 0; i < info.HandsOnArenaClosure.Length; i++)
        {
            if (info.HandsOnArenaClosure[i]
                && (i >= info.ParamSlots.Length || !info.Tco.IsRuntimeManagedSlot(info.ParamSlots[i])))
            {
                return true;
            }
        }

        return false;
    }

    // A release on a back edge of a loop another of whose back edges keeps the owner is placed where
    // it is: lifetime placement would otherwise carry the release onto every path leaving the
    // owner's last read, the keeping back edge included.
    private void EmitIterationOwnedDropBesideKeepingBackEdge(PendingTcoReset info, OwnershipInfo owned)
    {
        bool keptElsewhere = owned.BorrowedByArenaClosure
            && _pendingTcoResets.Values.Any(reset => ReferenceEquals(reset.Tco, info.Tco) && KeptForHandedOnArenaClosure(reset, owned))
            || _ownersKeptAtBackEdge.Contains(owned);
        bool resultMayView = owned.ResultMayViewValue;
        owned.ResultMayViewValue |= keptElsewhere;
        EmitWithBackEdgeCellOwner(info, owned, () => EmitIterationOwnedDrop(owned));
        owned.ResultMayViewValue = resultMayView;
    }

    // The owned slot general RC releases at the back edge for the same owner.
    private static bool KeptForHandedOnArenaClosure(PendingTcoReset info, int slot)
        => info.IterationOwnedDrops.Any(owned => owned.Slot == slot && KeptForHandedOnArenaClosure(info, owned));

    // A loop without an arena reset releases at the self call itself.
    private bool KeptForHandedOnArenaClosure(TcoContext tco, List<Expr> arguments, (int[] Temps, TypeRef[] Types) lowered, OwnershipInfo owned)
        => owned.BorrowedByArenaClosure
            && (OwnersBorrowedByCallClosureHandedOn(tco, arguments, lowered.Types, [owned]).TryGetValue(owned, out bool parked)
                ? !parked
                : HandedOnArenaClosureArguments(tco, arguments, lowered).Any(handed => handed));
}
