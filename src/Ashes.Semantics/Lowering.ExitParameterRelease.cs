using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // The exit release of an arena loop parameter's own fields (GRC_NO_EXITPARAMOWNFIELDS). A loop
    // parameter left in the arena (a linear-reuse accumulator, `agreed`) whose tail self-call builds its
    // successor as a constructor retaining its heap fields (`None -> loop(tail)(Some(label))`) carries an
    // arena cell owning a reference nothing releases: the arena is never walked. A flag per such
    // parameter records whether its current value is a cell this activation built: set by a constructor
    // successor, cleared by a nullary one, kept by passing the parameter on, zero at the loop's entry so
    // a caller's value is never touched. At the return, once the result holds references of its own, a
    // set flag releases the reference-counted direct fields of the arena cell.
    //
    // The shape is checked before the body is lowered: every tail self-call hands the parameter on, a
    // nullary constructor, or a constructor built in an arm where the parameter was matched nullary (so
    // the cell it replaces held nothing), or in a replacing arm (IsReplacingArm), where a set flag
    // releases the replaced cell's own fields before the successor is built. Each constructor
    // successor's heap fields must be retains once the loop's ownership is finalized (a constructor
    // reusing an arena cell's token builds an arena cell too); any other shape declines.

    // A replacing arm (IsReplacingArm) may build a successor cell where the parameter held one
    // (GRC_NO_EXITREPLACEDCELL).
    private static bool ExitReplacedCellRuleEnabled =>
        RuleSwitches.EXITREPLACEDCELL;

    private static bool ExitParameterOwnFieldsRuleEnabled =>
        RuleSwitches.EXITPARAMOWNFIELDS;

    private sealed class ExitParameterOwnFields
    {
        public required int Slot { get; init; }

        public required int FlagSlot { get; init; }

        public required int Ordinal { get; init; }

        public List<(int Cell, List<int> Stored)> Constructions { get; } = [];

        public HashSet<Expr> ReplacingArguments { get; init; } = new(ReferenceEqualityComparer.Instance);

        public List<IrInst.LoadConstInt> ReplacedCellGuards { get; } = [];
    }

    private readonly Dictionary<TcoContext, List<ExitParameterOwnFields>> _exitParameterOwnFields = new(ReferenceEqualityComparer.Instance);

    // Before the loop's entry: a flag, zeroed, per parameter of the checked shape.
    private void PrepareExitParameterOwnFields(Expr.Lambda lam, TcoContext tco)
    {
        if (!GeneralRcEnabled || !ExitParameterOwnFieldsRuleEnabled || tco.SelfName is not { Length: > 0 } selfName)
        {
            return;
        }

        Expr body = GetInnermostBody(lam);
        int arity = tco.ParamSlots.Count;
        List<ExitParameterOwnFields> tracked = [];
        int zeroTemp = -1;
        for (int ordinal = 0; ordinal < arity && ordinal < tco.ParamNames.Count; ordinal++)
        {
            string name = tco.ParamNames[ordinal];
            bool constructs = false;
            HashSet<Expr> replacing = new(ReferenceEqualityComparer.Instance);
            if (!ExitParameterSuccessorsQualify(body, new ExitSuccessorScan(selfName, ordinal, name, arity, replacing), nullaryKnown: false, replacingArm: false, ref constructs) || !constructs)
            {
                continue;
            }

            if (zeroTemp < 0)
            {
                zeroTemp = NewTemp();
                Emit(new IrInst.LoadConstInt(zeroTemp, 0));
            }

            int flagSlot = NewLocal();
            Emit(new IrInst.StoreLocal(flagSlot, zeroTemp));
            tracked.Add(new ExitParameterOwnFields { Slot = tco.ParamSlots[ordinal], FlagSlot = flagSlot, Ordinal = ordinal, ReplacingArguments = replacing });
        }

        if (tracked.Count > 0)
        {
            _exitParameterOwnFields[tco] = tracked;
        }
    }

    // The checked loop and parameter of a successor scan, and the constructor successors found in
    // arms that replace a present cell this activation may have built.
    private sealed record ExitSuccessorScan(string SelfName, int Ordinal, string Name, int Arity, HashSet<Expr> Replacing);

    private bool ExitParameterSuccessorsQualify(Expr expression, ExitSuccessorScan scan, bool nullaryKnown, bool replacingArm, ref bool constructs)
    {
        switch (StripOrSelf(expression))
        {
            case Expr.If iff:
                return ExitParameterSuccessorsQualify(iff.Then, scan, nullaryKnown, replacingArm, ref constructs)
                    && ExitParameterSuccessorsQualify(iff.Else, scan, nullaryKnown, replacingArm, ref constructs);
            case Expr.Match match:
                return ExitParameterMatchArmsQualify(match, scan, nullaryKnown, replacingArm, ref constructs);
            case Expr.Let let:
                return !string.Equals(let.Name, scan.Name, StringComparison.Ordinal)
                    && ExitParameterSuccessorsQualify(let.Body, scan, nullaryKnown, replacingArm, ref constructs);
            case Expr.Call call:
                {
                    List<Expr> arguments = CallArguments(call, out Expr root);
                    if (root is not Expr.Var callee
                        || !string.Equals(callee.Name, scan.SelfName, StringComparison.Ordinal)
                        || arguments.Count != scan.Arity)
                    {
                        return true;
                    }

                    switch (ExitParameterSuccessorKind(arguments[scan.Ordinal], scan.Name))
                    {
                        case 0:
                        case 1:
                            return true;
                        case 2 when nullaryKnown:
                            constructs = true;
                            return true;
                        case 2 when replacingArm && ExitReplacedCellRuleEnabled:
                            constructs = true;
                            scan.Replacing.Add(arguments[scan.Ordinal]);
                            return true;
                        default:
                            return false;
                    }
                }
            default:
                return true;
        }
    }

    private bool ExitParameterMatchArmsQualify(Expr.Match match, ExitSuccessorScan scan, bool nullaryKnown, bool replacingArm, ref bool constructs)
    {
        bool onParameter = StripOrSelf(match.Value) is Expr.Var scrutinee && string.Equals(scrutinee.Name, scan.Name, StringComparison.Ordinal);
        foreach (MatchCase arm in match.Cases)
        {
            if (PatternBinderNames(arm.Pattern).Contains(scan.Name))
            {
                return false;
            }

            bool armNullary = nullaryKnown || (onParameter && IsNullaryConstructorPattern(arm.Pattern));
            bool armReplacing = replacingArm || (onParameter && !armNullary && IsReplacingArm(arm, scan));
            if (!ExitParameterSuccessorsQualify(arm.Body, scan, armNullary, armReplacing, ref constructs))
            {
                return false;
            }
        }

        return true;
    }

    // An arm that matched the parameter as a constructor and reads neither the parameter nor the
    // fields it bound other than as comparison operands (`Some(previous) -> if previous == label
    // then loop(Some(label))`): once the arm builds a successor cell, nothing reads the cell it
    // replaces, and a release of that cell's own fields drops no reference anything still uses.
    private bool IsReplacingArm(MatchCase arm, ExitSuccessorScan scan)
    {
        if (arm.Guard is not null
            || arm.Pattern is not Pattern.Constructor constructor
            || constructor.Patterns.Any(field => field is not (Pattern.Var or Pattern.Wildcard)))
        {
            return false;
        }

        IEnumerable<(string Name, int Ordinal)> reads = PatternBinderNames(arm.Pattern)
            .Select(binder => (binder, -1))
            .Append((scan.Name, scan.Ordinal));
        foreach ((string read, int position) in reads)
        {
            var walk = new ClosureRecordStringWalk(read, position, scan.SelfName, scan.Arity) { StrictSelfCallArguments = true };
            if (ClosureRecordStringEscapes(arm.Body, walk) || walk.ClosureRecordFields > 0)
            {
                return false;
            }
        }

        return true;
    }

    // 0: the parameter handed on; 1: a nullary constructor; 2: a constructor application; -1: anything else.
    private int ExitParameterSuccessorKind(Expr argument, string name)
    {
        Expr stripped = StripOrSelf(argument);
        if (stripped is Expr.Var variable)
        {
            if (string.Equals(variable.Name, name, StringComparison.Ordinal))
            {
                return 0;
            }

            return _constructorSymbols.TryGetValue(variable.Name, out ConstructorSymbol? nullary) && nullary.Arity == 0 ? 1 : -1;
        }

        if (stripped is Expr.Call call)
        {
            List<Expr> arguments = CallArguments(call, out Expr root);
            return root is Expr.Var constructorName
                && _constructorSymbols.TryGetValue(constructorName.Name, out ConstructorSymbol? constructor)
                && constructor.Arity == arguments.Count
                ? 2
                : -1;
        }

        return -1;
    }

    private bool IsNullaryConstructorPattern(Pattern pattern)
        => pattern switch
        {
            Pattern.Constructor { Patterns.Count: 0 } constructor => _constructorSymbols.TryGetValue(constructor.Name, out ConstructorSymbol? symbol) && symbol.Arity == 0,
            Pattern.Var variable => _constructorSymbols.TryGetValue(variable.Name, out ConstructorSymbol? symbol) && symbol.Arity == 0,
            _ => false,
        };

    // After a tail self-call argument is lowered into a tracked parameter's position: the flag follows
    // the successor, and a constructor successor's stored fields are kept for the check at the return.
    private void NoteExitParameterSuccessor(TcoContext tco, int index, Expr argument, int loweredTemp)
    {
        if (!_exitParameterOwnFields.TryGetValue(tco, out List<ExitParameterOwnFields>? tracked)
            || index >= tco.ParamSlots.Count
            || index >= tco.ParamNames.Count
            || tracked.Find(entry => entry.Slot == tco.ParamSlots[index]) is not { } entry)
        {
            return;
        }

        int kind = ExitParameterSuccessorKind(argument, tco.ParamNames[index]);
        if (kind == 0)
        {
            return;
        }

        List<int> stored = [];
        for (int field = 0; kind == 2 && ConstructionFieldSource(loweredTemp, field) is int source; field++)
        {
            stored.Add(source);
        }


        int valueTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(valueTemp, kind == 2 ? 1 : 0));
        Emit(new IrInst.StoreLocal(entry.FlagSlot, valueTemp));
        if (kind == 2)
        {
            entry.Constructions.Add((loweredTemp, stored));
        }
    }

    // Before a replacing arm's successor argument is lowered: the cell the parameter holds may be
    // reused in place for the successor, so its own fields are released while they are still the
    // replaced cell's.
    private void NoteExitParameterReplacingArgument(TcoContext tco, int index, Expr argument)
    {
        if (_exitParameterOwnFields.TryGetValue(tco, out List<ExitParameterOwnFields>? tracked)
            && index < tco.ParamSlots.Count
            && tracked.Find(entry => entry.Slot == tco.ParamSlots[index]) is { } entry
            && entry.ReplacingArguments.Contains(argument))
        {
            EmitReplacedCellRelease(tco, entry);
        }
    }

    // A constructor that takes over an arena cell's reuse token builds an arena cell in place.
    private bool IsArenaReusedCellConstruction(int temp)
    {
        int index = FindLastInstruction(instruction => instruction is IrInst.AllocReusing allocation && allocation.Target == temp);
        return index >= 0
            && _inst[index] is IrInst.AllocReusing { RuntimeManaged: false, ListCell: false } reusing
            && FindLastInstruction(instruction => instruction is IrInst.DropReuse drop && drop.Target == reusing.TokenTemp) is int dropIndex
            && dropIndex >= 0
            && _inst[dropIndex] is IrInst.DropReuse { RuntimeManaged: false };
    }

    // Before a replacing arm's successor cell takes the parameter's place: when the cell it replaces
    // was built by this activation, its own fields are released. The release stays disabled unless
    // the loop's exit accepts every construction as holding its fields by retains.
    private void EmitReplacedCellRelease(TcoContext tco, ExitParameterOwnFields entry)
    {
        if (!tco.ParamTypes.TryGetValue(entry.Ordinal, out TypeRef? parameterType)
            || Prune(parameterType) is not TypeRef.TNamedType named
            || ContainsUnresolvedLayoutType(named, []))
        {
            return;
        }

        string skipLabel = NewLabel("exit_param_replaced_cell_skip");
        var guard = new IrInst.LoadConstInt(NewTemp(), 0);
        Emit(guard);
        entry.ReplacedCellGuards.Add(guard);
        Emit(new IrInst.JumpIfFalse(guard.Target, skipLabel));
        int flagTemp = NewTemp();
        Emit(new IrInst.LoadLocal(flagTemp, entry.FlagSlot));
        Emit(new IrInst.JumpIfFalse(flagTemp, skipLabel));
        int previousTemp = NewTemp();
        Emit(new IrInst.LoadLocal(previousTemp, entry.Slot));
        EmitOwnFieldWalk(previousTemp, named);
        Emit(new IrInst.Label(skipLabel));
    }

    // Guards of replaced-cell releases the loop's exit accepted, turned on when the function the exit
    // closes is finished: the arm holding one may still sit in a buffer of its own when the exit is
    // lowered. Temps number per function, so the set never outlives that finish.
    private readonly HashSet<int> _acceptedReplacedCellGuards = [];

    private void EnableReplacedCellReleases(ExitParameterOwnFields entry)
        => _acceptedReplacedCellGuards.UnionWith(entry.ReplacedCellGuards.Select(guard => guard.Target));

    private void TurnOnAcceptedReplacedCellGuards()
    {
        if (_acceptedReplacedCellGuards.Count == 0)
        {
            return;
        }

        for (int index = 0; index < _inst.Count; index++)
        {
            if (_inst[index] is IrInst.LoadConstInt { Value: 0 } guard && _acceptedReplacedCellGuards.Contains(guard.Target))
            {
                _inst[index] = guard with { Value = 1 };
            }
        }

        _acceptedReplacedCellGuards.Clear();
    }

    private void LowerLambdaCoreEmitTcoExitReleases(Expr.Lambda lam, TcoContext? tco, int bodyTemp, TypeRef bodyType, bool bodyRuntimeManaged)
    {
        // The last cell takes the base case's reference even when the spine has a different head.
        int transferTemp = tco?.TmcExitTransfer is { } transfer && transfer.ClosedResult == bodyTemp
            ? transfer.Base
            : bodyTemp;
        if (tco is null && bodyRuntimeManaged)
        {
            AnswerCallerWithOwnedClosureJoin(bodyTemp, bodyType);
        }

        InsertProcessExitLoopParameterReleases(tco);
        EmitSharedNormalizerTableRelease(tco);
        _loopExitParametersKept = tco is null ? [] : SettleLoopExitClosureCaptures(tco, transferTemp, bodyType);
        NoteLoopExitCountedResult(bodyTemp, bodyType);
        LowerLambdaCoreEmitRuntimeManagedTcoExitDrops(lam, tco, transferTemp);
        EmitClosureTupleExitPartsMask(lam, tco, bodyTemp, bodyType);
        EmitExitParameterOwnFieldReleases(tco, bodyTemp, bodyType, bodyRuntimeManaged);
        EmitKeptOwnerSlotExitReleases(tco);
        ReleaseLetCellsOfLoopBody(lam, tco, bodyType, bodyRuntimeManaged);
        ReleaseLoopBodyBranchResultSlots();
    }

    // A tail `if` of a loop body stores its branch into the join slot. Where the result machinery
    // built its own representation of the answer (a copy or retained duplicate replacing the body
    // temp), the value the slot holds was left behind by that flow: at the exit each such slot's
    // own references are released child-preservingly — a list gives up its spine, an aggregate its
    // header — leaving the children to whatever takes the value on. A pass-through branch, and a
    // result whose body temp flows through unchanged for the stage-result normalization to
    // consume, leave only an alias in the slot and are marked inactive instead
    // (GRC_NO_BRANCHRESULTSLOTEXITRELEASE).
    private readonly Dictionary<List<IrInst>, HashSet<(int Slot, int FlagSlot, TypeRef Type)>> _loopBodyBranchResultSlots = new();

    // Functions whose result-representation flow took a reference of its own, leaving the join slot's
    // value behind: only those release their registered branch-result slots at the exit.
    private readonly HashSet<List<IrInst>> _loopExitResultTookOwnReference = [];

    // Nesting depth of loop-body tail ifs currently lowering: only the outermost one registers an
    // exit-released join slot; a nested one's value flows into its parent's slot instead.
    private int _loopBodyTailIfNesting;

    /// <summary>
    /// The result-representation flow of a loop body: the predicted-result promise, the normalized
    /// parameter released behind the result, and the general-RC function-result settling. When the
    /// machinery builds its own representation of the answer — a copy or a retained duplicate
    /// replacing the body temp — the value a tail if's join slot holds was left behind by that
    /// flow, and the loop's exit releases the slot's reference; a body temp that flows through
    /// unchanged is consumed by the stage-result normalization instead.
    /// </summary>
    private int LowerLoopBodyResultRepresentation(
        Expr.Lambda lam,
        string label,
        TcoContext? savedTcoCtx,
        bool isChainLambda,
        int argSlot,
        TypeRef paramTy,
        int bodyTemp,
        TypeRef bodyType,
        TypeRef retTy)
    {
        int sourceTemp = bodyTemp;
        bodyTemp = WithBorrowedResultFunction(lam, savedTcoCtx, () => FinishLoopFunctionResult(label, ReleaseNormalizedParameterBehindResult(lam, label, argSlot, paramTy, KeepPredictedRuntimeManagedResult(label, FinalizeLambdaBodyOwnership(lam.Body, bodyTemp, bodyType, retTy), bodyType), bodyType, savedTcoCtx is null && !isChainLambda), bodyType, savedTcoCtx is { TmcActivated: true }, savedTcoCtx));
        NoteLoopExitResultTookOwnReference(sourceTemp, bodyTemp);
        return bodyTemp;
    }

    private void NoteLoopExitResultTookOwnReference(int sourceTemp, int resultTemp)
    {
        if (resultTemp != sourceTemp)
        {
            _loopExitResultTookOwnReference.Add(_inst);
        }
    }

    private void RegisterLoopBodyBranchResultSlot(int slot, int flagSlot, TypeRef type)
    {
        if (!_loopBodyBranchResultSlots.TryGetValue(_inst, out HashSet<(int Slot, int FlagSlot, TypeRef Type)>? slots))
        {
            slots = [];
            _loopBodyBranchResultSlots[_inst] = slots;
        }

        slots.Add((slot, flagSlot, type));
    }

    private void ReleaseLoopBodyBranchResultSlots()
    {
        bool flowTookItsOwnReference = _loopExitResultTookOwnReference.Remove(_inst);
        if (!_loopBodyBranchResultSlots.TryGetValue(_inst, out HashSet<(int Slot, int FlagSlot, TypeRef Type)>? slots))
        {
            return;
        }

        _loopBodyBranchResultSlots.Remove(_inst);
        if (!flowTookItsOwnReference || !RuleSwitches.BRANCHRESULTSLOTEXITRELEASE)
        {
            return;
        }

        foreach ((int slot, int flagSlot, TypeRef type) in slots)
        {
            if (IsScalarJoinType(Prune(type)))
            {
                EmitLoopBodyBranchResultSlotRelease(slot, flagSlot, Prune(type));
            }
        }
    }

    // An aggregate result is absorbed by the machinery that settles and represents it: the value
    // the slot holds is consumed there, and an exit release would take a second reference. A scalar
    // counted result has no such absorption — when the representation flow copies it out, the
    // slot's reference is all that is left, and the exit releases it.
    private static bool IsScalarJoinType(TypeRef prunedType)
        => prunedType is not (TypeRef.TTuple or TypeRef.TList or TypeRef.TNamedType);

    private void EmitLoopBodyBranchResultSlotRelease(int slot, int flagSlot, TypeRef type)
    {
        string skipLabel = NewLabel("branch_result_release_inactive");
        int flagTemp = NewTemp();
        Emit(new IrInst.LoadLocal(flagTemp, flagSlot));
        Emit(new IrInst.JumpIfFalse(flagTemp, skipLabel));
        int sourceTemp = NewTemp();
        Emit(new IrInst.LoadLocal(sourceTemp, slot));
        // The slot gives up only its own references: a list releases its spine, an aggregate its
        // header — the children the result flow keeps or copies stay referenced by whatever takes
        // the value on (EmitRuntimeManagedChildPreservingDrop).
        EmitRuntimeManagedChildPreservingDrop(sourceTemp, type);

        Emit(new IrInst.Label(skipLabel));
    }

    // At the return, ahead of the result's normalization: a set flag releases the arena cell's own
    // fields, when every constructor successor's heap fields are retains and the result cannot hold the
    // released fields without a reference of its own.
    private void EmitExitParameterOwnFieldReleases(TcoContext? tco, int bodyTemp, TypeRef bodyType, bool bodyRuntimeManaged)
    {
        if (tco is null || !_exitParameterOwnFields.Remove(tco, out List<ExitParameterOwnFields>? tracked))
        {
            return;
        }

        foreach (ExitParameterOwnFields entry in tracked)
        {
            if (tco.IsRuntimeManagedSlot(entry.Slot)
                || !tco.ParamTypes.TryGetValue(entry.Ordinal, out TypeRef? parameterType)
                || Prune(parameterType) is not TypeRef.TNamedType named
                || ContainsUnresolvedLayoutType(named, [])
                || entry.Constructions.Count == 0)
            {
                continue;
            }

            List<TypeRef> heapFields = HeapFieldTypes(named);
            bool resultOwns = bodyRuntimeManaged
                || !heapFields.Any(fieldType => ContainsResolvedType(Prune(bodyType), fieldType, []));
            if (!resultOwns || !entry.Constructions.All(construction => ExitParameterConstructionRetains(construction.Cell, construction.Stored, named)))
            {
                DeclineTakenOver("exit-parameter-own-fields", SourceNameOfLabel(tco.SelfLabel));
                continue;
            }

            EnableReplacedCellReleases(entry);
            string skipLabel = NewLabel("exit_param_own_fields_skip");
            int flagTemp = NewTemp();
            Emit(new IrInst.LoadLocal(flagTemp, entry.FlagSlot));
            Emit(new IrInst.JumpIfFalse(flagTemp, skipLabel));
            int valueTemp = NewTemp();
            Emit(new IrInst.LoadLocal(valueTemp, entry.Slot));
            EmitOwnFieldWalk(valueTemp, named);
            Emit(new IrInst.Label(skipLabel));
        }
    }

    // A constructor successor holds its heap fields as its own: an arena cell whose every stored
    // reference-counted field is a realized retain.
    private bool ExitParameterConstructionRetains(int cell, List<int> stored, TypeRef.TNamedType named)
    {
        if (!IsArenaCellConstruction(cell) && !(ExitReplacedCellRuleEnabled && IsArenaReusedCellConstruction(cell)))
        {
            return false;
        }

        foreach (int source in stored)
        {
            if (!IsDefinedByRealizedRetain(source) && !IsScalarOrStaticStoredValue(source))
            {
                return false;
            }
        }

        return true;
    }

    // A stored word that holds no reference: a constant.
    private bool IsScalarOrStaticStoredValue(int temp)
    {
        int index = FindLastInstruction(instruction => StateMachineTransform.GetDefinedTemps(instruction).Contains(temp));
        return index >= 0 && _inst[index] is IrInst.LoadConstInt or IrInst.LoadConstBool or IrInst.LoadConstStr;
    }
}
