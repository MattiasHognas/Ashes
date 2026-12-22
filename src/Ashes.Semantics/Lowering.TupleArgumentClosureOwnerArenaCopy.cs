using Ashes.Frontend;

namespace Ashes.Semantics;

// A tuple literal handed to a call whose escaping result may hold an arena closure built over it
// (`capturePair((a, b))`, a and b lets bound to counted closures) is an arena tuple holding the
// lets' closures as they are, so their owners were kept for the rest of the program
// (TupleArgumentClosureBorrow), and a closure a curry stage handed back (`b = mk(n) |> same`) waited
// in an owned slot the result reached. The call is handed a copy of the tuple instead, made where
// the tuple was, whose closure elements are arena copies running the twins of their labels
// (Lowering.ArenaClosureTwin.cs), demoted through a slot as an arena aggregate's element is: the
// owners are not marked borrowed and are released at the end of their scopes, and the slot is out
// of the result's reach. A counted closure whose label has no copy is stored with a reference of
// its own, as an arena closure capturing it does (GRC_NO_TUPLEARGUMENTCLOSUREOWNERARENACOPY).
public sealed partial class Lowering
{
    private static bool TupleArgumentClosureOwnerArenaCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_TUPLEARGUMENTCLOSUREOWNERARENACOPY") is null;

    private bool TryCopyClosureOwnersOfTupleArgument(Expr argument, int argumentTemp, TypeRef finalResultType, out int copyTemp)
    {
        copyTemp = argumentTemp;
        if (!TupleArgumentClosureOwnerArenaCopyEnabled
            || !TupleArgumentClosureBorrowEnabled
            || !ArenaClosureOwnerKeptEnabled
            || !ArenaClosureTwinEnabled
            || !GeneralRcEnabled
            || _inCoroutineBody
            || argument is not Expr.TupleLit tuple
            || DefinitionOf(argumentTemp) is not IrInst.Alloc { RuntimeManaged: false }
            || HoldsNoArenaClosure(finalResultType, new HashSet<string>(StringComparer.Ordinal))
            || !tuple.Elements.Any(element => CopiedTupleClosureType(element) is not null))
        {
            return false;
        }

        copyTemp = NewTemp();
        Emit(new IrInst.Alloc(copyTemp, tuple.Elements.Count * 8));
        for (int index = 0; index < tuple.Elements.Count; index++)
        {
            int fieldTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(fieldTemp, argumentTemp, index * 8));
            if (CopiedTupleClosureType(tuple.Elements[index]) is { } closureType)
            {
                fieldTemp = EmitDemotedClosureArenaCopy(fieldTemp, closureType);
                _arenaCopiedClosureArguments.Add(tuple.Elements[index]);
            }

            Emit(new IrInst.StoreMemOffset(copyTemp, index * 8, fieldTemp));
        }

        return true;
    }

    // The closure type of an element naming a let bound to a closure, an arena copy of which can be
    // made: a counted owner, or a closure some owned slot keeps.
    private TypeRef? CopiedTupleClosureType(Expr element)
        => element is Expr.Var variable
            && LookupOwnedValue(variable.Name) is { ReleaseKind: ResourceReleaseKind.None, IsResource: false, IsResourceBearing: false, IsDropped: false, Type: { } type }
            && Prune(type) is TypeRef.TFun function
            && !ContainsUnresolvedLayoutType(function, [])
            && !HasFreeTypeVariables(function)
                ? function
                : null;

    // The closure's arena copy when it is counted and its label has one; the closure itself, with a
    // reference of its own when it is counted, otherwise.
    private int EmitDemotedClosureArenaCopy(int closureTemp, TypeRef closureType)
    {
        int slot = NewLocal();
        string doneLabel = NewLabel("rc_arena_demote_done");
        Emit(new IrInst.StoreLocal(slot, closureTemp));
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, closureTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, doneLabel));
        string keptLabel = NewLabel("rc_arena_demote_kept");
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int copyTemp = NewTemp();
        Emit(new IrInst.CallKnown(copyTemp, ArenaClosureCopyDispatcherLabel(closureType), zeroTemp, closureTemp));
        _resultIndependentArgumentCalls.Add(_inst[^1]);
        int copiedTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(copiedTemp, copyTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(copiedTemp, keptLabel));
        Emit(new IrInst.StoreLocal(slot, copyTemp));
        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(keptLabel));
        Emit(new IrInst.RcDup(NewTemp(), closureTemp, RuntimeManaged: true));
        Emit(new IrInst.Label(doneLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, slot));
        return resultTemp;
    }
}
