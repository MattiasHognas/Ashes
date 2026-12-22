namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool ArenaTupleParameterFieldRetainEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ARENATUPLEPARAMETERFIELDRETAIN") is null;

    // A successor's arena tuple can store a string read straight out of a loop parameter's field
    // (`Full((cfg.name, k + cfg.step))`): the tuple only borrows it, while the tuples the other
    // constructions build own theirs, so no release of the successor's elements was possible and the
    // last cell's owned element was kept (GRC_NO_ARENATUPLEPARAMETERFIELDRETAIN). While the loop's
    // end settles the release, such an element is accepted as a candidate, and when every value
    // reaching the release is accepted, the construction is given a retain of the element of its own.
    private List<(int TupleTemp, int OffsetBytes, int Stored)>? _parameterFieldRetainCandidates;

    private HashSet<int>? _parameterFieldRetainSlots;

    // While the release is emitted the element is accepted without a retain: the loop's end checks
    // again, and gives the retain or zeroes the release's flag.
    private bool AcceptsParameterFieldRetainCandidate(int tupleTemp, int offsetBytes, int stored)
    {
        if (!ArenaTupleParameterFieldRetainEnabled || !GeneralRcEnabled)
        {
            return false;
        }

        if (_parameterFieldRetainCandidates is null)
        {
            return _emittingSuccessorLetCellRelease is { } emitting
                && IsBareFieldReadOfParameter(stored, [.. emitting.Tco.ParamSlots]);
        }

        if (_parameterFieldRetainSlots is not { } slots || !IsBareFieldReadOfParameter(stored, slots))
        {
            return false;
        }

        _parameterFieldRetainCandidates.Add((tupleTemp, offsetBytes, stored));
        return true;
    }

    // Runs check with the candidates collected; a passing check gives each candidate its retain.
    private bool WithParameterFieldRetains(TcoContext loop, Func<bool> check)
    {
        if (!ArenaTupleParameterFieldRetainEnabled || !GeneralRcEnabled)
        {
            return check();
        }

        _parameterFieldRetainCandidates = [];
        _parameterFieldRetainSlots = [.. loop.ParamSlots];
        bool accepted;
        List<(int TupleTemp, int OffsetBytes, int Stored)> candidates;
        try
        {
            accepted = check();
            candidates = _parameterFieldRetainCandidates;
        }
        finally
        {
            _parameterFieldRetainCandidates = null;
            _parameterFieldRetainSlots = null;
        }

        if (accepted)
        {
            foreach ((int tupleTemp, int offsetBytes, int stored) in candidates.Distinct())
            {
                RetainStoredParameterField(tupleTemp, offsetBytes, stored);
            }
        }

        return accepted;
    }

    private void RetainStoredParameterField(int tupleTemp, int offsetBytes, int stored)
    {
        int storeIndex = FindLastInstruction(instruction =>
            instruction is IrInst.StoreMemOffset store && store.BasePtr == tupleTemp && store.OffsetBytes == offsetBytes && store.Source == stored);
        if (storeIndex < 0)
        {
            return;
        }

        int retained = NewTemp();
        _inst[storeIndex] = new IrInst.StoreMemOffset(tupleTemp, offsetBytes, retained);
        _inst.Insert(storeIndex, new IrInst.RcDup(retained, stored, RuntimeManaged: true));
        ShiftRecordedInstructionIndices(storeIndex - 1, 1);
    }

    // A field read, with no retain between, of a value read from one of the loop's parameter slots.
    private bool IsBareFieldReadOfParameter(int temp, HashSet<int> slots)
    {
        int index = FindLastInstruction(instruction => StateMachineTransform.GetDefinedTemps(instruction).Contains(temp));
        if (index < 0)
        {
            return false;
        }

        int? basePointer = _inst[index] switch
        {
            IrInst.Borrow borrow => IsBareFieldReadOfParameter(borrow.SourceTemp, slots) ? -1 : null,
            IrInst.GetAdtField field => field.Ptr,
            IrInst.LoadMemOffset load => load.BasePtr,
            _ => null,
        };
        return basePointer is -1 || (basePointer is int pointer && ReadsParameterSlot(pointer, slots));
    }

    private bool ReadsParameterSlot(int temp, HashSet<int> slots)
    {
        int index = FindLastInstruction(instruction => StateMachineTransform.GetDefinedTemps(instruction).Contains(temp));
        return index >= 0
            && _inst[index] switch
            {
                IrInst.LoadLocal load => slots.Contains(load.Slot),
                IrInst.Borrow borrow => ReadsParameterSlot(borrow.SourceTemp, slots),
                _ => false,
            };
    }
}
