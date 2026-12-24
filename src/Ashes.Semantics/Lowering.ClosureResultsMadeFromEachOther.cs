namespace Ashes.Semantics;

/// <summary>
/// Two calls' closure results each bring a reference of their own, and two slots hold one reference
/// only where one value was made from the other (the slot a constructor storing the result made, a
/// call answering the closure it was given, the slot an earlier round's value was moved to). Every
/// pair of slots was compared at the return all the same: a function storing ten results of calls in
/// a list had 1,200 comparisons, two thirds of its instructions, and the number grew with the square
/// of the calls. A walk of the body notes which of the slots a value may be made from, and two
/// slots with nothing of each other are left out (<c>GRC_NO_CLOSURERESULTSMADEFROMEACHOTHER</c>).
/// </summary>
public sealed partial class Lowering
{
    // Per slot, those of `ownedSlots` whose value may be the slot's or may have gone into making it;
    // null when the rule is off. Walked twice, so that a value an earlier round of a loop left in a
    // slot is followed as well.
    private Dictionary<int, HashSet<int>>? ClosureResultsMadeFromEachOther(HashSet<int> ownedSlots)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_CLOSURERESULTSMADEFROMEACHOTHER") is not null)
        {
            return null;
        }

        Dictionary<int, HashSet<int>> temps = [];
        Dictionary<int, HashSet<int>> slots = [];
        NoteValuesOfOwnedSlots(ownedSlots, temps, slots);
        for (int walk = 0; walk < 2; walk++)
        {
            foreach (IrInst instruction in _inst)
            {
                PassOnOwnedValues(instruction, temps, slots);
            }
        }

        return slots;
    }

    // Marks each value stored into an owned slot, back through the copies it was read from, so that
    // whatever else is made from the same value carries the slot's mark. Another owned slot ends the
    // way back: what is read from it carries its own.
    private void NoteValuesOfOwnedSlots(HashSet<int> ownedSlots, Dictionary<int, HashSet<int>> temps, Dictionary<int, HashSet<int>> slots)
    {
        Dictionary<int, IrInst> definitions = [];
        Dictionary<int, List<int>> stores = [];
        foreach (IrInst instruction in _inst)
        {
            switch (instruction)
            {
                case IrInst.LoadLocal load:
                    definitions[load.Target] = load;
                    break;
                case IrInst.Borrow borrow:
                    definitions[borrow.Target] = borrow;
                    break;
                case IrInst.LoadConstInt constant:
                    definitions[constant.Target] = constant;
                    break;
                case IrInst.StoreLocal store:
                    if (!stores.TryGetValue(store.Slot, out List<int>? sources))
                    {
                        sources = [];
                        stores[store.Slot] = sources;
                    }

                    sources.Add(store.Source);
                    break;
            }
        }

        foreach (int owned in ownedSlots)
        {
            AddOwnedValue(slots, owned, owned);
            Stack<int> pending = new(stores.GetValueOrDefault(owned) ?? []);
            HashSet<int> visited = [];
            while (pending.TryPop(out int temp))
            {
                IrInst? definition = definitions.GetValueOrDefault(temp);
                if (!visited.Add(temp) || definition is IrInst.LoadConstInt)
                {
                    continue;
                }

                AddOwnedValue(temps, temp, owned);
                if (definition is IrInst.Borrow borrow)
                {
                    pending.Push(borrow.SourceTemp);
                }
                else if (definition is IrInst.LoadLocal load && !ownedSlots.Contains(load.Slot))
                {
                    AddOwnedValue(slots, load.Slot, owned);
                    foreach (int source in stores.GetValueOrDefault(load.Slot) ?? [])
                    {
                        pending.Push(source);
                    }
                }
            }
        }
    }

    private static void PassOnOwnedValues(IrInst instruction, Dictionary<int, HashSet<int>> temps, Dictionary<int, HashSet<int>> slots)
    {
        switch (instruction)
        {
            case IrInst.StoreLocal store:
                PassOn(temps, store.Source, slots, store.Slot);
                return;
            case IrInst.LoadLocal load:
                PassOn(slots, load.Slot, temps, load.Target);
                return;
            case IrInst.StoreMemOffset store:
                PassOn(temps, store.Source, temps, store.BasePtr);
                return;
            case IrInst.SetAdtField field:
                PassOn(temps, field.Source, temps, field.Ptr);
                return;
        }

        foreach (int defined in StateMachineTransform.GetDefinedTemps(instruction))
        {
            foreach (int used in StateMachineTransform.GetUsedTemps(instruction))
            {
                PassOn(temps, used, temps, defined);
            }
        }
    }

    private static void PassOn(Dictionary<int, HashSet<int>> from, int source, Dictionary<int, HashSet<int>> to, int target)
    {
        if (!from.TryGetValue(source, out HashSet<int>? values))
        {
            return;
        }

        if (!to.TryGetValue(target, out HashSet<int>? held))
        {
            held = [];
            to[target] = held;
        }

        held.UnionWith(values);
    }

    private static void AddOwnedValue(Dictionary<int, HashSet<int>> values, int key, int slot)
    {
        if (!values.TryGetValue(key, out HashSet<int>? owned))
        {
            owned = [];
            values[key] = owned;
        }

        owned.Add(slot);
    }

    private static bool AreMadeFromEachOther(Dictionary<int, HashSet<int>>? madeFrom, int slot, int other)
        => madeFrom is null
            || madeFrom.TryGetValue(slot, out HashSet<int>? values) && values.Contains(other)
            || madeFrom.TryGetValue(other, out values) && values.Contains(slot);
}
