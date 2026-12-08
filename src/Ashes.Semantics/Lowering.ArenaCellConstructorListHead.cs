namespace Ashes.Semantics;

/// <summary>
/// A newly produced counted list of a constructor type the contract does not admit (a producer's
/// `List(Op)` result for `Read(Int, Int) | Skip`) pushed onto an arena accumulator of such lists
/// (`gather(n - 1)(mkOps(n) :: acc)`): the arena cell was the list's only holder and never released
/// it, so every counted cell and constructor of it stayed behind. The cell stores an arena deep copy
/// and the original is released right away, as a fresh list of strings is.
/// </summary>
public sealed partial class Lowering
{
    private bool IsFreshConstructorListHead(TypeRef.TList list)
        => Environment.GetEnvironmentVariable("GRC_NO_ARENACELLFRESHCTORLISTHEAD") is null
            && Prune(list.Element) is TypeRef.TNamedType named
            && !BuiltinRegistry.IsResourceTypeName(named.Symbol.Name)
            && !IsGeneralRcValueType(named)
            && !ContainsUnresolvedLayoutType(named, [])
            && IsDeepCopyOutSafeType(list);

    // A let scope's result reload whose join holds a reference of its own (`match xs with | _ :: rest
    // -> rest | [] -> []` retains `rest`): no binding owns it, so the cell holding it is its owner.
    private bool HoldsOwnedJoinReference(int temp)
        => IsRuntimeManagedResultTemp(temp)
            && (IsOwnedScopeJoinTemp(temp) || IsNormalizedJoinTemp(temp));
}
