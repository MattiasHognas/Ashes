using Ashes.Frontend;

namespace Ashes.Semantics;

// A counted closure a call produced for the head of an arena cons cell (`mk(n) :: []`) has the cell
// as its only holder, and an arena cell releases nothing. A list literal's cell keeps such a head in
// an owned slot (IsLiteralFreshClosureHead); a cons cell kept only an escaping cell's general values,
// so the closure and everything it captured was left behind. It is kept the same way now, released
// once the function's result holds references of its own (GRC_NO_ARENACONSFRESHCLOSUREHEAD). A cell
// of the next iteration's argument is left to the back edge's own rules, and a function type the
// closure data gate declines to the arena copy (Lowering.ArenaCellFreshClosureHeadCopy.cs).
public sealed partial class Lowering
{
    private static bool ArenaConsFreshClosureHeadEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ARENACONSFRESHCLOSUREHEAD") is null;

    // A cell handed to a call inside the next iteration's argument (`loop(i - 1)(acc + run(mk(i) :: []))`)
    // is no cell of the parameter's new value, as a literal there is not: the call's result holds
    // references of its own to what it keeps (GRC_NO_TCOCALLARGUMENTCONS).
    private bool IsCallArgumentConsOfTcoArgument(Expr.Cons cons)
        => Environment.GetEnvironmentVariable("GRC_NO_TCOCALLARGUMENTCONS") is null
            && _tcoArgumentCallLiterals.Contains(cons);

    private void KeepArenaCellFreshClosureHeadOwned(Expr.Cons cons, LoweredValue head, bool headCopiedIntoArena)
    {
        if (!ArenaConsFreshClosureHeadEnabled
            || !GeneralRcEnabled
            || _inCoroutineBody
            || headCopiedIntoArena
            || (_tcoArgumentDestination is not null && !IsCallArgumentConsOfTcoArgument(cons))
            || IsBackEdgeCopiedCell(cons)
            || cons.Head is Expr.Var or Expr.QualifiedVar
            || IsNotedFunctionTemp(_freshHeadsOwnedBySlot, head.Temp)
            || !IsNewlyProducedRcTemp(head.Temp)
            || CollectsCallArgumentRetain(head.Temp)
            || ContainsUnresolvedLayoutType(Prune(head.Type), [])
            || !IsLiteralFreshClosureHead(head.Type))
        {
            return;
        }

        int ownedSlot = NewLocal();
        Emit(new IrInst.StoreLocal(ownedSlot, head.Temp));
        RegisterGeneralRcOwnedSlot(ownedSlot, Prune(head.Type));
        NoteFunctionTemp(_freshHeadsOwnedBySlot, head.Temp);
    }

    private static bool ClosureHeadOverCountedCellEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CLOSUREHEADOVERCOUNTEDCELL") is null;

    // A closure the arena would keep, heading a cell over a reference-counted one (a closure literal
    // or a parameter in `g :: mk(n) :: []`, `[g, mk(n)]`): its arena cell would be the only holder of
    // the cell after it. The head takes a reference of its own, or is copied onto the reference-
    // counted heap when it is an arena closure, which lets its cell follow
    // (GRC_NO_CLOSUREHEADOVERCOUNTEDCELL).
    private int OwnClosureHeadOverCountedCell(int headTemp, TypeRef elementType, LoweredValueRequest request)
    {
        TypeRef headType = Prune(elementType);
        if (!ClosureHeadOverCountedCellEnabled
            || !GeneralRcEnabled
            || !CanTestRepresentation
            || _inCoroutineBody
            || !ClosureListHeadRuleEnabled
            || headType is not TypeRef.TFun
            || !request.EmitsRuntime(LoweredValueRuntimeRepresentation.List)
            || IsRuntimeManageableListElement(headType, headTemp)
            || ContainsUnresolvedLayoutType(headType, [])
            || !IsClosureDataAdmissible(headType))
        {
            return headTemp;
        }

        int ownedTemp = EmitOwnedClosureListHead(headTemp);
        MarkRuntimeManagedTemp(ownedTemp, type: headType);
        _patternOwnerNormalizedTemps.Add(ownedTemp);
        return ownedTemp;
    }

    private LoweredValue OwnConsClosureHeadOverCountedCell(Expr.Cons cons, LoweredValue head, int tailTemp, LoweredValueRequest request)
        => cons.Tail is Expr.Cons
            && request.RuntimeTcoListTailSlot is null
            && !IsBackEdgeCopiedCell(cons)
            && DefinitionOf(tailTemp) is IrInst.Alloc { RuntimeManaged: true }
            && OwnClosureHeadOverCountedCell(head.Temp, head.Type, request) is int ownedTemp
            && ownedTemp != head.Temp
                ? CreateLoweredValue(ownedTemp, head.Type)
                : head;
}
