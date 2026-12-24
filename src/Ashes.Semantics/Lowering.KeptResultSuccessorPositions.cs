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

    private void AddKeptResultSuccessorPositions(GeneralRcOwnedSlot kept, int ownedSlot, PendingTcoReset info, HashSet<int> positions)
    {
        if (!KeptResultSuccessorPositionsEnabled
            || !(IsKeptBesideItsValue(kept.Type) || (KeptClosureSuccessorPositionsEnabled && Prune(kept.Type) is TypeRef.TFun)))
        {
            return;
        }

        HashSet<int> holdingTemps = [.. _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == ownedSlot && !IsNoMatchPlaceholder(store.Source)).Select(store => store.Source)];
        HashSet<int> holdingSlots = [];
        HashSet<int> unprovenResults = [.. ResultsKeptOnlyWhenHandedOver(), .. ResultsWithoutOwner()];
        HashSet<int> stages = [];
        bool changed = holdingTemps.Count > 0;
        while (changed)
        {
            changed = false;
            foreach (IrInst instruction in _inst)
            {
                if (instruction is IrInst.StoreLocal store && holdingTemps.Contains(store.Source))
                {
                    int position = Array.IndexOf(info.ParamSlots, store.Slot);
                    changed |= position < 0
                        ? holdingSlots.Add(store.Slot)
                        : SuccessorTypeMayHold(info, position, kept.Type) && positions.Add(position);
                }
                else if (TempHoldingPartOf(instruction, holdingTemps, holdingSlots) is { } holding)
                {
                    changed |= holdingTemps.Add(holding);
                }
                else if (unprovenResults.Count > 0 && CallHandedPartOf(instruction, holdingTemps, stages) is { } result)
                {
                    changed |= unprovenResults.Contains(result) ? holdingTemps.Add(result) : stages.Add(result);
                }
            }
        }
    }

    // The types whose result goes to its slot beside the value the loop uses. One of them is a type
    // with a part still open where the call is made, kept as a cell of a constructor it can release
    // (`keep(i - 1)(failed(i) :: acc)`, `failed` a local function answering `Error(..)` of a
    // `Result(Err, a)`): the next round but one freed the cells the list of the loop held, and the
    // list read as empty (GRC_NO_KEPTWRAPPEDRESULTSUCCESSORPOSITIONS).
    private bool IsKeptBesideItsValue(TypeRef type)
        => RequestsClosureHolderResult(type)
            || IsKeptClosureTuple(type)
            || (Environment.GetEnvironmentVariable("GRC_NO_KEPTWRAPPEDRESULTSUCCESSORPOSITIONS") is null
                && TakesWrappedOwnFieldResult(type));

    // `collect(i + 1)(n)(keepArg(own(i))(k) :: acc)`, `keepArg r n = r`: a call's result of a type
    // with a function field goes to its owned slot only when the callee says it handed it over.
    // Otherwise it is an arena value that may be the argument itself, so the slot does not prove
    // that the result holds references of its own, and the parameters the result reaches hold the
    // argument (GRC_NO_UNPROVENRESULTSUCCESSORPOSITIONS).
    private HashSet<int> ResultsKeptOnlyWhenHandedOver()
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_UNPROVENRESULTSUCCESSORPOSITIONS") is not null
            || !_generalRcBackEdgeSlots.TryGetValue(_generalRcBackEdgeId, out List<GeneralRcOwnedSlot>? loopSlots))
        {
            return [];
        }

        HashSet<int> slots = [.. loopSlots
            .Where(owned => !owned.Predecessor && IsKeptBesideItsValue(owned.Type))
            .Select(owned => owned.Slot)];
        return slots.Count == 0
            ? []
            : [.. _inst.OfType<IrInst.StoreLocal>().Where(store => slots.Contains(store.Slot)).Select(store => store.Source)];
    }

    // A call of a function the loop knows nothing of (`collect make .. = .. keepArg(make(i))(k) :: acc`
    // copied for the type `make` answers, where `keepArg` is a closure of the environment) asks for no
    // whole result, so no slot is kept for one and nothing told that the result may be the argument:
    // the back edge released the cell of the round before while the list held it. The last result of
    // such a call that goes to no owned slot is followed too, unlike a stage that is only applied
    // again (GRC_NO_UNOWNEDRESULTSUCCESSORPOSITIONS).
    private HashSet<int> ResultsWithoutOwner()
    {
        if (!UnownedResultSuccessorPositionsEnabled
            || !_generalRcBackEdgeSlots.TryGetValue(_generalRcBackEdgeId, out List<GeneralRcOwnedSlot>? loopSlots))
        {
            return [];
        }

        HashSet<int> ownedSlots = [.. loopSlots.Where(owned => !owned.Predecessor).Select(owned => owned.Slot)];
        HashSet<int> results = [];
        HashSet<int> appliedOrOwned = [];
        foreach (IrInst instruction in _inst)
        {
            switch (instruction)
            {
                case IrInst.CallClosure call:
                    _ = results.Add(call.Target);
                    _ = appliedOrOwned.Add(call.ClosureTemp);
                    break;
                case IrInst.CallKnown call:
                    _ = results.Add(call.Target);
                    _ = appliedOrOwned.Add(call.EnvTemp);
                    break;
                case IrInst.StoreLocal store when ownedSlots.Contains(store.Slot):
                    _ = appliedOrOwned.Add(store.Source);
                    break;
            }
        }

        results.ExceptWith(appliedOrOwned);
        return results;
    }

    private static bool UnownedResultSuccessorPositionsEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_UNOWNEDRESULTSUCCESSORPOSITIONS") is null;

    // A result of another type (`loop(i + 1)(acc + size(own(i)))`) keeps nothing of the argument.
    private bool SuccessorTypeMayHold(PendingTcoReset info, int position, TypeRef keptType)
        => !UnownedResultSuccessorPositionsEnabled
            || position >= info.ArgTypes.Length
            || CallResultMayContainArgumentType(Prune(info.ArgTypes[position]), Prune(keptType), new HashSet<string>(StringComparer.Ordinal));

    // The result of a call given a value holding a part of the kept one, or of a later stage of
    // the same curried call; null for any other instruction.
    private static int? CallHandedPartOf(IrInst instruction, HashSet<int> holdingTemps, HashSet<int> stages)
        => instruction switch
        {
            IrInst.CallClosure call when holdingTemps.Contains(call.ArgTemp) || stages.Contains(call.ClosureTemp) => call.Target,
            IrInst.CallKnown call when holdingTemps.Contains(call.ArgTemp) || stages.Contains(call.EnvTemp) => call.Target,
            _ => null,
        };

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
        => HoldingParameterPartsEnabled && IsKeptBesideItsValue(predecessor.Type)
            ? CollectDerivedNames(body, named, parameters, policy)
            : named;

    // The temp the instruction makes hold the value, a cell it is stored in or a part read out of
    // either; null for any other instruction. A call's result is followed by CallHandedPartOf alone.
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
