using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // The tuple literal a match takes apart in every arm, while that match lowers it.
    private Expr.TupleLit? _destructuredScrutineeTuple;

    // A tuple literal matched by tuple patterns only is no value of its own: no binding names it, no
    // arm can return or store it, and its elements are read only while the match runs, each exactly
    // as if the match had read the element's own expression. An element of unknown representation
    // (a parameter, or a field read of one) is therefore stored in it as it is, borrowed from the
    // owner the scrutinee read it from, which is in scope around the whole match: a reference taken
    // for the tuple would have no owner to release it (GRC_NO_DESTRUCTUREDSCRUTINEETUPLE).
    private static Expr.TupleLit? DestructuredScrutineeTupleOf(Expr.Match match)
        => match.Value is Expr.TupleLit tuple
            && Environment.GetEnvironmentVariable("GRC_NO_DESTRUCTUREDSCRUTINEETUPLE") is null
            && AllCasesTakeTupleApart(match.Cases)
                ? tuple
                : null;

    private static bool AllCasesTakeTupleApart(IReadOnlyList<MatchCase> cases)
    {
        foreach (MatchCase matchCase in cases)
        {
            if (!TakesTupleApart(matchCase.Pattern))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TakesTupleApart(Pattern pattern)
    {
        switch (pattern)
        {
            case Pattern.Tuple:
            case Pattern.Wildcard:
                return true;
            case Pattern.Or alternatives:
                foreach (Pattern alternative in alternatives.Alternatives)
                {
                    if (!TakesTupleApart(alternative))
                    {
                        return false;
                    }
                }

                return true;
            default:
                return false;
        }
    }

    private bool IsDestructuredScrutineeTuple(Expr.TupleLit tuple)
        => ReferenceEquals(tuple, _destructuredScrutineeTuple);
}

public sealed partial class Lowering
{
    private (int, TypeRef) LowerMatchScrutinee(Expr.Match match)
    {
        Expr.TupleLit? enclosingScrutineeTuple = _destructuredScrutineeTuple;
        _destructuredScrutineeTuple = DestructuredScrutineeTupleOf(match);
        NoteMatchedCells(match.Value);
        (int Temp, TypeRef Type) lowered = ShouldStackAllocateImmediateMatchScrutinee(match)
            && TryLowerConstructorExpression(match.Value, stackAllocate: true, out (int, TypeRef) loweredMatchValue)
                ? loweredMatchValue
                : LowerExpr(match.Value).AsPair();
        _destructuredScrutineeTuple = enclosingScrutineeTuple;
        KeepMatchedOwnerOfCompletedTask(match.Value, lowered.Temp, lowered.Type);
        return lowered;
    }
}
