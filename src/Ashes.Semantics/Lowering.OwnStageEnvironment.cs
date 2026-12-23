using Ashes.Frontend;

namespace Ashes.Semantics;

// A curried recursive function that captures an owned value of its scope
// (`let recursive total n x = .. base .. total(n - 1)(x) ..`) calls itself through its stages: the
// closure over the new `n` is built on the counted heap, with a reference of `base` and a counted
// copy of the function's own name, and applied to `x`. Those facts are only settled once the
// function is lowered, so the call inside it released none of it; and where the result is of an open
// type or a closure, it may read the stage, which no level can release then. The stage is the
// code already running over the same environment with other arguments in it, so the call builds that
// environment in its arena, out of the one it runs in, and goes to the running stage itself. What it
// borrows, the environment of the running stage keeps alive for the whole call. Only arguments
// that own nothing go into it: a scalar, or the evidence the function was given
// (GRC_NO_OWNSTAGEENVIRONMENT).
public sealed partial class Lowering
{
    private (int, TypeRef)? TryLowerOwnStageEnvironmentCall(
        Expr.Call call,
        Expr rootExpression,
        List<Expr> arguments,
        LoweredValueRequest request)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_OWNSTAGEENVIRONMENT") is not null
            || !GeneralRcEnabled
            || _inCoroutineBody
            || rootExpression is not Expr.Var function
            || RunningStagesOfOwnCall(function, arguments) is not { } stages)
        {
            return null;
        }

        AdoptionStageFrame running = stages[^1];
        int cursorSlot = NewLocal();
        int endSlot = NewLocal();
        Emit(new IrInst.SaveArenaState(cursorSlot, endSlot));
        TypeRef stageType = Lookup(function.Name)!.Type;
        Dictionary<string, int> replaced = new(StringComparer.Ordinal);
        for (int index = 0; index < stages.Count - 1; index++)
        {
            TypeRef.TFun applied = AsFunctionType(stageType);
            if (!IsOwnEvidenceArgument(stages[index], arguments[index]))
            {
                replaced[stages[index].Lambda.ParamName] = LowerCallArgumentValue(rootExpression, arguments, index, applied).Temp;
            }

            stageType = applied.Ret;
        }

        int environmentSlot = BuildOwnStageEnvironment(running, replaced);
        if (arguments.Count == stages.Count && OpenClosureSelfCallAsksEnabled && ReturnsLambda(running.Lambda.Body, []))
        {
            NameClosureResult(stageType);
        }

        _ownEvidenceStageLabels.Add(running.Label);
        string name = $"__own_stage_{running.Label}";
        Expr stageCall = ApplyRemainingArguments(call, rootExpression, name, arguments, stages.Count - 1);
        _scopes.Push(_scopes.Peek().SetItem(name, new Binding.Self(running.Label, stageType, running.Captures.Count * 8, EnvSlot: environmentSlot)));
        (int Temp, TypeRef Type) result;
        try
        {
            result = LowerCall((Expr.Call)stageCall, request);
        }
        finally
        {
            _scopes.Pop();
        }

        if (CanArenaReset(Prune(result.Type)))
        {
            int preRestoreEndSlot = NewLocal();
            Emit(new IrInst.RestoreArenaState(cursorSlot, endSlot, preRestoreEndSlot));
            Emit(new IrInst.ReclaimArenaChunks(endSlot, preRestoreEndSlot));
        }

        return result;
    }

    // The running stage's environment with the new arguments in it, in the arena; the slot holding it.
    private int BuildOwnStageEnvironment(AdoptionStageFrame running, Dictionary<string, int> replaced)
    {
        int environmentTemp = NewTemp();
        Emit(new IrInst.Alloc(environmentTemp, running.Captures.Count * 8));
        for (int index = 0; index < running.Captures.Count; index++)
        {
            if (!replaced.TryGetValue(running.Captures[index], out int valueTemp))
            {
                valueTemp = NewTemp();
                Emit(new IrInst.LoadEnv(valueTemp, index));
            }

            Emit(new IrInst.StoreMemOffset(environmentTemp, index * 8, valueTemp));
        }

        int environmentSlot = NewLocal();
        Emit(new IrInst.StoreLocal(environmentSlot, environmentTemp));
        return environmentSlot;
    }

    private static Expr ApplyRemainingArguments(Expr.Call call, Expr rootExpression, string name, List<Expr> arguments, int first)
    {
        Expr applied = new Expr.Var(name);
        AstSpans.Set(applied, GetSpan(rootExpression));
        for (int index = first; index < arguments.Count; index++)
        {
            applied = new Expr.Call(applied, arguments[index]);
            AstSpans.Set(applied, GetSpan(call));
        }

        return applied;
    }

    private TypeRef.TFun AsFunctionType(TypeRef type)
    {
        if (Prune(type) is TypeRef.TVar)
        {
            Unify(type, new TypeRef.TFun(NewTypeVar(), NewTypeVar()) { Row = NewTypeVar() });
        }

        return (TypeRef.TFun)Prune(type);
    }

    // The stages from the function's first to the running one, when the call names that function,
    // applies it at least as far as the running stage and puts nothing owned into its environment.
    // Null as well when no stage of it would be counted: nothing it captures is owned outside.
    private List<AdoptionStageFrame>? RunningStagesOfOwnCall(Expr.Var function, List<Expr> arguments)
    {
        if (Lookup(function.Name) is not { } binding
            || !_selfCaptureLabels.TryGetValue(binding, out string? selfLabel))
        {
            return null;
        }

        int first = _adoptionStageStack.FindLastIndex(stage => string.Equals(stage.Label, selfLabel, StringComparison.Ordinal));
        List<AdoptionStageFrame> stages = first < 0 ? [] : _adoptionStageStack.GetRange(first, _adoptionStageStack.Count - first);
        if (stages.Count < 2
            || arguments.Count < stages.Count
            || stages[^1] is not { CannotCarry: false, Lambda.Body: not Expr.Lambda } running
            || AdoptionRecordsOf(running.Label).Count > 0
            || stages.Select(stage => stage.Lambda.ParamName).Distinct(StringComparer.Ordinal).Count() != stages.Count
            || !running.Captures.Any(CapturesOuterOwner)
            || !IsFunctionSpine(Lookup(function.Name)!.Type, stages.Count - 1))
        {
            return null;
        }

        for (int index = 0; index < stages.Count - 1; index++)
        {
            if (!TryGetTcoLambdaContinuation(stages[index].Lambda.Body, out Expr.Lambda next)
                || !ReferenceEquals(next, stages[index + 1].Lambda)
                || !(IsOwnEvidenceArgument(stages[index], arguments[index]) || IsScalarParameter(stages[index])))
            {
                return null;
            }
        }

        return stages;
    }

    // Whether the type is, or can still become, a function of that many arguments.
    private bool IsFunctionSpine(TypeRef type, int argumentCount)
    {
        for (int index = 0; index < argumentCount; index++)
        {
            switch (Prune(type))
            {
                case TypeRef.TVar:
                    return true;
                case TypeRef.TFun function:
                    type = function.Ret;
                    break;
                default:
                    return false;
            }
        }

        return Prune(type) is TypeRef.TVar or TypeRef.TFun;
    }

    private bool CapturesOuterOwner(string capture)
        => LookupOwnedValue(capture) is { RuntimeManaged: true } owner && owner.FrameDepth < _lambdaDepth;

    private bool IsOwnEvidenceArgument(AdoptionStageFrame stage, Expr argument)
        => _traitDictionaryParameterMetadata.ContainsKey(stage.Lambda.ParamName)
            && argument is Expr.Var evidence
            && string.Equals(evidence.Name, stage.Lambda.ParamName, StringComparison.Ordinal);

    private bool IsScalarParameter(AdoptionStageFrame stage)
        => !_traitDictionaryParameterMetadata.ContainsKey(stage.Lambda.ParamName)
            && Prune(stage.ParameterType) is not TypeRef.TVar
            && CanArenaReset(Prune(stage.ParameterType));
}
