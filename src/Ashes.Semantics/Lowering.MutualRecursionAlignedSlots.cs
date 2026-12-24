namespace Ashes.Semantics;

// The slots of a merged recursive group whose members take the same parameter at different positions:
//
//     let recursive run xs state = match xs with | [] -> state | x :: rest -> known(x)(rest)(state)
//     and known x rest state = match state with | (m, b) -> run(rest)((x :: m, b))
//
// Slot by position, `state` shares position 1 with a list and stands alone at position 2, and a
// pair, a function or a value of a type that is still open has no default the calls of the other
// member could fill its slot with, so the group kept a stack frame per call. The members' parameter
// lists are aligned by type instead: `state` is one slot both members fill, and no value of its type
// is ever made up. The slots keep each member's own parameter order, so the arguments of a call are
// evaluated in the order they are written. A slot some member has no parameter for still needs a
// type with a default (GRC_NO_ALIGNEDGROUPSLOTS).
public sealed partial class Lowering
{
    private static bool AlignedGroupSlotsEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_ALIGNEDGROUPSLOTS") is null;

    // Sharing a slot of a type without a default outweighs sharing any number of others.
    private const int SlotWithoutDefaultWeight = 1 << 10;

    // Null when a slot not every member fills has a type with no default.
    private MutualRecursionSlotLayout? AlignedMutualRecursionSlots(List<TypeRef>[] paramTypes, int[] arities)
    {
        if (!AlignedGroupSlotsEnabled)
        {
            return null;
        }

        List<(TypeRef Type, int[] ParamOf)> slots = [];
        for (int member = 0; member < paramTypes.Length; member++)
        {
            slots = MergeMemberIntoSlots(slots, paramTypes[member], member, paramTypes.Length);
        }

        if (slots.Exists(slot => slot.ParamOf.Contains(-1) && !TryBuildDefaultValueExpr(slot.Type, out _)))
        {
            return null;
        }

        int[][] slotOf = [.. arities.Select(arity => new int[arity])];
        for (int slot = 0; slot < slots.Count; slot++)
        {
            for (int member = 0; member < paramTypes.Length; member++)
            {
                if (slots[slot].ParamOf[member] is >= 0 and int parameter)
                {
                    slotOf[member][parameter] = slot;
                }
            }
        }

        return new MutualRecursionSlotLayout([.. slots.Select(slot => slot.Type)], slotOf, arities);
    }

    // The slots with one more member's parameters: the heaviest order-preserving pairing of parameters
    // with slots of their type, every parameter left over a slot of its own in between.
    private List<(TypeRef Type, int[] ParamOf)> MergeMemberIntoSlots(List<(TypeRef Type, int[] ParamOf)> slots, List<TypeRef> parameters, int member, int memberCount)
    {
        int[,] weights = new int[slots.Count + 1, parameters.Count + 1];
        for (int slot = slots.Count - 1; slot >= 0; slot--)
        {
            for (int parameter = parameters.Count - 1; parameter >= 0; parameter--)
            {
                int skipped = Math.Max(weights[slot + 1, parameter], weights[slot, parameter + 1]);
                weights[slot, parameter] = SharedSlotWeight(slots[slot].Type, parameters[parameter]) is > 0 and int weight
                    ? Math.Max(skipped, weight + weights[slot + 1, parameter + 1])
                    : skipped;
            }
        }

        List<(TypeRef Type, int[] ParamOf)> merged = [];
        int nextSlot = 0;
        int nextParameter = 0;
        while (nextSlot < slots.Count || nextParameter < parameters.Count)
        {
            if (nextSlot < slots.Count
                && nextParameter < parameters.Count
                && SharedSlotWeight(slots[nextSlot].Type, parameters[nextParameter]) is > 0 and int weight
                && weights[nextSlot, nextParameter] == weight + weights[nextSlot + 1, nextParameter + 1])
            {
                slots[nextSlot].ParamOf[member] = nextParameter++;
                merged.Add(slots[nextSlot++]);
            }
            else if (nextSlot < slots.Count && weights[nextSlot, nextParameter] == weights[nextSlot + 1, nextParameter])
            {
                merged.Add(slots[nextSlot++]);
            }
            else
            {
                int[] paramOf = new int[memberCount];
                Array.Fill(paramOf, -1);
                paramOf[member] = nextParameter;
                merged.Add((parameters[nextParameter++], paramOf));
            }
        }

        return merged;
    }

    private int SharedSlotWeight(TypeRef slotType, TypeRef parameterType)
        => !TypesStructurallyEqual(slotType, parameterType)
            ? 0
            : TryBuildDefaultValueExpr(slotType, out _) ? 1 : SlotWithoutDefaultWeight;
}
