namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A closure a call made, of a function type declined for counted data, handed to a function this
    // one is given (`let call f n = f(n)(mk(1))(mk(2))`): what `f` returns is the caller's to know, so
    // its result has an open type and may hold the closure. A closure of an admitted type waits in an
    // owned slot (KeepHandedOverCountedClosureCallResultInOwnedSlot); a declined one was left to
    // nobody. The slot is released only where this function's result cannot reach the call's, and is
    // handed to a caller that asks for the owners behind a result of a type it alone knows
    // (PushKeptOwnersBesideUnknownStages), as any other argument's is. Not in a loop, whose rounds
    // would store the slot again (GRC_NO_DECLINEDCLOSUREBEHINDOPENRESULT).
    private bool IsDeclinedClosureBehindOpenResult(int temp, TypeRef valueType, TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_DECLINEDCLOSUREBEHINDOPENRESULT") is null
            && _tcoCtx is null
            && _generalRcBackEdgeLoop is null
            && !_inCoroutineBody
            && ContainsUnresolvedLayoutType(Prune(resultType), [])
            && DeclinedClosedFunctionType(valueType) is not null
            && IsKnownCallCountedResult(temp);
}
