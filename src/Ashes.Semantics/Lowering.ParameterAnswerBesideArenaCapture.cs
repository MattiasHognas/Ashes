using Ashes.Frontend;

namespace Ashes.Semantics;

// A local loop that answers one of its parameters on some exits and, on the others, a cell the scope
// around it built in the arena (`let q = (i, s, []) in let recursive inner j a = if j == 2 then (if
// i % 2 == 0 then q else a) else inner(j + 1)(a) in st |> inner(0) |> loop(i + 1)(n)`). The loop
// owns its counted parameter, and its exit hands the parameter out with that reference; the arena
// cell is answered as it stands. The arms are of an open type and are not normalized, so the answer
// is no counted value where the caller reads it: a counted answer was taken for a borrowed one, the
// next round or the reader took a reference of its own, and the one the exit handed over stayed
// behind with everything the value holds.
//
// A counted answer of such a function is always the handed-over parameter, so the caller keeps the
// answer in an owned slot, released where it is counted and left alone where it is the arena cell.
// Every call must be seen for that: only a function each mention of which is a full call in the
// body of its own let answers this way (GRC_NO_PARAMETERANSWERBESIDEARENACAPTURE).
public sealed partial class Lowering
{
    // The local function being lowered that may answer this way, with the parameters it answers.
    private (string Name, HashSet<string> Parameters)? _parameterAnswerCandidate;

    // Whether every exit of that function lowered so far hands its answered parameters out; null
    // before the first.
    private bool? _parameterAnswerHandedOut;

    // The slots holding such functions, each in the body that calls it.
    private readonly HashSet<(List<IrInst> Body, int Slot)> _functionsHandingParametersOut = [];

    private (int Temp, TypeRef Type) LowerNotingParameterAnswer(Expr.LetRecursive let, Func<(int Temp, TypeRef Type)> lower)
    {
        ((string Name, HashSet<string> Parameters)? outerCandidate, bool? outerHandedOut) = (_parameterAnswerCandidate, _parameterAnswerHandedOut);
        _parameterAnswerCandidate = ParameterAnswerCandidate(let);
        _parameterAnswerHandedOut = null;
        int environmentStart = _inst.Count;
        try
        {
            (int Temp, TypeRef Type) value = lower();
            if (_parameterAnswerHandedOut == true
                && LocalSlotOf(Lookup(let.Name)) is int slot and >= 0
                && EnvironmentIsBuiltOfPlainReads(environmentStart))
            {
                _functionsHandingParametersOut.Add((_inst, slot));
            }

            return value;
        }
        finally
        {
            (_parameterAnswerCandidate, _parameterAnswerHandedOut) = (outerCandidate, outerHandedOut);
        }
    }

    // Every exit of the function names a parameter of its own or an arena cell of the scope around
    // it, at least one of each, and no name of these is bound again inside the function.
    private (string Name, HashSet<string> Parameters)? ParameterAnswerCandidate(Expr.LetRecursive let)
    {
        if (!RuleSwitches.PARAMETERANSWERBESIDEARENACAPTURE || !GeneralRcEnabled || _lambdaDepth == 0 || _inCoroutineBody)
        {
            return null;
        }

        List<string> parameters = [];
        Expr body = let.Value;
        while (body is Expr.Lambda lambda)
        {
            parameters.Add(lambda.ParamName);
            body = lambda.Body;
        }

        if (parameters.Count == 0)
        {
            return null;
        }

        List<Expr> terminals = [];
        CollectFreshEscapeTerminals(body, terminals);
        HashSet<string> answered = new(StringComparer.Ordinal);
        HashSet<string> captured = new(StringComparer.Ordinal);
        foreach (Expr terminal in terminals)
        {
            if (IsFullCallOf(terminal, let.Name, parameters.Count))
            {
                continue;
            }

            if (terminal is not Expr.Var variable || string.Equals(variable.Name, let.Name, StringComparison.Ordinal))
            {
                return null;
            }

            if (parameters.Contains(variable.Name, StringComparer.Ordinal))
            {
                answered.Add(variable.Name);
            }
            else if (IsArenaCellOfThisScope(variable.Name))
            {
                captured.Add(variable.Name);
            }
            else
            {
                return null;
            }
        }

        if (answered.Count == 0
            || captured.Count == 0
            || EnumerateFlowNodes(body).Any(node => node is null || answered.Any(name => BindsName(node, name)) || captured.Any(name => BindsName(node, name)))
            || !EveryMentionIsFullCall(let))
        {
            return null;
        }

        return (let.Name, answered);
    }

