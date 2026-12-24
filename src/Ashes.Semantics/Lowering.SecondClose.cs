using Ashes.Frontend;

namespace Ashes.Semantics;

// A certain second close of a resource (`let a = File.close(f) in let b = File.close(f) in ..`). The
// number of a closed file is given to the next file opened, so the second close may close that one.
// Refused with ASH007 behind a close and with ASH008 behind a move into something that owns the
// resource from then on: a tuple, a list, a record, a constructor, or a function that closes its
// parameter on every path. A close in another function literal is not counted, as the literal may
// never be applied. `File.close` behind a call of a function that is not proven to close or keep the
// file stays accepted: when the function only read, nobody else closes the file.
//
// A name this function has no owner for (a parameter, a part of one) has no release state, so what
// closed it is noted beside the owners, branch by branch as theirs is (GRC_NO_CERTAINSECONDCLOSE).
public sealed partial class Lowering
{
    private static bool CertainSecondCloseEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CERTAINSECONDCLOSE") is null;

    // How each closed name without an owner was released, by function and binding.
    private Dictionary<(object Function, int Place), ResourceReleaseKind> _releasedUnownedResources = [];

    private readonly Dictionary<(FunctionOwnershipSummary Summary, int Parameter), bool> _closingParameters = [];

    private (object Function, int Place)? UnownedResourcePlace(string name)
        => Lookup(ResolveOwnershipAlias(name)) switch
        {
            Binding.Local local => (TempNoteScopeKey, local.Slot),
            Binding.Scheme bound => (TempNoteScopeKey, bound.Slot),
            Binding.Env captured => (TempNoteScopeKey, -1 - captured.Index),
            _ => null,
        };

    // Notes that the resource bound to the name was closed, or taken by something that closes it.
    private void NoteCertainRelease(string name, ResourceReleaseKind releaseKind)
    {
        if (LookupOwnedValue(name) is { } info)
        {
            info.CertainlyReleasedIn = TempNoteScopeKey;
            info.ReleasedPerhaps = false;
        }
        else if (UnownedResourcePlace(name) is { } place)
        {
            _releasedUnownedResources.TryAdd(place, releaseKind);
            _perhapsReleasedUnownedResources.Remove(place);
            bool perhaps = BorrowedChoiceBoundTo(name) is not { AnswersOnlyOwners: true, Owners.Count: 1 };
            foreach (OwnershipInfo owner in OwnersBehindChoice(name))
            {
                bool wasCertain = CertainReleaseOf(owner) is not null;
                owner.CertainlyReleasedIn = TempNoteScopeKey;
                owner.ReleasedPerhaps = perhaps && !wasCertain;
            }
        }
    }

    // Those of the closed names that only some branches in front of here released.
    private readonly HashSet<(object Function, int Place)> _perhapsReleasedUnownedResources = [];

    // Whether a name this function has no owner for (`let f (x: FileHandle) = let a = File.close(x) in
    // File.readLine(x)`) was closed by an operation in front of this point: a use of it is refused as
    // one of a closed binding is. What a store or a call took is no close (GRC_NO_UNOWNEDUSEAFTERCLOSE).
    private bool IsUnownedResourceClosed(string name)
        => CertainSecondCloseEnabled
            && Environment.GetEnvironmentVariable("GRC_NO_UNOWNEDUSEAFTERCLOSE") is null
            && UnownedResourcePlace(name) is { } place
            && _releasedUnownedResources.TryGetValue(place, out ResourceReleaseKind releaseKind)
            && releaseKind == ResourceReleaseKind.Closed;

