namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A scope whose result is a branch's reference to a pattern binding of a still-unresolved type
    // (TransferDeferredPatternOwnerResult), or a join every reaching arm of which is one, replaces
    // the result with its arena copy; once the binding's type resolves to a string, the branch's
    // reference is one of its own, so the copy's source is released behind the copy. The release is
    // emitted when the scope is popped and kept only if the type resolves to a string
    // (GRC_NO_DEFERREDOWNERSCOPERELEASE).
    private static bool DeferredOwnerScopeReleaseRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_DEFERREDOWNERSCOPERELEASE") is null;

    private readonly Dictionary<List<IrInst>, Dictionary<int, List<OwnershipInfo>>> _deferredOwnerJoinTempsByBody =
        new(ReferenceEqualityComparer.Instance);

    private readonly List<(List<IrInst> Body, IrInst.Label Placeholder, int ResultTemp, List<OwnershipInfo> Owners)> _deferredOwnerScopeReleases = [];

    private void RecordDeferredOwnerJoin(int resultTemp, IReadOnlyList<JoinArm> arms)
    {
        if (!DeferredOwnerScopeReleaseRuleEnabled
            || !_deferredPatternOwnerArmTempsByBody.TryGetValue(_inst, out Dictionary<int, OwnershipInfo>? deferred))
        {
            return;
        }

        List<OwnershipInfo> owners = [];
        foreach (JoinArm arm in arms.Where(arm => !IsOwnershipNeutralArm(arm)))
        {
            if (arm.Store is not { } store || !deferred.TryGetValue(store.Source, out OwnershipInfo? owner))
            {
                return;
            }

            owners.Add(owner);
        }

        if (owners.Count == 0)
        {
            return;
        }

        if (!_deferredOwnerJoinTempsByBody.TryGetValue(_inst, out Dictionary<int, List<OwnershipInfo>>? joins))
        {
            joins = [];
            _deferredOwnerJoinTempsByBody[_inst] = joins;
        }

        joins[resultTemp] = owners;
    }

    private List<OwnershipInfo>? DeferredOwnersOfScopeResult(int resultTemp)
    {
        if (_deferredPatternOwnerArmTempsByBody.TryGetValue(_inst, out Dictionary<int, OwnershipInfo>? arms)
            && arms.TryGetValue(resultTemp, out OwnershipInfo? owner))
        {
            return [owner];
        }

        return _deferredOwnerJoinTempsByBody.TryGetValue(_inst, out Dictionary<int, List<OwnershipInfo>>? joins)
            && joins.TryGetValue(resultTemp, out List<OwnershipInfo>? owners)
                ? owners
                : null;
    }

    private void ReleaseCopiedOwnerResults(int resultTemp, TypeRef resultType, bool guardedCopyPath = false)
    {
        ReleaseCopiedRetainedPatternOwnerResult(resultTemp, resultType, guardedCopyPath);
        ReleaseCopiedDeferredOwnerResult(resultTemp);
    }

    private void ReleaseCopiedDeferredOwnerResult(int resultTemp)
    {
        if (!DeferredOwnerScopeReleaseRuleEnabled || DeferredOwnersOfScopeResult(resultTemp) is not { } owners)
        {
            return;
        }

        int referenceCountedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(referenceCountedTemp, resultTemp));
        string skipLabel = NewLabel("rc_copied_deferred_owner_kept");
        Emit(new IrInst.JumpIfFalse(referenceCountedTemp, skipLabel));
        IrInst.Label placeholder = new(NewLabel("rc_copied_deferred_owner_release"));
        Emit(placeholder);
        Emit(new IrInst.Label(skipLabel));
        _deferredOwnerScopeReleases.Add((_inst, placeholder, resultTemp, owners));
        _hasDeferredTupleMaterializations = true;
    }

    // The release is placed once every binding has resolved to a string: the branch's value is then
    // a reference of its own. The function's instructions may have been moved to its finished body.
    private void ResolveDeferredOwnerScopeReleases()
    {
        foreach ((List<IrInst> body, IrInst.Label placeholder, int resultTemp, List<OwnershipInfo> owners) in _deferredOwnerScopeReleases)
        {
            if (!owners.All(owner => owner.Type is { } type && Prune(type) is TypeRef.TStr))
            {
                continue;
            }

            foreach (List<IrInst> instructions in _funcs.Select(func => func.Instructions).Prepend(_inst).Prepend(body))
            {
                int index = instructions.FindIndex(instruction => ReferenceEquals(instruction, placeholder));
                if (index >= 0)
                {
                    instructions[index] = new IrInst.RcDrop(resultTemp, "String", OwnerSlot: -1, RuntimeManaged: true);
                }
            }
        }
    }
}
