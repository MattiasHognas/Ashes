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

    // A named value a call returning a closure may keep is passed as a reference of its own, which
    // waits in an owned slot behind the closure (ParkArgumentsHandedToCurryStage). The closure reads
    // the value through that reference, so the let is released as if it had been passed as a copy:
    // `(let t = str(e) in Some(mk(t))) :: build(rest)` kept both, and only the slot's was given back
    // (GRC_NO_PARKEDARGUMENTCLOSUREBORROW).
    //
    // Only a value holding no closure: the closure returned out of one that does may be a part of it
    // (`firstOf(gs)`), which is retained because the let counts as borrowed, or the let may stand in
    // an arena value of another arm that borrows it unseen (`if c then (wrap(k)("w"), 1) else (k, 2)`).
    private readonly Dictionary<(List<IrInst> Body, int Temp), Expr> _argumentsPassedAsOwnReferences = [];

    // Records the argument a reference was retained for, and answers whether it was.
    private bool NotingOwnReference(bool retained, Expr argument, int referenceTemp)
    {
        if (retained
            && Environment.GetEnvironmentVariable("GRC_NO_PARKEDARGUMENTCLOSUREBORROW") is null
            && DefinitionOf(referenceTemp) is IrInst.RcDup { RuntimeManaged: true }
            && argument is Expr.Var variable
            && LookupOwnedValue(variable.Name) is { Type: { } type }
            && !ContainsUnresolvedLayoutType(Prune(type), [])
            && HoldsNoArenaClosure(type, new HashSet<string>(StringComparer.Ordinal)))
        {
            _argumentsPassedAsOwnReferences[(_inst, referenceTemp)] = argument;
        }

        return retained;
    }

    private void NoteOwnReferenceParked(int referenceTemp)
    {
        if (!_argumentsPassedAsOwnReferences.Remove((_inst, referenceTemp), out Expr? argument))
        {
            return;
        }

        if (!_argumentsPassedAsDeepCopies.TryGetValue(_inst, out HashSet<Expr>? arguments))
        {
            arguments = new HashSet<Expr>(ReferenceEqualityComparer.Instance);
            _argumentsPassedAsDeepCopies[_inst] = arguments;
        }

        _ = arguments.Add(argument);
    }

    private bool WasPassedAsDeepCopy(Expr argument)
        => _argumentsPassedAsDeepCopies.TryGetValue(_inst, out HashSet<Expr>? arguments) && arguments.Contains(argument);
}
