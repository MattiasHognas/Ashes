using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A fresh counted value stored into a cell of a type with a function field that a self call conses
/// onto its arena accumulator (<c>loop(Jobs(churn(3)([])) :: acc)</c>). The type is no contract
/// type, so the cell is an arena cell and releases nothing; an owned slot would hold one
/// iteration's value while the accumulator keeps them all, so every iteration's value was left
/// behind. The cell takes an arena deep copy of the field and the value is released right away, as
/// a fresh head consed onto such an accumulator is (<c>GRC_NO_ACCUMULATEDCELLFRESHFIELD</c>).
/// Only a value that alone owns its cells is copied: they were built for it, so the copy costs no
/// more than building them did.
/// </summary>
public sealed partial class Lowering
{
    private static bool AccumulatedCellFreshFieldEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_ACCUMULATEDCELLFRESHFIELD") is null;

    // The let whose value is being lowered, when every self call after it puts the value into an
    // arena accumulator.
    private sealed record AccumulatedLet(Expr Value, TcoContext Loop, List<List<Expr>> SelfCalls)
    {
        // The counted lets its cell took copies of (Lowering.AccumulatedCellLetOwner.cs).
        public List<OwnershipInfo> CopiedOwners { get; } = [];
    }

    private AccumulatedLet? _accumulatedLet;

    private static bool AccumulatedLetCallFieldEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_ACCUMULATEDLETCALLFIELD") is null;

    // The constructor is the let's value, or stands somewhere in it, as the argument of a call whose
    // result the let binds, say (`let w = keep(Jobs(churn(2)([]))) in loop(w :: acc)`,
    // GRC_NO_ACCUMULATEDLETCALLFIELD).
    private bool BuildsAccumulatedLetValue(IReadOnlyList<Expr> arguments)
        => _accumulatedLet is { } let
            && ReferenceEquals(let.Loop, _tcoCtx)
            && (AccumulatedLetCallFieldEnabled || IsConstructionOf(let.Value, arguments));

    private void CopyFreshFieldsOfAccumulatedArenaCell(IReadOnlyList<Expr> arguments, List<int> argumentTemps, IReadOnlyList<TypeRef> argumentTypes, TypeRef resultType, bool counted)
    {
        if (!AccumulatedCellFreshFieldEnabled
            || counted
            || !RequestsClosureHolderResult(resultType)
            || !(BuildsAccumulatedArenaSuccessor() || BuildsAccumulatedLetValue(arguments)))
        {
            return;
        }

        bool insideCall = _loweringCallArgumentInsideSuccessor || _accumulatedLet is not null;
        for (int index = 0; index < arguments.Count; index++)
        {
            TypeRef fieldType = Prune(argumentTypes[index]);
            if (CanArenaReset(fieldType)
                || ContainsUnresolvedLayoutType(fieldType, [])
                || !IsWrappedOwnFieldType(fieldType) && !IsGeneralRcValueType(fieldType)
                || MayHoldHiddenReference(fieldType, new HashSet<string>(StringComparer.Ordinal))
                || !EmitDeepCopyIsComplete(fieldType)
                || (insideCall && !SuccessorCallResultMayHoldPartOf(fieldType)))
            {
                continue;
            }

            if (IsFreshOwnedConstructorArgument(arguments[index], argumentTemps[index]) && IsNewlyProducedRcTemp(argumentTemps[index]))
            {
                argumentTemps[index] = EmitArenaCopyReleasingFreshValue(argumentTemps[index], fieldType);
            }
            else if (IsAccumulatedLetOwnerRead(arguments, index, argumentTemps[index]))
            {
                argumentTemps[index] = EmitArenaCopyOfLetOwner(arguments[index], argumentTemps[index], fieldType);
            }
            else if (IsHandedOnLetOwnerReference(arguments[index], argumentTemps[index]))
            {
                KeepOwnerBehindArenaValue(argumentTemps[index], fieldType, argumentTemps[index]);
                _ = _parkedSuccessorLists.Add((_inst, _generalRcOwnedSlots[^1].Slot));
                NoteFunctionTemp(_accumulatedFieldOwners, argumentTemps[index]);
            }
        }
    }

    // The references such a list holds: a cell that both replaces its parameter and is written beside
    // it (`loop(more)(match view with | Cell(x :: _) -> Cell(more) | _ -> view)`) has them owned here,
    // and gets no owned slot for the same reference (GRC_NO_ACCUMULATEDFIELDOWNEDONCE).
    private readonly Dictionary<object, HashSet<int>> _accumulatedFieldOwners = NewFunctionTempNotes();

