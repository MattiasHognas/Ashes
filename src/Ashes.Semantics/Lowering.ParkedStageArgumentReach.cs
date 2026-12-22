using System.Runtime.CompilerServices;

namespace Ashes.Semantics;

// The argument a curry stage's closure keeps waits in an owned slot, and inside a loop the slot's
// earlier value is released at the back edge where no successor names it. The names that can hold it
// are the ones bound to the stage's closure, not to the slot, so nothing was recorded for it and the
// value was taken to be out of reach: `keep(i - 1)(shout(text) :: acc)` freed the string of the
// earlier iteration while the arena closure in the list still pointed at it. The stage's closure is
// followed through this function's instructions instead: through slots, cells, environments and the
// results of calls it reaches. When it reaches a loop parameter the slot's earlier value is kept
// (GRC_NO_PARKEDSTAGEARGUMENTREACH). A reference taken of a counted closure ends the walk, since
// such a closure owns what it captured, and so does the arena copy a cell stores in a closure's
// place. A closure without a copy is stored as it is: that is known at run time only, and the back
// edge then forgets the argument, which stays unreleased.
public sealed partial class Lowering
{
    private static bool ParkedStageArgumentReachEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_PARKEDSTAGEARGUMENTREACH") is null;

    // The stage result each parked argument's predecessor slot was parked for.
    private readonly ConditionalWeakTable<GeneralRcOwnedSlot, StrongBox<int>> _parkedStageResults = [];

    private void NoteParkedStageArgumentPredecessor(int predecessorSlot, int stageResultTemp)
    {
        if (predecessorSlot >= 0 && stageResultTemp >= 0)
        {
            _parkedStageResults.AddOrUpdate(_generalRcOwnedSlots[^1], new StrongBox<int>(stageResultTemp));
        }
    }

    // Whether the back edge keeps the predecessor; where only a missing arena copy could make a
    // successor hold this iteration's argument, emits the run-time check that forgets it.
    private bool KeepsParkedStageArgument(PendingTcoReset info, GeneralRcOwnedSlot predecessor)
    {
        if (!ParkedStageArgumentReachEnabled || !_parkedStageResults.TryGetValue(predecessor, out StrongBox<int>? stageResult))
        {
            return false;
        }

        List<(int Slot, int Closure)> copiedJoins = [];
        if (HeldValueReachesSuccessor(info, stageResult.Value, copiedJoins))
        {
            return true;
        }

        foreach ((int slot, int closure) in copiedJoins)
        {
            string copiedLabel = NewLabel("parked_stage_argument_copied");
            int storedTemp = NewTemp();
            Emit(new IrInst.LoadLocal(storedTemp, slot));
            int uncopiedTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(uncopiedTemp, storedTemp, closure));
            Emit(new IrInst.JumpIfFalse(uncopiedTemp, copiedLabel));
            int zeroTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(zeroTemp, 0));
            Emit(new IrInst.StoreLocal(predecessor.Origin, zeroTemp));
            Emit(new IrInst.Label(copiedLabel));
        }

        return false;
    }

    private bool HeldValueReachesSuccessor(PendingTcoReset info, int heldTemp, List<(int Slot, int Closure)> copiedJoins)
    {
        Dictionary<int, int> copiedInto = CopiedClosureJoins();
        HashSet<int> temps = [heldTemp];
        HashSet<int> slots = [];
        int reached;
        do
        {
            reached = temps.Count + slots.Count;
            foreach (IrInst instruction in _inst)
            {
                if (!CarriesHeldValue(instruction, temps, slots))
                {
                    continue;
                }

                if (instruction is IrInst.StoreLocal store)
                {
                    if (Array.IndexOf(info.ParamSlots, store.Slot) >= 0)
                    {
                        return true;
                    }

                    if (copiedInto.TryGetValue(store.Slot, out int closure) && closure == store.Source)
                    {
                        if (!copiedJoins.Contains((store.Slot, closure)))
                        {
                            copiedJoins.Add((store.Slot, closure));
                        }

                        continue;
                    }

                    slots.Add(store.Slot);
                }
                else if (HeldValueContainer(instruction) is int container)
                {
                    temps.Add(container);
                }
                else
                {
                    temps.UnionWith(StateMachineTransform.GetDefinedTemps(instruction));
                }
            }
        }
        while (temps.Count + slots.Count > reached);

        return false;
    }

    // The slots a closure is stored into and then its arena copy over it, with the closure.
    private Dictionary<int, int> CopiedClosureJoins()
    {
        Dictionary<int, int> copies = [];
        foreach (IrInst instruction in _inst)
        {
            if (instruction is IrInst.CallKnown call && IsArenaClosureCopyCall(call))
            {
                copies[call.Target] = call.ArgTemp;
            }
        }

        Dictionary<int, int> joins = [];
        foreach (IrInst.StoreLocal store in _inst.OfType<IrInst.StoreLocal>())
        {
            if (copies.TryGetValue(store.Source, out int closure))
            {
                joins[store.Slot] = closure;
            }
        }

        return joins;
    }

    private static bool IsArenaClosureCopyCall(IrInst.CallKnown call)
        => call.FuncLabel.StartsWith("__arena_closure_copy", StringComparison.Ordinal);

    // The cell or environment a store writes into: it holds the value from then on.
    private static int? HeldValueContainer(IrInst instruction)
        => instruction switch
        {
            IrInst.StoreMemOffset store => store.BasePtr,
            IrInst.SetAdtField field => field.Ptr,
            _ => null,
        };

    private static bool CarriesHeldValue(IrInst instruction, HashSet<int> temps, HashSet<int> slots)
        => instruction switch
        {
            IrInst.LoadLocal load => slots.Contains(load.Slot),
            IrInst.StoreMemOffset store => temps.Contains(store.Source),
            IrInst.SetAdtField field => temps.Contains(field.Source),
            IrInst.RcDup { RuntimeManaged: true } or IrInst.IsReferenceCounted => false,
            IrInst.CallKnown call when IsArenaClosureCopyCall(call) => false,
            _ => StateMachineTransform.GetUsedTemps(instruction).Any(temps.Contains),
        };
}
