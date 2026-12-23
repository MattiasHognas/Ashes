namespace Ashes.Semantics;

// A function returning a tuple of scalars and strings that reads a string it owns through a call
// (`twice x = run(run(x))`, `run x = (1, x)`, x its own reference to the argument) returned an arena
// tuple nothing could release the string behind. A caller that names the function and asks for the
// whole result gets the tuple on the counted heap instead, each string with a reference of its own
// and none copied; the function's owned values are released behind it, and the caller keeps the
// tuple in an owned slot. A string that is not counted has no reference to take, so with one the
// arena tuple is returned as before, as it is to a caller that does not ask
// (GRC_NO_STRINGTUPLEHANDOVER).
public sealed partial class Lowering
{
    private static bool StringTupleHandOverEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_STRINGTUPLEHANDOVER") is null;

    // The functions whose return may hand such a tuple over.
    private readonly HashSet<string> _stringTupleHandOverLabels = new(StringComparer.Ordinal);

    private bool TakesStringTupleResult(TypeRef resultType)
        => StringTupleHandOverEnabled
            && GeneralRcEnabled
            && WholeResultHandOverEnabled
            && TupleResultPartsEnabled
            && !_inCoroutineBody
            && Prune(resultType) is TypeRef.TTuple tuple
            && IsStringTuple(tuple, 0)
            && HoldsStringLeaf(tuple);

    private bool IsStringTuple(TypeRef.TTuple tuple, int depth)
        => depth < MaxReturnedAggregateDepth
            && tuple.Elements.Count > 0
            && tuple.Elements.All(element => Prune(element) switch
            {
                TypeRef.TStr or TypeRef.TInt or TypeRef.TUInt or TypeRef.TFloat or TypeRef.TBool or TypeRef.TRune => true,
                TypeRef.TTuple nested => IsStringTuple(nested, depth + 1),
                _ => false,
            });

    private bool HoldsStringLeaf(TypeRef type)
        => Prune(type) is TypeRef.TStr || (Prune(type) is TypeRef.TTuple tuple && tuple.Elements.Any(HoldsStringLeaf));

#pragma warning disable MA0005, CA1825 // A distinct instance: the request is recognised by this array.
    private static readonly int[] WholeStringTupleParts = new int[0];
#pragma warning restore MA0005, CA1825

    // The request a call made with one of these arrays, taken off the pending requests. A call of the
    // same result type that asked for the tuple's parts instead (`f(n)` over a constrained
    // `f x = (x + x, tag)`) is answered with the parts, and its request stays for the path releasing
    // them.
    private TupleResultPartsRequest? TakeRequestMadeWith(int resultTemp, int[] parts)
    {
        for (int index = _inst.Count - 1; index >= 0 && index >= _inst.Count - 64; index--)
        {
            if (_inst[index] is IrInst.CallClosure call && call.Target == resultTemp)
            {
                return _tupleResultPartsRequests.TryGetValue(call, out TupleResultPartsRequest? request)
                    && ReferenceEquals(request.Parts, parts)
                    && _tupleResultPartsRequests.Remove(call)
                    ? request
                    : null;
            }
        }

        return null;
    }

    private bool HandsStringTupleOver(string label, TypeRef resultType)
        => _stringTupleHandOverLabels.Contains(label) && TakesStringTupleResult(resultType);

    // The string parameter an entry normalization took a reference to, kept as an owned slot of a
    // function whose return may hand its result over.
    private bool OwnsStringParameterBehindTuple(TypeRef parameterType, TypeRef resultType)
        => Prune(parameterType) is TypeRef.TStr && TakesStringTupleResult(resultType);

    // The function bodies whose string parameter waits for that return.
    private readonly HashSet<List<IrInst>> _stringTupleParameterBodies = new(ReferenceEqualityComparer.Instance);

    private void KeepStringParameterBehindTuple(int argumentSlot, TypeRef parameterType)
    {
        RegisterGeneralRcOwnedSlot(argumentSlot, Prune(parameterType));
        _stringTupleParameterBodies.Add(_inst);
    }

    // Such a body's tuple stays as it was built until the return: normalized onto the counted heap
    // for every caller, it was copied, strings and all, for each one taking an arena value.
    private bool LeavesStringTupleToItsReturn(TypeRef resultType)
        => _stringTupleParameterBodies.Remove(_inst) && TakesStringTupleResult(resultType);

    // The functions of one string parameter whose result holds it as an arena copy only
    // (`run x = (1, x)`): a call's result reaches nothing of the argument.
    private readonly HashSet<string> _clonedStringParameterLabels = new(StringComparer.Ordinal);

    private void NoteClonedStringParameterCall(Ashes.Frontend.Expr rootExpr, int argumentIndex)
    {
        if (StringTupleHandOverEnabled
            && argumentIndex == 0
            && _inst[^1] is IrInst.CallClosure call
            && TryResolveKnownFunctionLabel(rootExpr, out string label)
            && _clonedStringParameterLabels.Contains(label))
        {
            _resultIndependentArgumentCalls.Add(call);
        }
    }

    // Per tuple literal, how many of its elements were stored as arena copies of the string
    // parameter, and the function body it was lowered into: a literal is lowered once more for each
    // specialization of its function, which may store the parameter itself.
    private readonly Dictionary<Ashes.Frontend.Expr.TupleLit, (List<IrInst> Body, int Clones)> _parameterClonesByTuple = new(ReferenceEqualityComparer.Instance);

