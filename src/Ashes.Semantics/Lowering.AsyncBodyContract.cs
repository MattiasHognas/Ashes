using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A suspending task body is lowered under the ownership contract of ordinary code: a call's
    // owned result sits in an owned slot, the body releases its slots behind a result that holds
    // its own references, and that result is copied into the task's region. A slot alive across
    // an await is a saved local of the frame, which releases it when the task ends suspended.
    private static bool AsyncBodyContractEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ASYNCBODYCONTRACT") is null;

    // The looping coroutine of an async `let recursive` helper follows the contract as its task's
    // body does: its back edge and exit are those of an ordinary loop.
    private static bool AsyncLoopContractEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ASYNCLOOPCONTRACT") is null;

    private static bool AsyncBodyClosureRulesEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ASYNCBODYCLOSURERULES") is null;

    // The rules that keep a closure a call returned as the caller's own counted value decline in a
    // task body that is not under the contract: nothing there releases the slot keeping it.
    private bool DeclinesClosureRulesInTaskBody
        => _inCoroutineBody && !(_asyncBodyContract && AsyncBodyClosureRulesEnabled);

    // True while lowering a task body that follows the contract.
    private bool _asyncBodyContract;

    private int _nextAsyncBodyId;

    // Decided in the function creating the task: the body follows the contract where that function
    // does. Returns the label the body's owned slots and result are finished under.
    private string? EnterAsyncBodyContract(TypeRef successType)
    {
        if (!AsyncBodyContractEnabled || !GeneralRcEnabled)
        {
            _asyncBodyContract = false;
            return null;
        }

        _asyncBodyContract = true;
        return MarkGeneralRcInProgress($"coroutine_body_{_nextAsyncBodyId++}", successType);
    }

    // The body's value, made independent of the owned slots, which are released behind it, and
    // copied into the task's region: nobody owns a task's result. A loop's parameters are released
    // behind the independent value too.
    private int FinishAsyncBodyResult(string label, int valueTemp, TypeRef valueType, TcoContext? loop = null, Action<int>? releaseBehindResult = null)
    {
        int outerClosureResult = BeginSuspendingTaskClosureResult(valueType, loop);
        int returnedTemp = FinishLoopFunctionResult(label, valueTemp, valueType, closesProducerChain: false, loop);
        releaseBehindResult?.Invoke(returnedTemp);
        _builtAsyncBodyUnderContract = true;
        TypeRef resolved = Prune(valueType);
        bool ownsResult = IsGeneralRcValueType(resolved) || returnedTemp != valueTemp || IsRuntimeManagedResultTemp(returnedTemp);
        int storedTemp;
        if (_taskClosureResultOwnedSlot >= 0 && (ownsResult || _generalRcOwnedSlots.Count > 0))
        {
            storedTemp = FinishSuspendingTaskClosureResult(returnedTemp, resolved);
        }
        else
        {
            storedTemp = ownsResult && !CanArenaReset(resolved)
                ? EmitArenaCopyOfReferenceCounted(returnedTemp, resolved, releasesSource: true)
                : NormalizeCoroutineResultToRegion(returnedTemp, valueType);
        }

        _taskClosureResultOwnedSlot = outerClosureResult;
        return storedTemp;
    }

    // The loop's parameters are placed as an ordinary loop's, from the same facts about the
    // helper: those that hold reference-counted values get the slot saying whether the loop owns
    // the value in them.
    private void EnterAsyncLoopParameters(TcoContext tco, HelperCoroutineInfo info, TypeRef successType)
    {
        tco.CoroutineLoopFollowsContract = true;
        tco.ResultType = successType;
        tco.Body = info.Body;
        // The scopes the body opens are the turn's own: the back edge releases a value one of them
        // still owns and its result may view, since the release at its end is not reached.
        if (Environment.GetEnvironmentVariable("GRC_NO_ASYNCLOOPTURNOWNERS") is null)
        {
            tco.OwnershipDepthAtEntry = _ownershipScopes.Count;
        }

        if (info.Lambda is { } helper)
        {
            RecordGeneralRcSpecializationAccumulators(helper, tco);
        }

        RecordAsyncLoopParameterTypes(tco);
        LowerLambdaCoreIdentifyRuntimeManagedTcoParams(
            _scopes.Peek(), tco, TcoPlacementResolutionPoint.ProvisionalLoopEntry, includeFreshClosures: true);
        RecomputeTcoParameterFlow(tco, routed: true);
        WithdrawPlacementsTheBodysFlowBlocks(_scopes.Peek(), tco);
        foreach (int slot in tco.RuntimeManagedSlotsInOrder)
        {
            if (tco.IsRuntimeManagedClosureSlot(slot))
            {
                tco.RuntimeManagedClosureActiveSlots[slot] = NewLocal();
                tco.RuntimeManagedClosureSlotsNeedingEntryInitialization.Add(slot);
            }
            else
            {
                tco.RuntimeManagedParamActiveSlots[slot] = NewLocal();
            }
        }
    }

    // An ordinary loop learns its parameters' types while its lambda chain is lowered. The looping
    // coroutine binds the helper's parameters itself, so their types are recorded here: without
    // them every rule asking for a parameter's type by its position took the parameter for one of
    // an unknown type, and a successor cell the back edge copies (`go(i - 1)(s)(s :: kept)` beside
    // an arm handing `kept` on) kept a reference to its head that the copy took again.
    private void RecordAsyncLoopParameterTypes(TcoContext tco)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_ASYNCLOOPPARAMETERTYPES") is not null)
        {
            return;
        }

        for (int ordinal = 0; ordinal < tco.ParamNames.Count && ordinal < tco.ParamSlots.Count; ordinal++)
        {
            if (Lookup(tco.ParamNames[ordinal]) is Binding.Local local && local.Slot == tco.ParamSlots[ordinal])
            {
                tco.ParamTypes[ordinal] = local.T;
            }
        }
    }

    // The exit releases the parameters behind a result made independent of them.
    private int FinishAsyncLoopResult(string label, TcoContext tco, HelperCoroutineInfo info, int valueTemp, TypeRef valueType)
    {
        if (info.Lambda is not { } helper)
        {
            return FinishAsyncBodyResult(label, valueTemp, valueType);
        }

        int resultTemp = FinishAsyncBodyResult(
            label,
            valueTemp,
            valueType,
            tco,
            returnedTemp => LowerLambdaCoreEmitTcoExitReleases(helper, tco, returnedTemp, valueType, IsRuntimeManagedResultTemp(returnedTemp)));
        NoteAsyncLoopParameters(tco);
        return resultTemp;
    }

    // Whether the coroutine built last had its body lowered under the contract.
    private bool _builtAsyncBodyUnderContract;

    // Under the contract a reference-counted value in a saved word may be borrowed (a view of an
    // owned text, a part read out of an owned record), so the representation alone no longer says
    // the frame owns it: a saved temp or local is the frame's only when the body itself releases
    // it. The body's owned slots among the saved locals become frame-owned words; a slot holding
    // the value of a saved temp the frame already owns stays that word's alias.
    private List<CoroutineFrameSlot> OwnContractSlotsOfFrame(
        List<CoroutineFrameSlot> slots,
        List<IrInst> bodyInstructions,
        List<GeneralRcOwnedSlot> ownedSlots)
    {
        if (!_builtAsyncBodyUnderContract)
        {
            return slots;
        }

        _builtAsyncBodyUnderContract = false;
        DisownSavedWordsTheBodyNeverReleases(slots, bodyInstructions);
        HashSet<int> ownedTemps = [.. slots
            .Where(slot => slot.Kind == CoroutineFrameSlotKind.SavedTemp && IsFrameOwned(slot))
            .Select(slot => slot.SourceIndex)];
        for (int index = 0; index < slots.Count; index++)
        {
            CoroutineFrameSlot slot = slots[index];
            GeneralRcOwnedSlot? owned = slot.Kind == CoroutineFrameSlotKind.SavedLocal && !IsFrameOwned(slot)
                ? ownedSlots.Find(candidate => candidate.Slot == slot.SourceIndex)
                : null;
            if (owned is null
                || HoldsInlineValueOnly(owned.Type)
                || bodyInstructions.Exists(instruction => instruction is IrInst.StoreLocal store
                    && store.Slot == slot.SourceIndex
                    && ownedTemps.Contains(store.Source)))
            {
                continue;
            }

            TypeRef type = Prune(owned.Type);
            slots[index] = slot with
            {
                Ownership = CoroutineFrameSlotOwnership.FrameOwnedRuntimeRc,
                Type = type,
                TypeName = GetOwnedTypeName(type),
                MayBeEmpty = type is TypeRef.TList,
                Reason = CoroutineFrameSlotReason.ContractOwnedSlot,
            };
        }

        OwnLoopParametersOfFrame(slots);
        return slots;
    }

    // The parameters the loop of the coroutine built last holds as reference-counted values, each
    // with the slot saying whether the loop owns the value in it.
    private List<(int Slot, TypeRef Type, int ActiveSlot)> _asyncLoopParameters = [];

    private void NoteAsyncLoopParameters(TcoContext tco)
    {
        _asyncLoopParameters = [];
        foreach (int slot in tco.RuntimeManagedSlotsInOrder)
        {
            if (tco.TryGetRuntimeManagedActiveSlot(slot, out int activeSlot))
            {
                _asyncLoopParameters.Add((slot, Prune(tco.GetRuntimeManagedType(slot)), activeSlot));
            }
        }
    }

    // A loop parameter saved across an await is the frame's while its slot says the loop owns it:
    // the exit that would release it is never reached by a task that ends suspended.
    private void OwnLoopParametersOfFrame(List<CoroutineFrameSlot> slots)
    {
        foreach ((int parameterSlot, TypeRef type, int activeSlot) in _asyncLoopParameters)
        {
            int index = slots.FindIndex(slot => slot.Kind == CoroutineFrameSlotKind.SavedLocal && slot.SourceIndex == parameterSlot);
            CoroutineFrameSlot? guard = slots.Find(slot => slot.Kind == CoroutineFrameSlotKind.SavedLocal && slot.SourceIndex == activeSlot);
            if (index < 0 || guard is null)
            {
                continue;
            }

            slots[index] = slots[index] with
            {
                Ownership = CoroutineFrameSlotOwnership.FrameOwnedRuntimeRc,
                Type = type,
                TypeName = GetOwnedTypeName(type),
                MayBeEmpty = type is TypeRef.TList,
                Reason = CoroutineFrameSlotReason.ContractOwnedSlot,
                GuardOffsetBytes = guard.OffsetBytes,
            };
        }

        _asyncLoopParameters = [];
    }

    private static void DisownSavedWordsTheBodyNeverReleases(List<CoroutineFrameSlot> slots, List<IrInst> body)
    {
        for (int index = 0; index < slots.Count; index++)
        {
            CoroutineFrameSlot slot = slots[index];
            if (slot.Ownership != CoroutineFrameSlotOwnership.FrameOwnedRuntimeRc
                || slot.Kind == CoroutineFrameSlotKind.Capture
                || (slot.Kind == CoroutineFrameSlotKind.SavedTemp && BodyReleasesTemp(body, slot.SourceIndex, followsCursor: true))
                || (slot.Kind == CoroutineFrameSlotKind.SavedLocal && BodyReleasesLocal(body, slot.SourceIndex)))
            {
                continue;
            }

            slots[index] = slot with
            {
                Ownership = CoroutineFrameSlotOwnership.NotOwned,
                DropKind = OrdinaryHeapChildDropKind.None,
                Reason = CoroutineFrameSlotReason.AliasesOwnedFrameWord,
            };
        }
    }

    // A release of the temp itself, a call of a synthesized dropper on it, or a release loop
    // walking it through a cursor local of its own.
    private static bool BodyReleasesTemp(List<IrInst> body, int temp, bool followsCursor)
        => body.Exists(instruction => instruction switch
        {
            IrInst.RcDrop { RuntimeManaged: true } drop => drop.SourceTemp == temp,
            IrInst.CallKnown call => call.ArgTemp == temp && call.FuncLabel.StartsWith("__rcdrop", StringComparison.Ordinal),
            IrInst.StoreLocal store => followsCursor && store.Source == temp && IsReleaseCursor(body, store.Slot),
            _ => false,
        });

    // A local written only to be walked by a release: every value read out of it is released.
    private static bool IsReleaseCursor(List<IrInst> body, int slot)
    {
        bool read = false;
        foreach (IrInst instruction in body)
        {
            if (instruction is IrInst.LoadLocal load && load.Slot == slot)
            {
                read = true;
                if (!BodyReleasesTemp(body, load.Target, followsCursor: false))
                {
                    return false;
                }
            }
        }

        return read;
    }

    private static bool BodyReleasesLocal(List<IrInst> body, int slot)
        => body.Exists(instruction => instruction switch
        {
            IrInst.RcDrop { RuntimeManaged: true } drop => drop.OwnerSlot == slot,
            IrInst.LoadLocal load => load.Slot == slot && BodyReleasesTemp(body, load.Target, followsCursor: true),
            _ => false,
        });

    private static bool IsFrameOwned(CoroutineFrameSlot slot)
        => slot.Ownership is CoroutineFrameSlotOwnership.FrameOwnedRuntimeRc or CoroutineFrameSlotOwnership.FrameOwnedResource;

    // An owned slot holds a reference-counted value or one the arena keeps, as the body's own
    // release of it tests.
    private void EmitContractOwnedFrameSlotDrop(int valueTemp, TypeRef type)
    {
        int referenceCountedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(referenceCountedTemp, valueTemp));
        string arenaLabel = NewLabel("frame_slot_in_arena");
        Emit(new IrInst.JumpIfFalse(referenceCountedTemp, arenaLabel));
        EmitRuntimeManagedChildDrop(valueTemp, type);
        Emit(new IrInst.Label(arenaLabel));
    }
}
