using Ashes.Frontend;

namespace Ashes.Semantics;

// A let chain's result that is itself a call returning a closure of a declined type, or chooses one
// (`let k = length(xs) in if k > 100 then countOf(xs) else g`), escapes as a let bound to that call
// and returned does (Lowering.EscapingLetClosureArgumentArenaCopy.cs): the arena closure the call
// builds over the chain's let owner borrowed it, so the owner was kept for the rest of the program.
// The terminal's calls are handed arena copies of their let arguments the same way, and the owner
// is released at the end of its scope (GRC_NO_ESCAPINGTERMINALCLOSUREARGUMENTARENACOPY).
public sealed partial class Lowering
{
    private static bool EscapingTerminalClosureArgumentArenaCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ESCAPINGTERMINALCLOSUREARGUMENTARENACOPY") is null
            && EscapingLetClosureArgumentArenaCopyEnabled;

    private List<Expr.Call> EnterEscapingTerminalCalls(Expr terminal)
    {
        List<Expr.Call> added = [];
        if (EscapingTerminalClosureArgumentArenaCopyEnabled
            && GeneralRcEnabled
            && _tcoCtx is null)
        {
            CollectEscapingValueCalls(terminal, added, 0);
        }

        return added;
    }

    // A let whose value can hold no text or bytes (`let k = length(xs)`, an Int) hands its body no
    // view of the owner its call reads, whatever that call returns: the owner is not viewed through it
    // (GRC_NO_BYTELESSLETVIEW). Known once the let's value is lowered, so the scope's end asks again.
    private readonly HashSet<Expr.Let> _bytelessLetValues = new(ReferenceEqualityComparer.Instance);

