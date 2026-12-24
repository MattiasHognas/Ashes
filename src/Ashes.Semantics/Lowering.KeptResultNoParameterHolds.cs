namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A call result is kept until the function returns when a successor the loop keeps in the arena
    // may borrow a part of it, and a parameter whose type is not yet inferred at the call may hold
    // anything (`repeat(times - 1)(total + countEntries(made)(0))`, `total` unannotated: an Int once
    // the sum is typed). The back edge is emitted after inference has finished: when by then no
    // parameter of the loop is of a type that can hold a heap part of the result, the next round
    // cannot reach what the list keeps, and the back edge releases it. A loop that never returns
    // otherwise keeps every round's result (GRC_NO_KEPTRESULTNOPARAMETERHOLDS).
    private readonly Dictionary<TcoContext, List<GeneralRcOwnedSlot>> _keptResultLists =
        new(ReferenceEqualityComparer.Instance);

    private void NoteKeptResultList(GeneralRcOwnedSlot kept)
    {
        if (_tcoCtx is not { } tco)
        {
            return;
        }

        if (!_keptResultLists.TryGetValue(tco, out List<GeneralRcOwnedSlot>? lists))
        {
            lists = [];
            _keptResultLists[tco] = lists;
        }

        lists.Add(kept);
    }

    private void ReleaseKeptResultsNoParameterHolds(PendingTcoReset info)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_KEPTRESULTNOPARAMETERHOLDS") is not null
            || !_keptResultLists.TryGetValue(info.Tco, out List<GeneralRcOwnedSlot>? lists))
        {
            return;
        }

        List<GeneralRcOwnedSlot> released = [.. lists.Where(kept => kept.Type is TypeRef.TList list && !AnyLoopParameterMayHoldPartOf(info.Tco, list.Element))];
        foreach (GeneralRcOwnedSlot kept in released)
        {
            CleanClosuresBeforeParkedRelease(info, kept.Type);
        }

        EmitGeneralRcOwnedSlotDrops(released);
    }

    private bool AnyLoopParameterMayHoldPartOf(TcoContext tco, TypeRef resultType)
    {
        if (HeapPartTypes(resultType) is not { } parts || ContainsUnresolvedLayoutType(resultType, []))
        {
            return true;
        }

        for (int ordinal = 0; ordinal < tco.ParamCount; ordinal++)
        {
            if (!tco.ParamTypes.TryGetValue(KeepRuleParameterTypeKey(tco, ordinal), out TypeRef? parameterType))
            {
                return true;
            }

            TypeRef pruned = Prune(parameterType);
            if (!CanArenaReset(pruned)
                && parts.Exists(part => CallResultMayContainArgumentType(pruned, part, new HashSet<string>(StringComparer.Ordinal))))
            {
                return true;
            }
        }

        return false;
    }
}
