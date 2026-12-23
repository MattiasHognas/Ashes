namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A suspending task body is lowered under the ownership contract of ordinary code: a call's
    // owned result sits in an owned slot, the body releases its slots behind a result that holds
    // its own references, and that result is copied into the task's region. A slot alive across
    // an await is a saved local of the frame, which releases it when the task ends suspended.
    private static bool AsyncBodyContractEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ASYNCBODYCONTRACT") is null;

    private static bool AsyncBodyClosureRulesEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ASYNCBODYCLOSURERULES") is null;

    // The rules that keep a closure a call returned as the caller's own counted value decline in a
    // task body that is not under the contract: nothing there releases the slot keeping it.
    private bool DeclinesClosureRulesInTaskBody
        => _inCoroutineBody && !(_asyncBodyContract && AsyncBodyClosureRulesEnabled);

    // True while lowering a task body that follows the contract.
    private bool _asyncBodyContract;

    private int _nextAsyncBodyId;

    // Decided in the function creating the task: the contract holds there, and no parallel worker
    // can run it, since a frame resumed on another thread than the one counting its cells would
    // release nothing. Returns the label the body's owned slots and result are finished under.
    private string? EnterAsyncBodyContract(TypeRef successType)
    {
        if (!AsyncBodyContractEnabled
            || !GeneralRcEnabled
            || !AllowsParallelWorkerIndependentRcPlacement)
        {
            _asyncBodyContract = false;
            return null;
        }

        _asyncBodyContract = true;
        return MarkGeneralRcInProgress($"coroutine_body_{_nextAsyncBodyId++}", successType);
    }

    // The body's value, made independent of the owned slots, which are released behind it, and
    // copied into the task's region: nobody owns a task's result.
    private int FinishAsyncBodyResult(string label, int valueTemp, TypeRef valueType)
    {
        int returnedTemp = FinishGeneralRcFunctionResult(label, valueTemp, valueType);
        _builtAsyncBodyUnderContract = true;
        TypeRef resolved = Prune(valueType);
        bool ownsResult = IsGeneralRcValueType(resolved) || returnedTemp != valueTemp || IsRuntimeManagedResultTemp(returnedTemp);
        if (ownsResult && !CanArenaReset(resolved))
        {
            return EmitArenaCopyOfReferenceCounted(returnedTemp, resolved, releasesSource: true);
        }

        return NormalizeCoroutineResultToRegion(returnedTemp, valueType);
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

        return slots;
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
