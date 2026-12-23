namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool ClosureHolderResultRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_CLOSUREHOLDERRESULT") is null;

    // A result of a named type outside the contract's types with a function field (`Action(Int ->
    // Int)`), kept as the call returned it: a function that built its cell on the reference-counted
    // heap returns it owned, and a caller reaching it only through a function that returns its own
    // callee's result as it is (`app f = f(0)`) took it as an arena value and never released it.
    // Such a caller asks the forwarder for the whole result; the function that made the cell says
    // in the caller's mask that it handed it over, and the caller keeps it in an owned slot.
    private bool RequestsClosureHolderResult(TypeRef resultType)
        => ClosureHolderResultRuleEnabled
            && GeneralRcEnabled
            && WholeResultHandOverEnabled
            && TupleResultPartsEnabled
            && !_inCoroutineBody
            && Prune(resultType) is TypeRef.TNamedType named
            && !ContainsUnresolvedLayoutType(named, [])
            && !IsGeneralRcValueType(named)
            && GetCallCopyOutKind(named, out _, out _) == CopyOutKind.None
            && named.Symbol.Constructors.Any(constructor =>
                Enumerable.Range(0, constructor.Arity).Any(index =>
                    Prune(InstantiateConstructorParameterType(constructor, index, named)) is TypeRef.TFun));

    private static bool ClosureHolderRequestForwardEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_CLOSUREHOLDERREQUESTFORWARD") is null;

    // A function returning a call's result of such a type as it is (`given (v) -> mk(v)`) answers
    // its caller's request through that call: the request and mask address are forwarded to it, so
    // the function that made the cell writes the hand-over into the asking caller's mask.
    private bool ForwardsClosureHolderRequest(TypeRef resultType)
        => ClosureHolderRequestForwardEnabled && RequestsClosureHolderResult(resultType);

    // At the return of a function whose result is a cell of such a type it allocated itself on the
    // reference-counted heap: asked for the whole result, it writes the hand-over into the caller's
    // mask. The cell is returned as it was either way.
    private void HandOverFreshClosureHolderResult(string label, int resultTemp, TypeRef resultType)
    {
        if (!IsFreshClosureTupleResult(label, resultTemp, resultType)
            && (!RequestsClosureHolderResult(resultType)
                || !(IsFreshRuntimeManagedCell(resultTemp, 0)
                    || IsOwnedClosureHolderResultCopy(resultTemp)
                    || IsRetainedCaptureResult(resultTemp)
                    || IsReturnedNormalizedCallResult(resultTemp)
                    || IsOwnedJoinOfCallResults(resultTemp))))
        {
            return;
        }

        string keepLabel = NewLabel("closure_holder_result_not_requested");
        EmitJumpUnlessTuplePartsRequested(keepLabel);
        EmitResultHandOverMask(WholeResultHandedOverBit);
        Emit(new IrInst.Label(keepLabel));
        PushOwnedResultToUnknownCaller(resultTemp, resultType);
    }

    // A constructor cell allocated on the reference-counted heap by this function: allocated here,
    // or stored once into the slot it is loaded from, or a join every arm of which stores such a
    // cell (a match's no-match path stores a zero).
    private bool IsFreshRuntimeManagedCell(int temp, int depth)
    {
        IrInst? definition = DefinitionOf(temp);
        if (definition is IrInst.AllocAdt { RuntimeManaged: true } or IrInst.Alloc { RuntimeManaged: true })
        {
            return true;
        }

        if (definition is not IrInst.LoadLocal { Slot: int slot } || depth > 4 || IsLoopParameterRead(slot))
        {
            return false;
        }

        List<IrInst.StoreLocal> stores = [.. _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == slot)];
        if (stores.Count == 1)
        {
            return IsFreshRuntimeManagedCell(stores[0].Source, depth + 1);
        }

        return ClosureHolderJoinedCellsEnabled
            && stores.Count > 1
            && stores.All(store => IsNoMatchPlaceholder(store.Source) || IsFreshRuntimeManagedCell(store.Source, depth + 1))
            && stores.Any(store => !IsNoMatchPlaceholder(store.Source));
    }

    private static bool ClosureHolderOwnedCopyEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_CLOSUREHOLDEROWNEDCOPY") is null;

    // The function's result made its own on the reference-counted heap at the return (an arena
    // result copied so it holds references of its own): the caller owns it like a fresh cell.
    private bool IsOwnedClosureHolderResultCopy(int temp)
        => ClosureHolderOwnedCopyEnabled
            && temp >= 0
            && temp == _generalRcIndependentResultTemp
            && IsRuntimeManagedResultTemp(temp);

    private static bool RetainedCaptureResultEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_RETAINEDCAPTURERESULT") is null;

    // A closure returning a value it captured (`given (v) -> r`) retains it for its caller: the
    // returned reference is the caller's own, and an asking caller keeps it in an owned slot
    // instead of leaving it behind a forwarder that returns it as it is (`app f = f(0)`).
    private bool IsRetainedCaptureResult(int temp)
        => RetainedCaptureResultEnabled
            && _lambdaDepth > 0
            && DefinitionOf(temp) is IrInst.RcDup { RuntimeManaged: true, SourceTemp: int source }
            && IsCaptureRead(source);

    private bool IsCaptureRead(int temp)
        => DefinitionOf(temp) switch
        {
            IrInst.LoadEnv => true,
            IrInst.Borrow borrow => DefinitionOf(borrow.SourceTemp) is IrInst.LoadEnv,
            _ => false,
        };

    private static bool ClosureHolderJoinedCellsEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_CLOSUREHOLDERJOINEDCELLS") is null;

    // The zero a match stores into its join slot on the path where no arm matched.
    private bool IsNoMatchPlaceholder(int temp)
        => DefinitionOf(temp) is IrInst.LoadConstInt { Value: 0 };
}
