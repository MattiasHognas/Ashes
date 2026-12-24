using Ashes.Frontend;

namespace Ashes.Semantics;

// `let recursive fails n = if n <= 0 then [] else Error(str(n)) :: fails(n - 1)`, read as a list of
// results of texts here and of records there: the variable of its result stands in no parameter, and no
// one type serves all its uses (Lowering.ResultVariableUses.cs), so the function's own body has no
// layout for what it answers. It can neither count its cells nor release what they hold, while its
// callers know the type and take a copy. Such a function is copied like one whose result's layout a
// parameter settles (Lowering.GenericTypeCopies.cs), but once for each type its result is used at:
// the result's type stands behind the parameters' in the key, in what the discovery pass proves of a
// call, and in what the copy is pinned to (GRC_NO_OPENRESULTTYPECOPIES).
public sealed partial class Lowering
{
    private static bool OpenResultTypeCopiesEnabled
        => FunctionResultVariablePinEnabled && Environment.GetEnvironmentVariable("GRC_NO_OPENRESULTTYPECOPIES") is null;

    // The variables bindings' types still held when they were generalized: a variable some one type
    // stood for inside the binding is not among them.
    private readonly HashSet<int> _variablesLeftOpen = [];

    private void NoteVariablesLeftOpen(TypeRef type)
    {
        if (OpenResultTypeCopiesEnabled && Prune(type) is TypeRef.TFun)
        {
            FtvType(type, _variablesLeftOpen);
        }
    }

    // A recursive function that reads nothing around it is known by a scheme with variables of its own
    // (`let recursive called n a b = .. (s, g, None) ..`): each stands for the one it replaces, and is
    // left open where that one was. Without it only a function that captures another was copied
    // (GRC_NO_CLOSEDOPENRESULTCOPIES).
    private void NoteFreshenedVariablesLeftOpen(TypeScheme scheme, TypeScheme freshened)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_CLOSEDOPENRESULTCOPIES") is not null)
        {
            return;
        }

