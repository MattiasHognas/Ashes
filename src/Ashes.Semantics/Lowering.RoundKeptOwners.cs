namespace Ashes.Semantics;

// The owners a call in a loop handed over with its arena result were pushed onto a list beside the
// loop and released at the loop's return, although the result is used up in the round that made it:
// nothing was left at exit, but memory grew with the loop
// (`go(i - 1)(acc + size(some(5)([])))`). A loop whose every parameter is a scalar, a value every
// back edge hands on unchanged, or a value the
// loop holds counted of a type with no function in it (a string, a list of strings), hands nothing
// of a round on to the next one but values that own themselves, since the back edge copies or
// retains every part of such a successor:
// no successor can borrow from the result the owners came with, so they belong to the round and
// are released at its back edge, as a call result's own slot is. At a return in the same round
// the slot is treated as before: released unless the function's result reaches the call's result,
// and handed on with a result that does. Any other loop keeps the list
// (GRC_NO_ROUNDKEPTOWNERS).
public sealed partial class Lowering
{
    private static bool RoundKeptOwnersEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ROUNDKEPTOWNERS") is null;

    private bool LoopHandsOnOnlySelfOwningValues()
    {
        if (!RoundKeptOwnersEnabled || !UnifiedKeptOwnersEnabled || _tcoCtx is not { } tco)
        {
            return false;
        }

        for (int index = 0; index < tco.ParamSlots.Count; index++)
        {
            if (!tco.ParamTypes.TryGetValue(index, out TypeRef? type))
            {
                return false;
            }

            // A parameter every back edge hands on as it is holds nothing of any round
            // (GRC_NO_ROUNDKEPTOWNERSINVARIANT).
            if (tco.ParamFacts.TryGetValue(tco.ParamSlots[index], out TcoParamStaticFacts? facts)
                && facts.LoopInvariant
                && Environment.GetEnvironmentVariable("GRC_NO_ROUNDKEPTOWNERSINVARIANT") is null)
            {
                continue;
            }

            TypeRef parameterType = ResolveTypeDeep(type);
            if (!(CanArenaReset(parameterType) || (tco.IsRuntimeManagedSlot(tco.ParamSlots[index]) && IsSelfOwningWhenCounted(parameterType))))
            {
                return false;
            }
        }

        return true;
    }

    // A type whose counted value holds references of its own to every part: no function, which
    // may stay an arena closure borrowing its captures, no non-regular type, and nothing unresolved.
    private bool IsSelfOwningWhenCounted(TypeRef type)
        => !HasFreeTypeVariables(type)
            && !ContainsUnresolvedLayoutType(type, [])
            && !ReachesNonRegularType(type)
            && !HoldsClosureInField(type, new HashSet<TypeSymbol>(ReferenceEqualityComparer.Instance));

    private void RegisterReceivedKeptOwners(int keptSlot, TypeRef keptType, KeptOwnerRequest request)
    {
        bool behindHolderTuple = request.CallTemp >= 0 && !ReachesNonRegularType(request.ResultType);
        if (LoopHandsOnOnlySelfOwningValues())
        {
            _ = RegisterGeneralRcOwnedSlot(keptSlot, keptType);
            _generalRcOwnedSlots[^1] = _generalRcOwnedSlots[^1] with { HandedOwnersOf = request.CallTemp, BehindHolderTuple = behindHolderTuple };
            return;
        }

        _generalRcOwnedSlots.Add(new GeneralRcOwnedSlot(
            keptSlot,
            keptType,
            Loop: null,
            Branches: [],
            HandedOwnersOf: request.CallTemp,
            BehindHolderTuple: behindHolderTuple));
    }
}
