using Ashes.Frontend;

namespace Ashes.Semantics;

// A newly produced counted value (a call's result, branches joined into one) passed on, borrowed, to
// a call whose result may read it and is no function (`loop(i + 1)(n)(renamed(mk(i))(st))` with `mk`
// building a record that holds a closure, and `renamed` answering
// `Run(name = x.name, go = x.go, jobs = [])`). The callee takes no
// reference and answers with an arena value over the argument's parts, which the call does not copy
// for a type with a closure in it: released behind the call, the parts are gone while the result
// reads them, and left alone the argument has no owner. It is kept in an owned slot, released once
// the function's result or the loop's successors hold references of their own. An argument the
// result cannot reach is released behind the call by the rules before this one
// (GRC_NO_FRESHBORROWEDARGUMENTSLOT).
public sealed partial class Lowering
{
    private void KeepFreshBorrowedArgumentInOwnedSlot(
        Expr argument,
        (int Original, int Passed) argumentTemps,
        TypeRef argumentType,
        (bool FreshBorrowed, bool ResultMayReach) placement,
        List<ConsumedRuntimeArgument> consumedRuntimeArguments)
    {
        TypeRef type = Prune(argumentType);
        if (!placement.FreshBorrowed
            || Environment.GetEnvironmentVariable("GRC_NO_FRESHBORROWEDARGUMENTSLOT") is not null
            || !GeneralRcEnabled
            || _inCoroutineBody
            || argumentTemps.Original != argumentTemps.Passed
            || StripOrSelf(argument) is Expr.Var or Expr.QualifiedVar
            || !(IsOwnedJoinArgumentOfContract(argument, argumentTemps.Original, type) || IsFreshArgumentOutsideContract(argumentTemps.Original, type))
            || consumedRuntimeArguments.Exists(consumed => consumed.Temp == argumentTemps.Original))
        {
            return;
        }

        int ownedSlot = NewLocal();
        int predecessorSlot = SaveGeneralRcOwnedPredecessor(ownedSlot, type);
        Emit(new IrInst.StoreLocal(ownedSlot, argumentTemps.Original));
        GeneralRcOwnedSlot owned = RegisterGeneralRcOwnedSlot(ownedSlot, type);
        RegisterGeneralRcOwnedPredecessor(predecessorSlot, type, owned.Binders, ownedSlot);
    }

    private bool IsFreshArgumentOutsideContract(int argumentTemp, TypeRef type)
        => type is TypeRef.TNamedType
            && !IsGeneralRcValueType(type)
            && GetCallCopyOutKind(type, out _, out _) == CopyOutKind.None
            && !ContainsUnresolvedLayoutType(type, [])
            && !IsResourceBearing(type)
            && _appliedCallFinalResultType is { } finalResultType
            && Prune(finalResultType) is not (TypeRef.TFun or TypeRef.TVar)
            && IsNewlyProducedArgumentTemp(argumentTemp);

    // A value of the general contract is always passed borrowed, and a call's result of it has its
    // owned slot already. A value chosen between branches (`inner(0)(n)(if i == 3 then st else
    // mk(i))`) has none: the join took a reference on every arm, and the argument is its only
    // reader (GRC_NO_JOINEDARGUMENTSLOT).
    private bool IsOwnedJoinArgumentOfContract(Expr argument, int argumentTemp, TypeRef type)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_JOINEDARGUMENTSLOT") is not null
            || !IsGeneralRcValueType(type)
            || IsResourceBearing(type))
        {
            return false;
        }

        if (ValueBehindLets(argument, out bool named) is not (Expr.If or Expr.Match) || !IsRuntimeManagedResultTemp(argumentTemp))
        {
            return false;
        }

        int joinTemp = named ? JoinBehindLetNames(argumentTemp) : argumentTemp;
        return joinTemp >= 0
            && (IsNormalizedJoinTemp(joinTemp) || EveryArmStoresItsOwnReference(joinTemp));
    }

    // The join a chain of let names holds, each name stored once and nothing but its parts read
    // elsewhere: no owner of its own releases it. -1 where that is not so.
    private int JoinBehindLetNames(int argumentTemp)
    {
        int temp = argumentTemp;
        for (int depth = 0; depth < 64; depth++)
        {
            if (DefinitionOf(temp) is not IrInst.LoadLocal { Slot: int slot })
            {
                return -1;
            }

            List<int> sources = [.. _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == slot).Select(store => store.Source)];
            if (sources.Count != 1)
            {
                return depth > 0 ? temp : -1;
            }

            if (_generalRcOwnedSlots.Exists(owned => owned.Slot == slot) || !OtherReadsAreOfParts(slot, temp))
            {
                return -1;
            }

            temp = sources[0];
        }

        return -1;
    }

    private bool OtherReadsAreOfParts(int slot, int readTemp)
    {
        HashSet<int> reads = [.. _inst.OfType<IrInst.LoadLocal>().Where(load => load.Slot == slot && load.Target != readTemp).Select(load => load.Target)];
        return reads.Count == 0
            || _inst.TrueForAll(instruction => !StateMachineTransform.GetUsedTemps(instruction).Any(reads.Contains)
                || instruction is IrInst.GetAdtField or IrInst.GetAdtTag or IrInst.LoadMemOffset);
    }

    // The expression whose value a chain of lets yields. A let answering its own name hands on what the
    // name is bound to (`inner(0)(n)(let q = (if i == 3 then st else mk(i)) in q)`): the join under the
    // name has no other holder (GRC_NO_JOINEDLETARGUMENTSLOT).
    private Expr ValueBehindLets(Expr expression, out bool named)
    {
        named = false;
        Dictionary<string, Expr> bound = new(StringComparer.Ordinal);
        Expr value = StripOrSelf(expression);
        for (int depth = 0; depth < 64; depth++)
        {
            if (value is Expr.Let let)
            {
                bound[let.Name] = StripOrSelf(let.Value);
                value = StripOrSelf(let.Body);
            }
            else if (value is Expr.Var variable
                && bound.Remove(variable.Name, out Expr? behind)
                && Environment.GetEnvironmentVariable("GRC_NO_JOINEDLETARGUMENTSLOT") is null)
            {
                named = true;
                value = behind;
            }
            else
            {
                break;
            }
        }

        return value;
    }

    private bool IsNewlyProducedArgumentTemp(int argumentTemp)
        => !IsNotedFunctionTemp(_inlinedCallResultTemps, argumentTemp)
            && _tempOwnershipFacts.TryGetValue(argumentTemp, out LoweredTempOwnershipFact? fact)
            && fact is
            {
                Representation: LoweredTempRepresentation.RuntimeRc,
                Ownership: LoweredTempOwnershipKind.NewlyProduced,
            };
}