        for (int index = 0; index < scheme.Quantified.Count; index++)
        {
            if (_variablesLeftOpen.Contains(scheme.Quantified[index].Id))
            {
                _ = _variablesLeftOpen.Add(freshened.Quantified[index].Id);
            }
        }
    }

    // Whether a call's parameter types leave open what the result holds: a variable that was left
    // open in the function's body stands below the result's root and in no parameter.
    private bool LeavesResultTypeOpen(TypeRef functionType, int arity)
    {
        if (!OpenResultTypeCopiesEnabled || AppliedResult(functionType, arity, out HashSet<int> parameterVariables) is not { } result
            || result is not (TypeRef.TList or TypeRef.TTuple or TypeRef.TNamedType))
        {
            return false;
        }

        HashSet<int> resultVariables = [];
        CollectValueTypeVariables(result, resultVariables);
        resultVariables.ExceptWith(parameterVariables);
        return resultVariables.Overlaps(_variablesLeftOpen);
    }

    // The variables a value's layout hangs on. The capability row of a closure in the result (`(mk(n),
    // b)`, a pair of `Int -> Int`) is a variable too, which no reader of the result settles and no
    // layout asks for: taken for an open part, it made a copy of every loop answering a new closure
    // (GRC_NO_RESULTROWNOTOPEN).
    private void CollectValueTypeVariables(TypeRef type, HashSet<int> variables)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_RESULTROWNOTOPEN") is not null)
        {
            FtvType(type, variables);
            return;
        }

        switch (Prune(type))
        {
            case TypeRef.TVar variable:
                _ = variables.Add(variable.Id);
                break;
            case TypeRef.TFun function:
                CollectValueTypeVariables(function.Arg, variables);
                CollectValueTypeVariables(function.Ret, variables);
                break;
            case TypeRef.TList list:
                CollectValueTypeVariables(list.Element, variables);
                break;
            case TypeRef.TTuple tuple:
                foreach (TypeRef element in tuple.Elements)
                {
                    CollectValueTypeVariables(element, variables);
                }

                break;
            case TypeRef.TNamedType named:
                foreach (TypeRef argument in named.TypeArgs)
                {
                    CollectValueTypeVariables(argument, variables);
                }

                break;
            case TypeRef.TPtr pointer:
                CollectValueTypeVariables(pointer.Pointee, variables);
                break;
        }
    }

    private TypeRef? AppliedResult(TypeRef functionType, int arity, out HashSet<int> parameterVariables)
    {
        parameterVariables = [];
        TypeRef stage = Prune(functionType);
        for (int index = 0; index < arity; index++)
        {
            if (stage is not TypeRef.TFun function)
            {
                return null;
            }

            FtvType(function.Arg, parameterVariables);
            stage = Prune(function.Ret);
        }

        return stage;
    }

    // The types that tell one copy of the candidate from another at a call: its parameters' and, where
    // they leave the result open, the result's.
    private List<TypeRef> CopySettlingTypes(ElementSpecializationCandidate candidate, TypeRef calleeType)
    {
        List<TypeRef> types = CollectAppliedParameterTypes(calleeType, candidate.ChainArity);
        if (candidate.ResultTyped
            && types.Count == candidate.ChainArity
            && AppliedResult(calleeType, candidate.ChainArity, out _) is { } result)
        {
            types.Add(result);
        }

        return types;
    }

    // The emitting pass may know the function by its parameters alone: a stand-in the discovery pass
    // proved closes what its result left open (`let recursive answered i n st = if i == n then (match st
    // with | (s, _) -> (s, [])) else ..`). Its calls then ask for what the discovery pass proved of the
    // parameters, which stood under the key with the result's type only: the call kept the generic
    // body, whose state nobody releases. A call is recorded both ways
    // (GRC_NO_OPENRESULTPARAMETERTYPES).
    private void RecordParameterTypesOfOpenResultCall(ElementSpecializationCandidate candidate, Expr rootExpression, List<TypeRef> settlingTypes)
    {
        if (candidate.ResultTyped
            && _collectInferredTraitElaboration
            && settlingTypes.Count == CopySettlingTypeCount(candidate)
            && Environment.GetEnvironmentVariable("GRC_NO_OPENRESULTPARAMETERTYPES") is null)
        {
            RecordOrPinSpecializationTypes(rootExpression, [.. settlingTypes.Take(candidate.ChainArity)]);
        }
    }

    private static int CopySettlingTypeCount(ElementSpecializationCandidate candidate)
        => candidate.ChainArity + (candidate.ResultTyped ? 1 : 0);

    // The whole type of a copy that is not recursive, met before its body is lowered as a recursive
    // copy's self type is.
    private LoweredValueRequest OpenResultCopyRequest(ElementSpecializationCandidate candidate, IReadOnlyList<TypeRef> settlingTypes)
    {
        if (!candidate.ResultTyped)
        {
            return default;
        }

        TypeRef copyType = NewTypeVar();
        SeedTypeCopySelfType(candidate, copyType, settlingTypes);

        // A function of two parameters (`let last i j = let ys = mks(i) in Ok(ys)`) answers from the
        // innermost one, which the request for the whole did not reach: the error's type was still open
        // at the return, whose bounded arena copy declined a longer list and left it to nobody
        // (GRC_NO_CURRIEDOPENRESULTREQUEST).
        if (candidate.Lambda.Body is Expr.Lambda && Environment.GetEnvironmentVariable("GRC_NO_CURRIEDOPENRESULTREQUEST") is null)
        {
            _openResultCopyChain = candidate.Lambda;
        }

        return default(LoweredValueRequest).WithExpectedType(copyType);
    }

    // A recursive copy's body meets that type too, not only its self call, which in tail position answers
    // nothing: `if n == want then Error(Deep(xs)("w")) else find(rest)(want)` was still open at the
    // return, so the loop answered an arena value over the list it had retained, and nobody released
    // that reference. The innermost function of the parameters' chain takes the type down
    // (GRC_NO_RECURSIVEOPENRESULTREQUEST).
    private Expr.Lambda? _openResultCopyChain;

    private LoweredValueRequest RecursiveOpenResultCopyRequest(ElementSpecializationCandidate candidate, TypeRef recursiveType)
    {
        if (!candidate.ResultTyped || Environment.GetEnvironmentVariable("GRC_NO_RECURSIVEOPENRESULTREQUEST") is not null)
        {
            return default;
        }

        _openResultCopyChain = candidate.Lambda;
        return default(LoweredValueRequest).WithExpectedType(recursiveType);
    }

    private bool TakesOpenResultCopyType(Expr.Lambda lambda)
    {
        if (!ReferenceEquals(lambda, _openResultCopyChain))
        {
            return false;
        }

        _openResultCopyChain = lambda.Body as Expr.Lambda;
        return true;
    }

    // Such a copy is made once, wherever it is first asked for, and which call that is differs between
    // the passes: its sites are keyed by the copy alone, without the copies around it.
    private readonly Stack<string> _pinScopesOutsideOpenResultCopies = new();

    // The calls of the discovery pass whose result's type was settled only behind them (`(str(n),
    // record(n))` in a copy of its own function, before the pair meets the copy's type). The emitting
    // pass knows the type at the call and makes the copy, so the discovery pass makes it too, once it
    // is through, for what that copy's sites settle on.
    private readonly List<(ElementSpecializationCandidate Candidate, List<TypeRef> Types)> _openResultCallsSettledLater = [];

    private void NoteOpenResultCallSettledLater(ElementSpecializationCandidate candidate, List<TypeRef> settlingTypes)
    {
        if (candidate.ResultTyped && _collectInferredTraitElaboration && settlingTypes.Count == CopySettlingTypeCount(candidate))
        {
            _openResultCallsSettledLater.Add((candidate, settlingTypes));
        }
    }

    private void MakeOpenResultCopiesSettledLater()
    {
        // A copy lowered here adds the calls of its own body.
        for (int index = 0; index < _openResultCallsSettledLater.Count; index++)
        {
            (ElementSpecializationCandidate candidate, List<TypeRef> types) = _openResultCallsSettledLater[index];
            List<TypeRef> settled = [.. types.Select(PruneConstraintType)];
            if (!settled.Exists(type => ValueTypeRemainsAbstract(type) || ReachesNonRegularType(type)))
            {
                _ = GetOrCreateElementSpecialization(candidate, settled);
            }
        }
    }

    // Marks the sites of such a copy among those of all copies: the open part a constructor leaves
    // there (`Held(texts = make(n), open = None)`) is known when the copy is made, a closure's type
    // included, and is met where the constructor is written, before its fields are given owners.
    private const string OpenResultCopyMark = "^";

    private static bool IsOpenResultCopySite(string key)
        => key.Contains("|" + OpenResultCopyMark, StringComparison.Ordinal);

    private static bool IsPinnableWithClosures(TypeRef type) => type switch
    {
        TypeRef.TFun function => IsPinnableWithClosures(function.Arg) && IsPinnableWithClosures(function.Ret),
        TypeRef.TList list => IsPinnableWithClosures(list.Element),
        TypeRef.TTuple tuple => tuple.Elements.All(IsPinnableWithClosures),
        TypeRef.TNamedType named => named.TypeArgs.All(IsPinnableWithClosures),
        _ => IsPinnableType(type),
    };

    // A closure among the parts of a proven result, left out of what is pinned of parameters: its row
    // is a variable of its own, met at the call.
    private void PinOpenResultClosures(TypeRef current, TypeRef proven)
    {
        switch (Prune(current), proven)
        {
            case (TypeRef.TVar variable, TypeRef.TFun) when IsPinnableWithClosures(proven) && TranslateProvenType(proven) is { } translated:
                Unify(variable, translated);
                break;
            case (TypeRef.TList list, TypeRef.TList provenList):
                PinOpenResultClosures(list.Element, provenList.Element);
                break;
            case (TypeRef.TTuple tuple, TypeRef.TTuple provenTuple) when tuple.Elements.Count == provenTuple.Elements.Count:
                for (int index = 0; index < tuple.Elements.Count; index++)
                {
                    PinOpenResultClosures(tuple.Elements[index], provenTuple.Elements[index]);
                }

                break;
            case (TypeRef.TNamedType named, TypeRef.TNamedType provenNamed) when named.TypeArgs.Count == provenNamed.TypeArgs.Count:
                for (int index = 0; index < named.TypeArgs.Count; index++)
                {
                    PinOpenResultClosures(named.TypeArgs[index], provenNamed.TypeArgs[index]);
                }

                break;
        }
    }

    private void PinOpenResultClosures(ElementSpecializationCandidate candidate, Expr rootExpression, List<TypeRef> settlingTypes)
    {
        if (candidate.ResultTyped
            && !_collectInferredTraitElaboration
            && CallResultTypeKey(rootExpression, settlingTypes.Count) is { } key
            && _provenSpecializationTypes.TryGetValue(key, out List<TypeRef>? proven)
            && proven.Count == settlingTypes.Count)
        {
            PinOpenResultClosures(settlingTypes[^1], proven[^1]);
        }
    }
}
