using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A fresh counted value stored into a cell of a type with a function field that a self call conses
/// onto its arena accumulator (<c>loop(Jobs(churn(3)([])) :: acc)</c>). The type is no contract
/// type, so the cell is an arena cell and releases nothing; an owned slot would hold one
/// iteration's value while the accumulator keeps them all, so every iteration's value was left
/// behind. The cell takes an arena deep copy of the field and the value is released right away, as
/// a fresh head consed onto such an accumulator is (<c>GRC_NO_ACCUMULATEDCELLFRESHFIELD</c>).
/// The value was built in this iteration, so the copy costs no more than building it did.
/// </summary>
public sealed partial class Lowering
{
    private static bool AccumulatedCellFreshFieldEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_ACCUMULATEDCELLFRESHFIELD") is null;

    // The value of the let being lowered, when the lets from it to the self call put it into an
    // arena accumulator.
    private Expr? _accumulatedLetValue;

    private void CopyFreshFieldsOfAccumulatedArenaCell(IReadOnlyList<Expr> arguments, List<int> argumentTemps, IReadOnlyList<TypeRef> argumentTypes, TypeRef resultType, bool counted)
    {
        if (!AccumulatedCellFreshFieldEnabled
            || counted
            || !RequestsClosureHolderResult(resultType)
            || !(BuildsAccumulatedArenaSuccessor() || IsConstructionOf(_accumulatedLetValue, arguments)))
        {
            return;
        }

        for (int index = 0; index < arguments.Count; index++)
        {
            TypeRef fieldType = Prune(argumentTypes[index]);
            if (CanArenaReset(fieldType)
                || ContainsUnresolvedLayoutType(fieldType, [])
                || !IsFreshOwnedConstructorArgument(arguments[index], argumentTemps[index])
                || !IsNewlyProducedRcTemp(argumentTemps[index])
                || !IsWrappedOwnFieldType(fieldType) && !IsGeneralRcValueType(fieldType)
                || MayHoldHiddenReference(fieldType, new HashSet<string>(StringComparer.Ordinal))
                || !EmitDeepCopyIsComplete(fieldType)
                || (_loweringCallArgumentInsideSuccessor && !SuccessorCallResultMayHoldPartOf(fieldType)))
            {
                continue;
            }

            argumentTemps[index] = EmitArenaCopyReleasingFreshValue(argumentTemps[index], fieldType);
        }
    }

    // The value itself when it is not the sole owner of its cells (Lowering.SoleOwnerCopy.cs).
    private int EmitArenaCopyReleasingFreshValue(int valueTemp, TypeRef type)
    {
        int storedSlot = NewLocal();
        Emit(new IrInst.StoreLocal(storedSlot, valueTemp));
        string keptLabel = NewLabel("accumulated_cell_field_kept");
        EmitSkipUnlessReferenceCounted(valueTemp, keptLabel);
        EmitSkipUnlessSoleOwner(valueTemp, type, keptLabel);
        Emit(new IrInst.StoreLocal(storedSlot, EmitDeepCopyBehindRelease(valueTemp, type)));
        EmitRuntimeManagedChildDrop(valueTemp, type);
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
        TypeRef result = Prune(function.Ret);
        for (int stage = 1; stage < remainingArguments && result is TypeRef.TFun next; stage++)
        {
            result = Prune(next.Ret);
        }

        _successorCallResultType = result;
        return outer;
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

    private Expr? EnterAccumulatedLetValue(Expr.Let let)
    {
        Expr? outer = _accumulatedLetValue;
        _accumulatedLetValue = AccumulatedCellFreshFieldEnabled && IsAccumulatedByStraightSelfCall(let) ? let.Value : null;
        return outer;
    }

    // Every argument of the self call the lets lead to that names the let's value, itself or through
    // a later one of the lets, keeps the arena parameter it replaces.
    private bool IsAccumulatedByStraightSelfCall(Expr.Let let)
    {
        if (!GeneralRcEnabled
            || _inCoroutineBody
            || !IsConstructorExpression(let.Value)
            || _tcoCtx is not { InTailPosition: true, TmcShapePresent: false } tco
            || SuccessorLetChain(let, tco) is not { } chain)
        {
            return false;
        }

        HashSet<string> names = CollectDerivedNames(let.Body, [let.Name], tco.ParamNames, tco.FlowPolicy);
        return chain.SelfCalls.TrueForAll(arguments => AccumulatesNamedValue(arguments, names, tco));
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
