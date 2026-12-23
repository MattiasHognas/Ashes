using Ashes.Frontend;

namespace Ashes.Semantics;

// An argument at a position its generic callee leaves open is passed as a deep copy of its own
// (`thunk(sumLen)(x :: names)`, `thunk` returning a closure over it). The closure the call returns
// reads the copy and never the caller's value, yet the let owning the value counted as borrowed by
// that closure, and was kept for the rest of the program wherever the function's result could hold
// one. The same expression is lowered again for each instance of its function, where it may be
// passed as it is, so an argument is known as copied only in the body it was copied in
// (GRC_NO_COPIEDARGUMENTCLOSUREBORROW).
public sealed partial class Lowering
{
    private static bool CopiedArgumentClosureBorrowEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_COPIEDARGUMENTCLOSUREBORROW") is null;

    private readonly Dictionary<List<IrInst>, HashSet<Expr>> _argumentsPassedAsDeepCopies = new(ReferenceEqualityComparer.Instance);

    // Whether the argument prepared last was replaced by a deep copy.
    private bool _preparedArgumentDeepCopied;

    // Records how the argument is passed in this body, and answers the temp it is passed as.
    private int NotingHowArgumentIsPassed(Expr argument, int passedTemp)
    {
        bool copied = _preparedArgumentDeepCopied && CopiedArgumentClosureBorrowEnabled;
        _preparedArgumentDeepCopied = false;
        if (!_argumentsPassedAsDeepCopies.TryGetValue(_inst, out HashSet<Expr>? arguments))
        {
            if (!copied)
            {
                return passedTemp;
            }

            arguments = new HashSet<Expr>(ReferenceEqualityComparer.Instance);
            _argumentsPassedAsDeepCopies[_inst] = arguments;
        }

        _ = copied ? arguments.Add(argument) : arguments.Remove(argument);
        return passedTemp;
    }

    private bool WasPassedAsDeepCopy(Expr argument)
        => _argumentsPassedAsDeepCopies.TryGetValue(_inst, out HashSet<Expr>? arguments) && arguments.Contains(argument);
}
