namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool FunctionKeptTuplePartsRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_FUNCTIONKEPTTUPLEPARTS") is null;

    // A call inside a function that may keep the parts of its tuple result as the entry code does,
    // decided at the function's return: the call's result, its request (withdrawn until then), the
    // tuple's type and the owned slots the parts are kept in.
    private sealed record FunctionKeptTupleParts(int CallTemp, TupleResultPartsRequest Request, TypeRef.TTuple Tuple, List<GeneralRcOwnedSlot> Slots);

    private readonly Dictionary<List<IrInst>, List<FunctionKeptTupleParts>> _functionKeptTuplePartsByBody =
        new(ReferenceEqualityComparer.Instance);

    private bool KeepsTuplePartsInThisBody()
        => _lambdaDepth == 0 || FunctionKeptTuplePartsRuleEnabled;

    // Inside a function the request is withdrawn where the call is lowered, as any request of a
    // result that is not copied out is: the function's result type is not known yet, and a result
    // that is the call's own forwards the caller's request in its place.
    private void WithdrawUntilTheReturn(int callTemp, TupleResultPartsRequest request)
    {
        if (_lambdaDepth == 0)
        {
            return;
        }

        WithdrawTakenTupleResultPartsRequest(request);
        if (_inst.FindLast(instruction => instruction is IrInst.CallClosure candidate && candidate.Target == callTemp) is IrInst.CallClosure call)
        {
            _withdrawnTupleResultPartsRequests[call] = request;
        }
    }

    private void NoteFunctionKeptTupleParts(int callTemp, TypeRef resultType, TupleResultPartsRequest? request, List<GeneralRcOwnedSlot> slots)
    {
        if (request is null || _lambdaDepth == 0 || Prune(resultType) is not TypeRef.TTuple tuple)
        {
            return;
        }

        if (!_functionKeptTuplePartsByBody.TryGetValue(_inst, out List<FunctionKeptTupleParts>? kept))
        {
            kept = [];
            _functionKeptTuplePartsByBody[_inst] = kept;
        }

        kept.Add(new FunctionKeptTupleParts(callTemp, request, tuple, slots));
    }

    // At the function's return: a result whose type can hold no heap part of the parts asked for is
    // not the call's result and names none of its parts, so the request stands after all and the
    // parts the callee hands over stay in the function's owned slots, released with them; so do they
    // when the result is of the contract's types, which the return makes self-owning. Any other
    // result may be the call's own or name a part: the request stays withdrawn, the slots (never
    // stored, the callee's mask staying clear) are forgotten, and a result returned as it is
    // forwards the caller's request.
    private TypeRef SettleFunctionKeptTupleParts(TypeRef resultType)
    {
        if (!_functionKeptTuplePartsByBody.Remove(_inst, out List<FunctionKeptTupleParts>? kept))
        {
            return resultType;
        }

        foreach (FunctionKeptTupleParts entry in kept)
        {
            int constantIndex = _inst.FindIndex(instruction => instruction is IrInst.LoadConstInt constant && constant.Target == entry.Request.ConstantTemp);
            IrInst.CallClosure? call = _inst.FindLast(instruction => instruction is IrInst.CallClosure candidate && candidate.Target == entry.CallTemp) as IrInst.CallClosure;
            if (constantIndex < 0
                || call is null
                || !_withdrawnTupleResultPartsRequests.ContainsKey(call)
                || !(ResultHoldsNoPartOf(resultType, entry) || ContractResultOwnsItsParts(resultType)))
            {
                foreach (GeneralRcOwnedSlot slot in entry.Slots)
                {
                    _generalRcOwnedSlots.Remove(slot);
                }

                continue;
            }

            _withdrawnTupleResultPartsRequests.Remove(call);
            _inst[constantIndex] = ((IrInst.LoadConstInt)_inst[constantIndex]) with { Value = TupleResultPartsRequestBit };
        }

        return resultType;
    }

    // A result of the contract's types is made to hold references of its own at the return (kept
    // when it is a fresh counted value, copied otherwise) before the function's owned slots are
    // released behind it, so the parts the callee handed over into those slots may be named by the
    // result as well: the copy retains them, and the slots release the call's references after it
    // (GRC_NO_CONTRACTRESULTKEPTTUPLEPARTS).
    private bool ContractResultOwnsItsParts(TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_CONTRACTRESULTKEPTTUPLEPARTS") is null
            && GeneralRcEnabled
            && (IsGeneralRcValueType(resultType) || StringResultOwnsItsParts(resultType));

    // A string result is likewise copied or retained at the return (GRC_NO_STRINGRESULTKEPTTUPLEPARTS).
    private bool StringResultOwnsItsParts(TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_STRINGRESULTKEPTTUPLEPARTS") is null
            && Prune(resultType) is TypeRef.TStr;

    private bool ResultHoldsNoPartOf(TypeRef resultType, FunctionKeptTupleParts entry)
    {
        foreach (int part in entry.Request.Parts)
        {
            if (HeapPartTypes(entry.Tuple.Elements[part]) is not { } partTypes
                || partTypes.Exists(partType => CallResultMayContainArgumentType(resultType, partType, new HashSet<string>(StringComparer.Ordinal))))
            {
                return false;
            }
        }

        return true;
    }
}