    // The check in front of a close. A closing operation that refuses every close behind a move
    // passes `acceptsUnprovenMove` false.
    private void CheckSecondClose(Expr argument, bool acceptsUnprovenMove)
    {
        if (argument is not Expr.Var variable)
        {
            return;
        }

        ResourceReleaseKind releaseKind;
        if (LookupOwnedValue(variable.Name) is { } info)
        {
            releaseKind = acceptsUnprovenMove
                && !(CertainSecondCloseEnabled && ReferenceEquals(info.CertainlyReleasedIn, TempNoteScopeKey))
                    ? ResourceReleaseKind.None
                    : info.ReleaseKind;
        }
        else if (CertainSecondCloseEnabled && ReleaseOfWholeChoice(variable.Name) is { } wholeRelease)
        {
            releaseKind = wholeRelease;
        }
        else if (!CertainSecondCloseEnabled
            || UnownedResourcePlace(variable.Name) is not { } place
            || !_releasedUnownedResources.TryGetValue(place, out releaseKind))
        {
            return;
        }

        if (releaseKind == ResourceReleaseKind.Moved)
        {
            ReportDiagnostic(
                GetSpan(argument),
                $"Resource '{variable.Name}' has been moved and can no longer be closed here. Ownership was transferred when it was passed to a function or stored in a data structure.",
                DiagnosticCodes.UseAfterMove);
        }
        else if (releaseKind != ResourceReleaseKind.None)
        {
            ReportDiagnostic(
                GetSpan(argument),
                $"Resource '{variable.Name}' has already been closed. Closing a resource twice is not allowed.",
                DiagnosticCodes.DoubleDrop);
        }
    }

    private static bool CloseBehindChoiceEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CLOSEBEHINDCHOICE") is null;

    // How a binding chosen between resources was released through their own names, when that is certain:
    // every resource it may stand for was (`let k = if c then f else g`, `File.close(f)`,
    // `File.close(g)`, then `File.close(k)`) (GRC_NO_CLOSEBEHINDCHOICE).
    private ResourceReleaseKind? ReleaseOfWholeChoice(string name)
        => CloseBehindChoiceEnabled
            && BorrowedChoiceBoundTo(name) is { AnswersOnlyOwners: true, Owners.Count: > 0 } choice
            && choice.Owners.TrueForAll(owner => CertainReleaseOf(owner) is not null)
                ? choice.Owners[0].ReleaseKind
                : null;

    // The resources a chosen binding may stand for that were certainly released already.
    private List<OwnershipInfo> ReleasedOwnersBehindChoice(Expr closed)
        => CloseBehindChoiceEnabled && closed is Expr.Var chosen && LookupOwnedValue(chosen.Name) is null
            ? [.. OwnersBehindChoice(chosen.Name).Where(owner => owner.FrameDepth == _lambdaDepth && CertainReleaseOf(owner) is not null)]
            : [];

