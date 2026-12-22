using Ashes.Frontend;

namespace Ashes.Semantics;

// A let chain's result that is itself a call returning a closure of a declined type, or chooses one
// (`let k = length(xs) in if k > 100 then countOf(xs) else g`), escapes as a let bound to that call
// and returned does (Lowering.EscapingLetClosureArgumentArenaCopy.cs): the arena closure the call
// builds over the chain's let owner borrowed it, so the owner was kept for the rest of the program.
// The terminal's calls are handed arena copies of their let arguments the same way, and the owner
// is released at the end of its scope (GRC_NO_ESCAPINGTERMINALCLOSUREARGUMENTARENACOPY).
public sealed partial class Lowering
{
    private static bool EscapingTerminalClosureArgumentArenaCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ESCAPINGTERMINALCLOSUREARGUMENTARENACOPY") is null
            && EscapingLetClosureArgumentArenaCopyEnabled;

    private List<Expr.Call> EnterEscapingTerminalCalls(Expr terminal)
    {
        List<Expr.Call> added = [];
        if (EscapingTerminalClosureArgumentArenaCopyEnabled
            && GeneralRcEnabled
            && _tcoCtx is null)
        {
            CollectEscapingValueCalls(terminal, added, 0);
        }

        return added;
    }

    // A let whose value can hold no text or bytes (`let k = length(xs)`, an Int) hands its body no
    // view of the owner its call reads, whatever that call returns: the owner is not viewed through it
    // (GRC_NO_BYTELESSLETVIEW). Known once the let's value is lowered, so the scope's end asks again.
    private readonly HashSet<Expr.Let> _bytelessLetValues = new(ReferenceEqualityComparer.Instance);

    private void NoteBytelessLetValue(Expr.Let let, TypeRef valueType)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_BYTELESSLETVIEW") is null
            && EscapingTerminalClosureArgumentArenaCopyEnabled
            && !ContainsUnresolvedLayoutType(Prune(valueType), [])
            && !HasFreeTypeVariables(Prune(valueType))
            && !TypeCarriesTextBytes(valueType, [])
            && !ResultTypeMayHoldClosure(valueType, new HashSet<string>(StringComparer.Ordinal)))
        {
            _bytelessLetValues.Add(let);
        }
        else
        {
            _bytelessLetValues.Remove(let);
        }
    }

    private bool IsBytelessLetValue(Expr.Let let) => _bytelessLetValues.Contains(let);

    // An `if` branch returning a counted closure owner of a declined type (`if c then f else g`,
    // `f = headOf(xs)` counted, `g` an arena closure) took a reference of its own for the join; a
    // join of a declined type is an arena value, which no consumer releases, so that reference was
    // never released. The branch hands the join the closure's arena copy, running its label's twin,
    // and the owner is released by its own scope; a closure without a copy keeps the reference, as
    // before (GRC_NO_DECLINEDBRANCHCLOSUREARENACOPY). Not for a match arm, whose own arena window
    // ends at the arm.
    private TypeRef.TFun? DeclinedBranchClosureType(OwnershipInfo owner, bool matchArm)
        => !matchArm
            && _declinedBranchSibling is { } sibling
            && SiblingIsArenaClosure(sibling)
            && Environment.GetEnvironmentVariable("GRC_NO_DECLINEDBRANCHCLOSUREARENACOPY") is null
            && ArenaClosureTwinEnabled
            && GeneralRcEnabled
            && !_collectInferredTraitElaboration
            && _closureLabelFacts is not null
            && CanArenaCopyCapturedClosure(owner)
            && ResolveTypeDeep(owner.Type!) is TypeRef.TFun function
            && !HasFreeTypeVariables(function)
            && !IsClosureTypeAdmitted(function)
                ? function
                : null;

    // The sibling of the `if` branch whose result is being transferred.
    private Expr? _declinedBranchSibling;

    // A sibling whose result is a closure literal or a binding with no counted owner is an arena
    // value, so the join is one: a join of two counted owners keeps its counted references.
    private bool SiblingIsArenaClosure(Expr sibling)
    {
        Expr result = sibling;
        while (result is Expr.Let let)
        {
            result = let.Body;
        }

        return result switch
        {
            Expr.Lambda => true,
            Expr.Var variable => LookupOwnedValue(variable.Name) is { RuntimeManaged: false }
                && Lookup(variable.Name) is Binding.Local or Binding.Scheme,
            _ => false,
        };
    }

    private void LeaveEscapingTerminalCalls(List<Expr.Call> added)
    {
        foreach (Expr.Call call in added)
        {
            _escapingLetValueCalls.Remove(call);
        }
    }
}
