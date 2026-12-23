using Ashes.Frontend;

namespace Ashes.Semantics;

// An arena closure a loop returns may read a counted parameter that nothing else holds: its last
// value, or a part of an earlier one the last value goes on with (`bare(Registry(names = rest))(given
// (k) -> .. rest ..)`). The exit keeps such a parameter (Lowering.LoopExitClosureCapture.cs), and a
// caller that asks for the owners behind the closure takes it over as it takes a value a function
// built (Lowering.ClosureResultKeptOwner.cs). Where nobody asks the exit does as before
// (GRC_NO_LOOPPARAMETERHANDEDON).
public sealed partial class Lowering
{
    // The slots holding the parameters offered to the caller, by function body and parameter slot:
    // empty behind the return's hand-over where the caller took the reference.
    private readonly Dictionary<(List<IrInst> Body, int Parameter), int> _loopParametersHandedOn = [];

    // Right before the return hands the kept owners over.
    private void OfferLoopParametersBehindClosure(int resultTemp, TypeRef resultType)
    {
        if (_borrowedResultLoop is not { } tco
            || Environment.GetEnvironmentVariable("GRC_NO_LOOPPARAMETERHANDEDON") is not null
            || !LoopExitClosureCaptureEnabled
            || _inCoroutineBody
            || !(ReturnsDeclinedClosure(resultType) || BorrowsOwnersBehindDeclinedClosure(resultType)))
        {
            return;
        }

        KeepCapturedCellRetainsForExit(tco);
        foreach (int parameter in LoopParametersBehindClosure(tco, resultTemp, resultType))
        {
            if (!tco.TryGetRuntimeManagedActiveSlot(parameter, out int activeSlot)
                || tco.IsRuntimeManagedClosureSlot(parameter)
                || tco.GetRuntimeManagedType(parameter) is not { } type
                || !IsKeptOwnerReleasableType(type))
            {
                continue;
            }

            int offeredSlot = NewLocal();
            int zeroTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(zeroTemp, 0));
            Emit(new IrInst.StoreLocal(offeredSlot, zeroTemp));
            string inactiveLabel = NewLabel("loop_parameter_not_offered");
            int activeTemp = NewTemp();
            Emit(new IrInst.LoadLocal(activeTemp, activeSlot));
            Emit(new IrInst.JumpIfFalse(activeTemp, inactiveLabel));
            int valueTemp = NewTemp();
            Emit(new IrInst.LoadLocal(valueTemp, parameter));
            Emit(new IrInst.StoreLocal(offeredSlot, valueTemp));
            Emit(new IrInst.Label(inactiveLabel));
            _generalRcOwnedSlots.Add(new GeneralRcOwnedSlot(offeredSlot, Prune(type), Loop: null, Branches: []));
            _ = _letOwnerSlotsBehindResult.Add((_inst, offeredSlot));
            _loopParametersHandedOn[(_inst, parameter)] = offeredSlot;
        }
    }

    private HashSet<int> LoopParametersBehindClosure(TcoContext tco, int resultTemp, TypeRef resultType)
    {
        List<int> parameters = [.. tco.RuntimeManagedSlotsInOrder.Where(slot => tco.TryGetRuntimeManagedActiveSlot(slot, out _))];
        if (parameters.Count == 0)
        {
            return [];
        }

        HashSet<int> settledTemps = [.. _loopExitClosureCaptures.Where(capture => ReferenceEquals(capture.Tco, tco)).Select(capture => capture.CaptureTemp)];
        AddReferencesKeptBesideLoop(tco, settledTemps);
        return ParametersReachedThroughArenaClosures(resultTemp, resultType, parameters, settledTemps);
    }

    // Around the exit's release of a parameter: a reference the caller took is not the loop's.
    private void EmitUnlessHandedOn(int parameter, Action release)
    {
        if (!_loopParametersHandedOn.Remove((_inst, parameter), out int offeredSlot))
        {
            release();
            return;
        }

        string takenLabel = NewLabel("loop_parameter_handed_on");
        int offeredTemp = NewTemp();
        Emit(new IrInst.LoadLocal(offeredTemp, offeredSlot));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int leftTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(leftTemp, offeredTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(leftTemp, takenLabel));
        release();
        Emit(new IrInst.Label(takenLabel));
    }
}
