using Ashes.Frontend;

namespace Ashes.Semantics;

// A call that hands its callee a counted argument and gets a result owned on every path compares the
// two: a loop may return the argument it was handed with the reference it was handed, and then the
// caller has nothing left to release (`fresh(n) |> walk(tree)(0)`). A function whose return takes a
// reference of its own to its result, or copies it, answers with that reference even where the
// result is the argument (`sum(same(mixed(0)(shared)(shared)))`, `same x = x` over a tuple of
// closures): the caller's own reference to the argument was then left to nobody. The functions that
// finish their result that way are noted, and their closures say so in the bit of a function that
// normalizes its result at its return. A call of one, known by name or read out of the closure,
// releases an argument it did not adopt whatever the result is
// (GRC_NO_RETAINEDRESULTBESIDEARGUMENT).
public sealed partial class Lowering
{
    private static bool RetainedResultBesideArgumentEnabled
        => RuleSwitches.RETAINEDRESULTBESIDEARGUMENT;

    // The temps holding a reference taken, or a copy made, for a function's result.
    private readonly Dictionary<object, HashSet<int>> _retainedResultTemps = NewFunctionTempNotes();

    private readonly HashSet<string> _retainedResultLabels = new(StringComparer.Ordinal);

    private void NoteRetainedResultTemp(int resultTemp)
        => NoteFunctionTemp(_retainedResultTemps, resultTemp);

    // A loop's exit settles its parameters beside the result; the result itself is still the loop
    // function's own when it is counted, so a loop function is noted too and its closures hand such
    // a result over owned. Its result is counted: a function that applies its closure parameter hands
    // the bit on with its own result, and an arena tuple (`pick(value)(k) = (value, make(k))`) would
    // pass for an owned one.
    private void NoteRetainedResultFunction(string label, int bodyTemp)
    {
        bool registered = RetainedResultBesideArgumentEnabled
            && IsRuntimeManagedResultTemp(bodyTemp)
            && (IsNotedFunctionTemp(_retainedResultTemps, bodyTemp)
                || (DefinitionOf(bodyTemp) is IrInst.LoadLocal && EveryResultSourceIsRetained(bodyTemp)));
        if (registered)
        {
            _ = _retainedResultLabels.Add(label);
        }
    }

    // Whether every value the result is read from through locals holds such a reference, or is a cell
    // this function made, which is no caller's argument (`if n > 50 then (mk(1), mk(n)) else x`).
    private bool EveryResultSourceIsRetained(int bodyTemp)
    {
        Dictionary<int, int> loadedSlots = [];
        ILookup<int, int> stored = _inst.OfType<IrInst.StoreLocal>().ToLookup(store => store.Slot, store => store.Source);
        HashSet<int> ownTemps = [];
        foreach (IrInst instruction in _inst)
        {
            switch (instruction)
            {
                case IrInst.LoadLocal load:
                    loadedSlots[load.Target] = load.Slot;
                    break;
                case IrInst.RcDup { RuntimeManaged: true } retain:
                    _ = ownTemps.Add(retain.Target);
                    break;
                case IrInst.Alloc cell:
                    _ = ownTemps.Add(cell.Target);
                    break;
                case IrInst.AllocAdt cell:
                    _ = ownTemps.Add(cell.Target);
                    break;
                case IrInst.LoadConstInt none:
                    _ = ownTemps.Add(none.Target);
                    break;
                default:
                    break;
            }
        }

        HashSet<int> visitedSlots = [];
        Stack<int> pending = new([bodyTemp]);
        while (pending.TryPop(out int temp))
        {
            if (ownTemps.Contains(temp) || IsNotedFunctionTemp(_retainedResultTemps, temp))
            {
                continue;
            }

            if (!loadedSlots.TryGetValue(temp, out int slot) || !stored.Contains(slot))
            {
                return false;
            }

            if (visitedSlots.Add(slot))
            {
                foreach (int source in stored[slot])
                {
                    pending.Push(source);
                }
            }
        }

        return true;
    }

    // Whether the callee's result holds a reference of its own: 1 or 0 at run time, or -1 where no
    // argument waits to be compared with the result. Read before the call's arena window is given
    // back, since a curry stage's closure lies in it.
    private int EmitRetainedResultFlag(int resultTemp, TypeRef resultType, IReadOnlyList<ConsumedRuntimeArgument> arguments)
    {
        if (!RetainedResultBesideArgumentEnabled
            || CanArenaReset(resultType)
            || resultType is TypeRef.TFun
            || IsGeneralRcValueType(resultType)
            || !arguments.Any(argument => argument.AdoptionFlagTemp >= 0 && Prune(argument.Type).GetType() == resultType.GetType()))
        {
            return -1;
        }

        switch (DefinitionOf(resultTemp))
        {
            case IrInst.CallClosure call:
                return EmitClosureReturnsGeneralRcOwnedFlag(call.ClosureTemp);
            case IrInst.CallKnown call when _retainedResultLabels.Contains(call.FuncLabel):
                int ownedTemp = NewTemp();
                Emit(new IrInst.LoadConstInt(ownedTemp, 1));
                return ownedTemp;
            default:
                return -1;
        }
    }

    // The value the call's arguments are compared with before they are released: none where the
    // callee's result holds a reference of its own.
    private int ResultHoldingArgumentReference(int comparedTemp, int retainedFlagTemp)
    {
        if (comparedTemp < 0 || retainedFlagTemp < 0)
        {
            return comparedTemp;
        }

        int comparedSlot = NewLocal();
        int noneTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(noneTemp, 0));
        Emit(new IrInst.StoreLocal(comparedSlot, comparedTemp));
        string argumentsReferenceLabel = NewLabel("result_may_hold_argument_reference");
        Emit(new IrInst.JumpIfFalse(retainedFlagTemp, argumentsReferenceLabel));
        Emit(new IrInst.StoreLocal(comparedSlot, noneTemp));
        Emit(new IrInst.Label(argumentsReferenceLabel));
        int guardedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(guardedTemp, comparedSlot));
        return guardedTemp;
    }
}
