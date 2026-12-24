using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A function that returns its string parameter owns it: the entry adopts the caller's reference or
/// takes one of its own. When the parameter is returned out of a scope that held another value
/// (`let _ = Ashes.IO.write(label) in value`), the scope's end copied it out of the arena, as it does
/// with any text it cannot place, for the entry's normalization is decided only after the body.
/// The copy became the result and nothing released the parameter: one cell a call.
///
/// The parameter is no arena value, so the copy is not needed. Once the function is known to own
/// it, the copy becomes another read of the parameter, and the function returns the reference it
/// owns. A parameter a reference-counted aggregate took over keeps the copy, since its reference
/// went into that aggregate. GRC_NO_RETURNEDPARAMSCOPECOPY turns the rule off.
/// </summary>
public sealed partial class Lowering
{
    private static bool ReturnedParameterScopeCopyRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_RETURNEDPARAMSCOPECOPY") is null;

    private void ReturnParameterInsteadOfScopeCopy(
        Expr.Lambda lambda,
        string label,
        int argumentSlot,
        TypeRef parameterType,
        int bodyTemp)
    {
        if (!ReturnedParameterScopeCopyRuleEnabled
            || Prune(parameterType) is not TypeRef.TStr
            || !_runtimeNormalizedFunctionArgumentLabels.Contains(label)
            || _normalizedStringParameterTakenOverLabels.Contains(label)
            || !ReadOnlyBesideClosures(lambda, out bool captured))
        {
            return;
        }

        // A temp on the way that is released on its own is an owner beside the result: reading the
        // parameter there would release the parameter's reference instead.
        var rewrites = new List<(int Index, int Target)>();
        if (!IsReturnedArgument(bodyTemp, argumentSlot, rewrites, 0)
            || !rewrites.Exists(rewrite => _inst[rewrite.Index] is IrInst.CopyOutArena)
            || (captured && !ClosuresHoldTheirOwnParameter(argumentSlot, rewrites))
            || _inst.OfType<IrInst.RcDrop>().Any(drop => rewrites.Exists(rewrite => rewrite.Target == drop.SourceTemp)))
        {
            return;
        }

        foreach ((int index, int target) in rewrites)
        {
            _inst[index] = new IrInst.LoadLocal(target, argumentSlot) { Location = _inst[index].Location };
        }
    }

    // Whether the body only reads the parameter; captured says that a closure mentions it, which
    // needs a look at what the closure was given.
    private static bool ReadOnlyBesideClosures(Expr.Lambda lambda, out bool captured)
    {
        captured = !ParameterReadOnlyThroughFieldsOrCalls(lambda.Body, lambda.ParamName, 0, returned: true, aggregatesRetain: true);
        return !captured
            || (Environment.GetEnvironmentVariable("GRC_NO_RETURNEDPARAMCLONEDCAPTURE") is null
                && ParameterReadOnlyThroughFieldsOrCalls(WithoutClosureBodies(lambda.Body), lambda.ParamName, 0, returned: true, aggregatesRetain: true));
    }

    // Whether each closure was given a clone of the parameter or a reference of its own (`let f =
    // given (x) -> value + x in let _ = f("a") in value`, where the closure's environment lies on the
    // stack): the parameter's own reference is then still the function's to return. A closure whose
    // environment took the parameter itself releases it, so the copy stays. The slots the result is
    // read through hold the parameter as well and are no captures, nor is a slot nothing reads.
    private bool ClosuresHoldTheirOwnParameter(int argumentSlot, List<(int Index, int Target)> resultReads)
    {
        HashSet<int> resultSlots = [.. resultReads.Select(read => _inst[read.Index]).OfType<IrInst.LoadLocal>().Select(load => load.Slot)];
        HashSet<int> loadedSlots = [.. _inst.OfType<IrInst.LoadLocal>().Select(load => load.Slot)];

        // The entry reads the slot too, to make the argument a counted value and store it back.
        int entryEnd = _inst.FindLastIndex(instruction => instruction is IrInst.StoreLocal store && store.Slot == argumentSlot);
        HashSet<int> reads = [.. _inst.Skip(entryEnd + 1).OfType<IrInst.LoadLocal>().Where(load => load.Slot == argumentSlot).Select(load => load.Target)];
        Dictionary<int, int> clones = _inst.OfType<IrInst.CopyOutArena>()
            .Where(copy => copy.Purpose == IrInst.CopyOutPurpose.IndependentClone && reads.Contains(copy.SrcTemp))
            .ToDictionary(copy => copy.DestTemp, copy => copy.SrcTemp);
        List<IrInst.StoreLocal> stores = [.. _inst.OfType<IrInst.StoreLocal>()];
        return !_inst.OfType<IrInst.StoreMemOffset>().Any(store => reads.Contains(store.Source))
            && stores.TrueForAll(store => !reads.Contains(store.Source)
                || resultSlots.Contains(store.Slot)
                || !loadedSlots.Contains(store.Slot)
                || stores.Exists(clone => clone.Slot == store.Slot && clones.TryGetValue(clone.Source, out int source) && source == store.Source));
    }

    private static Expr WithoutClosureBodies(Expr expression)
        => expression switch
        {
            Expr.Lambda closure => closure with { Body = new Expr.IntLit(0) },
            RecursiveGroupExpr => expression,
            _ => MapChildExpressions(expression, WithoutClosureBodies),
        };

    // Whether the temp holds the argument on every way: a read of its slot, a scope's copy or a
    // join's duplicate of such a value, or a slot only such values are stored in (the result of an
    // enclosing let, the arms of a branch, and the join behind a copy that is skipped while a post
    // is pending). A branch's slot also takes the zero of the arm no value reaches. Notes the
    // copies, duplicates and slot reads on the way, each of which can read the argument's slot
    // instead: one of them is executed on each way to the return.
    private bool IsReturnedArgument(int temp, int argumentSlot, List<(int Index, int Target)> rewrites, int depth)
    {
        int index = _inst.FindLastIndex(instruction => instruction switch
        {
            IrInst.LoadLocal load => load.Target == temp,
            IrInst.CopyOutArena copy => copy.DestTemp == temp,
            IrInst.RcDup duplicate => duplicate.Target == temp,
            IrInst.LoadConstInt constant => constant.Target == temp,
            _ => false,
        });
        if (index < 0 || depth > 64)
        {
            return false;
        }

        switch (_inst[index])
        {
            case IrInst.LoadLocal load when load.Slot == argumentSlot:
                return true;
            case IrInst.LoadLocal load:
                List<int> stored = [.. _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == load.Slot).Select(store => store.Source)];
                rewrites.Add((index, temp));
                return stored.Count > 0 && stored.TrueForAll(source => IsReturnedArgument(source, argumentSlot, rewrites, depth + 1));
            case IrInst.CopyOutArena { RuntimeManaged: true, Purpose: IrInst.CopyOutPurpose.RcNormalization } copy:
                rewrites.Add((index, temp));
                return IsReturnedArgument(copy.SrcTemp, argumentSlot, rewrites, depth + 1);
            case IrInst.RcDup { RuntimeManaged: true } duplicate:
                rewrites.Add((index, temp));
                return IsReturnedArgument(duplicate.SourceTemp, argumentSlot, rewrites, depth + 1);
            case IrInst.LoadConstInt { Value: 0 }:
                return depth > 0;
            default:
                return false;
        }
    }
}
