namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A thunk result that is or holds a closure (`Action(given (x) -> x + sumLen(names))`, a closure over a
    // counted list) is no contract value type, so a sequential `both` called the thunk with an arena
    // request it cannot meet and stored the counted result it got back into the arena pair, which
    // releases nothing: the result, its closure and every capture stayed live. Such a `both` is
    // lowered as the tuple literal of the two applications too, whose elements own their results as
    // a hand-written pair's do (GRC_NO_SEQUENTIALBOTHCLOSURERESULT).
    private static bool SequentialBothClosureResultEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_SEQUENTIALBOTHCLOSURERESULT") is null;

    private bool ThunkClosureResultEscapesArenaPair(TypeRef resultType)
    {
        TypeRef pruned = Prune(resultType);
        return SequentialBothClosureResultEnabled
            && GeneralRcEnabled
            && pruned is TypeRef.TNamedType or TypeRef.TTuple or TypeRef.TFun
            && !CanArenaReset(pruned)
            && !ContainsUnresolvedLayoutType(pruned, [])
            && !HasFreeTypeVariables(pruned)
            && !IsResourceBearing(pruned)
            && !ResultCopyHoldsNoClosure(pruned, new HashSet<string>(StringComparer.Ordinal))
            && !ParallelThunkRequestsArenaResult(pruned);
    }

    // A thunk whose result is a list of closures a call copies out onto the reference-counted heap
    // (`given (_u) -> mapG(f)(half)`, f returning a closure) returns that copy, its own reference,
    // and hands it over only to a caller that asks. The arena pair asked nothing and releases
    // nothing, so each level of a divide-and-conquer map left both halves live. Such a `both` is
    // lowered as the tuple literal of the two applications as well: each application asks, and the
    // pair owns what it is handed (GRC_NO_SEQUENTIALBOTHCLOSURELIST).
    private static bool SequentialBothClosureListEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_SEQUENTIALBOTHCLOSURELIST") is null;

    private bool ThunkClosureListResultEscapesArenaPair(TypeRef resultType)
        => SequentialBothClosureListEnabled
            && SequentialBothClosureResultEnabled
            && IsClosureListCellHandOverType(resultType)
            && !ParallelThunkRequestsArenaResult(resultType);
}

public sealed partial class Lowering
{
    // The thunk bound for the tuple literal keeps the code label of the closure it was lowered to, so
    // the application is a call of a known function whose result the tuple owns.
    private void BindBothThunkToFreshLocal(string name, int temp, TypeRef type)
    {
        int slot = NewLocal();
        Emit(new IrInst.StoreLocal(slot, temp));
        if (SequentialBothClosureResultEnabled && DefinitionOf(temp) is IrInst.MakeClosure { FuncLabel: var label })
        {
            _knownFunctionLabelsBySlot[slot] = label;
        }

        _scopes.Push(_scopes.Peek().SetItem(name, new Binding.Local(slot, type)));
    }
}
