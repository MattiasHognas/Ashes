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
        => IsClosureHolderResultType(resultType, throughFields: true);

    // With throughFields off, only a type whose own constructor has a function field: the answer
    // for a reader that must not take a type holding such a type one field further in for one.
    private bool IsClosureHolderResultType(TypeRef resultType, bool throughFields)
        => !_inCoroutineBody && IsClosureHolderType(resultType, throughFields);

    // The same of a cell a task body builds, which asks no call for one.
    private bool IsClosureHolderType(TypeRef resultType, bool throughFields)
        => ClosureHolderResultRuleEnabled
            && GeneralRcEnabled
            && WholeResultHandOverEnabled
            && TupleResultPartsEnabled
            && Prune(resultType) is TypeRef.TNamedType named
            && !ContainsUnresolvedLayoutType(named, [])
            && !IsGeneralRcValueType(named)
            && GetCallCopyOutKind(named, out _, out _) == CopyOutKind.None
            && named.Symbol.Constructors.Any(constructor =>
                Enumerable.Range(0, constructor.Arity).Any(index =>
                    Prune(InstantiateConstructorParameterType(constructor, index, named)) is TypeRef.TFun
                        || (throughFields && HoldsClosureHolderInField(InstantiateConstructorParameterType(constructor, index, named), [named.Symbol], 0))));

    // A type holding such a type through a field (`All(List(H), List(Str), List(R))` over `H =
    // Cell(List(Str)) | Fn(Int -> Int)`) is copied to the reference-counted heap and returned owned
    // the same way, and reached a caller through a forwarder (`through f i = f(i)`) as nobody's:
    // that caller did not ask, since the function field is one type further in
    // (GRC_NO_NESTEDCLOSUREHOLDERRESULT). A type is walked once.
    private bool HoldsClosureHolderInField(TypeRef fieldType, HashSet<TypeSymbol> walked, int depth)
        => depth < 4
            && Environment.GetEnvironmentVariable("GRC_NO_NESTEDCLOSUREHOLDERRESULT") is null
            && Prune(fieldType) switch
            {
                TypeRef.TList list => HoldsClosureHolderInField(list.Element, walked, depth + 1),
                TypeRef.TTuple tuple => tuple.Elements.Any(element => HoldsClosureHolderInField(element, walked, depth + 1)),
                TypeRef.TNamedType inner => walked.Add(inner.Symbol)
                    && inner.Symbol.Constructors.Any(constructor => Enumerable.Range(0, constructor.Arity).Any(index =>
                        Prune(InstantiateConstructorParameterType(constructor, index, inner)) is TypeRef.TFun
                            || HoldsClosureHolderInField(InstantiateConstructorParameterType(constructor, index, inner), walked, depth + 1))),
                _ => false,
            };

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
            && (!(RequestsClosureHolderResult(resultType) || AnswersForOwnedCell(resultType))
                || !(IsFreshRuntimeManagedCell(resultTemp, 0)
                    || IsOwnedClosureHolderResultCopy(resultTemp)
                    || IsRetainedCaptureResult(resultTemp)
                    || IsReturnedNormalizedCallResult(resultTemp)
                    || IsOwnedJoinOfCallResults(resultTemp))))
        {
            return;
        }

        AnswerWholeHolderResult(resultTemp, resultType);
    }

    private void AnswerWholeHolderResult(int resultTemp, TypeRef resultType)
    {
        string keepLabel = NewLabel("closure_holder_result_not_requested");
        EmitJumpUnlessTuplePartsRequested(keepLabel);
        EmitResultHandOverMask(WholeResultHandedOverBit);
        Emit(new IrInst.Label(keepLabel));
        if (!NoteAnsweredCellWithArenaCopy(resultTemp, resultType))
        {
            PushOwnedResultToUnknownCaller(resultTemp, resultType);
        }
    }

    // A loop answers for such a result as any other function does (`let recursive lp i n = if i == n
    // then Cell(churn(2)([])) else lp(i + 1)(n)`): called through a function that cannot name it
    // (`apply f n = f(0)(n)`), its counted cell reached a caller that was told nothing, and was
    // released by nobody. An exit join normalized where it joins (`if i == n then last else let w =
    // Cell(names) in lp(i + 1)(n)(w)`, whose exit retains the parameter the loop then releases)
    // holds a reference of its own on every path that reaches it, and is answered for as well
    // (GRC_NO_LOOPHOLDERRESULT).
    private void HandOverLoopHolderResult(string label, int resultTemp, TypeRef resultType, bool inLoop)
    {
        if (!inLoop || !LoopHolderResultEnabled)
        {
            return;
        }

        if ((RequestsClosureHolderResult(resultType) || AnswersForOwnedCell(resultType)) && IsRuntimeManagedResultTemp(resultTemp) && IsNormalizedJoinTemp(resultTemp))
        {
            AnswerWholeHolderResult(resultTemp, resultType);
        }
        else
        {
            HandOverFreshClosureHolderResult(label, resultTemp, resultType);
        }
    }

    private static bool LoopHolderResultEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_LOOPHOLDERRESULT") is null;

    // Where the loop's exit finds at run time that its result is a counted parameter it owns and gives
    // the parameter's reference away with it (`if i == n then last else ..`), it says so.
    private void AnswerTransferredHolderParameter(TcoContext tco, int parameterSlot)
    {
        if (!LoopHolderResultEnabled
            || _inCoroutineBody
            || tco.ParamSlots.IndexOf(parameterSlot) is not (>= 0 and int index)
            || !tco.ParamTypes.TryGetValue(index, out TypeRef? type)
            || !(RequestsClosureHolderResult(type) || AnswersForOwnedCell(type) || AnswersForTransferredClosure(type)))
        {
            return;
        }

        string keepLabel = NewLabel("transferred_holder_not_requested");
        EmitJumpUnlessTuplePartsRequested(keepLabel);
        EmitResultHandOverMask(WholeResultHandedOverBit);
        Emit(new IrInst.Label(keepLabel));
    }

    // The same for a counted closure parameter (`if i == 1 then st else cl(st(Unit))` with the closures'
    // type declined: the join is an arena value to its reader, who took the parameter's reference for
    // no one's, GRC_NO_TRANSFERREDCLOSUREANSWER).
    private bool AnswersForTransferredClosure(TypeRef type)
        => Environment.GetEnvironmentVariable("GRC_NO_TRANSFERREDCLOSUREANSWER") is null
            && Prune(type) is TypeRef.TFun;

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
