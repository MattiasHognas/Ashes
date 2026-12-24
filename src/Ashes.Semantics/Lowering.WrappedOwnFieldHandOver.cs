using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// The wrapped-result hand-over for a field outside the contract's types
/// (<c>GRC_NO_WRAPPEDOWNFIELDHANDOVER</c>). A generic function building <c>Ok(reverse(acc))</c> while
/// its error type is a variable builds the cell in the arena and keeps the fresh list in an owned
/// slot its return leaves unreleased, since the result reaches it. A caller that knows the concrete
/// type (<c>Result(Str, List(Job))</c>) asks for the whole result; the callee then copies the cell
/// onto the reference-counted heap with the slot's reference moved into it and writes
/// <see cref="WholeResultHandedOverBit"/>, and the caller keeps the cell in an owned slot of the
/// result's type, released with its children at the caller's exit (or its loop's back edge) behind
/// the caller's own result. The field's type needs no place in the contract: only a release by
/// type that reaches every cell below it. A slot stored inside the callee's loop is handed over
/// only when no back edge can follow its store, so a value it holds is this run's own.
/// </summary>
public sealed partial class Lowering
{
    private static bool WrappedOwnFieldHandOverEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_WRAPPEDOWNFIELDHANDOVER") is null;

    // The owned slots holding a constructor's fresh field, stored where the cell is built.
    private readonly Dictionary<List<IrInst>, HashSet<int>> _freshFieldHandOverSlots = new(ReferenceEqualityComparer.Instance);

    private void NoteFreshFieldHandOverSlot(GeneralRcOwnedSlot owned)
    {
        if (WrappedOwnFieldHandOverEnabled)
        {
            if (!_freshFieldHandOverSlots.TryGetValue(_inst, out HashSet<int>? slots))
            {
                slots = [];
                _freshFieldHandOverSlots[_inst] = slots;
            }

            slots.Add(owned.Slot);
        }
    }

    // A field type a wrapping cell can own although the contract has no place for it: resolved,
    // and made only of types whose release by type is complete.
    private bool IsWrappedOwnFieldType(TypeRef fieldType)
    {
        TypeRef pruned = Prune(fieldType);
        if (!WrappedOwnFieldHandOverEnabled || CanArenaReset(pruned) || ContainsUnresolvedLayoutType(pruned, []))
        {
            return false;
        }

        List<TypeRef> parts = [];
        CollectHeapPartTypes(pruned, parts, new HashSet<string>(StringComparer.Ordinal));
        return parts.Count > 0 && parts.TrueForAll(IsReleasableFieldPart);
    }

    // The fresh-field slots of the function's loop a result cell may wrap: kept behind the result,
    // and in no back edge's set, so the store of one is followed only by the loop's exit and a
    // value found there belongs to the run that returns.
    private List<GeneralRcOwnedSlot> WrappedOwnFieldLoopCandidates(List<GeneralRcOwnedSlot> releasable)
    {
        if (!WrappedOwnFieldHandOverEnabled
            || !WholeResultHandOverEnabled
            || !TupleResultPartsEnabled
            || _inCoroutineBody
            || !_freshFieldHandOverSlots.TryGetValue(_inst, out HashSet<int>? freshSlots))
        {
            return [];
        }

        return [.. _generalRcOwnedSlots.Where(owned => owned.Loop is not null
            && !owned.Predecessor
            && !owned.HandedOverParts
            && !owned.PartDuplicate
            && freshSlots.Contains(owned.Slot)
            && !releasable.Contains(owned)
            && !_generalRcBackEdgeSlots.Values.Any(slots => slots.Exists(other => other.Slot == owned.Slot && ReferenceEquals(other.Loop, owned.Loop))))];
    }

    // The parts of a request made for this rule alone (it names none): the caller withdraws such a
    // request when it cannot release what it would be handed, which a request another rule made
    // must not be.
#pragma warning disable MA0005, CA1825 // A distinct instance: the request is recognised by this array, which the shared empty one would not tell apart.
    private static readonly int[] WrappedOwnFieldOnlyParts = new int[0];
#pragma warning restore MA0005, CA1825

