namespace Ashes.Semantics;

/// <summary>
/// An arena cell one branch of a call's argument builds (<c>inner(0)(if i % 2 == 0 then
/// Run(name = "q", go = st.go) else st)</c>, <c>inner(0)(match fs with | f :: _ -> [f] | [] -> [])</c>).
/// The reference such a cell takes to the value it stores belongs to the call, which releases it once
/// its result holds references of its own, but only a reference taken on every path to the call was
/// collected: one taken in a branch stayed with a cell nothing releases. It is kept in a local of its
/// own, zero on the paths that did not take it, and released behind the call as the others are
/// (<c>GRC_NO_BRANCHARGUMENTCELLRETAIN</c>).
/// </summary>
public sealed partial class Lowering
{
    private static bool BranchArgumentCellRetainRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_BRANCHARGUMENTCELLRETAIN") is null;

    // The retain just emitted for a word of an arena cell, while an argument the result may keep is
    // lowered. Any element of a list literal and a loop parameter's part in a constructor's field come
    // here; the other retains have an owner of their own where the frame declines them.
    private bool HoldBranchArgumentCellRetain(int elementTemp, int retainedTemp, TypeRef elementType, int pendingSlot = -1)
    {
        TypeRef type = Prune(elementType);
        if (!BranchArgumentCellRetainRuleEnabled
            || !GeneralRcEnabled
            || _inCoroutineBody
            || retainedTemp == elementTemp
            || _callArgumentRetainFrame is not { Collecting: true } frame
            || !ReferenceEquals(frame.Body, _inst)
            || CanArenaReset(type)
            || ContainsUnresolvedLayoutType(type, [])
            || DefinitionOf(retainedTemp) is not IrInst.RcDup retain
            || (!retain.RuntimeManaged && pendingSlot < 0))
        {
            return false;
        }

        frame.BranchRetains.Add((retainedTemp, type, retain.RuntimeManaged ? -1 : pendingSlot));
        return true;
    }

    // Once the call's result holds references of its own. A retain some other owner took over in the
    // meantime (it has a second reader) or that was released where it was taken is left alone.
    private void ReleaseBranchArgumentCellRetains(CallArgumentRetainFrame frame, bool resultOwnsItself)
    {
        if (!resultOwnsItself)
        {
            return;
        }

        foreach ((int temp, TypeRef type, int pendingSlot) in frame.BranchRetains)
        {
            int definition = FindLastInstruction(instruction => instruction is IrInst.RcDup retain && retain.Target == temp);
            if (definition < 0 || TempUseCount(temp, definition) != 1)
            {
                continue;
            }

            string absentLabel = NewLabel("branch_argument_retain_absent");
            int slot = KeepRetainInSlot(temp);
            if (pendingSlot >= 0)
            {
                int flagTemp = NewTemp();
                Emit(new IrInst.LoadConstInt(flagTemp, 1));
                _pendingRuntimeArgumentFlags[flagTemp] = pendingSlot;
                Emit(new IrInst.JumpIfFalse(flagTemp, absentLabel));
            }

            int heldTemp = NewTemp();
            Emit(new IrInst.LoadLocal(heldTemp, slot));
            EmitSkipUnlessPresent(heldTemp, absentLabel);
            EmitRuntimeManagedChildDrop(heldTemp, type);
            int zeroTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(zeroTemp, 0));
            Emit(new IrInst.StoreLocal(slot, zeroTemp));
            Emit(new IrInst.Label(absentLabel));
        }
    }
}