    private bool IsAccumulatedFieldOwner(int temp)
        => Environment.GetEnvironmentVariable("GRC_NO_ACCUMULATEDFIELDOWNEDONCE") is null
            && IsNotedFunctionTemp(_accumulatedFieldOwners, temp);

    // A counted let of this iteration that the loop hands on as well (`let more = grow(prev)(i) in
    // loop(more)(Cell(more) :: acc)`) is not copied for the cell, and the reference the cell took
    // was left to nobody. It goes onto the list beside the loop, as a shared fresh value does
    // (GRC_NO_HANDEDONLETOWNERKEPT).
    private bool IsHandedOnLetOwnerReference(Expr argument, int temp)
        => Environment.GetEnvironmentVariable("GRC_NO_HANDEDONLETOWNERKEPT") is null
            && UnifiedKeptOwnersEnabled
            && AccumulatedCellLetOwnerEnabled
            && argument is Expr.Var variable
            && _tcoCtx is { TmcShapePresent: false } tco
            && TakesReferenceForCell(temp)
            && LookupOwnedValue(variable.Name) is
            { RuntimeManaged: true, IsDropped: false, PerceusPatternOwner: false, IsResource: false, IsResourceBearing: false } owner
            && owner.FrameDepth == _lambdaDepth
            && !tco.ParamSlots.Contains(owner.Slot)
            && IsHandedOnBySelfCall(variable.Name);

    // The let is an argument of the self call the cell is built for. A constructor merely standing
    // inside a self call's argument (`loop(i - 1)(acc + length(show(Jobs(names))))`) holds a let
    // its own scope releases, and the kept list released it a second time
    // (GRC_NO_HANDEDONLETISSELFCALLARGUMENT).
    private bool IsHandedOnBySelfCall(string name)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_HANDEDONLETISSELFCALLARGUMENT") is not null)
        {
            return true;
        }

