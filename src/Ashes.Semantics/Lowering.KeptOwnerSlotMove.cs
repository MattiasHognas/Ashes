using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A back edge handing a closure parameter on in another position (`pick(n - 1)(b)(a)`, a swap, a
/// rotation, or `pick(n - 1)(a)(a)`, a duplicate) used to forget the owner slot of every parameter
/// another position read: the owner kept for that closure was never released. Where every
/// position is classified (a parameter handed on as it is, the one closure this edge built over
/// its kept owner, or a value reading no closure parameter), the slots move with their closures:
/// each position's slot takes the slot of the parameter it receives, retained once more for every
/// further position receiving the same one, and a slot no position receives is released
/// (GRC_NO_KEPTOWNERSLOTMOVE).
/// </summary>
public sealed partial class Lowering
{
    private static bool KeptOwnerSlotMoveEnabled
        => LoopKeptStageClosureOwnerSlotEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_KEPTOWNERSLOTMOVE") is null;

    private const int NoKeptOwnerSource = -1;

    private const int FreshKeptOwnerSource = -2;

    // Per argument: the loop parameter it reads as it is, or -1.
    private int[] BareParameterArguments(TcoContext tco, List<Expr> arguments)
    {
        int[] bare = new int[arguments.Count];
        for (int j = 0; j < arguments.Count; j++)
        {
            bare[j] = -1;
            if (arguments[j] is Expr.Var variable
                && tco.ParamNames.IndexOf(variable.Name) is int i and >= 0
                && i < tco.ParamSlots.Count
                && Lookup(variable.Name) is Binding.Local { Slot: int slot }
                && slot == tco.ParamSlots[i])
            {
                bare[j] = i;
            }
        }

        return bare;
    }

    // A slot receiving another parameter's slot holds owners of that slot's plan.
    private void PropagateKeptOwnerPlans(TcoContext tco, PendingTcoReset[] edges)
    {
        if (!KeptOwnerSlotMoveEnabled)
        {
            return;
        }

        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (PendingTcoReset edge in edges)
            {
                int[] bare = edge.KeptOwnerEdge.BareParameters;
                for (int j = 0; j < bare.Length && j < tco.KeptOwnerPlans.Length; j++)
                {
                    if (bare[j] is int i and >= 0
                        && i != j
                        && tco.KeptOwnerPlans[i] is { } plan
                        && tco.KeptOwnerSlots[j] >= 0
                        && tco.KeptOwnerPlans[j] is null)
                    {
                        tco.KeptOwnerPlans[j] = plan;
                        changed = true;
                    }
                }
            }
        }
    }

    private bool TryEmitKeptOwnerSlotMoves(PendingTcoReset info)
    {
        TcoContext tco = info.Tco;
        if (!KeptOwnerSlotMoveEnabled
            || info.ArgTemps.Length != tco.KeptOwnerPlans.Length
            || KeptOwnerSlotSources(info, out OwnershipInfo? fresh) is not { } sources)
        {
            return false;
        }

        int count = sources.Length;
        int[] held = new int[count];
        int[] uses = new int[count];
        for (int i = 0; i < count; i++)
        {
            held[i] = -1;
            if (tco.KeptOwnerPlans[i] is not null)
            {
                held[i] = NewTemp();
                Emit(new IrInst.LoadLocal(held[i], tco.KeptOwnerSlots[i]));
            }

            if (sources[i] >= 0)
            {
                uses[sources[i]]++;
            }
        }

        for (int i = 0; i < count; i++)
        {
            if (tco.KeptOwnerPlans[i] is { } plan && uses[i] == 0)
            {
                EmitKeptOwnerValueRelease(held[i], plan);
            }
        }

        EmitKeptOwnerSlotMoveStores(tco, sources, held, fresh);
        return true;
    }

    private void EmitKeptOwnerSlotMoveStores(TcoContext tco, int[] sources, int[] held, OwnershipInfo? fresh)
    {
        bool[] moved = new bool[sources.Length];
        for (int j = 0; j < sources.Length; j++)
        {
            if (tco.KeptOwnerPlans[j] is null)
            {
                continue;
            }

            int value;
            if (sources[j] >= 0 && !moved[sources[j]])
            {
                value = held[sources[j]];
                moved[sources[j]] = true;
            }
            else
            {
                value = NewTemp();
                Emit(sources[j] >= 0
                    ? new IrInst.RcDup(value, held[sources[j]], RuntimeManaged: true, MayBeEmpty: true)
                    : sources[j] == FreshKeptOwnerSource && fresh is not null
                        ? new IrInst.LoadLocal(value, fresh.Slot)
                        : new IrInst.LoadConstInt(value, 0));
            }

            Emit(new IrInst.StoreLocal(tco.KeptOwnerSlots[j], value));
        }
    }

    // Per position, where its slot's owner comes from; null when a position is not classified.
    private int[]? KeptOwnerSlotSources(PendingTcoReset info, out OwnershipInfo? fresh)
    {
        fresh = null;
        TcoContext tco = info.Tco;
        int count = tco.KeptOwnerPlans.Length;
        int[] bare = info.KeptOwnerEdge.BareParameters;
        bool[][] mentions = info.KeptOwnerEdge.Mentions;
        if (bare.Length != count || mentions.Length != count || Array.Exists(mentions, row => row.Length != count))
        {
            return null;
        }

        int[] sources = new int[count];
        int freshPosition = -1;
        for (int j = 0; j < count; j++)
        {
            if (bare[j] >= 0)
            {
                sources[j] = tco.KeptOwnerPlans[bare[j]] is null ? NoKeptOwnerSource : bare[j];
                continue;
            }

            if (Enumerable.Range(0, count).Any(i => tco.KeptOwnerSlots[i] >= 0 && mentions[i][j]))
            {
                return null;
            }

            // A position on the counted heap copies its closure, which takes references of its own.
            bool handed = j < info.HandsOnArenaClosure.Length
                && info.HandsOnArenaClosure[j]
                && !tco.IsRuntimeManagedSlot(info.ParamSlots[j]);
            if (handed && freshPosition >= 0)
            {
                return null;
            }

            freshPosition = handed ? j : freshPosition;
            sources[j] = handed ? FreshKeptOwnerSource : NoKeptOwnerSource;
        }

        return KeptOwnerFreshSourceValid(info, sources, freshPosition, out fresh) && KeptOwnerMovesValid(info, sources)
            ? sources
            : null;
    }

    private bool KeptOwnerFreshSourceValid(PendingTcoReset info, int[] sources, int freshPosition, out OwnershipInfo? fresh)
    {
        fresh = null;
        OwnershipInfo[] kept = [.. info.IterationOwnedDrops.Where(owned => KeptForHandedOnArenaClosure(info, owned))];
        if (freshPosition < 0)
        {
            return kept.Length == 0;
        }

        if (kept.Length == 0)
        {
            sources[freshPosition] = NoKeptOwnerSource;
            return true;
        }

        HashSet<int>? reached = null;
        if (kept is not [OwnershipInfo owner]
            || info.Tco.KeptOwnerPlans[freshPosition] is not { } plan
            || !IsKeptOwnerSlotDroppable(owner)
            || !SameKeptOwnerDrop(plan, owner)
            || ArenaSuccessorMayHoldPartOf(info, owner, successorsNormalized: false, ref reached))
        {
            return false;
        }

        fresh = owner;
        return true;
    }

    // A moved slot goes between two parameters left in the arena whose slots release the same way.
    private bool KeptOwnerMovesValid(PendingTcoReset info, int[] sources)
    {
        TcoContext tco = info.Tco;
        for (int j = 0; j < sources.Length; j++)
        {
            if (sources[j] < 0)
            {
                continue;
            }

            int i = sources[j];
            if (tco.KeptOwnerPlans[j] is not { } target
                || tco.KeptOwnerPlans[i] is not { } source
                || !SameKeptOwnerDrop(target, source)
                || tco.IsRuntimeManagedSlot(info.ParamSlots[i])
                || tco.IsRuntimeManagedSlot(info.ParamSlots[j]))
            {
                return false;
            }
        }

        return true;
    }

    private void EmitKeptOwnerValueRelease(int held, OwnershipInfo plan)
    {
        int zero = NewTemp();
        Emit(new IrInst.LoadConstInt(zero, 0));
        int present = NewTemp();
        Emit(new IrInst.CmpIntNe(present, held, zero));
        string skip = NewLabel("rc_kept_owner_slot_moved_empty");
        Emit(new IrInst.JumpIfFalse(present, skip));
        Emit(new IrInst.RcDrop(held, plan.TypeName, -1, RuntimeManaged: true));
        Emit(new IrInst.Label(skip));
    }
}
