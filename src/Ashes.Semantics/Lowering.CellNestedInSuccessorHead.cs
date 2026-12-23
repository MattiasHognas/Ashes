using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// The head of a cell a self call pushes may itself be built from parts matched out of the list the
/// loop walks: a cell grown in it (<c>loop(("c" :: xs) :: rest)</c>, <c>(a, "c" :: xs) :: rest</c>),
/// a tuple a branch answers (<c>(if c then (a, b) else (b, a)) :: rest</c>), or the branch's text
/// (<c>(if c then a else "n") :: rest</c>). Each takes a reference to the parts it holds. The back
/// edge copies the pushed cell with its head, and the copy takes references of its own, so the
/// first ones were given back by nothing. They go to owned slots, as those of an inner cell of the
/// chain itself do (<c>GRC_NO_NESTEDSUCCESSORCELLPARTS</c>).
/// </summary>
public sealed partial class Lowering
{
    private static bool NestedSuccessorCellPartsEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_NESTEDSUCCESSORCELLPARTS") is null;

    private void KeepMatchedPartsOfNestedCellOwned(Expr.Cons cons, LoweredValue head, int tailTemp, TypeRef tailType)
    {
        if (!NestedSuccessorCellPartsEnabled || !GeneralRcEnabled || !IsInCountedSuccessorHead(cons, behindBranch: false))
        {
            return;
        }

        HandNestedPartToOwnedSlot(cons.Head, head.Temp, head.Type);
        HandNestedPartToOwnedSlot(cons.Tail, tailTemp, tailType);
    }

    // A tuple written directly as the head only borrows its parts; one a branch answers has taken
    // its references by the time the arms join.
    private void KeepMatchedPartsOfBranchTupleOwned(Expr.TupleLit tuple, List<(int Temp, TypeRef Type)> duplicates, bool runtimeManaged)
    {
        if (runtimeManaged
            || duplicates.Count == 0
            || !NestedSuccessorCellPartsEnabled
            || !GeneralRcEnabled
            || !IsInCountedSuccessorHead(tuple, behindBranch: true))
        {
            return;
        }

        foreach ((int temp, TypeRef type) in duplicates)
        {
            HandNestedMarkerToOwnedSlot(temp, type);
        }
    }

    private void HandNestedPartToOwnedSlot(Expr part, int temp, TypeRef type)
    {
        if (IsOwnedBranchResult(part, temp) && !AnOwnedSlotAnswersFor(temp) && !ContainsUnresolvedLayoutType(Prune(type), []))
        {
            int ownedSlot = NewLocal();
            Emit(new IrInst.StoreLocal(ownedSlot, temp));
            RegisterGeneralRcOwnedSlot(ownedSlot, Prune(type));
            NoteFunctionTemp(_freshHeadsOwnedBySlot, temp);
            return;
        }

        HandNestedMarkerToOwnedSlot(temp, type);
    }

    private void HandNestedMarkerToOwnedSlot(int temp, TypeRef type)
    {
        if (IsArenaCellPatternOwnerMarker(temp)
            && !_handedOverMarkerSlots.Exists(marker => marker.MarkerTemp == temp && ReferenceEquals(marker.Body, _inst))
            && IsBorrowedRetainableParameterType(Prune(type)))
        {
            HandArenaCellMarkerToOwnedSlot(temp, Prune(type));
        }
    }

    // A branch every arm of which hands over a reference of its own.
    private bool IsOwnedBranchResult(Expr expression, int temp)
        => NestedSuccessorCellPartsEnabled
            && StripOrSelf(expression) is Expr.If or Expr.Match
            && IsRuntimeManagedResultTemp(temp)
            && (IsNormalizedJoinTemp(temp) || EveryArmStoresItsOwnReference(temp));

    private bool IsInCountedSuccessorHead(Expr part, bool behindBranch)
    {
        if (_tcoArgumentExpression is not { } argument
            || _tcoArgumentDestination is not { } destination
            || !destination.Loop.IsRuntimeManagedSlot(destination.Slot))
        {
            return false;
        }

        for (Expr current = StripOrSelf(argument); current is Expr.Cons cell; current = StripOrSelf(cell.Tail))
        {
            if (HoldsPart(cell.Head, part, behindBranch))
            {
                return true;
            }
        }

        return false;
    }

    // The part is the expression itself, a further cell of its chain, a part of a tuple, list or
    // constructor written there, or any of these in a branch or a let: with a branch asked for, only
    // below one. A call's argument belongs to the call.
    private bool HoldsPart(Expr expression, Expr part, bool behindBranch)
    {
        Expr current = StripOrSelf(expression);
        if (!behindBranch && ReferenceEquals(current, part))
        {
            return true;
        }

        return current switch
        {
            Expr.If conditional => HoldsPart(conditional.Then, part, false) || HoldsPart(conditional.Else, part, false),
            Expr.Match match => match.Cases.Any(matchCase => HoldsPart(matchCase.Body, part, false)),
            Expr.Let let => HoldsPart(let.Value, part, behindBranch) || HoldsPart(let.Body, part, behindBranch),
            Expr.Cons cell => HoldsPart(cell.Head, part, behindBranch) || HoldsPart(cell.Tail, part, behindBranch),
            Expr.TupleLit tuple => tuple.Elements.Any(element => HoldsPart(element, part, behindBranch)),
            Expr.ListLit list => list.Elements.Any(element => HoldsPart(element, part, behindBranch)),
            Expr.Call call when IsConstructorExpression(call) => ConstructorArgumentsOf(call).Any(argument => HoldsPart(argument, part, behindBranch)),
            _ => false,
        };
    }

    private static List<Expr> ConstructorArgumentsOf(Expr.Call call)
    {
        List<Expr> arguments = [];
        CollectCallArgs(call, arguments);
        return arguments;
    }
}
