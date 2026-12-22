using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool KeptNamedSuccessorRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_KEPTNAMEDSUCCESSOR") is null;

    // A loop parameter every self call hands either a part walked out of the parameter itself or a
    // plain name (`| (_, result) :: _ -> rows(arity - 1)(result)(next)`, the name bound out of another
    // parameter): Slot keeps a reference of the loop's own to the named value the parameter last
    // took, FlagSlot is set once a value was met that no reference could be taken to.
    private sealed record KeptNamedSuccessor(int Slot, int FlagSlot, TypeRef Type, HashSet<Expr> Walked, List<Expr.Let> CallLets);

    private readonly Dictionary<TcoContext, Dictionary<int, KeptNamedSuccessor?>> _keptNamedSuccessors = new(ReferenceEqualityComparer.Instance);

    // Per `let` whose value a loop's owned call result becomes, those calls.
    private readonly Dictionary<Expr.Let, List<Expr.Call>> _refreshCallsByLet = new(ReferenceEqualityComparer.Instance);

    private KeptNamedSuccessor? KeptNamedSuccessorOf(TcoContext tco, int index)
        => _keptNamedSuccessors.TryGetValue(tco, out Dictionary<int, KeptNamedSuccessor?>? byIndex)
            ? byIndex.GetValueOrDefault(index)
            : null;

    // Decided once per loop and parameter, where the loop's first back edge is lowered.
    private KeptNamedSuccessor? DecideKeptNamedSuccessor(TcoContext tco, int index, TypeRef type)
    {
        if (!_keptNamedSuccessors.TryGetValue(tco, out Dictionary<int, KeptNamedSuccessor?>? byIndex))
        {
            byIndex = [];
            _keptNamedSuccessors[tco] = byIndex;
        }

        if (byIndex.TryGetValue(index, out KeptNamedSuccessor? decided))
        {
            return decided;
        }

        KeptNamedSuccessor? kept = FindKeptNamedSuccessor(tco, index, Prune(type));
        byIndex[index] = kept;
        return kept;
    }

    private KeptNamedSuccessor? FindKeptNamedSuccessor(TcoContext tco, int index, TypeRef type)
    {
        if (!KeptNamedSuccessorRuleEnabled
            || !RefreshedPredecessorRuleEnabled
            || tco.Body is not { } body
            || tco.SelfName is not { } selfName
            || tco.TmcShapePresent
            || tco.CoroutineLoopReset
            || index >= tco.ParamNames.Count
            || !IsGeneralRcValueType(type))
        {
            return null;
        }

        List<Expr.Let> callLets = [.. _refreshLetsByOwnedSlot.Values
            .Where(noted => ReferenceEquals(noted.Loop, tco))
            .Select(noted => noted.Let)
            .Distinct(ReferenceEqualityComparer.Instance)
            .Cast<Expr.Let>()];
        if (callLets.Count == 0 || WalkedOrNamedSelfCalls(body, selfName, tco.ParamNames, index) is not { } scan || scan.Named == 0)
        {
            return null;
        }

        Dictionary<string, int> bindings = new(StringComparer.Ordinal);
        CountBindings(body, bindings);
        if (callLets.Exists(let => bindings.GetValueOrDefault(let.Name) != 1 || tco.ParamNames.Contains(let.Name)))
        {
            return null;
        }

        HashSet<string> derived = NamesDerivedFromParameter(body, tco.ParamNames[index]);
        foreach (List<Expr> arguments in scan.Calls)
        {
            for (int other = 0; other < arguments.Count; other++)
            {
                if (other != index && MentionsAnyName(arguments[other], derived))
                {
                    return null;
                }
            }
        }

        return new KeptNamedSuccessor(NewLocal(), NewLocal(), type, scan.WalkedArguments, callLets);
    }

    private WalkedSuccessorScan? WalkedOrNamedSelfCalls(Expr body, string selfName, List<string> parameters, int index)
    {
        int selfReferences = 0;
        foreach (Expr? node in EnumerateFlowNodes(body))
        {
            if (node is null)
            {
                return null;
            }

            if (node is Expr.Var { Name: var name } && string.Equals(name, selfName, StringComparison.Ordinal))
            {
                selfReferences++;
            }
        }

        WalkedSuccessorScan scan = new(selfName, parameters.Count, index, acceptsNames: true);
        System.Collections.Immutable.ImmutableHashSet<string> parts =
            System.Collections.Immutable.ImmutableHashSet.Create(StringComparer.Ordinal, parameters[index]);
        return scan.Walk(this, body, parts, 0) && scan.SelfCalls > 0 && scan.SelfCalls == selfReferences ? scan : null;
    }

    // The names a part of the parameter's value can be read through, by name alone: the parameter,
    // the binders of a match whose scrutinee mentions one, a `let` whose value mentions one, and
    // every name of any other binding form that mentions one. A `let` whose value is an owned call
    // result on some arm counts by its other arms only: the owned result holds references of its
    // own to whatever of its arguments it keeps.
    private HashSet<string> NamesDerivedFromParameter(Expr body, string parameter)
    {
        HashSet<string> names = new(StringComparer.Ordinal) { parameter };
        bool grew = true;
        while (grew)
        {
            grew = false;
            Stack<Expr> pending = new();
            pending.Push(body);
            while (pending.Count > 0)
            {
                Expr expression = pending.Pop();
                foreach (string name in NamesBoundToDerivedValues(expression, names))
                {
                    grew |= names.Add(name);
                }

                foreach (Expr child in BinderScanChildren(expression))
                {
                    pending.Push(child);
                }
            }
        }

        return names;
    }

    private IEnumerable<string> NamesBoundToDerivedValues(Expr expression, HashSet<string> names)
    {
        switch (expression)
        {
            case Expr.Let let:
                bool derived = _refreshCallsByLet.TryGetValue(let, out List<Expr.Call>? calls)
                    ? ResultLeaves(let.Value).Any(leaf => !calls.Exists(call => ReferenceEquals(call, leaf)) && MentionsAnyName(leaf, names))
                    : MentionsAnyName(let.Value, names);
                return derived ? [let.Name] : [];
            case Expr.Match match:
                return MentionsAnyName(match.Value, names)
                    ? match.Cases.SelectMany(matchCase => PatternBinderNames(matchCase.Pattern))
                    : [];
            case Expr.Lambda:
                return [];
            default:
                List<string> bound = [.. BoundNames(expression)];
                return bound.Count > 0 && MentionsAnyName(expression, names) ? bound : [];
        }
    }

    // The expressions a value is on its paths: the arms of a match, the branches of a conditional,
    // the body of a `let`.
    private static IEnumerable<Expr> ResultLeaves(Expr expression) => expression switch
    {
        Expr.Match match => match.Cases.SelectMany(matchCase => ResultLeaves(matchCase.Body)),
        Expr.If conditional => ResultLeaves(conditional.Then).Concat(ResultLeaves(conditional.Else)),
        Expr.Let let => ResultLeaves(let.Body),
        _ => [expression],
    };

    private static bool MentionsAnyName(Expr root, HashSet<string> names)
    {
        Stack<Expr> pending = new();
        pending.Push(root);
        while (pending.Count > 0)
        {
            Expr expression = pending.Pop();
            if ((expression is Expr.Var variable && names.Contains(variable.Name))
                || (expression is Expr.QualifiedVar qualified && names.Contains(qualified.Module)))
            {
                return true;
            }

            foreach (Expr child in BinderScanChildren(expression))
            {
                pending.Push(child);
            }
        }

        return false;
    }

    // At a back edge of such a loop: a call result bound by one of the loop's lets that is not on
    // the reference-counted heap may hold parts of its arguments without references, and so may a
    // named successor that is not; either sets the flag for good. Otherwise the named successor
    // takes a reference the loop keeps, and the reference kept for the value the parameter held
    // until now is released: no other successor mentions a name a part of that value is read through.
    private void KeepNamedSuccessors(TcoContext tco, List<Expr> arguments, int[] argumentTemps, TypeRef[] argumentTypes)
    {
        for (int index = 0; index < arguments.Count && index < tco.ParamNames.Count; index++)
        {
            if (DecideKeptNamedSuccessor(tco, index, argumentTypes[index]) is not { } kept)
            {
                continue;
            }

            string doneLabel = NewLabel("kept_named_successor_done");
            string unkeptLabel = NewLabel("kept_named_successor_unkept");
            int flagTemp = NewTemp();
            Emit(new IrInst.LoadLocal(flagTemp, kept.FlagSlot));
            int zeroTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(zeroTemp, 0));
            int clearTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(clearTemp, flagTemp, zeroTemp));
            Emit(new IrInst.JumpIfFalse(clearTemp, doneLabel));
            foreach (Expr.Let let in kept.CallLets)
            {
                if (ContainsNode(let.Body, arguments[0]) && Lookup(let.Name) is { } binding && LetSlotOf(binding) is int letSlot)
                {
                    int letTemp = NewTemp();
                    Emit(new IrInst.LoadLocal(letTemp, letSlot));
                    EmitJumpUnlessEmptyOrReferenceCounted(letTemp, unkeptLabel);
                }
            }

            if (!kept.Walked.Contains(arguments[index]))
            {
                EmitJumpUnlessEmptyOrReferenceCounted(argumentTemps[index], unkeptLabel);
                EmitRetainIfReferenceCounted(argumentTemps[index]);
                EmitGeneralRcOwnedSlotDrops([new GeneralRcOwnedSlot(kept.Slot, kept.Type, Loop: null)]);
                Emit(new IrInst.StoreLocal(kept.Slot, argumentTemps[index]));
            }

            Emit(new IrInst.Jump(doneLabel));
            Emit(new IrInst.Label(unkeptLabel));
            int oneTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(oneTemp, 1));
            Emit(new IrInst.StoreLocal(kept.FlagSlot, oneTemp));
            Emit(new IrInst.Label(doneLabel));
        }
    }

    private void EmitJumpUnlessEmptyOrReferenceCounted(int valueTemp, string target)
    {
        string emptyLabel = NewLabel("kept_named_successor_empty");
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int presentTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(presentTemp, valueTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, emptyLabel));
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, valueTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, target));
        Emit(new IrInst.Label(emptyLabel));
    }

    // The references kept for named successors are released at the loop's exit behind a result
    // holding references of its own.
    private bool ReleaseKeptNamedSuccessors(TcoContext? tco, bool resultIndependent)
    {
        if (tco is null || !resultIndependent || !_keptNamedSuccessors.TryGetValue(tco, out Dictionary<int, KeptNamedSuccessor?>? byIndex))
        {
            return resultIndependent;
        }

        foreach (KeptNamedSuccessor? kept in byIndex.Values)
        {
            if (kept is not null)
            {
                EmitGeneralRcOwnedSlotDrops([new GeneralRcOwnedSlot(kept.Slot, kept.Type, Loop: null)]);
            }
        }

        return resultIndependent;
    }
}
