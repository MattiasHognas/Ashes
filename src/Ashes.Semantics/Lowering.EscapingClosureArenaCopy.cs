using Ashes.Frontend;

namespace Ashes.Semantics;

// A closure literal that is a result of a let chain (the chain's terminal, through nested lets,
// conditionals and match arms) outlives every owner the chain binds. When it stays an arena closure
// (its environment is not reference-counted), a reference-counted value it captures is copied into
// the arena at the capture, beside the environment, and the closure's body reads that copy; the
// counted owner is then released at the end of its scope as if nothing had captured it, instead of
// being kept for the rest of the program (GRC_NO_ESCAPINGCLOSUREARENACOPY). A closure that becomes
// reference-counted takes its captures over or holds references of its own and is left alone.
public sealed partial class Lowering
{
    private static bool EscapingClosureArenaCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ESCAPINGCLOSUREARENACOPY") is null;

    private readonly Dictionary<Expr.Lambda, int> _escapingArenaCopyClosures = new(ReferenceEqualityComparer.Instance);

    // The registered closures that are elements of an aggregate literal the chain returns.
    private readonly Dictionary<Expr.Lambda, int> _escapingAggregateElementClosures = new(ReferenceEqualityComparer.Instance);

    private (int Temp, TypeRef Type) LowerSequentialBindingChainResult(Expr terminal, SequentialBindingKind lastKind, LoweredValueRequest request)
    {
        (List<Expr.Lambda> Closures, List<Expr.Lambda> Elements)? escapingClosures = RegisterEscapingArenaCopyClosures(terminal);
        List<Expr.Call> terminalCalls = EnterEscapingTerminalCalls(terminal);
        try
        {
            return NoteOwnedClosureJoin(terminal, lastKind != SequentialBindingKind.Recursive
                ? LowerEscapingResult(terminal, request: request)
                : LowerExpr(terminal, request).AsPair());
        }
        finally
        {
            LeaveEscapingTerminalCalls(terminalCalls);
            if (escapingClosures is { } registered)
            {
                CountDown(_escapingArenaCopyClosures, registered.Closures);
                CountDown(_escapingAggregateElementClosures, registered.Elements);
            }
        }
    }

    // A closure literal a chain's `let` binds (`let h = given (y) -> tag + y`) escapes with the
    // chain's result when the terminal reaches it through the chain's other bindings (a stage of a
    // local function capturing it, `mk(1)`). Such a closure stays in the arena when the stage copy
    // is declined, so it is registered as a terminal closure is, from the chain's start: its counted
    // captures of this frame are copied into the arena beside its environment and their owners
    // released at their scope's end, instead of kept for the rest of the program
    // (GRC_NO_CHAINREACHEDCLOSUREARENACOPY).
    private static bool ChainReachedClosureArenaCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CHAINREACHEDCLOSUREARENACOPY") is null;

    private List<Expr.Lambda>? RegisterChainReachedArenaCopyClosures(Expr first)
    {
        if (!ChainReachedClosureArenaCopyEnabled || !EscapingClosureArenaCopyEnabled || !GeneralRcEnabled || first is not Expr.Let)
        {
            return null;
        }

        List<Expr.Let> lets = [];
        Expr current = first;
        while (current is Expr.Let binding)
        {
            lets.Add(binding);
            current = binding.Body;
        }

        if (lets.Count < 2 || current is Expr.Lambda)
        {
            return null;
        }

        HashSet<string> reached = FreeVars(current, new HashSet<string>(StringComparer.Ordinal));
        List<Expr.Lambda> closures = [];
        for (int index = lets.Count - 1; index >= 0; index--)
        {
            Expr.Let binding = lets[index];
            if (!reached.Remove(binding.Name))
            {
                continue;
            }

            reached.UnionWith(FreeVars(binding.Value, new HashSet<string>(StringComparer.Ordinal)));
            if (binding.Value is Expr.Lambda closure)
            {
                closures.Add(closure);
            }
            else if (ChainReachedBranchClosureArenaCopyEnabled)
            {
                CollectBranchLambdas(binding.Value, closures, 0);
            }
        }

        CountUp(_escapingArenaCopyClosures, closures);
        return closures;
    }

