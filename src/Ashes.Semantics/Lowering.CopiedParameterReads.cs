using Ashes.Frontend;

namespace Ashes.Semantics;

// `match up(n)([]) with | (_, ys) -> (x, length(ys))` over a string parameter x: the function's entry
// made x an owned value, and the arena tuple stores an independent copy of it, so nothing holds the
// owned one at the return. The body was only searched for that tuple behind lets, so behind a match
// or a conditional every call kept a string.
//
// The emitted code decides here instead, whatever the body's shape: when every read of the
// parameter is only copied independently, compared, measured or concatenated, no path stores,
// returns, captures or passes on the owned string, and it is released at the return on all. One arm
// taking the string over as it is reads it for a store, and the parameter is kept as before
// (GRC_NO_COPIEDPARAMETERREADS).
public sealed partial class Lowering
{
    private bool ParameterReadsAreAllIndependentCopies(int argumentSlot, TypeRef parameterType)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_COPIEDPARAMETERREADS") is not null
            || !StringParameterBehindResultEnabled
            || Prune(parameterType) is not TypeRef.TStr)
        {
            return false;
        }

        // The entry normalization reads the incoming argument and stores the owned value once.
        int owned = _inst.FindIndex(instruction => instruction is IrInst.StoreLocal store && store.Slot == argumentSlot);
        if (owned < 0 || _inst.FindIndex(owned + 1, instruction => instruction is IrInst.StoreLocal store && store.Slot == argumentSlot) >= 0)
        {
            return false;
        }

        HashSet<int> reads = [];
        for (int index = owned + 1; index < _inst.Count; index++)
        {
            if (_inst[index] is IrInst.LoadLocal load && load.Slot == argumentSlot)
            {
                reads.Add(load.Target);
            }
        }

        return reads.Count > 0 && reads.All(read => UsedOnlyByIndependentCopies(read, owned));
    }

    private bool UsedOnlyByIndependentCopies(int temp, int from)
    {
        for (int index = from + 1; index < _inst.Count; index++)
        {
            if (!CopiesOrReadsString(_inst[index]) && StateMachineTransform.GetUsedTemps(_inst[index]).Contains(temp))
            {
                return false;
            }
        }

        return true;
    }

    // An instruction whose result holds nothing of the strings it is given: an independent copy, a
    // comparison, a length, a concatenation into fresh bytes.
    private static bool CopiesOrReadsString(IrInst instruction)
        => instruction is IrInst.CopyOutArena { RuntimeManaged: false, Purpose: IrInst.CopyOutPurpose.IndependentClone }
            or IrInst.CmpStrEq
            or IrInst.CmpStrNe
            or IrInst.TextByteLength
            or IrInst.ConcatStr;
}
