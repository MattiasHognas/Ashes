using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A tuple written as an element of a tuple the loop returns (`| [] -> ((xs, acc), 1)`) is part of
/// the loop's result as the outer tuple is, though the outer tuple lowers its elements out of tail
/// position. The duplicates the inner tuple took of pattern owners wait for placement and become
/// arena copies like those of a tail-position tuple. Left as retains, the arena tuple released
/// nothing, the exit released the parameter the parts were read out of, and the caller took the
/// arena result as one holding no references of its own: every call left the parts behind.
/// </summary>
public sealed partial class Lowering
{
    private static bool LoopResultNestedTupleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_LOOPRESULTNESTEDTUPLE") is null;

    // The tuple literals written as elements of a tuple the loop returns, by reference.
    private readonly HashSet<Expr.TupleLit> _loopResultNestedTuples = new(ReferenceEqualityComparer.Instance);

    // Whether the tuple is part of the loop's result: in tail position, an element of a list
    // literal the loop returns, or an element of such a tuple. The record of an element is taken
    // once: a body lowered again (a specialization) records its tuples anew.
    private bool TakeLoopResultTuple(Expr.TupleLit tuple, bool tailPosition)
    {
        bool nested = _loopResultNestedTuples.Remove(tuple);
        return nested || tailPosition || IsLoopResultLiteralElementTuple(tuple);
    }

    // The tuple elements of a tuple that is part of the loop's result, recorded before the
    // elements are lowered.
    private void RecordLoopResultNestedTuples(Expr.TupleLit tuple, bool loopResult)
    {
        if (!LoopResultNestedTupleEnabled
            || !loopResult
            || !BuildsLoopResultAggregate(tailPosition: true))
        {
            return;
        }

        foreach (Expr element in tuple.Elements)
        {
            if (StripOrSelf(element) is Expr.TupleLit inner)
            {
                _loopResultNestedTuples.Add(inner);
            }
        }
    }
}
