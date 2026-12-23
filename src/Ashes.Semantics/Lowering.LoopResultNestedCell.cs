using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // The constructor being built as a field of the constructor a loop returns, at any depth
    // (`Deep(xs)("w")` in `then Error(Deep(xs)("w")) else find(rest)`).
    private Expr? _loopResultNestedCell;

    // Called where a constructor's argument is lowered: whether the argument is part of the loop's
    // result, as the constructor is the result itself or such a field already.
    private Expr? EnterLoopResultNestedCell(Expr argument, bool declined)
    {
        Expr? saved = _loopResultNestedCell;
        bool ofResult = _loopResultConstructorField is not null || (saved is not null && IsArgumentOfConstructorCall(saved, argument));
        _loopResultNestedCell = !declined && ofResult && IsConstructorExpression(StripOrSelf(argument)) ? StripOrSelf(argument) : null;
        return saved;
    }

    private static bool IsArgumentOfConstructorCall(Expr call, Expr argument)
    {
        while (call is Expr.Call application)
        {
            if (ReferenceEquals(application.Arg, argument))
            {
                return true;
            }

            call = application.Func;
        }

        return false;
    }

    // Such a cell holding a value the loop matched out of its list stays in the arena when it builds
    // nothing fresh, and the duplicate it took of the value had no owner, where the constructor the
    // loop returns hands its own to a slot (HandFreshConstructorChildrenToOwnedSlots). The exit
    // released the list and every call left the value behind. The duplicate goes to an owned slot the
    // same way, released once the return has settled the result (GRC_NO_LOOPRESULTNESTEDCELL).
    // Always false: the cell is not placed on the reference-counted heap.
    private bool KeepMatchedPartsOfLoopResultNestedCell(IReadOnlyList<Expr> arguments, IReadOnlyList<int> argumentTemps, IReadOnlyList<TypeRef> argumentTypes)
    {
        if (_loopResultNestedCell is not { } cell
            || Environment.GetEnvironmentVariable("GRC_NO_LOOPRESULTNESTEDCELL") is not null
            || arguments.Count == 0
            || !IsArgumentOfConstructorCall(cell, arguments[0]))
        {
            return false;
        }

        for (int i = 0; i < arguments.Count; i++)
        {
            TypeRef fieldType = Prune(argumentTypes[i]);
            if (!CanArenaReset(fieldType)
                && !ContainsUnresolvedLayoutType(fieldType, [])
                && IsArenaCellPatternOwnerMarker(argumentTemps[i])
                && IsBorrowedRetainableParameterType(fieldType))
            {
                HandArenaCellMarkerToOwnedSlot(argumentTemps[i], fieldType);
                _ownedSlotConstructorArguments.Add(arguments[i]);
            }
        }

        return false;
    }
}
