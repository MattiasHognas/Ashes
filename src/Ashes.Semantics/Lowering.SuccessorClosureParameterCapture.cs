using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A counted closure literal handed to the next iteration (`go(i - 1)(next)(given (u) -> a(u) + ".")`)
    // that captures a closure parameter of the loop stored the parameter's closure bare: the loop
    // could then never release that closure while a wrapper might still call it, so the slot that
    // owned it kept it, and every later one, for the whole loop. The wrapper takes a reference of its
    // own when the captured closure is reference-counted, released by its dropper; an arena closure
    // is stored as it was (GRC_NO_SUCCESSORCLOSURERETAINSPARAMETER).
    private TcoContext? _countedSuccessorClosureLoop;

    private static bool SuccessorClosureRetainsParameterEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORCLOSURERETAINSPARAMETER") is null;

    private TypeRef? SuccessorClosureParameterCaptureType(string capture, LoweredValueRequest request)
    {
        if (!SuccessorClosureRetainsParameterEnabled
            || !GeneralRcEnabled
            || !CanTestRepresentation
            || !request.EmitsRuntime(LoweredValueRuntimeRepresentation.Closure)
            || _tcoCtx is not { } tco
            || !ReferenceEquals(tco, _countedSuccessorClosureLoop)
            || LookupOwnedValue(capture) is not null
            || Lookup(capture) is not Binding.Local { Slot: int slot, Type: var type }
            || !tco.ParamSlots.Contains(slot)
            || IsNormalizedAlwaysReturnedStringParameterRead(new Expr.Var(capture)))
        {
            return null;
        }

        TypeRef captureType = Prune(type);
        return captureType is TypeRef.TFun
            || !CanArenaReset(captureType) && !ContainsUnresolvedLayoutType(captureType, []) && CanRuntimeNormalizeClosureCapture(captureType)
                ? captureType
                : null;
    }

    private (int Temp, TypeRef Type) LowerSuccessorArgument(TcoContext tco, int index, Expr argument, LoweredValueRequest request, bool countedClosure)
    {
        TcoContext? saved = _countedSuccessorClosureLoop;
        _countedSuccessorClosureLoop = countedClosure ? tco : null;
        try
        {
            return LowerTcoArgumentCollectingTransferChildren(tco, index, argument, request);
        }
        finally
        {
            _countedSuccessorClosureLoop = saved;
        }
    }

    // A capture that is not reference-counted (the closure the caller handed the loop) is copied
    // onto the counted heap where its type is admitted to reference-counted data, so the copy owns
    // every capture of its own; a type that is not admitted is stored as it was.
    private int RetainSuccessorClosureParameterCapture(int captureTemp, TypeRef captureType)
    {
        bool copies = captureType is TypeRef.TStr or TypeRef.TBytes or TypeRef.TBigInt
            || captureType is TypeRef.TFun function && !ContainsUnresolvedLayoutType(function, []) && IsClosureDataAdmissible(function);
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, captureTemp));
        int storedSlot = NewLocal();
        Emit(new IrInst.StoreLocal(storedSlot, captureTemp));
        string copyLabel = NewLabel("rc_successor_closure_capture_not_counted");
        string doneLabel = NewLabel("rc_successor_closure_capture_done");
        Emit(new IrInst.JumpIfFalse(countedTemp, copyLabel));
        int retainedTemp = NewTemp();
        Emit(new IrInst.RcDup(retainedTemp, captureTemp, RuntimeManaged: true));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(copyLabel));
        if (copies)
        {
            int copiedTemp = EmitRuntimeManagedTcoDeepCopyByCopy(captureTemp, captureType, releaseAdtSourceChildren: false, sourceExpression: null);
            Emit(new IrInst.StoreLocal(storedSlot, copiedTemp));
        }

        Emit(new IrInst.Label(doneLabel));
        int storedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(storedTemp, storedSlot));
        return storedTemp;
    }

    // The offsets of the captures the closure being made retains only when they are
    // reference-counted: its dropper tests each before releasing it.
    private List<int> _guardedCaptureOffsets = [];

    // A position every back edge hands a counted closure literal (or its own parameter): its slot
    // owns the closure it holds, so an exit handing the parameter on returns that reference.
    private bool IsCountedClosureLiteralPosition(TcoContext tco, int ordinal)
    {
        if (!SuccessorClosureRetainsParameterEnabled
            || ordinal >= tco.ParamSlots.Count
            || !tco.ParamFacts[tco.ParamSlots[ordinal]].FreshClosureRebuild
            || !tco.RuntimeManagedClosureActiveSlots.ContainsKey(tco.ParamSlots[ordinal]))
        {
            return false;
        }

        bool sawLiteral = false;
        foreach (PendingTcoReset reset in _pendingTcoResets.Values)
        {
            if (!ReferenceEquals(reset.Tco, tco))
            {
                continue;
            }

            if (ordinal >= reset.ArgTemps.Length)
            {
                return false;
            }

            if (reset.PassThrough[ordinal])
            {
                continue;
            }

            if (!IsFreshClosureRebuildExpr(reset.ArgExpressions[ordinal])
                || !(reset.RuntimeManagedArgResults[ordinal] || IsRuntimeManagedResultTemp(reset.ArgTemps[ordinal])))
            {
                return false;
            }

            sawLiteral = true;
        }

        return sawLiteral;
    }

    private readonly Dictionary<FuncKey, HashSet<int>> _chainedFreshClosureOrdinals = [];

    // A closure literal capturing a parameter some self-call rebuilds as a fresh closure (its own
    // predecessor, `given (x) -> f(x) + n`): each closure of the chain takes a reference to the
    // predecessor it captures, so the position is counted and the chain is released link by link
    // with the closure the loop returns. The position is recorded: it stays in the arena where its
    // function type is not admitted to reference-counted data, since a link may then hold an arena
    // closure no copy can own (GRC_NO_CHAINEDCLOSURECOUNTED restores the decline for every chain).
    private bool DeclinesChainedFreshClosure(FuncKey function, TcoParamFactsState state, int position)
    {
        if (!CapturesFreshClosureParameter(state, position))
        {
            return false;
        }

        if (!SuccessorClosureRetainsParameterEnabled
            || Environment.GetEnvironmentVariable("GRC_NO_CHAINEDCLOSURECOUNTED") is not null)
        {
            return true;
        }

        if (!_chainedFreshClosureOrdinals.TryGetValue(function, out HashSet<int>? ordinals))
        {
            ordinals = [];
            _chainedFreshClosureOrdinals[function] = ordinals;
        }

        ordinals.Add(position);
        return false;
    }

    // A closure position whose exit keeps the parameter in something it builds stays in the arena,
    // chained or not: the exit releases the counted slot under the value that holds its closure
    // (GRC_NO_EXITKEPTCLOSUREPOSITION restores the counted placement for positions that are no chain).
    private bool CountedClosurePositionDeclined(TcoContext tco, int ordinal)
        => ChainedClosurePositionDeclined(tco, ordinal)
            || SuccessorClosureRetainsParameterEnabled
                && Environment.GetEnvironmentVariable("GRC_NO_EXITKEPTCLOSUREPOSITION") is null
                && AnyExitKeepsParameter(tco, ordinal);

    private bool ChainedClosurePositionDeclined(TcoContext tco, int ordinal)
        => tco.ChainedFreshClosureOrdinals.Contains(ordinal)
            && (AnyExitKeepsParameter(tco, ordinal)
            || !(tco.ParamTypes.TryGetValue(ordinal, out TypeRef? type)
                && Prune(type) is TypeRef.TFun function
                && !ContainsUnresolvedLayoutType(function, [])
                && IsClosureDataAdmissible(function)));

    // An exit of the loop that keeps the chain's parameter in something it builds (a closure
    // capturing it, an aggregate or a call's argument holding it): the exit releases the slot's
    // reference, which such a value does not share, so the chain stays in the arena there. An exit
    // handing the parameter on as it is, or only calling it, keeps nothing.
    private bool AnyExitKeepsParameter(TcoContext tco, int ordinal)
    {
        if (tco.Body is not { } body || ordinal >= tco.ParamNames.Count)
        {
            return true;
        }

        List<Expr> exits = [];
        CollectLoopExitLeaves(body, tco.SelfName, exits, 0);
        string name = tco.ParamNames[ordinal];
        return exits.Any(exit => exit is not Expr.Var && ExpressionKeepsName(exit, name, 0));
    }

    private bool ExpressionKeepsName(Expr expression, string name, int depth)
    {
        if (depth > 256)
        {
            return true;
        }

        switch (expression)
        {
            case Expr.Var:
                return false;
            case Expr.Lambda lambda:
                return FreeVars(lambda.Body, new HashSet<string>(StringComparer.Ordinal) { lambda.ParamName }).Contains(name);
            case Expr.Call call:
                return IsNamed(call.Arg, name)
                    || !IsNamed(call.Func, name) && ExpressionKeepsName(call.Func, name, depth + 1)
                    || ExpressionKeepsName(call.Arg, name, depth + 1);
            default:
                List<Expr> children = [.. EnumerateChildren(expression)];
                return children.Count == 0
                    ? FreeVars(expression, new HashSet<string>(StringComparer.Ordinal)).Contains(name)
                    : children.Any(child => IsNamed(child, name) || ExpressionKeepsName(child, name, depth + 1));
        }
    }

    private static bool IsNamed(Expr expression, string name)
        => expression is Expr.Var { Name: var variable } && string.Equals(variable, name, StringComparison.Ordinal);
}
