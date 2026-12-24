using Ashes.Frontend;

namespace Ashes.Semantics;

// A newly produced counted argument of a trait method whose result is itself a heap value
// (`Adv.adv(if i % 2 == 0 then a else st)(st)`, whose joined branches are a counted value of the
// call alone). The method borrows the argument and returns an arena value that may point into it, so
// it is not released right behind the call, and nothing released it later: a loop left one value
// behind per round. It goes to an owned slot like an argument a call hands to a curry stage:
// released at the back edge, once the loop's successors hold references of their own, or at the
// function's exit behind its result. Behind a scalar result, which holds nothing, an argument a
// `let` or a `match` handed on is released at once (GRC_NO_TRAITMETHODARGUMENTSLOT).
public sealed partial class Lowering
{
    private readonly record struct FreshTraitMethodArgument(int Temp, TypeRef Type, LoweredTempOwnershipFact? Fact);

    // The arguments the call alone owns, with the types the method's signature gives them.
    private List<FreshTraitMethodArgument> FreshArgumentsOfTraitMethod(IReadOnlyList<Expr> arguments, List<int> argumentTemps, TypeRef signature)
    {
        List<FreshTraitMethodArgument> fresh = [];
        if (Environment.GetEnvironmentVariable("GRC_NO_TRAITMETHODARGUMENTSLOT") is not null || !GeneralRcEnabled || _inCoroutineBody)
        {
            return fresh;
        }

        TypeRef current = Prune(signature);
        for (int i = 0; i < argumentTemps.Count && current is TypeRef.TFun function; i++)
        {
            TypeRef type = Prune(function.Arg);
            if (IsFreshRuntimeArgument(arguments[i], argumentTemps[i])
                && type is TypeRef.TStr or TypeRef.TBytes or TypeRef.TBigInt or TypeRef.TList or TypeRef.TTuple or TypeRef.TNamedType
                && !CanArenaReset(type)
                && !ContainsUnresolvedLayoutType(type, [])
                && !IsResourceBearing(type))
            {
                fresh.Add(new FreshTraitMethodArgument(argumentTemps[i], type, _tempOwnershipFacts.GetValueOrDefault(argumentTemps[i])));
            }

            current = Prune(function.Ret);
        }

        return fresh;
    }

    private void ReleaseFreshArgumentsBehindTraitMethod(List<FreshTraitMethodArgument> arguments, int resultTemp, TypeRef resultType)
    {
        if (resultType is TypeRef.TFun or TypeRef.TNever)
        {
            return;
        }

        foreach (FreshTraitMethodArgument argument in arguments)
        {
            // One released since the call was emitted has another fact by now.
            if (!Equals(argument.Fact, _tempOwnershipFacts.GetValueOrDefault(argument.Temp)))
            {
                continue;
            }

            if (CanArenaReset(resultType))
            {
                EmitRuntimeManagedChildDrop(argument.Temp, argument.Type);
            }
            else
            {
                int ownedSlot = NewLocal();
                int predecessorSlot = SaveGeneralRcOwnedPredecessor(ownedSlot, parkedArgumentType: argument.Type);
                Emit(new IrInst.StoreLocal(ownedSlot, argument.Temp));
                GeneralRcOwnedSlot owned = RegisterGeneralRcOwnedSlot(ownedSlot, argument.Type);
                RegisterGeneralRcOwnedPredecessor(predecessorSlot, argument.Type, owned.Binders, ownedSlot);
                NoteParkedStageArgumentPredecessor(predecessorSlot, resultTemp);
            }

            if (argument.Fact is { } fact)
            {
                _tempOwnershipFacts[argument.Temp] = fact with { Ownership = LoweredTempOwnershipKind.Transferred };
            }
        }
    }
}