    private void NoteBytelessLetValue(Expr.Let let, int valueTemp, TypeRef valueType)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_BYTELESSLETVIEW") is null
            && EscapingTerminalClosureArgumentArenaCopyEnabled
            && !ContainsUnresolvedLayoutType(Prune(valueType), [])
            && !HasFreeTypeVariables(Prune(valueType))
            && ((!TypeCarriesTextBytes(valueType, [])
                    && !ResultTypeMayHoldClosure(valueType, new HashSet<string>(StringComparer.Ordinal)))
                || IsCountedOwningClosureValue(valueTemp, valueType)
                || IsCountedOwnedTextValue(valueTemp, valueType)))
        {
            _bytelessLetValues.Add(let);
        }
        else
        {
            _bytelessLetValues.Remove(let);
        }
    }

    private bool IsBytelessLetValue(Expr.Let let) => _bytelessLetValues.Contains(let);

    // A string or byte buffer the let owns on the reference-counted heap (`let h = headOr(xs)`, the
    // call's result owned or copied there) holds its bytes itself: a view of another value's bytes is
    // always an arena value, and the copy onto that heap writes the bytes out. A borrowed read may
    // still be one of the owner's own cells (GRC_NO_COUNTEDTEXTLETVIEW).
    private bool IsCountedOwnedTextValue(int valueTemp, TypeRef valueType)
        => Environment.GetEnvironmentVariable("GRC_NO_COUNTEDTEXTLETVIEW") is null
            && Prune(valueType) is TypeRef.TStr or TypeRef.TBytes
            && IsRuntimeManagedResultTemp(valueTemp)
            && !IsBorrowedOwnershipTemp(valueTemp);

    // A counted closure of a type admitted to counted data (`let f = headOf(xs)`) holds references of
    // its own to what it captured (CountedResultOwnsItsClosures), so it names no bytes of the owner
    // its call read either (GRC_NO_COUNTEDCLOSURELETVIEW).
    private bool IsCountedOwningClosureValue(int valueTemp, TypeRef valueType)
        => Environment.GetEnvironmentVariable("GRC_NO_COUNTEDCLOSURELETVIEW") is null
            && Prune(valueType) is TypeRef.TFun
            && IsRuntimeManagedResultTemp(valueTemp)
            && CountedResultOwnsItsClosures(valueType, new HashSet<string>(StringComparer.Ordinal));

    // An `if` branch returning a counted closure owner of a declined type (`if c then f else g`,
    // `f = headOf(xs)` counted, `g` an arena closure) took a reference of its own for the join; a
    // join of a declined type is an arena value, which no consumer releases, so that reference was
    // never released. The branch hands the join the closure's arena copy, running its label's twin,
    // and the owner is released by its own scope; a closure without a copy keeps the reference, as
    // before (GRC_NO_DECLINEDBRANCHCLOSUREARENACOPY). Not for a match arm, whose own arena window
    // ends at the arm.
    private TypeRef.TFun? DeclinedBranchClosureType(OwnershipInfo owner, bool matchArm)
        => !matchArm
            && _declinedBranchSibling is { } sibling
            && SiblingIsArenaClosure(sibling)
            && Environment.GetEnvironmentVariable("GRC_NO_DECLINEDBRANCHCLOSUREARENACOPY") is null
            && ArenaClosureTwinEnabled
            && GeneralRcEnabled
            && !_collectInferredTraitElaboration
            && _closureLabelFacts is not null
            && CanArenaCopyCapturedClosure(owner)
            && ResolveTypeDeep(owner.Type!) is TypeRef.TFun function
            && !HasFreeTypeVariables(function)
            && !IsClosureTypeAdmitted(function)
                ? function
                : null;

    // The sibling of the `if` branch whose result is being transferred.
    private Expr? _declinedBranchSibling;

    // A sibling whose result is a closure literal or a binding with no counted owner is an arena
    // value, so the join is one: a join of two counted owners keeps its counted references.
    private bool SiblingIsArenaClosure(Expr sibling)
    {
        Expr result = sibling;
        while (result is Expr.Let let)
        {
            result = let.Body;
        }

        return result switch
        {
            Expr.Lambda => true,
            Expr.Var variable => LookupOwnedValue(variable.Name) is { RuntimeManaged: false }
                && Lookup(variable.Name) is Binding.Local or Binding.Scheme,
            Expr.Call call => IsCallOverCountedDeclinedClosure(call),
            _ => false,
        };
    }

    // A chain ending in `if c then f else g` over two let-bound closures of an admitted type joins
    // references each branch already owns: a counted owner's branch retained it for the join, and an
    // arena closure's branch hands the arena value the function's return copies onto the counted
    // heap (OwnAdmittedClosureResult), releasing the owners kept for it behind the copy. The let's own
    // admitted copy retained the counted join a second time, and since it settled the result early the
    // owners kept for the arena closure were never released (GRC_NO_OWNEDCLOSUREJOINLETCOPY).
    private readonly HashSet<Expr> _ownedClosureJoinTerminals = new(ReferenceEqualityComparer.Instance);

    // Asked while the chain's bindings are still in scope: the chain's frames, unwound right after,
    // ask by the terminal. Only the latest chain's terminal is held, so a lowering of the same
    // expression elsewhere (another specialization) asks afresh.
    private (int Temp, TypeRef Type) NoteOwnedClosureJoin(Expr terminal, (int Temp, TypeRef Type) result)
    {
        _ownedClosureJoinTerminals.Clear();
        _nestedOwnedClosureJoinBranches.Clear();
        if (!IsJoinOfOwnedClosureBranches(terminal, result.Type))
        {
            return result;
        }

        if (IsFunctionResultTerminal(terminal))
        {
            _ownedClosureJoinTerminals.Add(terminal);
            return result;
        }

        if (Environment.GetEnvironmentVariable("GRC_NO_NESTEDOWNEDCLOSUREJOINCOPY") is not null)
        {
            return result;
        }

        Expr.If join = (Expr.If)terminal;
        _ownedClosureJoinTerminals.Add(terminal);
        _nestedOwnedClosureJoinBranches.Add(((Expr.Var)join.Then).Name);
        _nestedOwnedClosureJoinBranches.Add(((Expr.Var)join.Else).Name);
        return (EmitOwnedJoinClosureCopy(result.Temp, Prune(result.Type)), result.Type);
    }

    // A chain ending in such a join that is not the function's result (`let r = (.. if c then f else
    // g) in given (u) -> r(u)`) settles it where it ends: an arena branch's closure is copied onto the
    // counted heap by its normalizer, and a counted branch's reference, already the join's own, is
    // kept as it is. The copy holds references of its own, so the branch lets no longer view the
    // owners their calls read, and those owners are released at their scope's end
    // (GRC_NO_NESTEDOWNEDCLOSUREJOINCOPY).
    private readonly HashSet<string> _nestedOwnedClosureJoinBranches = new(StringComparer.Ordinal);

    private int EmitOwnedJoinClosureCopy(int joinTemp, TypeRef resultType)
    {
        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, joinTemp));
        string doneLabel = NewLabel("rc_owned_join_closure_done");
        int zeroTemp = NewTemp();
        int presentTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.CmpIntNe(presentTemp, joinTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, doneLabel));
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, joinTemp));
        int copiedTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(copiedTemp, 1));
        int arenaTemp = NewTemp();
        Emit(new IrInst.SubInt(arenaTemp, copiedTemp, countedTemp));
        Emit(new IrInst.JumpIfFalse(arenaTemp, doneLabel));
        int copyTemp = NewTemp();
        Emit(new IrInst.CopyOutClosure(copyTemp, joinTemp, RuntimeManaged: true, IrInst.CopyOutPurpose.RcNormalization));
        Emit(new IrInst.StoreLocal(resultSlot, copyTemp));
        Emit(new IrInst.Label(doneLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        MarkRuntimeManagedTemp(resultTemp, type: resultType);
        _stageClosureResultCopies.Add(_inst[^1]);
        return resultTemp;
    }

    // At each of the chain's let frames: the let's own result settling, unless the chain's join
    // already was; a branch let read only by the join views nothing once the join is copied.
    private (int Temp, TypeRef Type) SettleChainLetResult(Expr.Let let, Expr terminal, (int Temp, TypeRef Type) result)
    {
        if (!_ownedClosureJoinTerminals.Contains(terminal))
        {
            return OwnStageClosureLetResult(let.Name, result);
        }

        if (_nestedOwnedClosureJoinBranches.Contains(let.Name) && CountNameOccurrences(let.Body, let.Name) == 1)
        {
            _bytelessLetValues.Add(let);
        }

        return result;
    }

    private bool IsJoinOfOwnedClosureBranches(Expr terminal, TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_OWNEDCLOSUREJOINLETCOPY") is null
            && GeneralRcEnabled
            && _tcoCtx is null
            && terminal is Expr.If join
            && ResolveTypeDeep(resultType) is TypeRef.TFun function
            && !HasFreeTypeVariables(function)
            && IsClosureDataAdmissible(function)
            && IsOwnedClosureBranch(join.Then)
            && IsOwnedClosureBranch(join.Else);

    // The body of the function being lowered: only a chain the function returns has its result
    // settled by the function's own result copy.
    private Expr? _functionBodyExpr;

    private TypeRef? _functionBodyResultType;

    private (int, TypeRef) WithFunctionBody(Expr body, TypeRef resultType, Func<(int, TypeRef)> lower)
    {
        (Expr? outer, TypeRef? outerResultType) = (_functionBodyExpr, _functionBodyResultType);
        (_functionBodyExpr, _functionBodyResultType) = (body, resultType);
        NoteNamedCallResultsOf(body);
        try
        {
            return lower();
        }
        finally
        {
            (_functionBodyExpr, _functionBodyResultType) = (outer, outerResultType);
        }
    }

    private bool IsFunctionResultTerminal(Expr terminal)
    {
        Expr? current = _functionBodyExpr;
        while (current is Expr.Let let)
        {
            current = let.Body;
        }

        return ReferenceEquals(current, terminal);
    }

    private bool IsOwnedClosureBranch(Expr branch)
        => branch is Expr.Var variable
            && Lookup(variable.Name) is Binding.Local or Binding.Scheme
            && LookupOwnedValue(variable.Name) is { IsResource: false, IsResourceBearing: false, PerceusPatternOwner: false } owner
            && (Lookup(variable.Name) switch
            {
                Binding.Local local => local.Slot,
                Binding.Scheme scheme => scheme.Slot,
                _ => -1,
            }) == owner.Slot;

    private void LeaveEscapingTerminalCalls(List<Expr.Call> added)
    {
        foreach (Expr.Call call in added)
        {
            _escapingLetValueCalls.Remove(call);
        }
    }
}
