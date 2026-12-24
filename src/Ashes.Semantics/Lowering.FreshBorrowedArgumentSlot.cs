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

        Expr chosen = StripOrSelf(argument);
        while (chosen is Expr.Let let)
        {
            chosen = StripOrSelf(let.Body);
        }

        return chosen is Expr.If or Expr.Match
            && IsRuntimeManagedResultTemp(argumentTemp)
            && (IsNormalizedJoinTemp(argumentTemp) || EveryArmStoresItsOwnReference(argumentTemp));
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