    // A chain's let bound to a conditional or a match whose arms are closure literals
    // (`let h = if flag then given (y) -> tag + y else given (y) -> y + tag`) holds whichever arm ran,
    // and escapes as a let bound to a closure literal does: the arms' literals are registered
    // alike (GRC_NO_CHAINREACHEDBRANCHCLOSUREARENACOPY).
    private static bool ChainReachedBranchClosureArenaCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CHAINREACHEDBRANCHCLOSUREARENACOPY") is null;

    private static void CollectBranchLambdas(Expr expression, List<Expr.Lambda> closures, int depth)
    {
        if (depth > 16)
        {
            return;
        }

        switch (expression)
        {
            case Expr.Lambda lambda when depth > 0:
                closures.Add(lambda);
                break;
            case Expr.If conditional:
                CollectBranchLambdas(conditional.Then, closures, depth + 1);
                CollectBranchLambdas(conditional.Else, closures, depth + 1);
                break;
            case Expr.Match match:
                foreach (MatchCase matchCase in match.Cases)
                {
                    CollectBranchLambdas(matchCase.Body, closures, depth + 1);
                }

                break;
            case Expr.Call call when depth > 0 && ChainReachedArmCallArgumentArenaCopyEnabled:
                CollectCallArgumentLambdas(call, closures);
                break;
        }
    }

    // An arm that is a call taking a closure literal (`thunk(given (s) -> s + tag)("t" + tag)`) may
    // return a closure keeping the literal, which then escapes with the let as an arm's literal
    // does: the literal was left borrowing the counted owners it captures, so they were kept for the
    // rest of the program. It is registered alike, its captures copied into the arena
    // (GRC_NO_CHAINREACHEDARMCALLARGUMENTARENACOPY).
    private static bool ChainReachedArmCallArgumentArenaCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CHAINREACHEDARMCALLARGUMENTARENACOPY") is null;

    private static void CollectCallArgumentLambdas(Expr.Call call, List<Expr.Lambda> closures)
    {
        Expr current = call;
        while (current is Expr.Call application)
        {
            if (application.Arg is Expr.Lambda argument)
            {
                closures.Add(argument);
            }

            current = application.Func;
        }
    }

    private void UnregisterChainReachedArenaCopyClosures(List<Expr.Lambda>? closures)
    {
        if (closures is not null)
        {
            CountDown(_escapingArenaCopyClosures, closures);
        }
    }

    private (List<Expr.Lambda> Closures, List<Expr.Lambda> Elements)? RegisterEscapingArenaCopyClosures(Expr terminal)
    {
        if (!EscapingClosureArenaCopyEnabled || !GeneralRcEnabled)
        {
            return null;
        }

        List<Expr.Lambda> closures = [];
        List<Expr.Lambda> elements = [];
        CollectEscapingTerminalLambdas(terminal, closures, 0, elements);
        CountUp(_escapingArenaCopyClosures, closures);
        CountUp(_escapingAggregateElementClosures, elements);
        return (closures, elements);
    }

    private static void CountUp(Dictionary<Expr.Lambda, int> counts, List<Expr.Lambda> closures)
    {
        foreach (Expr.Lambda closure in closures)
        {
            counts[closure] = counts.GetValueOrDefault(closure) + 1;
        }
    }

    private static void CountDown(Dictionary<Expr.Lambda, int> counts, List<Expr.Lambda> closures)
    {
        foreach (Expr.Lambda closure in closures)
        {
            int remaining = counts[closure] - 1;
            if (remaining == 0)
            {
                counts.Remove(closure);
            }
            else
            {
                counts[closure] = remaining;
            }
        }
    }

    private static void CollectEscapingTerminalLambdas(Expr expression, List<Expr.Lambda> closures, int depth, List<Expr.Lambda>? elementClosures = null, bool inAggregate = false)
    {
        if (depth > 16)
        {
            return;
        }

        switch (expression)
        {
            case Expr.Lambda lambda:
                closures.Add(lambda);
                if (inAggregate)
                {
                    elementClosures?.Add(lambda);
                }

                break;
            case Expr.Let let:
                CollectEscapingTerminalLambdas(let.Body, closures, depth + 1, elementClosures, inAggregate);
                break;
            case Expr.LetRecursive recursive:
                CollectEscapingTerminalLambdas(recursive.Body, closures, depth + 1, elementClosures, inAggregate);
                break;
            case Expr.If conditional:
                CollectEscapingTerminalLambdas(conditional.Then, closures, depth + 1, elementClosures, inAggregate);
                CollectEscapingTerminalLambdas(conditional.Else, closures, depth + 1, elementClosures, inAggregate);
                break;
            case Expr.Match match:
                foreach (MatchCase matchCase in match.Cases)
                {
                    CollectEscapingTerminalLambdas(matchCase.Body, closures, depth + 1, elementClosures, inAggregate);
                }

                break;
            default:
                CollectEscapingAggregateElementLambdas(expression, closures, depth, elementClosures);
                break;
        }
    }

