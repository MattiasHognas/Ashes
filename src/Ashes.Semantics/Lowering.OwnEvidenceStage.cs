using Ashes.Frontend;

namespace Ashes.Semantics;

// A constrained recursive function calls itself with the evidence it was given
// (`let recursive levels n = .. levels(n - 1) ..` with an `x + x` of an open type inside is
// `levels(evidence)(n - 1)` in the body of the stage that takes `n`). The stage that call asks for
// is the closure already running: the same code over the same environment. Asking for it again
// built a counted closure at every level when the function captures an owned value of its scope,
// with its environment and the counted copy of the function's own name, and a level whose result is
// an arena closure cannot release it: the result may read that environment. The call goes to the
// running stage itself, as a recursive function without evidence calls its own name, over the
// environment the caller keeps alive for this very call (GRC_NO_OWNEVIDENCESTAGE).
public sealed partial class Lowering
{
    // The stages whose environment is read back whole by their own body: every capture stays in it.
    private readonly HashSet<string> _ownEvidenceStageLabels = new(StringComparer.Ordinal);

    private (int, TypeRef)? TryLowerOwnEvidenceStageCall(
        Expr.Call call,
        Expr rootExpression,
        List<Expr> arguments,
        LoweredValueRequest request)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_OWNEVIDENCESTAGE") is not null
            || !GeneralRcEnabled
            || _inCoroutineBody
            || rootExpression is not Expr.Var function)
        {
            return null;
        }

        int evidenceCount = arguments.TakeWhile(argument => argument is Expr.Var name && _traitDictionaryParameterMetadata.ContainsKey(name.Name)).Count();
        if (evidenceCount == 0
            || evidenceCount == arguments.Count
            || RunningStageOfOwnEvidence(function, arguments, evidenceCount) is not { } running
            || AppliedStageType(Lookup(function.Name)!.Type, evidenceCount) is not { } stageType)
        {
            return null;
        }

        // The stage's own name is no hover target: the call shows the function the source names.
        Binding written = Lookup(function.Name)!;
        RecordVariableReadHover(function, written, written.Type);

        string name = $"__own_evidence_stage_{running.Label}";
        Expr applied = new Expr.Var(name);
        AstSpans.Set(applied, GetSpan(rootExpression));
        for (int index = evidenceCount; index < arguments.Count; index++)
        {
            applied = new Expr.Call(applied, arguments[index]);
            AstSpans.Set(applied, GetSpan(call));
        }

        if (arguments.Count == evidenceCount + 1 && OpenClosureSelfCallAsksEnabled && ReturnsLambda(running.Lambda.Body, []))
        {
            NameClosureResult(stageType);
        }

        _ownEvidenceStageLabels.Add(running.Label);
        _scopes.Push(_scopes.Peek().SetItem(name, new Binding.Self(running.Label, stageType, running.Captures.Count * 8)));
        try
        {
            return LowerCall((Expr.Call)applied, request);
        }
        finally
        {
            _scopes.Pop();
        }
    }

    // Whether a branch of the body returns a lambda, written there or bound to the name it returns:
    // the function's result is a function then, which a self-call met before the end of the body
    // cannot read off its type yet.
    private static bool ReturnsLambda(Expr body, HashSet<string> lambdas)
    {
        while (true)
        {
            switch (body)
            {
                case Expr.Lambda:
                    return true;
                case Expr.Var name:
                    return lambdas.Contains(name.Name);
                case Expr.Let let:
                    lambdas = [.. lambdas];
                    if (let.Value is not Expr.Lambda || !lambdas.Add(let.Name))
                    {
                        lambdas.Remove(let.Name);
                    }

                    body = let.Body;
                    continue;
                case Expr.If branch:
                    return ReturnsLambda(branch.Then, lambdas) || ReturnsLambda(branch.Else, lambdas);
                case Expr.Match match:
                    return match.Cases.Any(arm => ReturnsLambda(arm.Body, [.. lambdas.Where(name => !PatternBinds(arm.Pattern, name))]));
                default:
                    return false;
            }
        }
    }

    private void NameClosureResult(TypeRef stageType)
    {
        TypeRef.TFun closure = new(NewTypeVar(), NewTypeVar()) { Row = NewTypeVar() };
        if (Prune(stageType) is TypeRef.TVar)
        {
            Unify(stageType, new TypeRef.TFun(NewTypeVar(), closure) { Row = NewTypeVar() });
        }
        else if (Prune(stageType) is TypeRef.TFun { Ret: var result } && Prune(result) is TypeRef.TVar)
        {
            Unify(result, closure);
        }
    }

    // The type left once the evidence is applied: a function, or a variable the call makes one while
    // the body that decides it is still being lowered.
    private TypeRef? AppliedStageType(TypeRef type, int evidenceCount)
    {
        for (int index = 0; index < evidenceCount; index++)
        {
            if (Prune(type) is TypeRef.TVar)
            {
                Unify(type, new TypeRef.TFun(NewTypeVar(), NewTypeVar()) { Row = NewTypeVar() });
            }

            if (Prune(type) is not TypeRef.TFun function)
            {
                return null;
            }

            type = function.Ret;
        }

        return Prune(type) is TypeRef.TFun or TypeRef.TVar ? type : null;
    }

    // The stage running when the call names the function it belongs to and hands every evidence
    // parameter on unchanged; null when the call asks for another stage. The evidence stages are the
    // only ones before the running one: behind a parameter of the source the closure asked for
    // differs from the running one in what it captured.
    private AdoptionStageFrame? RunningStageOfOwnEvidence(Expr.Var function, List<Expr> arguments, int evidenceCount)
    {
        int first = _adoptionStageStack.Count - 1 - evidenceCount;
        if (first < 0
            || Lookup(function.Name) is not { } binding
            || !_selfCaptureLabels.TryGetValue(binding, out string? selfLabel)
            || !string.Equals(_adoptionStageStack[first].Label, selfLabel, StringComparison.Ordinal))
        {
            return null;
        }

        for (int index = 0; index < evidenceCount; index++)
        {
            Expr.Lambda stage = _adoptionStageStack[first + index].Lambda;
            if (!string.Equals(stage.ParamName, ((Expr.Var)arguments[index]).Name, StringComparison.Ordinal)
                || !TryGetTcoLambdaContinuation(stage.Body, out Expr.Lambda next)
                || !ReferenceEquals(next, _adoptionStageStack[first + index + 1].Lambda))
            {
                return null;
            }
        }

        AdoptionStageFrame running = _adoptionStageStack[^1];
        return running is { CannotCarry: false, Lambda.Body: not Expr.Lambda } ? running : null;
    }
}