    // A close of a binding that may stand for a resource closed or stored already: where the handle is
    // that one, nothing is closed and the answer is an `Error`.
    private int EmitCloseUnlessReleased(int handleTemp, List<OwnershipInfo> released, Func<int> close)
    {
        if (released.Count == 0 || !TryGetStandardResultParts(out _, out _, out ConstructorSymbol errorConstructor))
        {
            return close();
        }

        int resultSlot = NewLocal();
        string closedLabel = NewLabel("resource_closed_already");
        string doneLabel = NewLabel("resource_close_done");
        foreach (OwnershipInfo owner in released)
        {
            int ownerTemp = NewTemp();
            Emit(new IrInst.LoadLocal(ownerTemp, owner.Slot));
            int otherTemp = NewTemp();
            Emit(new IrInst.CmpIntNe(otherTemp, handleTemp, ownerTemp));
            Emit(new IrInst.JumpIfFalse(otherTemp, closedLabel));
        }

        Emit(new IrInst.StoreLocal(resultSlot, close()));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(closedLabel));
        int messageTemp = NewTemp();
        Emit(new IrInst.LoadConstStr(messageTemp, InternString("the resource is closed already")));
        Emit(new IrInst.StoreLocal(resultSlot, LowerSingleFieldConstructorValue(errorConstructor, messageTemp)));
        Emit(new IrInst.Label(doneLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        return resultTemp;
    }

    private static bool SecondStoreEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CERTAINSECONDSTORE") is null;

    // A resource, or a value holding one, stored a second time (`let t = (f, 1) in let u = (f, 2)`,
    // `[f, f]`), or stored behind its close: both aggregates would close it. A store behind a call that
    // is not proven to keep or close the resource stays accepted (GRC_NO_CERTAINSECONDSTORE).
    private void CheckSecondStore(Expr.Var stored)
    {
        if (SecondStoreEnabled && CertainReleaseOf(stored.Name) is { } releaseKind)
        {
            ReportReleasedResource(GetSpan(stored), stored.Name, releaseKind);
        }
    }

    // How the resource the name stands for was released in this function, when it certainly was. One
    // that only may have been (a branch released it, or a choice it is one of) is not certain.
    private ResourceReleaseKind? CertainReleaseOf(string name)
        => LookupOwnedValue(name) is { } info ? CertainReleaseOf(info)
            : ReleaseOfWholeChoice(name) is { } whole ? whole
            : UnownedResourcePlace(name) is { } place
                && _releasedUnownedResources.TryGetValue(place, out ResourceReleaseKind releaseKind)
                && !_perhapsReleasedUnownedResources.Contains(place) ? releaseKind
            : null;

    private ResourceReleaseKind? CertainReleaseOf(OwnershipInfo owner)
        => owner is { IsDropped: true, ReleasedPerhaps: false } && ReferenceEquals(owner.CertainlyReleasedIn, TempNoteScopeKey)
            ? owner.ReleaseKind
            : null;

    // The function literals that leave a scope with its result while the scope owns a value holding a
    // resource.
    private readonly HashSet<Expr.Lambda> _keptLiterals = new(ReferenceEqualityComparer.Instance);

    private void NoteKeptLiterals(Expr result)
    {
        switch (result)
        {
            case Expr.Lambda literal:
                _keptLiterals.Add(literal);
                break;
            case Expr.TupleLit tuple:
                tuple.Elements.ToList().ForEach(NoteKeptLiterals);
                break;
            case Expr.ListLit list:
                list.Elements.ToList().ForEach(NoteKeptLiterals);
                break;
            case Expr.Cons cons:
                NoteKeptLiterals(cons.Head);
                NoteKeptLiterals(cons.Tail);
                break;
        }
    }

    // Such a literal reading a resource that was stored or closed in front of it
    // (`let t = (f, 1) in given (n) -> line(f)`) would hold it beside its new owner.
    private void CheckCapturesOfKeptLiteral(Expr.Lambda literal)
    {
        if (!SecondStoreEnabled || !_keptLiterals.Contains(literal))
        {
            return;
        }

        foreach (string name in FreeVars(literal, []).Order(StringComparer.Ordinal))
        {
            if (Lookup(name) is { } captured && HoldsResource(captured.Type) && CertainReleaseOf(name) is { } releaseKind)
            {
                ReportReleasedResource(GetSpan(literal), name, releaseKind);
            }
        }
    }

    // Passing a resource to a known function that closes it on every path is a close.
    private void SettleArgumentOfClosingParameter(Expr rootExpr, List<Expr> arguments, int argumentIndex)
    {
        if (arguments[argumentIndex] is Expr.Var passed && PassesResourceToClosingParameter(rootExpr, arguments, argumentIndex))
        {
            CheckSecondClose(passed, acceptsUnprovenMove: true);
            NoteCertainRelease(passed.Name, ResourceReleaseKind.Moved);
        }
    }

    private bool PassesResourceToClosingParameter(Expr rootExpr, List<Expr> arguments, int argumentIndex)
    {
        if (!CertainSecondCloseEnabled
            || _collectInferredTraitElaboration
            || rootExpr is not Expr.Var
            || GetOwnershipSummaryForCallRoot(rootExpr) is not { } summary
            || arguments.Count < summary.Parameters.Count
            || argumentIndex >= summary.Parameters.Count)
        {
            return false;
        }

        if (!_closingParameters.TryGetValue((summary, argumentIndex), out bool closes))
        {
            _closingParameters[(summary, argumentIndex)] = false;
            closes = AnalyzedFunction(summary) is { } function
                && function.Params.Count == summary.Parameters.Count
                && ClosesOnEveryPath(function.Body, new ClosedParameter(function.Params[argumentIndex], FreeVars(function.Body, [.. function.Params])), 0);
            _closingParameters[(summary, argumentIndex)] = closes;
        }

        return closes;
    }

    private (List<string> Params, Expr Body)? AnalyzedFunction(FunctionOwnershipSummary summary)
    {
        _functionKeysBySummary ??= _ownershipSummaries.ToDictionary(
            entry => entry.Value, entry => entry.Key, ReferenceEqualityComparer.Instance as IEqualityComparer<FunctionOwnershipSummary>);
        return _functionKeysBySummary.TryGetValue(summary, out FuncKey key)
            && _maFuncs.TryGetValue(key, out (List<string> Params, Expr Body) function)
                ? function
                : null;
    }

    // A parameter whose function is tested, and the names the function takes from outside: only a
    // callee among those is the function of that name at the call.
    private sealed record ClosedParameter(string Name, HashSet<string> OuterNames);

    // True when evaluating the expression closes the parameter whichever way it goes. A node that is
    // not listed answers false.
    private bool ClosesOnEveryPath(Expr expression, ClosedParameter parameter, int depth)
    {
        if (depth > 256)
        {
            return false;
        }

        string name = parameter.Name;
        bool Closes(Expr part) => ClosesOnEveryPath(part, parameter, depth + 1);
        bool ClosesUnder(string binder, Expr part) => !string.Equals(binder, name, StringComparison.Ordinal) && Closes(part);
        return expression switch
        {
            Expr.Call call => CallCloses(call, parameter, depth),
            Expr.If conditional => Closes(conditional.Cond) || (Closes(conditional.Then) && Closes(conditional.Else)),
            Expr.Let let => Closes(let.Value) || ClosesUnder(let.Name, let.Body),
            Expr.LetRecursive let => ClosesUnder(let.Name, let.Body),
            Expr.LetResult let => Closes(let.Value),
            Expr.Match match => Closes(match.Value)
                || match.Cases.All(matchCase => !PatternBinds(matchCase.Pattern, name) && Closes(matchCase.Body)),
            Expr.TupleLit tuple => tuple.Elements.Any(Closes),
            Expr.ListLit list => list.Elements.Any(Closes),
            Expr.Cons cons => Closes(cons.Head) || Closes(cons.Tail),
            Expr.Await awaited => Closes(awaited.Task),
            _ => false,
        };
    }

    private bool CallCloses(Expr.Call call, ClosedParameter parameter, int depth)
    {
        string name = parameter.Name;
        if (IsAsyncIntrinsicCall(call) || call.Func is Expr.QualifiedVar { Name: "task" })
        {
            return false;
        }

        var arguments = new List<Expr>();
        Expr root = CollectCallArgs(call, arguments);
        bool closingOperation = root is Expr.QualifiedVar operation
            && $"{ResolveModuleAlias(operation.Module)}.{operation.Name}" is "Ashes.IO.File.close" or "Ashes.Net.Tcp.close" or "Ashes.Net.Tls.close"
            && arguments is [Expr.Var closed]
            && string.Equals(closed.Name, name, StringComparison.Ordinal);
        bool passedToClosingParameter = root is Expr.Var callee
            && parameter.OuterNames.Contains(callee.Name)
            && Enumerable.Range(0, arguments.Count).Any(index =>
                arguments[index] is Expr.Var passed
                && string.Equals(passed.Name, name, StringComparison.Ordinal)
                && PassesResourceToClosingParameter(root, arguments, index));
        return closingOperation || passedToClosingParameter || arguments.Exists(argument => ClosesOnEveryPath(argument, parameter, depth + 1));
    }
}
