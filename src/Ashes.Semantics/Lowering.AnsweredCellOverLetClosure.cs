using Ashes.Frontend;

namespace Ashes.Semantics;

// `let f = mk(i) in let b = Bx(f) in b`, or `if c then b else ..` in place of the last `b`: the arena
// cell answered by its name stores the counted closure `f` owns, and `f`'s let released it under the
// cell. `Bx(f)` written in the result's place, and `Ok(b)` around the name, take a reference of their
// own, kept in an owned slot the function releases once its result owns what it holds
// (RetainBorrowedRuntimeOwnersOfAlias). The bare name takes the same one. A type the branch can copy
// onto the counted heap has been copied there already and holds its own references, and a value that
// holds no closure is copied where the function returns it (GRC_NO_ANSWEREDCELLOVERLETCLOSURE).
public sealed partial class Lowering
{
    private static bool AnsweredCellOverLetClosureEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ANSWEREDCELLOVERLETCLOSURE") is null;

    // The names a chain of lets bound are out of reach for the branch or arm the chain stands in, so
    // the chain answers for them itself.
    private (int Temp, TypeRef Type) RetainOwnersOfAnsweredChainName(List<SequentialBindingFrame> frames, Expr terminal, (int Temp, TypeRef Type) result)
    {
        if (terminal is Expr.Var answered
            && frames.Exists(frame => string.Equals(frame.Name, answered.Name, StringComparison.Ordinal))
            && BorrowsLiveRuntimeOwner(answered))
        {
            RetainOwnersOfAnsweredCell(answered, result.Temp, result.Type);
        }

        return result;
    }

    private int CopyOrRetainOwnersOfAnsweredCell(Expr.Var answered, int branchTemp)
    {
        int ownedTemp = NormalizeBranchResultBorrowingRuntimeOwner(branchTemp);
        if (ownedTemp == branchTemp
            && _tempOwnershipFacts.TryGetValue(branchTemp, out LoweredTempOwnershipFact? fact)
            && fact.Type is { } type)
        {
            RetainOwnersOfAnsweredCell(answered, branchTemp, type);
        }

        return ownedTemp;
    }

    private void RetainOwnersOfAnsweredCell(Expr.Var answered, int answeredTemp, TypeRef type)
    {
        if (AnsweredCellOverLetClosureEnabled
            && GeneralRcEnabled
            && !_inCoroutineBody
            && !IsRuntimeManagedResultTemp(answeredTemp)
            && !HoldsNoArenaClosure(type, new HashSet<string>(StringComparer.Ordinal)))
        {
            RetainBorrowedRuntimeOwnersOfAlias(answered, answeredTemp, keepOwned: true);
        }
    }
}
