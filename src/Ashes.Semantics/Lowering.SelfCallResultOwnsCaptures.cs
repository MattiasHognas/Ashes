using System.Collections.Immutable;
using Ashes.Frontend;

namespace Ashes.Semantics;

// A let owner put in a cell a function hands to itself (`let reaches = .. in (given (u) -> .. reaches)
// :: factsOf(rest)(Some(reaches))`) was kept for the rest of the program: the closures the call returns
// may have been built over the cell. They were not when every result of the function is built from
// closure literals and self calls alone, and each literal captured scalars, top-level functions and
// arena copies of its owners: whatever step of the recursion built a closure, it reads nothing of an
// argument. The literals of a later arm are lowered after the call, so the owner's release at the end
// of its let stands behind a constant switched on when the function is finished and all of them are
// known (GRC_NO_SELFCALLRESULTOWNSCAPTURES).
public sealed partial class Lowering
{
    private static bool SelfCallResultOwnsCapturesEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_SELFCALLRESULTOWNSCAPTURES") is null;

    // Per closure literal, whether its environment as last lowered reads none of its function's values.
    private readonly Dictionary<Expr.Lambda, bool> _literalOwnsCaptures = new(ReferenceEqualityComparer.Instance);

    // The owners whose only borrow by an arena closure is through the arguments of a self call.
    private readonly HashSet<OwnershipInfo> _selfCallBorrowedOwners = new(ReferenceEqualityComparer.Instance);

    private bool _notingSelfCallArguments;

    private readonly record struct SelfCallOwnerGuard(List<IrInst> Body, int GuardTemp, SelfFunction Function);

    private readonly List<SelfCallOwnerGuard> _selfCallOwnerGuards = [];

    private void BeginLiteralCaptures(Expr.Lambda lambda, bool ownEnvironment)
        => _literalOwnsCaptures[lambda] = ownEnvironment;

    private int NoteLiteralCapture(Expr.Lambda lambda, string capture, int captureTemp, int storedTemp, TypeRef captureType)
    {
        if (CanArenaReset(Prune(captureType)))
        {
            return storedTemp;
        }

        bool topLevelFunction = TryResolveKnownFunctionLabel(capture, out string label)
            && _closureLayoutsByLabel.TryGetValue(label, out (IReadOnlyList<string> Captures, int Records) layout)
            && layout.Captures.Count == 0
            && layout.Records == 0;
        bool copied = storedTemp != captureTemp
            && LookupOwnedValue(capture) is { } owner
            && _arenaCopiedCapturesByLambda.TryGetValue(lambda, out List<OwnershipInfo>? owners)
            && owners.Contains(owner)
            && HoldsNoArenaClosure(captureType, new HashSet<string>(StringComparer.Ordinal));
        bool loopParameterCopied = storedTemp != captureTemp && IsNotedFunctionTemp(_loopParameterCaptureCopies, storedTemp);
        if (!topLevelFunction && !copied && !loopParameterCopied)
        {
            _literalOwnsCaptures[lambda] = false;
        }

        return storedTemp;
    }

    // The arena copies closure literals store of a loop's counted parameters.
    private readonly Dictionary<object, HashSet<int>> _loopParameterCaptureCopies = NewFunctionTempNotes();

