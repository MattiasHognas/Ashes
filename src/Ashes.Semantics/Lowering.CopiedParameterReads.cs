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
    private bool ParameterReadsAreAllIndependentCopies(int argumentSlot, TypeRef parameterType, int resultTemp)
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

        return reads.Count > 0 && reads.All(read => read != resultTemp && UsedOnlyByIndependentCopies(read, owned, resultTemp));
    }

    // The function's return is not emitted yet, so its result is a use the code does not show.
    private bool UsedOnlyByIndependentCopies(int temp, int from, int resultTemp)
    {
        for (int index = from + 1; index < _inst.Count; index++)
        {
            if (!CopiesOrReadsString(_inst[index])
                && StateMachineTransform.GetUsedTemps(_inst[index]).Contains(temp)
                && !StoresIntoDeepCopiedCell(_inst[index], temp, resultTemp)
                && !IsReplacedByCopyWhenCounted(index, temp))
            {
                return false;
            }
        }

        return true;
    }

    // The sequence EmitArenaCopyOfReferenceCounted makes for an arena closure capturing the string: it
    // stores the string into a slot and, when the string is counted, an independent copy over it
    // before the slot is read. What the slot then holds is never the owned string. The test itself
    // reads only the count.
    private bool IsReplacedByCopyWhenCounted(int index, int temp)
        => _inst[index] is IrInst.IsReferenceCounted
            || index + 5 < _inst.Count
                && _inst[index] is IrInst.StoreLocal store
                && _inst[index + 1] is IrInst.IsReferenceCounted test
                && test.SourceTemp == temp
                && _inst[index + 2] is IrInst.JumpIfFalse skip
                && skip.CondTemp == test.Target
                && _inst[index + 3] is IrInst.CopyOutArena { RuntimeManaged: false, Purpose: IrInst.CopyOutPurpose.IndependentClone } copy
                && copy.SrcTemp == temp
                && _inst[index + 4] is IrInst.StoreLocal replacement
                && replacement.Slot == store.Slot
                && replacement.Source == copy.DestTemp
                && _inst[index + 5] is IrInst.Label done
                && string.Equals(done.Name, skip.Target, StringComparison.Ordinal);

    // `(Some(x), given (k) -> ..)` stores a deep copy of the constructor, not the constructor: the
    // arena cell the string was put into is read by that copy alone, so the string is as good as
    // copied (GRC_NO_DEEPCOPIEDPARAMETERCELL). A cell nothing copies, or the function's result itself
    // (`Token(kind = k, text = x)`), goes on holding the string.
    private bool StoresIntoDeepCopiedCell(IrInst instruction, int temp, int resultTemp)
        => Environment.GetEnvironmentVariable("GRC_NO_DEEPCOPIEDPARAMETERCELL") is null
            && instruction is IrInst.SetAdtField store
            && store.Source == temp
            && store.Ptr != temp
            && store.Ptr != resultTemp
            && DefinitionOf(store.Ptr) is IrInst.AllocAdt { RuntimeManaged: false }
            && _inst.Exists(use => DeepCopies(use, store.Ptr, resultTemp))
            && _inst.TrueForAll(use => !StateMachineTransform.GetUsedTemps(use).Contains(store.Ptr)
                || use is IrInst.SetAdtField fill && fill.Ptr == store.Ptr && fill.Source != store.Ptr
                || DeepCopies(use, store.Ptr, resultTemp));

    private bool DeepCopies(IrInst use, int cell, int resultTemp)
        => use is IrInst.CallClosure call
                && call.ArgTemp == cell
                && DefinitionOf(call.ClosureTemp) is IrInst.MakeClosure copier
                && _wholeAdtCopierLabels.Contains(copier.FuncLabel)
            || StoresIntoDeepCopiedCell(use, cell, resultTemp);

    // The deep copiers whose copy shares nothing with the value: of a finite type of strings and
    // inline values. The copier of any other type may keep a reference to a part it cannot copy.
    private readonly HashSet<string> _wholeAdtCopierLabels = new(StringComparer.Ordinal);

    private void RegisterAdtCopier(string key, string label, TypeRef.TNamedType named)
    {
        _adtCopierLabels[key] = label;
        if (IsFiniteStringAggregateType(named, []))
        {
            _wholeAdtCopierLabels.Add(label);
        }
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