    private static bool EscapingAggregateClosureCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ESCAPINGAGGREGATECLOSURECOPY") is null;

    // A closure literal that is an element of an aggregate literal the chain returns (a cons, list,
    // tuple or record literal, nested) escapes with it as a terminal closure does
    // (GRC_NO_ESCAPINGAGGREGATECLOSURECOPY).
    private static void CollectEscapingAggregateElementLambdas(Expr expression, List<Expr.Lambda> closures, int depth, List<Expr.Lambda>? elementClosures)
    {
        if (!EscapingAggregateClosureCopyEnabled)
        {
            return;
        }

        IEnumerable<Expr> elements = expression switch
        {
            Expr.Cons cons => [cons.Head, cons.Tail],
            Expr.ListLit list => list.Elements,
            Expr.TupleLit tuple => tuple.Elements,
            Expr.RecordLit record => record.Fields.Select(field => field.Value),
            _ => [],
        };
        foreach (Expr element in elements)
        {
            CollectEscapingTerminalLambdas(element, closures, depth + 1, elementClosures, inAggregate: true);
        }
    }

    // A let bound to an aggregate literal that the chain's result returns as an element of an
    // aggregate literal (`let fs = [given (k) -> renderAll(trees) + k] in (renderAll(trees), fs)`)
    // escapes with it: the closures among its elements copy their captures as a returned
    // aggregate's do (GRC_NO_ESCAPINGLETAGGREGATECLOSURECOPY).
    private (int Temp, TypeRef Type) LowerEscapingLetAggregate(Expr.Let let, LoweredValueRequest request)
    {
        List<Expr.Lambda> closures = [];
        List<Expr.Lambda> elements = [];
        if (Environment.GetEnvironmentVariable("GRC_NO_ESCAPINGLETAGGREGATECLOSURECOPY") is null
            && EscapingClosureArenaCopyEnabled
            && GeneralRcEnabled
            && let.Value is Expr.Cons or Expr.ListLit or Expr.TupleLit or Expr.RecordLit
            && TerminalReturnsBinding(let.Body, let.Name, 0))
        {
            CollectEscapingAggregateElementLambdas(let.Value, closures, 0, elements);
        }

        CountUp(_escapingArenaCopyClosures, elements);
        CountUp(_escapingAggregateElementClosures, elements);
        try
        {
            return LowerExpr(let.Value, request).AsPair();
        }
        finally
        {
            CountDown(_escapingArenaCopyClosures, elements);
            CountDown(_escapingAggregateElementClosures, elements);
        }
    }

    // Whether the chain's result is the binding, or an aggregate literal holding it, through lets
    // that do not rebind its name, conditionals and match arms.
    private static bool TerminalReturnsBinding(Expr expression, string name, int depth)
    {
        if (depth > 16)
        {
            return false;
        }

        return expression switch
        {
            Expr.Var variable => string.Equals(variable.Name, name, StringComparison.Ordinal),
            Expr.Let let => !string.Equals(let.Name, name, StringComparison.Ordinal) && TerminalReturnsBinding(let.Body, name, depth + 1),
            Expr.If conditional => TerminalReturnsBinding(conditional.Then, name, depth + 1) || TerminalReturnsBinding(conditional.Else, name, depth + 1),
            Expr.Match match => match.Cases.Any(matchCase => TerminalReturnsBinding(matchCase.Body, name, depth + 1)),
            Expr.Cons cons => TerminalReturnsBinding(cons.Head, name, depth + 1) || TerminalReturnsBinding(cons.Tail, name, depth + 1),
            Expr.ListLit list => list.Elements.Any(element => TerminalReturnsBinding(element, name, depth + 1)),
            Expr.TupleLit tuple => tuple.Elements.Any(element => TerminalReturnsBinding(element, name, depth + 1)),
            Expr.RecordLit record => record.Fields.Any(field => TerminalReturnsBinding(field.Value, name, depth + 1)),
            _ => false,
        };
    }