    private static int LocalSlotOf(Binding? binding)
        => binding switch
        {
            Binding.Local local => local.Slot,
            Binding.Scheme scheme => scheme.Slot,
            _ => -1,
        };

    // A name of this function bound once, to a cell it allocated in the arena.
    private bool IsArenaCellOfThisScope(string name)
        => LocalSlotOf(Lookup(name)) is int slot and >= 0
            && _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == slot).Take(2).ToList() is [IrInst.StoreLocal only]
            && DefinitionOf(only.Source) is IrInst.Alloc { RuntimeManaged: false };

    // The function's closure was made over the values as they stand: nothing was copied or retained
    // for its environment, so a captured arena cell is read back as the same arena cell.
    private bool EnvironmentIsBuiltOfPlainReads(int start)
    {
        for (int index = start; index < _inst.Count; index++)
        {
            if (_inst[index] is not (IrInst.Alloc { RuntimeManaged: false }
                or IrInst.AllocStack
                or IrInst.LoadLocal
                or IrInst.LoadEnv
                or IrInst.LoadConstInt
                or IrInst.Borrow
                or IrInst.StoreMemOffset
                or IrInst.StoreLocal
                or IrInst.MakeClosure { RuntimeManaged: false }
                or IrInst.MakeClosureStack))
            {
                return false;
            }
        }

        return true;
    }

    // The exit of the loop being lowered: whether it hands out, with the loop's reference, each
    // parameter the function answers.
    private void NoteParameterAnswerExit(TcoContext tco, int bodyTemp, bool transfers)
    {
        if (_parameterAnswerCandidate is not { } candidate
            || !string.Equals(tco.SelfName, candidate.Name, StringComparison.Ordinal))
        {
            return;
        }

        bool handedOut = transfers
            && !_inCoroutineBody
            && !IsRuntimeManagedResultTemp(bodyTemp)
            && candidate.Parameters.All(name => LoopOwnsAnsweredParameter(tco, name));
        _parameterAnswerHandedOut = handedOut && _parameterAnswerHandedOut != false;
    }

    // The parameter is a counted aggregate the loop holds a reference to from its entry on.
    private bool LoopOwnsAnsweredParameter(TcoContext tco, string name)
    {
        int ordinal = tco.ParamNames.LastIndexOf(name);
        if (ordinal < 0 || ordinal >= tco.ParamSlots.Count || !tco.IsVisibleParameterOrdinal(ordinal))
        {
            return false;
        }

        int slot = tco.ParamSlots[ordinal];
        return tco.TryGetRuntimeManagedActiveSlot(slot, out _)
            && !tco.IsRuntimeManagedClosureSlot(slot)
            && !tco.UnreadParamSlots.Contains(slot)
            && !_loopParametersHandedOn.ContainsKey((_inst, slot))
            && Prune(tco.GetRuntimeManagedType(slot)) is TypeRef.TTuple or TypeRef.TNamedType or TypeRef.TList;
    }

    // The caller's slot for what such a function answered: the reference the exit handed over when
    // the answer is counted, nothing to release when it is the arena cell.
    private (int Temp, TypeRef Type) OwnParameterAnswer(Expr root, (int Temp, TypeRef Type) result)
    {
        if (_functionsHandingParametersOut.Count == 0
            || root is not Expr.Var callee
            || LocalSlotOf(Lookup(callee.Name)) is not (int slot and >= 0)
            || !_functionsHandingParametersOut.Contains((_inst, slot))
            || IsRuntimeManagedResultTemp(result.Temp)
            || Prune(result.Type) is not (TypeRef.TTuple or TypeRef.TNamedType or TypeRef.TList))
        {
            return result;
        }

        int ownedSlot = NewLocal();
        int predecessorSlot = SaveGeneralRcOwnedPredecessor(ownedSlot, result.Type);
        Emit(new IrInst.StoreLocal(ownedSlot, result.Temp));
        return (TakeGeneralRcCallResultSlot(ownedSlot, predecessorSlot, result.Type), result.Type);
    }
}
