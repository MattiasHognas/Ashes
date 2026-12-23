using System.Diagnostics;
using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool ArenaSuccessorJoinEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ARENASUCCESSORJOIN") is null;

    // The if or match whose value becomes a loop parameter left in the arena: a tail self-call's
    // argument written in place, or the value of a `let` the self-call passes on.
    private Expr? _arenaSuccessorJoin;

    private static Expr? SuccessorJoinOf(Expr value)
    {
        while (value is Expr.Let let)
        {
            value = let.Body;
        }

        return value is Expr.If or Expr.Match ? value : null;
    }

    private bool IsArenaSuccessorJoin(Expr.If iff) => ReferenceEquals(iff, _arenaSuccessorJoin);

    private bool IsArenaSuccessorMatch(IReadOnlyList<MatchCase> cases)
        => _arenaSuccessorJoin is Expr.Match match && ReferenceEquals(match.Cases, cases);

    // Marks the join a `let` value ends in when the self-call in tail position of its body passes
    // the binding to a parameter left in the arena. Returns the join it replaces.
    private Expr? EnterArenaSuccessorLetJoin(Expr.Let let)
    {
        Expr? outer = _arenaSuccessorJoin;
        if (ArenaSuccessorJoinEnabled
            && _tcoCtx is { } tco
            && TailSelfCallOrdinalPassing(let.Body, let.Name, tco.SelfName) is int ordinal
            && ordinal < tco.ParamSlots.Count
            && !tco.IsRuntimeManagedSlot(tco.ParamSlots[ordinal])
            && SuccessorJoinOf(let.Value) is { } join)
        {
            _arenaSuccessorJoin = join;
        }

        return outer;
    }

    // The position at which a self-call in tail position of the expression passes the name as an
    // argument, or null.
    private static int? TailSelfCallOrdinalPassing(Expr expression, string name, string selfName)
    {
        switch (expression)
        {
            case Expr.Let let:
                return string.Equals(let.Name, name, StringComparison.Ordinal)
                    ? null
                    : TailSelfCallOrdinalPassing(let.Body, name, selfName)
                        ?? (IsSuccessorLetAlias(let, name) ? TailSelfCallOrdinalPassing(let.Body, let.Name, selfName) : null);
            case Expr.If iff:
                return TailSelfCallOrdinalPassing(iff.Then, name, selfName)
                    ?? TailSelfCallOrdinalPassing(iff.Else, name, selfName);
            case Expr.Match match:
                foreach (MatchCase matchCase in match.Cases)
                {
                    // An arm whose pattern binds the name passes that binding, not the one asked about.
                    if (!(MoveArgumentIdentityEnabled && PatternBinds(matchCase.Pattern, name))
                        && TailSelfCallOrdinalPassing(matchCase.Body, name, selfName) is int found)
                    {
                        return found;
                    }
                }

                return null;
            case Expr.Call call:
                return SelfCallArgumentPassing(call, name, selfName);
            default:
                return null;
        }
    }

    // Walks a saturated self-call's argument chain from the last argument inward.
    private static int? SelfCallArgumentPassing(Expr.Call call, string name, string selfName)
    {
        var arguments = new List<Expr>();
        Expr root = call;
        while (root is Expr.Call applied)
        {
            arguments.Add(applied.Arg);
            root = applied.Func;
        }

        if (root is not Expr.Var callee || !string.Equals(callee.Name, selfName, StringComparison.Ordinal))
        {
            return null;
        }

        arguments.Reverse();
        int ordinal = arguments.FindIndex(argument => argument is Expr.Var variable && string.Equals(variable.Name, name, StringComparison.Ordinal));
        return ordinal < 0 ? null : ordinal;
    }

    /// <summary>
    /// A join whose arms mix a reference-counted value with an arena value, when the join becomes a
    /// loop parameter left in the arena: normalizing the arena arm onto the reference-counted heap
    /// would hand the parameter an owned reference that nothing releases, since an arena parameter
    /// releases nothing it is given. The reference-counted arms are copied into the arena instead,
    /// an owned one released after its copy, so the join is an arena value on every arm. Returns
    /// true when the arms were copied.
    /// </summary>
    private bool DemoteArenaSuccessorJoinArms(bool successorJoin, IReadOnlyList<JoinArm> arms, TypeRef resultType)
    {
        TypeRef pruned = Prune(resultType);
        List<JoinArm> reaching = arms.Where(arm => !IsOwnershipNeutralArm(arm)).ToList();
        if (!ArenaSuccessorJoinEnabled
            || !GeneralRcEnabled
            || _tcoCtx is null
            || !successorJoin
            || reaching.Count < 2
            || reaching.Any(arm => arm.Store is null)
            || !reaching.Any(IsReferenceCountedJoinArm)
            || reaching.All(IsReferenceCountedJoinArm)
            || CanArenaReset(pruned)
            || ContainsUnresolvedLayoutType(pruned, [])
            || !IsGeneralRcAdmissible(pruned))
        {
            return false;
        }

        foreach (JoinArm arm in reaching)
        {
            if (IsReferenceCountedJoinArm(arm))
            {
                bool owned = IsOwnedJoinArm(arm);
                MoveJoinArmStoreBehindArmRestores(arm.Store!);
                ReplaceJoinArmStore(arm.Store!, source => NoteDemotedCountedJoinArm(EmitArenaCopyOfReferenceCounted(source, pruned, releasesSource: owned), owned), runtimeManaged: false);
            }
        }

        return true;
    }

    // The arena copy of an arm's value must outlive the arm: an arm that produced a counted value
    // resets its own arena windows right behind its store, and a copy written before those resets
    // would be reclaimed with them (`let reaches = match known with | [] -> compute(..) | _ -> known`,
    // the copy of the call's result read after the arm's reset). The store moves behind the run of resets
    // that directly follows it, so the copy is allocated in the window the join's value lives in; the
    // counted source survives those resets (GRC_NO_ARENAJOINCOPYBEHINDRESTORE).
    private void MoveJoinArmStoreBehindArmRestores(IrInst.StoreLocal store)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_ARENAJOINCOPYBEHINDRESTORE") is not null)
        {
            return;
        }

        int index = _inst.FindLastIndex(instruction => ReferenceEquals(instruction, store));
        if (index < 0)
        {
            return;
        }

        int target = LastArmResetBehindReleases(store, index);
        for (int i = target + 1; i < _inst.Count; i++)
        {
            IrInst instruction = _inst[i];
            if (instruction is IrInst.RestoreArenaState or IrInst.ReclaimArenaChunks)
            {
                target = i;
                continue;
            }

            break;
        }

        if (target == index)
        {
            return;
        }

        _inst.RemoveAt(index);
        _inst.Insert(target, store);
        ShiftRecordedInstructionIndices(index, -1);
        ShiftRecordedInstructionIndices(target - 1, 1);
    }

    // The instruction that ends each match arm and if branch (its jump to the join, or the join's
    // label for a branch falling into it), by the store of the arm's value.
    private readonly Dictionary<IrInst.StoreLocal, IrInst> _armEndByStore = new(ReferenceEqualityComparer.Instance);

    private void EmitArmEnd(IrInst.StoreLocal armStore, IrInst end)
    {
        Emit(end);
        _armEndByStore[armStore] = _inst[^1];
    }

    // The store a join normalization writes in place of an arm's store ends where that one did.
    private void CarryArmEnd(IrInst.StoreLocal replaced, IrInst replacement)
    {
        if (replacement is IrInst.StoreLocal store && _armEndByStore.TryGetValue(replaced, out IrInst? end))
        {
            _armEndByStore[store] = end;
        }
    }

    // An arm that owns what it matched or bound releases those owners between its store and its
    // arena resets (`| s :: js -> let x = [s] in match x with ..`, the cells of the scrutinee released
    // there), so the resets do not directly follow the store. The last reset before the arm's end
    // is the place: the value copied holds a reference of its own, or is borrowed from a loop
    // parameter, and so outlives the arm's releases (GRC_NO_ARENAJOINCOPYBEHINDARMRELEASES).
    private int LastArmResetBehindReleases(IrInst.StoreLocal store, int index)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_ARENAJOINCOPYBEHINDARMRELEASES") is not null)
        {
            return index;
        }

        if (!_armEndByStore.TryGetValue(store, out IrInst? end))
        {
            Debug.Assert(false, "An arena successor join arm's store has no recorded arm end: a reset of the arm's window behind it would reclaim the copy.");
            return index;
        }

        int target = index;
        for (int i = index + 1; i < _inst.Count && !ReferenceEquals(_inst[i], end); i++)
        {
            if (_inst[i] is IrInst.RestoreArenaState or IrInst.ReclaimArenaChunks)
            {
                target = i;
            }
        }

        return target;
    }
}
