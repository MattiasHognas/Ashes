using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A tuple written as an element of a list literal a loop binds with a `let`
/// (`let entries = [(name + "!", name)] in append(entries)(self(rest))`) is an arena tuple in an
/// arena cell. The duplicate it takes of a pattern owner becomes a retain once the loop's list
/// parameter is placed on the reference-counted heap, and nothing releases it: whatever reads the
/// literal (a call's result normalized onto the reference-counted heap) takes references of its
/// own, and the binding's release of an arena list releases nothing. A string or bytes part is
/// copied into the arena instead, as a part of a literal the loop returns is: the copy lives in
/// the window the tuple lives in.
/// </summary>
public sealed partial class Lowering
{
    private static bool LetBoundLiteralTupleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_LETBOUNDLITERALTUPLE") is null;

    // A literal a lambda of the let's body captures is admitted too: the string copies live in the
    // window the literal's own arena tuples live in, and a closure leaving that window is copied
    // with its environment (strings included) like any closure over an arena value
    // (`GRC_NO_CAPTUREDLETBOUNDLITERAL`). Declined before the forwarder's result-ownership bits
    // (GRC_NO_FORWARDERRESULTBITS), when the closure's leaked result hid the copies' cost.
    private static bool CapturedLetBoundLiteralEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CAPTUREDLETBOUNDLITERAL") is null;

    // The list literal a sequential let binds, while its value is lowered.
    private Expr.ListLit? _letBoundLiteral;

    private Expr.ListLit? EnterLetBoundLiteral(Expr.Let let)
    {
        Expr.ListLit? outer = _letBoundLiteral;
        _letBoundLiteral = LetBoundLiteralTupleEnabled && GeneralRcEnabled && _tcoCtx is not null && (CapturedLetBoundLiteralEnabled || !IsCapturedByNestedLambda(let.Name, let.Body))
            ? StripOrSelf(let.Value) as Expr.ListLit
            : null;
        return outer;
    }

    private bool IsLetBoundLiteralElementTuple(Expr.TupleLit tuple)
        => _letBoundLiteral is { } literal
            && _backEdgeArgumentPosition is null
            && _tcoArgumentDestination is null
            && literal.Elements.Any(element => ReferenceEquals(StripOrSelf(element), tuple));

    private void DeferArenaCopiesOfLetBoundLiteralTupleParts(
        Expr.TupleLit tuple,
        List<(int Temp, TypeRef Type)> duplicates,
        bool runtimeManaged,
        bool copiedSuccessor)
    {
        if (!IsLetBoundLiteralElementTuple(tuple))
        {
            return;
        }

        if (runtimeManaged || copiedSuccessor)
        {
            _letBoundLiteralRetainsBuilding?.Declined = true;
            return;
        }

        foreach ((int temp, TypeRef type) in duplicates)
        {
            if (Prune(type) is TypeRef.TStr or TypeRef.TBytes)
            {
                DeferArenaCopyOfPatternPartDuplicate(temp, type);
            }
            else
            {
                HoldLetBoundLiteralTuplePartRetain(temp, type);
            }
        }
    }
}
