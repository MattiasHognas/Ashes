using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // For every registered function, the parameters its result holds nothing of: no returning path
    // builds its value from the parameter or a part of it (a pattern binding, a let binding of a
    // value that may hold either), stores one into what it builds, captures one in a closure it
    // returns, or hands one to a callee whose result may hold it. Computed as a greatest fixpoint, so
    // a recursive call keeps the property it has. Anything the walk does not recognize holds the
    // parameter, so the table only ever errs towards "may hold".
    private readonly Dictionary<FuncKey, HashSet<string>> _maResultHoldsNothingOf = new();

    // Calls whose result holds nothing of their argument (see CallResultHoldsNothingOfArgument):
    // lifetime placement does not count such a call's result as an alias of an owner it was given
    // (`GRC_NO_RESULTHOLDSNOTHINGCALL`).
    private readonly ResultIndependentCallSet _resultIndependentArgumentCalls = new();

    private static bool ResultHoldsNothingCallRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_RESULTHOLDSNOTHINGCALL") is null;

    private void ComputeResultHoldsNothingOf()
    {
        _maResultHoldsNothingOf.Clear();
        if (!ResultHoldsNothingCallRuleEnabled)
        {
            return;
        }

        foreach ((FuncKey key, (List<string> parameters, _)) in _maFuncs)
        {
            if (!_maNestedRecursive.ContainsKey(key))
            {
                _maResultHoldsNothingOf[key] = new HashSet<string>(parameters, StringComparer.Ordinal);
            }
        }

        // An answer only changes with those of the callees the walk asked about, so a function is
        // walked again when one of them lost a parameter. The table only shrinks, and a smaller one
        // never answers fewer parameters away: whatever the order, the walks end at the same table.
        Dictionary<FuncKey, HashSet<FuncKey>> askedBy = [];
        Queue<FuncKey> pending = new(_maResultHoldsNothingOf.Keys);
        HashSet<FuncKey> queued = [.. pending];
        while (pending.TryDequeue(out FuncKey key))
        {
            _ = queued.Remove(key);
            _resultHoldsNothingAsked = [];
            bool changed = DropParametersResultMayHold(key);
            foreach (FuncKey callee in _resultHoldsNothingAsked)
            {
                if (!askedBy.TryGetValue(callee, out HashSet<FuncKey>? callers))
                {
                    callers = [];
                    askedBy.Add(callee, callers);
                }

                _ = callers.Add(key);
            }

            if (changed && askedBy.TryGetValue(key, out HashSet<FuncKey>? dependents))
            {
                foreach (FuncKey caller in dependents.Where(queued.Add))
                {
                    pending.Enqueue(caller);
                }
            }
        }

        _resultHoldsNothingAsked = null;
    }

    // The functions whose entry the walks of one function read, while the table is computed.
    private HashSet<FuncKey>? _resultHoldsNothingAsked;

    private bool DropParametersResultMayHold(FuncKey key)
    {
        HashSet<string> holdsNothing = _maResultHoldsNothingOf[key];
        Expr body = _maFuncs[key].Body;
        IReadOnlyDictionary<string, FuncKey> scope = _maFunctionScopes.GetValueOrDefault(key) ?? NoFunctionScope;
        bool changed = false;
        foreach (string parameter in holdsNothing.ToList())
        {
            if (MayHold(body, new HashSet<string>(StringComparer.Ordinal) { parameter }, scope, 0))
            {
                holdsNothing.Remove(parameter);
                changed = true;
            }
        }

        return changed;
    }

    // Whether the value of the expression may hold any of the tainted names' values or parts.
    private bool MayHold(Expr expression, HashSet<string> tainted, IReadOnlyDictionary<string, FuncKey> scope, int depth)
    {
        if (depth > 200)
        {
            return true;
        }

        int next = depth + 1;
        switch (expression)
        {
            case Expr.IntLit or Expr.UIntLit or Expr.BigIntLit or Expr.FloatLit or Expr.StrLit or Expr.RuneLit or Expr.BoolLit:
                return false;
            case Expr.Var variable:
                return tainted.Contains(variable.Name);
            case Expr.QualifiedVar qualified:
                return tainted.Contains(qualified.Module);
            case Expr.Lambda lambda:
                return tainted.Any(name => !string.Equals(name, lambda.ParamName, StringComparison.Ordinal)
                    && ExprMentionsName(lambda.Body, name, 0));
            case Expr.Let let:
                return MayHold(let.Body, WithBinders(tainted, [let.Name], MayHold(let.Value, tainted, scope, next)), RemoveFuncNames(scope, [let.Name]), next);
            case Expr.If conditional:
                return MayHold(conditional.Then, tainted, scope, next) || MayHold(conditional.Else, tainted, scope, next);
            case Expr.Match match:
                bool scrutineeHolds = MayHold(match.Value, tainted, scope, next);
                return match.Cases.Any(matchCase =>
                {
                    HashSet<string> binders = PatternBinderNames(matchCase.Pattern);
                    return MayHold(matchCase.Body, WithBinders(tainted, binders, scrutineeHolds), RemoveFuncNames(scope, binders), next);
                });
            case Expr.TupleLit tuple:
                return tuple.Elements.Any(element => MayHold(element, tainted, scope, next));
            case Expr.ListLit list:
                return list.Elements.Any(element => MayHold(element, tainted, scope, next));
            case Expr.Cons cons:
                return MayHold(cons.Head, tainted, scope, next) || MayHold(cons.Tail, tainted, scope, next);
            case Expr.RecordLit record:
                return record.Fields.Any(field => MayHold(field.Value, tainted, scope, next));
            case Expr.RecordUpdate update:
                return MayHold(update.Target, tainted, scope, next)
                    || update.Updates.Any(field => MayHold(field.Value, tainted, scope, next));
            case Expr.Equal or Expr.NotEqual or Expr.LessThan or Expr.GreaterThan or Expr.LessOrEqual
                or Expr.GreaterOrEqual or Expr.LogicalAnd or Expr.LogicalOr or Expr.LogicalNot:
                return false;
            case Expr.Add or Expr.Subtract or Expr.Multiply or Expr.Divide or Expr.Modulo:
                return !EnumerateChildren(expression).Any(IsFreshResultOperatorLiteral)
                    && EnumerateChildren(expression).Any(child => MayHold(child, tainted, scope, next));
            case Expr.Call:
                return CallMayHold(expression, tainted, scope, next);
            default:
                return true;
        }
    }

    // A non-empty string or number literal operand fixes an operator to the built-in concatenation or
    // arithmetic, whose result is a new value holding neither operand.
    private static bool IsFreshResultOperatorLiteral(Expr operand)
        => operand is Expr.IntLit or Expr.FloatLit or Expr.StrLit { Value.Length: > 0 };

    private static HashSet<string> WithBinders(HashSet<string> tainted, IEnumerable<string> binders, bool bindersHold)
    {
        HashSet<string> result = new(tainted, StringComparer.Ordinal);
        foreach (string binder in binders)
        {
            if (bindersHold)
            {
                result.Add(binder);
            }
            else
            {
                result.Remove(binder);
            }
        }

        return result;
    }

    private bool CallMayHold(Expr expression, HashSet<string> tainted, IReadOnlyDictionary<string, FuncKey> scope, int depth)
    {
        List<Expr> arguments = [];
        Expr root = CollectCallArgs(expression, arguments);
        bool[] argumentHolds = [.. arguments.Select(argument => MayHold(argument, tainted, scope, depth))];
        if (!argumentHolds.Any(holds => holds))
        {
            return MayHold(root, tainted, scope, depth);
        }

        if (root is not Expr.Var callee
            || tainted.Contains(callee.Name)
            || _constructorSymbols.ContainsKey(callee.Name)
            || TryResolveFunctionKey(root, callee.Name, scope) is not { } key
            || !_maFuncs.TryGetValue(key, out var info)
            || arguments.Count != info.Params.Count
            || !_maResultHoldsNothingOf.TryGetValue(key, out HashSet<string>? holdsNothing))
        {
            return true;
        }

        _ = _resultHoldsNothingAsked?.Add(key);
        for (int index = 0; index < arguments.Count; index++)
        {
            if (argumentHolds[index] && !holdsNothing.Contains(info.Params[index]))
            {
                return true;
            }
        }

        return false;
    }

    // Whether a known function's application to its last argument returns a value holding nothing of
    // that argument, per the table above.
    private bool CallResultHoldsNothingOfArgument(Expr rootExpr, int argumentIndex)
        => ResultHoldsNothingCallRuleEnabled
            && TryResolveKnownFunctionLabel(rootExpr, out string label)
            && _functionKeyByLabel.TryGetValue(label, out FuncKey function)
            && _maFuncs.TryGetValue(function, out var callee)
            && argumentIndex == callee.Params.Count - 1
            && _maResultHoldsNothingOf.TryGetValue(function, out HashSet<string>? holdsNothing)
            && holdsNothing.Contains(callee.Params[argumentIndex]);

    // A dictionary call whose result has no place for a heap value (`assertEqual("3,b,")(t)`, a Unit)
    // holds nothing of its arguments, and no ownership word of the chain hands one over: a stage
    // only borrows the argument it captures, for as long as the stage is read. The stages released
    // behind the call leave the argument's owner alive over a branch, for which lifetime placement
    // gave the call a duplicate that nobody released (GRC_NO_HEAPFREERESULTBORROWS).
    private void MarkArgumentsOfHeapFreeResultBorrowed(List<int> callTemps, TypeRef resultType)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_HEAPFREERESULTBORROWS") is not null
            || !(CanArenaReset(Prune(resultType)) || IsVariantWithoutFields(resultType) || IsScalarFieldVariant(resultType)))
        {
            return;
        }

        foreach (IrInst.CallClosure call in _inst.OfType<IrInst.CallClosure>().Where(call => callTemps.Contains(call.Target)))
        {
            _borrowedArgumentCalls.Add(call);
        }
    }

    // The same for an argument before the last (`assertEqual(t)("3,b,")` with `t` read again): the
    // stage applied to it is called without an ownership word, captures it for the rest of the chain
    // and is released before the owner. The duplicate placement gave the call was released by nobody
    // (GRC_NO_HEAPFREERESULTBORROWSEARLIERARGUMENT).
    private void MarkEarlierArgumentOfHeapFreeResultBorrowed(int stageTemp, TypeRef resultType)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_HEAPFREERESULTBORROWSEARLIERARGUMENT") is null)
        {
            MarkArgumentsOfHeapFreeResultBorrowed([stageTemp], resultType);
        }
    }

    private bool IsVariantWithoutFields(TypeRef type)
        => Prune(type) is TypeRef.TNamedType named
            && named.Symbol.Constructors.Count > 0
            && named.Symbol.Constructors.All(constructor => constructor.Arity == 0);

    private int EmitAppliedClosureCall(
        Expr rootExpr,
        int argumentIndex,
        int closureTemp,
        int argumentTemp,
        bool borrowsOnly,
        int runtimeManagedArgumentFlagTemp,
        bool requestsArenaResult,
        int[]? tupleResultParts)
    {
        int target = NewTemp();
        (KeptOwnerContract Contract, TypeRef ResultType, bool IsLastApplication)? keptOwners = _appliedKeptOwnerContract;
        _appliedKeptOwnerContract = null;
        if (TryEmitUnknownStageCall(target, closureTemp, argumentTemp, borrowsOnly, runtimeManagedArgumentFlagTemp))
        {
            return target;
        }

        bool asksForClosureToo = !requestsArenaResult && tupleResultParts is not { Length: > 0 } && AsksForClosureBesideKeptOwners(keptOwners?.ResultType, tupleResultParts);
        if (asksForClosureToo)
        {
            _closureRequestIdentity = keptOwners?.Contract.Identity;
            tupleResultParts ??= [];
        }
        else if (keptOwners is var (contract, resultType, _) && (!requestsArenaResult || AsksOwnersBesideArenaResult(resultType)) && AsksForKeptOwnersInsteadOfParts(tupleResultParts, contract, resultType))
        {
            runtimeManagedArgumentFlagTemp = EmitKeptOwnerRequestWord(runtimeManagedArgumentFlagTemp, contract, out int cellTemp);
            _keptOwnerRequest = new KeptOwnerRequest(cellTemp, target, contract, resultType, tupleResultParts ?? []);
            tupleResultParts = null;
            _keptOwnerRequestCallTargets.GetOrCreateValue(_inst).Add(target);
        }

        SettleStageOwnersRequest(requestsArenaResult, tupleResultParts);
        EmitClosureCall(target, closureTemp, argumentTemp, borrowsOnly, runtimeManagedArgumentFlagTemp, requestsArenaResult, tupleResultParts);
        KeepStageOwnersForTheCall();
        if (asksForClosureToo && keptOwners is var (closureContract, closureType, _))
        {
            NoteOwnersRequestBesideClosure(target, closureContract, closureType);
            _keptOwnerRequestCallTargets.GetOrCreateValue(_inst).Add(target);
        }

        ReceiveOwnersOfIntermediateClosure(keptOwners?.IsLastApplication ?? true);
        NoteResultIndependentArgumentCall(rootExpr, argumentIndex, target, borrowsOnly);
        NoteClonedStringParameterCall(rootExpr, argumentIndex);
        return target;
    }

    // Records the borrowing call just emitted as one whose result holds nothing of its argument.
    private void NoteResultIndependentArgumentCall(Expr rootExpr, int argumentIndex, int target, bool borrowsOnly)
    {
        if (!borrowsOnly || !CallResultHoldsNothingOfArgument(rootExpr, argumentIndex))
        {
            return;
        }

        for (int index = _inst.Count - 1; index >= 0; index--)
        {
            if (_inst[index] is IrInst.CallClosure call && call.Target == target)
            {
                if (_borrowedArgumentCalls.Contains(call))
                {
                    _resultIndependentArgumentCalls.Add(call);
                }

                return;
            }
        }
    }
}
