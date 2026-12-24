using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// The loop parameters an unnamed handed-over result is a successor of. A slot keeping such a
/// result is filled beside the value: the loop uses the call's result itself
/// (<c>loop(own(i))(a)</c>) and never reads the slot, so the search for reads of the slot found no
/// parameter that could hold the earlier iteration's value, and the back edge released it while
/// the parameter it had been shifted into still did (<c>GRC_NO_KEPTRESULTSUCCESSORPOSITIONS</c>).
/// </summary>
public sealed partial class Lowering
{
    private static bool KeptResultSuccessorPositionsEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_KEPTRESULTSUCCESSORPOSITIONS") is null;

    // A closure handed over whole is kept the same way, beside the call's result the loop goes on
    // using: consed onto an arena accumulator (`collect(n - 1)(applied(n) :: acc)`, a list of a
    // closure type no counted cell holds), it was released at the next back edge while the list
    // still held it (GRC_NO_KEPTCLOSURESUCCESSORPOSITIONS).
    private static bool KeptClosureSuccessorPositionsEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_KEPTCLOSURESUCCESSORPOSITIONS") is null;

    private void AddKeptResultSuccessorPositions(GeneralRcOwnedSlot kept, int ownedSlot, int[] parameterSlots, HashSet<int> positions)
    {
        if (!KeptResultSuccessorPositionsEnabled
            || !(RequestsClosureHolderResult(kept.Type) || IsKeptClosureTuple(kept.Type) || (KeptClosureSuccessorPositionsEnabled && Prune(kept.Type) is TypeRef.TFun)))
        {
            return;
        }

        HashSet<int> holdingTemps = [.. _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == ownedSlot && !IsNoMatchPlaceholder(store.Source)).Select(store => store.Source)];
        HashSet<int> holdingSlots = [];
        bool changed = holdingTemps.Count > 0;
        while (changed)
        {
            changed = false;
            foreach (IrInst instruction in _inst)
            {
                if (instruction is IrInst.StoreLocal store && holdingTemps.Contains(store.Source))
                {
                    int position = Array.IndexOf(parameterSlots, store.Slot);
                    changed |= position >= 0 ? positions.Add(position) : holdingSlots.Add(store.Slot);
                }
                else if (TempHoldingPartOf(instruction, holdingTemps, holdingSlots) is { } holding)
                {
                    changed |= holdingTemps.Add(holding);
                }
            }
        }
    }

    // A tuple with a closure in it, kept as the owned arm of a join (`loop(i + 1)(n)(if c then (next, i)
    // else p)`): the back edge of a round handing `p` on released the tuple `p` still was
    // (GRC_NO_KEPTCLOSURETUPLESUCCESSORPOSITIONS).
    private bool IsKeptClosureTuple(TypeRef type)
        => Environment.GetEnvironmentVariable("GRC_NO_KEPTCLOSURETUPLESUCCESSORPOSITIONS") is null
            && Prune(type) is TypeRef.TTuple tuple
            && HoldsClosurePart(tuple, 0);

    private static bool HoldingParameterPartsEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_HOLDINGPARAMETERPARTS") is null;

    // A parameter that may hold a handed-over result of a type with a function field holds it in
    // its parts too: a successor naming a name matched out of the parameter
    // (<c>match p with | (a, b) -> loop((own(i), a))</c>) names the earlier value as much as one
    // naming the parameter, and the back edge released the value while the tuple built from that
    // name still held it (<c>GRC_NO_HOLDINGPARAMETERPARTS</c>).
    private HashSet<string> WithPartsOfHoldingParameters(GeneralRcOwnedSlot predecessor, HashSet<string> named, Expr body, List<string> parameters, FlowCallPolicy policy)
        => HoldingParameterPartsEnabled && (RequestsClosureHolderResult(predecessor.Type) || IsKeptClosureTuple(predecessor.Type))
            ? CollectDerivedNames(body, named, parameters, policy)
            : named;

    // The temp the instruction makes hold the value, a cell it is stored in or a part read out of
    // either; null for any other instruction. A call's result is not followed.
    private static int? TempHoldingPartOf(IrInst instruction, HashSet<int> holdingTemps, HashSet<int> holdingSlots)
        => instruction switch
        {
            IrInst.LoadLocal load when holdingSlots.Contains(load.Slot) => load.Target,
            IrInst.Borrow borrow when holdingTemps.Contains(borrow.SourceTemp) => borrow.Target,
            IrInst.StoreMemOffset store when holdingTemps.Contains(store.Source) => store.BasePtr,
            IrInst.SetAdtField set when holdingTemps.Contains(set.Source) => set.Ptr,
            IrInst.LoadMemOffset load when holdingTemps.Contains(load.BasePtr) => load.Target,
            IrInst.GetAdtField get when holdingTemps.Contains(get.Ptr) => get.Target,
            _ => null,
        };
}
