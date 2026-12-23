using Ashes.Frontend;

namespace Ashes.Semantics;

// A string, a list of strings or a data value passed to a parameter of a type variable
// (`delay(join(""))(names)`) of a call whose result is a closure or holds one. The result may read
// the argument for as long as it lives and the callee knows no layout to copy it by, so the call was
// handed a deep copy in the persistent region, which nothing reclaims: a loop making such a call grew
// by the whole argument at every round. The call borrows a reference-counted reference instead (a
// retain, the reference of a fresh value, or a counted copy of an arena one), kept behind the result
// as the let's value behind a closure call is (Lowering.ReferenceBehindClosureCall.cs): released at
// the return or with the round, and handed to a caller that asks. A result whose type is not known
// where the call is made keeps the persistent copy (GRC_NO_GENERICARGUMENTBEHINDRESULT).
public sealed partial class Lowering
{
    private static bool GenericArgumentBehindResultEnabled
        => ReferenceBehindClosureCallEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_GENERICARGUMENTBEHINDRESULT") is null;

    private bool KeepsGenericArgumentBehindResult(TypeRef argumentType, TypeRef.TFun functionType, int remainingArguments)
    {
        if (!GenericArgumentBehindResultEnabled
            || !UnifiedKeptOwnersEnabled
            || !KeptOwnerHandOverEnabled
            || !GeneralRcEnabled
            || !CanTestRepresentation
            || _inCoroutineBody
            || _closureLabelFacts is null
            || CanArenaReset(argumentType)
            || !IsKeptOwnerReleasableType(argumentType))
        {
            return false;
        }

        TypeRef resultType = Prune(FinalCallResultType(functionType, remainingArguments));
        return resultType is TypeRef.TFun || BorrowsOwnersBehindDeclinedClosure(resultType) || HoldsClosuresInSight(resultType);
    }

    // The reference the call borrows, kept behind its result once it is finished.
    private int EmitGenericArgumentBehindResult(Expr argument, int argumentTemp, TypeRef argumentType)
    {
        int ownedTemp = IsFreshRuntimeArgument(argument, argumentTemp)
            ? argumentTemp
            : argumentType is TypeRef.TNamedType or TypeRef.TList
                ? EmitRuntimeManagedTcoDeepCopy(argumentTemp, argumentType)
                : EmitCountedReferenceOrCopy(argumentTemp, argumentType);
        int slot = NewLocal();
        // The closure reads this reference, not the owner the argument names, and a let bound to it
        // views none of the owner.
        _preparedArgumentDeepCopied = true;
        if (argument is Expr.Var variable && _escapingLetValueCalls.Any(call => ReferenceEquals(call.Arg, argument)))
        {
            _escapingLetCopiedArguments.Add(variable);
        }

        IrInst.StoreLocal taken = new(slot, ownedTemp);
        Emit(taken);
        _referencesBehindCalls.Add(new ReferenceBehindCall(_inst, argument, ownedTemp, taken, slot, argumentType));
        return ownedTemp;
    }

    private int EmitCountedReferenceOrCopy(int argumentTemp, TypeRef argumentType)
        => EmitReferenceOrCopy(argumentTemp, () =>
        {
            int copiedTemp = NewTemp();
            Emit(new IrInst.CopyOutArena(copiedTemp, argumentTemp, TcoRuntimeManagedCopySize(argumentType), RuntimeManaged: true, IrInst.CopyOutPurpose.RcNormalization));
            return copiedTemp;
        });
}