    // A capture bound to a let whose counted value the function holds in a general reference-counted
    // owned slot (a call result: `let trees = build(n)`): the slot's release at the end of the scope
    // was withdrawn because the escaping closure aliases the value, so the value was never released.
    // The closure stores a complete arena copy instead, whose copier call lifetime placement does
    // not take for an alias of the value, and the slot is released as for any other value
    // (GRC_NO_ESCAPINGOWNEDSLOTCAPTURECOPY). A counted closure is copied with its environment,
    // running the twin of its label (Lowering.ArenaClosureTwin.cs). Only for a closure that is an
    // element of the returned aggregate: a closure that is the result itself has its capture field
    // demoted right before the return (Lowering.ReturnedClosureCaptureDemote.cs).
    private TypeRef? EscapingOwnedSlotCaptureType(string capture)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_ESCAPINGOWNEDSLOTCAPTURECOPY") is not null
            || !EscapingAggregateClosureCopyEnabled
            || Lookup(capture) is not { } binding
            || binding switch { Binding.Local local => local.Slot, Binding.Scheme scheme => scheme.Slot, _ => -1 } is not (>= 0 and int slot)
            || !_generalRcOwnedSlots.Exists(owned => !owned.Predecessor && owned.Loop is null && (owned.Slot == slot || IsCopyOfSlot(slot, owned.Slot))))
        {
            return null;
        }

        TypeRef type = Prune(binding.Type);
        if (ContainsUnresolvedLayoutType(type, []) || CanArenaReset(type))
        {
            return null;
        }

        return type is TypeRef.TFun
            ? (ArenaClosureTwinEnabled && !HasFreeTypeVariables(type) ? type : null)
            : (ArenaDeepCopyCoversValue(type) || ArenaCopySharesNothingValue(type) ? type : null);
    }

    // Whether every store into the binding's slot stores a value loaded from the owned slot.
    private bool IsCopyOfSlot(int slot, int ownedSlot)
    {
        List<IrInst.StoreLocal> stores = [.. _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == slot)];
        return stores.Count > 0
            && stores.TrueForAll(store => DefinitionOf(store.Source) is IrInst.LoadLocal { Slot: int source } && source == ownedSlot);
    }

    // The arena copy of the slot's value, counted or not, so that the closure's environment holds
    // nothing of the slot's value; the empty value 0 is stored as the constant.
    private int EmitOwnedSlotCaptureArenaCopy(int captureTemp, TypeRef type)
    {
        int resultSlot = NewLocal();
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreLocal(resultSlot, zeroTemp));
        string doneLabel = NewLabel("rc_owned_slot_capture_copy_done");
        int presentTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(presentTemp, captureTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, doneLabel));
        int copyStart = _inst.Count;
        int copyTemp = type is TypeRef.TFun
            ? EmitArenaClosureCaptureCopy(captureTemp, type)
            : EmitSharesNothingArenaCopy(captureTemp, type);
        NoteCopierCallsResultIndependent(copyStart, captureTemp);
        Emit(new IrInst.StoreLocal(resultSlot, copyTemp));
        Emit(new IrInst.Label(doneLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        return resultTemp;
    }

    // The copier calls emitted since the index build their results from nothing of the source.
    private void NoteCopierCallsResultIndependent(int start, int sourceTemp)
    {
        for (int index = start; index < _inst.Count; index++)
        {
            if (_inst[index] is IrInst.CallClosure { ArgTemp: int closureArgument } && closureArgument == sourceTemp
                || _inst[index] is IrInst.CallKnown { ArgTemp: int knownArgument } && knownArgument == sourceTemp)
            {
                _resultIndependentArgumentCalls.Add(_inst[index]);
            }
        }
    }

    // The arena copy of a counted capture of a registered closure that stays in the arena.
    private bool TryCopyEscapingCaptureIntoArena(Expr.Lambda lambda, string capture, int captureTemp, LoweredValueRequest request, out int copyTemp)
    {
        if (TryCopyMatchedPartCapture(lambda, capture, captureTemp, request, out copyTemp))
        {
            return true;
        }

        copyTemp = captureTemp;
        bool copiesEveryCapture = _escapingArenaCopyClosures.ContainsKey(lambda);
        if (!copiesEveryCapture && !_closureCopyClosures.ContainsKey(lambda)
            || request.EmitsRuntime(LoweredValueRuntimeRepresentation.Closure))
        {
            return false;
        }

        if (_escapingAggregateElementClosures.ContainsKey(lambda)
            && LookupOwnedValue(capture) is null or { RuntimeManaged: false, IsResource: false, IsResourceBearing: false }
            && EscapingOwnedSlotCaptureType(capture) is { } slotType)
        {
            copyTemp = EmitOwnedSlotCaptureArenaCopy(captureTemp, slotType);
            return true;
        }

        if (LookupOwnedValue(capture) is not
            {
                RuntimeManaged: true,
                IsResource: false,
                IsResourceBearing: false,
                IsDropped: false,
                Type: { } ownedType,
            } owner
            || owner.FrameDepth != _lambdaDepth)
        {
            return false;
        }

        // A counted closure is copied with its environment, running the twin of its label.
        if (CanArenaCopyCapturedClosure(owner))
        {
            HideArenaCopiedCapture(lambda, owner);
            NoteArenaCopiedClosureOwner(lambda, owner);
            copyTemp = EmitArenaClosureCaptureCopy(captureTemp, Prune(ownedType));
            return true;
        }

        return copiesEveryCapture && TryCopyEscapingOwnerIntoArena(lambda, owner, captureTemp, Prune(ownedType), out copyTemp);
    }

    private bool TryCopyEscapingOwnerIntoArena(Expr.Lambda lambda, OwnershipInfo owner, int captureTemp, TypeRef type, out int copyTemp)
    {
        copyTemp = captureTemp;
        if (ArenaDeepCopyCoversValue(type))
        {
            HideArenaCopiedCapture(lambda, owner);
            copyTemp = EmitDeepCopyBehindRelease(captureTemp, type);
            return true;
        }

        // Under the aggregate rule's switch, a value of a self-recursive type is copied by the copy
        // sharing nothing with it.
        if (!EscapingAggregateClosureCopyEnabled
            || ContainsUnresolvedLayoutType(type, [])
            || !ArenaCopySharesNothingValue(type))
        {
            return false;
        }

        HideArenaCopiedCapture(lambda, owner);
        copyTemp = EmitSharesNothingArenaCopy(captureTemp, type);
        return true;
    }

    // The closure owners a registered closure stored arena copies of: they stay with their scope.
    private readonly Dictionary<Expr.Lambda, HashSet<OwnershipInfo>> _arenaCopiedClosureOwners = new(ReferenceEqualityComparer.Instance);

    // Closures escaping as a let's own value or an arena result, registered for the copy of the
    // counted closures they capture only.
    private readonly Dictionary<Expr.Lambda, int> _closureCopyClosures = new(ReferenceEqualityComparer.Instance);

    private void NoteArenaCopiedClosureOwner(Expr.Lambda lambda, OwnershipInfo owner)
    {
        if (!_arenaCopiedClosureOwners.TryGetValue(lambda, out HashSet<OwnershipInfo>? owners))
        {
            owners = new HashSet<OwnershipInfo>(ReferenceEqualityComparer.Instance);
            _arenaCopiedClosureOwners.Add(lambda, owners);
        }

        owners.Add(owner);
    }

    private bool IsArenaCopiedClosureOwner(Expr.Lambda lambda, OwnershipInfo owner)
        => _arenaCopiedClosureOwners.TryGetValue(lambda, out HashSet<OwnershipInfo>? owners) && owners.Contains(owner);

    // A closure escaping as a let's own value or an arena result copies the counted closures it
    // captures as a let chain's result closure does.
    private T WithEscapingArenaClosureCopies<T>(Expr escaping, Func<T> lower)
    {
        List<Expr.Lambda> closures = [];
        if (ArenaClosureTwinEnabled && GeneralRcEnabled)
        {
            CollectEscapingTerminalLambdas(escaping, closures, 0);
        }

        foreach (Expr.Lambda closure in closures)
        {
            _closureCopyClosures[closure] = _closureCopyClosures.GetValueOrDefault(closure) + 1;
        }

        try
        {
            return lower();
        }
        finally
        {
            foreach (Expr.Lambda closure in closures)
            {
                int remaining = _closureCopyClosures[closure] - 1;
                if (remaining == 0)
                {
                    _closureCopyClosures.Remove(closure);
                }
                else
                {
                    _closureCopyClosures[closure] = remaining;
                }
            }
        }
    }
}