    private static int[]? WrappedOwnFieldOnlyRequest(bool asks) => asks ? WrappedOwnFieldOnlyParts : null;

    // A known callee that may hand a wrapped result over is asked for it when the caller can keep
    // the cell: see TakesWrappedOwnFieldResult.
    private bool RequestsWrappedOwnFieldResult(string label, TypeRef resultType)
        => _wholeResultHandOverLabels.Contains(label) && TakesWrappedOwnFieldResult(resultType);

    // A result type whose handed-over cell the caller keeps in an owned slot: a resolved named type
    // outside the contract, taken as the call returned it, every heap part released by type.
    private bool TakesWrappedOwnFieldResult(TypeRef resultType)
        => WrappedOwnFieldHandOverEnabled
            && GeneralRcEnabled
            && WholeResultHandOverEnabled
            && !_inCoroutineBody
            && Prune(resultType) is TypeRef.TNamedType named
            && !IsGeneralRcValueType(named)
            && GetCallCopyOutKind(named, out _, out _) == CopyOutKind.None
            && !DeclinesFunctionFieldType(named)
            && (IsWrappedOwnFieldType(named) || WrappedResultConstructors(named).Count > 0 || SeveralHeapFieldConstructors(named).Count > 0);

    // A type with a function field is released by type through the live constructor's fields
    // (ReleasesByLiveConstructor), so a kept `Jobs(names)` cell beside `Act(f)` is released as the
    // `Jobs` it is. Only with that release switched off does this rule leave such a type to the
    // closure-holder hand-over, whose by-type release would then read the first constructor's
    // fields from any cell.
    private bool DeclinesFunctionFieldType(TypeRef.TNamedType named)
        => !AdtDropLiveConstructorEnabled && HasFunctionField(named);

    private bool HasFunctionField(TypeRef.TNamedType named)
        => named.Symbol.Constructors.Any(constructor =>
            Enumerable.Range(0, constructor.Arity).Any(index =>
                Prune(InstantiateConstructorParameterType(constructor, index, named)) is TypeRef.TFun));

    // The constructors a handed-over cell of this type must be one of for the caller to keep it:
    // none when the whole type is released by type. A type with a part no release reaches (an
    // error type still a variable where the call is lowered) is kept only as a cell of a
    // constructor the callee can wrap, whose fields are resolved here as they are there; any other
    // handed-over cell is left as it was.
    private List<WrappedResultConstructor> WrappedOwnFieldKeptConstructors(TypeRef resultType)
        => TakesWrappedOwnFieldResult(resultType)
            && !RequestsWholeClosureResult(resultType)
            && !TakesOwnedPartResult(resultType)
            && !IsWrappedOwnFieldType(resultType)
            ? WithSeveralHeapFieldConstructors(WrappedResultConstructors(resultType), resultType)
            : [];

    // A type whose only such constructors hold several heap fields keeps any handed-over cell, as it
    // did when none could be wrapped: it is resolved, and the release reaches every constructor.
    private List<WrappedResultConstructor> WithSeveralHeapFieldConstructors(List<WrappedResultConstructor> wrappers, TypeRef resultType)
        => wrappers.Count == 0
            ? wrappers
            : [.. wrappers, .. HandedOverSeveralHeapFieldConstructors(resultType)];

    private IEnumerable<WrappedResultConstructor> HandedOverSeveralHeapFieldConstructors(TypeRef resultType)
        => SeveralHeapFieldConstructors(resultType)
            .Select(constructor => new WrappedResultConstructor(constructor.Tag, constructor.Arity, constructor.Tagless, -1, []));

    // The request each caller's slot was filled by, until the function returns.
    private readonly Dictionary<List<IrInst>, Dictionary<int, TupleResultPartsRequest>> _wrappedOwnFieldSlotRequests = new(ReferenceEqualityComparer.Instance);

    private static bool KeptRequestForwardWithdrawnEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_KEPTREQUESTFORWARDWITHDRAWN") is null;

    // A closure-holder result's request is recorded for the forwarding alone: left standing beside
    // the forwarded one (`let own n = viaCapture(n)`), the call's word joined two mask addresses
    // into one no cell has, and the callee wrote its mask there
    // (GRC_NO_KEPTREQUESTFORWARDWITHDRAWN).
    private void NoteWrappedOwnFieldSlotRequest(GeneralRcOwnedSlot owned, int resultTemp, TupleResultPartsRequest request)
    {
        if (KeptRequestForwardWithdrawnEnabled
            && !ReferenceEquals(request.Parts, WrappedOwnFieldOnlyParts)
            && RequestsClosureHolderResult(owned.Type)
            && SoleCallThroughLocals(resultTemp) is { } keptCall)
        {
            _wrappedOwnFieldCallRequests[keptCall] = request;
        }

        if (ReferenceEquals(request.Parts, WrappedOwnFieldOnlyParts))
        {
            if (!_wrappedOwnFieldSlotRequests.TryGetValue(_inst, out Dictionary<int, TupleResultPartsRequest>? requests))
            {
                requests = [];
                _wrappedOwnFieldSlotRequests[_inst] = requests;
            }

            requests[owned.Slot] = request;
            if (SoleCallThroughLocals(resultTemp) is { } call)
            {
                _wrappedOwnFieldCallRequests[call] = request;
            }
        }
    }

    private readonly Dictionary<IrInst.CallClosure, TupleResultPartsRequest> _wrappedOwnFieldCallRequests = new(ReferenceEqualityComparer.Instance);

    // A function returning the call's result as it is forwards its own caller's request: the
    // call's own request is withdrawn first, as an untaken one is, so the callee answers one
    // caller and writes one mask.
    private void WithdrawWrappedOwnFieldRequestOfForwardedCall(IrInst.CallClosure call)
    {
        if (!_wrappedOwnFieldCallRequests.Remove(call, out TupleResultPartsRequest? request))
        {
            return;
        }

        ZeroWrappedOwnFieldRequest(request);
        _withdrawnTupleResultPartsRequests[call] = request;
    }

    private void ZeroWrappedOwnFieldRequest(TupleResultPartsRequest request)
    {
        int index = _inst.FindIndex(instruction => instruction is IrInst.LoadConstInt { Value: TupleResultPartsRequestBit } constant && constant.Target == request.ConstantTemp);
        if (index >= 0)
        {
            _inst[index] = ((IrInst.LoadConstInt)_inst[index]) with { Value = 0 };
        }
    }

    // At the return: a slot outside any loop that the return keeps, because the function's own
    // result may reach the cell (its type is still generic here), would hold a cell nothing
    // releases. Its call's request is withdrawn instead, so the callee keeps its arena cell and
    // the caller is where it was without the rule.
    private void WithdrawKeptWrappedOwnFieldRequests(List<GeneralRcOwnedSlot> releasable, TypeRef resultType)
    {
        if (!_wrappedOwnFieldSlotRequests.Remove(_inst, out Dictionary<int, TupleResultPartsRequest>? requests))
        {
            return;
        }

        foreach (GeneralRcOwnedSlot owned in _generalRcOwnedSlots)
        {
            if (owned.Loop is not null
                || releasable.Contains(owned)
                || owned.Predecessor
                || !requests.Remove(owned.Slot, out TupleResultPartsRequest? request))
            {
                continue;
            }

            if (KeptWrappedCellOutOfResultReach(owned, resultType))
            {
                releasable.Add(owned);
                continue;
            }

            ZeroWrappedOwnFieldRequest(request);
        }
    }

    private static bool WrappedCellReachByConstructorEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_WRAPPEDCELLREACHBYCONSTRUCTOR") is null;