    private void NoteParameterClonedIntoTuple(Ashes.Frontend.Expr.TupleLit tuple)
    {
        int earlier = _parameterClonesByTuple.TryGetValue(tuple, out (List<IrInst> Body, int Clones) noted) && ReferenceEquals(noted.Body, _inst)
            ? noted.Clones
            : 0;
        _parameterClonesByTuple[tuple] = (_inst, earlier + 1);
    }

    // Whether the parameter reaches the result of a branching body only as such copies: every arm
    // either does not mention it or is a tuple literal each of whose reads of it was copied, and
    // nothing decided or bound on the way mentions it.
    private bool EveryArmClonesParameter(Ashes.Frontend.Expr body, string name)
        => !ExprMentionsName(body, name, 0) || body switch
        {
            Ashes.Frontend.Expr.TupleLit tuple => tuple.Elements.All(element => IsVariableNamed(element, name) || !ExprMentionsName(element, name, 0))
                && _parameterClonesByTuple.TryGetValue(tuple, out (List<IrInst> Body, int Clones) noted)
                && ReferenceEquals(noted.Body, _inst)
                && noted.Clones == tuple.Elements.Count(element => IsVariableNamed(element, name)),
            Ashes.Frontend.Expr.Let let => !string.Equals(let.Name, name, StringComparison.Ordinal)
                && !ExprMentionsName(let.Value, name, 0)
                && EveryArmClonesParameter(let.Body, name),
            Ashes.Frontend.Expr.If branch => !ExprMentionsName(branch.Cond, name, 0)
                && EveryArmClonesParameter(branch.Then, name)
                && EveryArmClonesParameter(branch.Else, name),
            Ashes.Frontend.Expr.Match match => !ExprMentionsName(match.Value, name, 0)
                && match.Cases.All(matchCase => !PatternBinds(matchCase.Pattern, name)
                    && (matchCase.Guard is null || !ExprMentionsName(matchCase.Guard, name, 0))
                    && EveryArmClonesParameter(matchCase.Body, name)),
            _ => false,
        };

    // At the return: the temp to return, the counted tuple on the path that hands it over.
    private int HandOverStringTuple(string label, int resultTemp, TypeRef resultType, List<GeneralRcOwnedSlot> kept, bool inLoop)
    {
        List<GeneralRcOwnedSlot> values = [.. kept.Where(IsPlainOwnedValueSlot)];
        if (inLoop
            || values.Count == 0
            || values.Count != kept.Count
            || !TakesStringTupleResult(resultType)
            || IsRuntimeManagedResultTemp(resultTemp))
        {
            return resultTemp;
        }

        _stringTupleHandOverLabels.Add(label);
        TypeRef.TTuple tuple = (TypeRef.TTuple)Prune(resultType);
        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, resultTemp));
        string keptLabel = NewLabel("string_tuple_not_handed_over");
        EmitJumpUnlessTuplePartsRequested(keptLabel);
        EmitJumpUnlessStringsCounted(resultTemp, tuple, keptLabel);
        Emit(new IrInst.StoreLocal(resultSlot, EmitCountedStringTuple(resultTemp, tuple)));
        EmitGeneralRcOwnedSlotDrops(values);
        EmitResultHandOverMask(WholeResultHandedOverBit);
        Emit(new IrInst.Label(keptLabel));
        int returnedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(returnedTemp, resultSlot));
        return returnedTemp;
    }

    // Reads every string of the tuple, whichever heap its cells are on.
    private void EmitJumpUnlessStringsCounted(int tupleTemp, TypeRef.TTuple tuple, string label)
    {
        for (int index = 0; index < tuple.Elements.Count; index++)
        {
            TypeRef element = Prune(tuple.Elements[index]);
            if (element is not (TypeRef.TStr or TypeRef.TTuple))
            {
                continue;
            }

            int elementTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(elementTemp, tupleTemp, index * 8));
            if (element is TypeRef.TTuple nested)
            {
                EmitJumpUnlessStringsCounted(elementTemp, nested, label);
                continue;
            }

            int countedTemp = NewTemp();
            Emit(new IrInst.IsReferenceCounted(countedTemp, elementTemp));
            Emit(new IrInst.JumpIfFalse(countedTemp, label));
        }
    }

    private int EmitCountedStringTuple(int tupleTemp, TypeRef.TTuple tuple)
    {
        int[] elementTemps = new int[tuple.Elements.Count];
        for (int index = 0; index < elementTemps.Length; index++)
        {
            int elementTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(elementTemp, tupleTemp, index * 8));
            switch (Prune(tuple.Elements[index]))
            {
                case TypeRef.TTuple nested:
                    elementTemp = EmitCountedStringTuple(elementTemp, nested);
                    break;
                case TypeRef.TStr:
                    int ownedTemp = NewTemp();
                    Emit(new IrInst.RcDup(ownedTemp, elementTemp, RuntimeManaged: true));
                    elementTemp = ownedTemp;
                    break;
            }

            elementTemps[index] = elementTemp;
        }

        int cellTemp = NewTemp();
        Emit(new IrInst.Alloc(cellTemp, elementTemps.Length * 8, RuntimeManaged: true));
        for (int index = 0; index < elementTemps.Length; index++)
        {
            Emit(new IrInst.StoreMemOffset(cellTemp, index * 8, elementTemps[index]));
        }

        return cellTemp;
    }
}