        List<List<Expr>> selfCalls = _accumulatedLet is { } let ? let.SelfCalls
            : _loweringSelfCallArguments is { } selfCallArguments ? [selfCallArguments]
            : [];
        return selfCalls.Count > 0
            && selfCalls.TrueForAll(call => call.Exists(argument => argument is Expr.Var handed && string.Equals(handed.Name, name, StringComparison.Ordinal)));
    }

    // The value itself when it is not the sole owner of its cells (Lowering.SoleOwnerCopy.cs).
    private int EmitArenaCopyReleasingFreshValue(int valueTemp, TypeRef type)
    {
        int storedSlot = NewLocal();
        Emit(new IrInst.StoreLocal(storedSlot, valueTemp));
        string keptLabel = NewLabel("accumulated_cell_field_kept");
        string sharedLabel = UnifiedKeptOwnersEnabled ? NewLabel("accumulated_cell_field_shared") : keptLabel;
        EmitSkipUnlessReferenceCounted(valueTemp, keptLabel);
        EmitSkipUnlessSoleOwner(valueTemp, type, sharedLabel);
        Emit(new IrInst.StoreLocal(storedSlot, EmitDeepCopyBehindRelease(valueTemp, type)));
        EmitRuntimeManagedChildDrop(valueTemp, type);
        KeepSharedValueBehindAccumulator(valueTemp, type, sharedLabel, keptLabel);
        Emit(new IrInst.Label(keptLabel));
        _tempOwnershipFacts[valueTemp] = _tempOwnershipFacts[valueTemp] with { Ownership = LoweredTempOwnershipKind.Transferred };
        int storedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(storedTemp, storedSlot));
        return storedTemp;
    }

    private static bool AccumulatedCallCellFreshFieldEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_ACCUMULATEDCALLCELLFRESHFIELD") is null;

    // The result type of the innermost call whose argument is being lowered, once it has all its
    // arguments.
    private TypeRef? _successorCallResultType;

    private TypeRef? EnterSuccessorCallArgument(TypeRef.TFun function, int remainingArguments)
    {
        TypeRef? outer = _successorCallResultType;
        _successorCallResultType = CallResultType(function, remainingArguments);
        return outer;
    }

    // What the call answers once the remaining arguments are applied.
    private TypeRef CallResultType(TypeRef.TFun function, int remainingArguments)
    {
        TypeRef result = Prune(function.Ret);
        for (int stage = 1; stage < remainingArguments && result is TypeRef.TFun next; stage++)
        {
            result = Prune(next.Ret);
        }

        return result;
    }

    // Whether the call may answer a part of the field: the list, or one of its texts. The field of a
    // cell handed to a call answering a number stays with its owned slot, which the back edge
    // releases.
    private bool SuccessorCallResultMayHoldPartOf(TypeRef fieldType)
        => _successorCallResultType is not { } result
            || HeapPartTypes(fieldType) is not { } parts
            || parts.Exists(part => CallResultMayContainArgumentType(result, part, new HashSet<string>(StringComparer.Ordinal)));

    // The constructor stands in a self call's argument that keeps the parameter it replaces. As the
    // argument of another call there (`loop(keep(Jobs(churn(2)([]))) :: acc)`) its field may end up
    // in that call's result, which the accumulator keeps just as long
    // (GRC_NO_ACCUMULATEDCALLCELLFRESHFIELD).
    private bool BuildsAccumulatedArenaSuccessor()
        => GeneralRcEnabled
            && !_inCoroutineBody
            && _loweringTcoBackEdgeArguments
            && (!_loweringCallArgumentInsideSuccessor || AccumulatedCallCellFreshFieldEnabled)
            && _tcoCtx is { TmcShapePresent: false } tco
            && _tcoArgumentExpression is { } argument
            && _tcoArgumentDestination is { } destination
            && ReferenceEquals(destination.Loop, tco)
            && !tco.IsRuntimeManagedSlot(destination.Slot)
            && IsAccumulatingArgument(argument, tco, tco.ParamSlots.IndexOf(destination.Slot));

    private bool IsAccumulatingArgument(Expr argument, TcoContext tco, int position)
        => position >= 0
            && AccumulatesOntoOwnParameter(
                NamedThroughLoopLets(FreeVars(argument, new HashSet<string>(StringComparer.Ordinal)), tco),
                tco,
                position);

    // The arguments are the ones the expression applies its constructor to.
    private static bool IsConstructionOf(Expr? expression, IReadOnlyList<Expr> arguments)
        => arguments.Count > 0
            && expression is Expr.Call call
            && ReferenceEquals(call.Arg, arguments[^1]);

    // Lowers a let with its value marked as one the loop accumulates, when it is.
    private SequentialBindingFrame LowerMarkingAccumulatedValue(Expr.Let let, Func<SequentialBindingFrame> lower)
    {
        (AccumulatedLet? outerLet, TypeRef? outerCallResult) = (_accumulatedLet, _successorCallResultType);
        _accumulatedLet = AccumulatedCellFreshFieldEnabled ? AccumulatedByEverySelfCall(let) : null;
        _successorCallResultType = null;
        SequentialBindingFrame frame = lower();
        ForgetOwnersOfCopiedLetCell(let, _accumulatedLet);
        ForgetOwnersOfReplacedLetCell(let);
        (_accumulatedLet, _successorCallResultType) = (outerLet, outerCallResult);
        return frame;
    }

    // Whether the value builds a cell of a type with a function field somewhere in it.
    private bool BuildsFunctionFieldCell(Expr value)
        => EnumerateFlowNodes(value).Any(node => node is not null
            && TryDescribeConstructorExpression(node, out ConstructorSymbol? constructor, out _, out _)
            && constructor is { ParentType: { } parent }
            && _typeSymbols.TryGetValue(parent, out TypeSymbol? type)
            && type.Constructors.Any(sibling => sibling.ParameterTypes.Any(field => Prune(field) is TypeRef.TFun)));

    // Every argument of the self calls the lets lead to that names the let's value, itself or through
    // a later one of the lets, keeps the arena parameter it replaces; null when one does not.
    private AccumulatedLet? AccumulatedByEverySelfCall(Expr.Let let)
    {
        if (!GeneralRcEnabled
            || _inCoroutineBody
            || !(AccumulatedLetCallFieldEnabled ? BuildsFunctionFieldCell(let.Value) : IsConstructorExpression(let.Value))
            || _tcoCtx is not { InTailPosition: true, TmcShapePresent: false } tco
            || SuccessorLetChain(let, tco) is not { } chain)
        {
            return null;
        }

        HashSet<string> names = CollectDerivedNames(let.Body, [let.Name], tco.ParamNames, tco.FlowPolicy);
        return chain.SelfCalls.TrueForAll(arguments => AccumulatesNamedValue(arguments, names, tco))
            ? new AccumulatedLet(let.Value, tco, chain.SelfCalls)
            : null;
    }

    private bool AccumulatesNamedValue(List<Expr> arguments, HashSet<string> names, TcoContext tco)
    {
        List<int> positions = [.. Enumerable.Range(0, Math.Min(arguments.Count, tco.ParamSlots.Count)).Where(position =>
            FreeVars(arguments[position], new HashSet<string>(StringComparer.Ordinal)).Overlaps(names)
            && !(tco.ParamTypes.TryGetValue(position, out TypeRef? type) && CanArenaReset(Prune(type))))];
        return positions.Count > 0
            && positions.TrueForAll(position => !tco.IsRuntimeManagedSlot(tco.ParamSlots[position])
                && IsAccumulatingArgument(arguments[position], tco, position));
    }
}
