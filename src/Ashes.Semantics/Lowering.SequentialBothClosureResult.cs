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

    // A thunk whose result type is not known where `both` is lowered (`viaParam t = both(t)(t)`,
    // the pair read only afterwards) was called with no request at all, and whatever it returned
    // as a reference of its own went into the arena pair. Such a `both` runs sequentially in any
    // case, so it is the tuple literal of the two applications, each of which asks its callee as
    // a hand-written application does once the type is known (GRC_NO_SEQUENTIALBOTHUNRESOLVED).
    private static bool SequentialBothUnresolvedEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_SEQUENTIALBOTHUNRESOLVED") is null;

    private bool ThunkUnresolvedResultEscapesArenaPair(TypeRef resultType)
        => SequentialBothUnresolvedEnabled
            && SequentialBothClosureResultEnabled
            && GeneralRcEnabled
            && Prune(resultType) is TypeRef.TVar;

    // A list of lists of texts (`map(n -> [text, ..])(xs)`), or a tuple holding one, has no arena
    // copy, so its thunk is called without a request, and it is no general value type either: each
    // half of a divide-and-conquer map came back as a counted list, went into the arena pair and
    // was released by nobody. Such a `both` is lowered as the tuple literal of the two applications
    // as well, which owns both results (GRC_NO_SEQUENTIALBOTHUNCOPIABLERESULT).
    private bool ThunkUncopiableResultEscapesArenaPair(TypeRef resultType)
    {
        TypeRef pruned = Prune(resultType);
        return Environment.GetEnvironmentVariable("GRC_NO_SEQUENTIALBOTHUNCOPIABLERESULT") is null
            && GeneralRcEnabled
            && pruned is TypeRef.TList or TypeRef.TTuple
            && !CanArenaReset(pruned)
            && !ContainsUnresolvedLayoutType(pruned, [])
            && !HasFreeTypeVariables(pruned)
            && !IsResourceBearing(pruned)
            && !ParallelThunkRequestsArenaResult(pruned);
    }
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