    // A slot kept only as a cell of a wrapper constructor (its type has a part still a variable, so
    // EmitSkipUnlessWrappedConstructor filters what it holds), whose heap fields the function's
    // result type has no place for: the flow test keeps it when the result is built from another
    // constructor of the same value (`Error(message) -> Error(message)` beside `Ok(jobs)`), yet
    // the cell the slot holds is never that constructor. The result cannot hold the cell itself
    // (another type) nor its fields, so it is released behind the result. A result that may be or
    // hold a closure, whose captures its type does not show, is never so judged.
    private bool KeptWrappedCellOutOfResultReach(GeneralRcOwnedSlot owned, TypeRef resultType)
    {
        if (!WrappedCellReachByConstructorEnabled
            || Prune(owned.Type) is not TypeRef.TNamedType named
            || Prune(resultType) is TypeRef.TVar or TypeRef.TTypeParam
            || MayHoldHiddenReference(resultType, new HashSet<string>(StringComparer.Ordinal)))
        {
            return false;
        }

        List<WrappedResultConstructor> kept = WrappedOwnFieldKeptConstructors(named);
        if (kept.Count == 0)
        {
            return false;
        }

        HashSet<ConstructorSymbol> clear = ConstructorsOutOfMatchResultReach(named, resultType);
        return kept.TrueForAll(wrapper => clear.Any(constructor => GetConstructorTag(constructor) == wrapper.Tag));
    }

    // A type whose values may hold a reference their type does not name: a closure's captures, a
    // resource or a task.
    private bool MayHoldHiddenReference(TypeRef type, HashSet<string> visiting)
        => visiting.Count == 0
            ? RememberedTypeAnswer(TypeQuestion.MayHoldHiddenReference, type, static (lowering, asked) =>
                lowering.WalkMayHoldHiddenReference(asked, new HashSet<string>(StringComparer.Ordinal)))
            : WalkMayHoldHiddenReference(type, visiting);

    private bool WalkMayHoldHiddenReference(TypeRef type, HashSet<string> visiting)
        => Prune(type) switch
        {
            TypeRef.TFun or TypeRef.TOpaque or TypeRef.TPtr => true,
            TypeRef.TList list => MayHoldHiddenReference(list.Element, visiting),
            TypeRef.TTuple tuple => tuple.Elements.Any(element => MayHoldHiddenReference(element, visiting)),
            TypeRef.TNamedType named => BuiltinRegistry.IsResourceTypeName(named.Symbol.Name)
                || IsNonRegularRecursiveType(named)
                || string.Equals(named.Symbol.Name, "Task", StringComparison.Ordinal)
                || visiting.Add(Pretty(named))
                    && named.Symbol.Constructors.Any(constructor => Enumerable.Range(0, constructor.Arity).Any(index =>
                        MayHoldHiddenReference(InstantiateConstructorParameterType(constructor, index, named), visiting))),
            _ => false,
        };

    // Jumps to the label unless the cell is one of the constructors.
    private void EmitSkipUnlessWrappedConstructor(int resultTemp, List<WrappedResultConstructor> constructors, string skipLabel)
    {
        if (constructors.Count == 0 || constructors.Exists(constructor => constructor.Tagless))
        {
            return;
        }

        string keepLabel = NewLabel("wrapped_result_constructor_kept");
        int tagTemp = NewTemp();
        Emit(new IrInst.GetAdtTag(tagTemp, resultTemp));
        foreach (WrappedResultConstructor constructor in constructors)
        {
            int expectedTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(expectedTemp, constructor.Tag));
            int differsTemp = NewTemp();
            Emit(new IrInst.CmpIntNe(differsTemp, tagTemp, expectedTemp));
            Emit(new IrInst.JumpIfFalse(differsTemp, keepLabel));
        }

        Emit(new IrInst.Jump(skipLabel));
        Emit(new IrInst.Label(keepLabel));
    }
}
