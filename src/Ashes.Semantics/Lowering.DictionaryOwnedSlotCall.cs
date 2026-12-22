using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool DictionaryOwnedSlotCallEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_DICTIONARYOWNEDSLOTCALL") is null;

    // The call each trait dictionary call chain being lowered belongs to, by the chain's root.
    private readonly Dictionary<Expr, Expr.Call> _dictionaryCallNodes = new(ReferenceEqualityComparer.Instance);

    private T WithDictionaryCallNode<T>(Expr.Call call, Expr rootExpression, Func<T> lower)
    {
        bool hadOuter = _dictionaryCallNodes.Remove(rootExpression, out Expr.Call? outer);
        _dictionaryCallNodes[rootExpression] = call;
        try
        {
            return lower();
        }
        finally
        {
            _dictionaryCallNodes.Remove(rootExpression);
            if (hadOuter)
            {
                _dictionaryCallNodes[rootExpression] = outer!;
            }
        }
    }

    // A dictionary call's result taken into an owned call-result slot of the loop is that call's,
    // as a directly applied call's is (NoteLoopOwnedSlotCall): the names bound out of it are parts
    // of the counted result in the slot, not of a loop parameter.
    private int FinishDictionaryCallResultOfCall(Expr rootExpression, Func<int> finish)
        => DictionaryOwnedSlotCallEnabled && _dictionaryCallNodes.TryGetValue(rootExpression, out Expr.Call? call)
            ? WithFinishingCall(call, finish)
            : finish();
}
