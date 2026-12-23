namespace Ashes.Semantics;

// A consumed tuple argument gives up its cell alone when the call's result may hold its parts. A
// call that goes on applying what it got (`first(pair(i))(Unit)`, the pair's closure called at
// once) has a result of another type altogether, a string here: no element of the tuple can be in
// it, so the parts were preserved for nobody, the pair's closure with its environment on every
// call. A tuple none of whose heap parts the result's type can contain is released with its
// parts, as a constructor's fields out of the result's reach are
// (GRC_NO_CONSUMEDTUPLEOUTOFREACH).
public sealed partial class Lowering
{
    private bool ResultHoldsNoPartOfTuple(TypeRef.TTuple tuple, TypeRef? resultType)
        => resultType is not null
            && Environment.GetEnvironmentVariable("GRC_NO_CONSUMEDTUPLEOUTOFREACH") is null
            && !ContainsUnresolvedLayoutType(Prune(resultType), [])
            && HeapPartTypes(tuple) is { } parts
            && parts.TrueForAll(part => !ResultMayContainPart(resultType, part));
}