    // A complete copy of a loop's parameter is the literal's own as an owner's is. Without the note
    // `build(s)(n) = if .. then [] else (given (u) -> .. s) :: build(s)(n - 1)` was taken to return
    // closures over s, and every call kept its own copy of the string
    // (GRC_NO_LOOPPARAMETERCAPTURECOPIED).
    private int NoteLoopParameterCaptureCopy(int copyTemp, TypeRef type)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_LOOPPARAMETERCAPTURECOPIED") is null
            && EmitDeepCopyIsComplete(type)
            && HoldsNoArenaClosure(type, new HashSet<string>(StringComparer.Ordinal)))
        {
            NoteFunctionTemp(_loopParameterCaptureCopies, copyTemp);
        }

        return copyTemp;
    }

    // A recursive function by its innermost stage, the one whose body makes the self calls, and by the
    // label that stage is lowered under.
    private sealed record SelfFunction(string Name, Expr Body, int ParameterCount);

    private readonly Dictionary<Expr.Lambda, SelfFunction> _selfFunctions = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, SelfFunction> _selfFunctionsByLabel = new(StringComparer.Ordinal);

    private void NoteSelfFunction(Expr.Lambda outermost, string name, Expr body, int parameterCount)
    {
        Expr.Lambda stage = outermost;
        while (!ReferenceEquals(stage.Body, body) && stage.Body is Expr.Lambda inner)
        {
            stage = inner;
        }

        if (ReferenceEquals(stage.Body, body) && !RebindsName(body, name))
        {
            _selfFunctions[stage] = new SelfFunction(name, body, parameterCount);
        }
    }

    private void NoteSelfFunctionLabel(string label, Expr.Lambda lambda)
    {
        if (_selfFunctions.TryGetValue(lambda, out SelfFunction? function))
        {
            _selfFunctionsByLabel[label] = function;
        }
    }

    private SelfFunction? FunctionBeingLowered()
        => _loweringLambdaLabels.TryPeek(out string? label) ? _selfFunctionsByLabel.GetValueOrDefault(label) : null;

    private bool IsOwnSelfCall(Expr rootExpr, int argumentCount)
        => SelfCallResultOwnsCapturesEnabled
            && FunctionBeingLowered() is { } function
            && argumentCount == function.ParameterCount
            && rootExpr is Expr.Var variable
            && string.Equals(variable.Name, function.Name, StringComparison.Ordinal);

    // Every borrow of an owner by an arena closure passes here before it is recorded.
    private void NoteBorrowPath(OwnershipInfo? owned)
    {
        if (owned is null)
        {
            return;
        }

        if (!_notingSelfCallArguments)
        {
            _selfCallBorrowedOwners.Remove(owned);
        }
        else if (!owned.BorrowedByArenaClosure)
        {
            _selfCallBorrowedOwners.Add(owned);
        }
    }

    private bool TryReleaseOwnerBehindSelfCallProof(OwnershipInfo owner)
    {
        if (!_selfCallBorrowedOwners.Contains(owner)
            || FunctionBeingLowered() is not { } function
            || !GeneralRcEnabled
            || _inCoroutineBody
            || owner.FrameDepth != _lambdaDepth
            || owner is not { RuntimeManaged: true, IsResource: false, IsResourceBearing: false, PerceusPatternOwner: false, PlacedPatternOwnerRelease: null, Type: { } type }
            || ContainsUnresolvedLayoutType(type, [])
            || HasFreeTypeVariables(type))
        {
            return false;
        }

        string keptLabel = NewLabel("self_call_owner_kept");
        int guardTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(guardTemp, 0));
        Emit(new IrInst.JumpIfFalse(guardTemp, keptLabel));
        int valueTemp = NewTemp();
        Emit(new IrInst.LoadLocal(valueTemp, owner.Slot));
        EmitRuntimeManagedChildDrop(valueTemp, Prune(type));
        int clearedTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(clearedTemp, 0));
        Emit(new IrInst.StoreLocal(owner.Slot, clearedTemp));
        Emit(new IrInst.Label(keptLabel));
        _selfCallOwnerGuards.Add(new SelfCallOwnerGuard(_inst, guardTemp, function));

        // Without the proof the owner is kept as any other is, for the function's return to hand on
        // with the closures (`reader(tailOf(found)) :: readers(n - 1)(Some(x :: found))`, the reader
        // built by a call, left the list `found` to nobody); its slot is empty once released here
        // (GRC_NO_SELFCALLOWNERHANDEDON).
        if (Environment.GetEnvironmentVariable("GRC_NO_SELFCALLOWNERHANDEDON") is null)
        {
            return false;
        }

        if (!TryKeepAppliedClosureInOwnedSlot(owner) && !TryKeepMatchArmOwnerInOwnedSlot(owner))
        {
            owner.ReleaseKind = ResourceReleaseKind.Moved;
        }

        return true;
    }

    private void TurnOnSelfCallOwnerGuards()
    {
        foreach (SelfCallOwnerGuard guard in _selfCallOwnerGuards.Where(guard => ReferenceEquals(guard.Body, _inst)).ToList())
        {
            _selfCallOwnerGuards.Remove(guard);
            int index = ResultReadsNoArgument(guard.Function.Body, guard.Function, [], 0)
                ? _inst.FindIndex(instruction => instruction is IrInst.LoadConstInt constant && constant.Target == guard.GuardTemp)
                : -1;
            if (index >= 0 && _inst[index] is IrInst.LoadConstInt off)
            {
                _inst[index] = off with { Value = 1 };
            }
        }
    }

    // A literal never lowered in this form has no entry and fails the proof. A name bound to such a
    // value (`let others = factsOf(rest)(Some(reaches)) in f :: others`) is one of its own.
    private bool ResultReadsNoArgument(Expr expression, SelfFunction function, ImmutableHashSet<string> independent, int depth)
    {
        bool Independent(Expr part) => ResultReadsNoArgument(part, function, independent, depth + 1);
        return depth <= 64 && expression switch
        {
            Expr.IntLit or Expr.UIntLit or Expr.FloatLit or Expr.StrLit or Expr.RuneLit or Expr.BoolLit => true,
            Expr.Var variable => independent.Contains(variable.Name),
            Expr.Lambda lambda => _literalOwnsCaptures.GetValueOrDefault(lambda),
            Expr.Let let => ResultReadsNoArgument(
                let.Body,
                function,
                !RebindsName(let.Body, let.Name) && Independent(let.Value) ? independent.Add(let.Name) : independent.Remove(let.Name),
                depth + 1),
            Expr.LetRecursive recursive => ResultReadsNoArgument(recursive.Body, function, independent.Remove(recursive.Name), depth + 1),
            Expr.If conditional => Independent(conditional.Then) && Independent(conditional.Else),
            Expr.Match match => match.Cases.All(matchCase => Independent(matchCase.Body)),
            Expr.Cons or Expr.ListLit or Expr.TupleLit or Expr.RecordLit => EnumerateChildren(expression).All(Independent),
            Expr.Call call when IsConstructorApplication(call, out List<Expr> fields) => fields.TrueForAll(Independent),
            Expr.Call call => IsFullCallOf(call, function),
            _ => false,
        };
    }

    private static bool IsFullCallOf(Expr.Call call, SelfFunction function)
    {
        int arguments = 0;
        Expr current = call;
        while (current is Expr.Call application)
        {
            arguments++;
            current = application.Func;
        }

        return arguments == function.ParameterCount
            && current is Expr.Var variable
            && string.Equals(variable.Name, function.Name, StringComparison.Ordinal);
    }
}
