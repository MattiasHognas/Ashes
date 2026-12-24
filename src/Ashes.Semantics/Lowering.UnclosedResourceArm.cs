using Ashes.Frontend;

namespace Ashes.Semantics;

// Two matches whose arms must not close what they take out, beside the borrowing one.
//
// A value nothing in this function owns (a parameter whose type is known where the arm is
// lowered, `let use (r: Result(Str, FileHandle)) = match r with | Ok(fh) -> ..`): the arm's binder
// became the owner and closed the caller's file at the arm's end, so a caller that used the value
// twice read a closed file and closed it again. The binder gets no owner; the file is closed by
// whoever owns the value, or explicitly (GRC_NO_UNOWNEDRESOURCEVALUEARM).
//
// A value with an owner here that is named again in its scope, matched through a pattern the
// borrow walk cannot type (an or-pattern, a record pattern, a list cell, a binder whose type is
// still a variable) by arms that do more than read: nobody can tell whether an arm consumed the
// resource, so no arm closes it and the owner does not either; it stays open
// (GRC_NO_REUSEDRESOURCEVALUEARM). A value named once keeps the hand-over to the arm.
public sealed partial class Lowering
{
    private static bool UnownedResourceValueArmEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_UNOWNEDRESOURCEVALUEARM") is null;

    private static bool ReusedResourceValueArmEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_REUSEDRESOURCEVALUEARM") is null;

    // The scrutinee expressions of the matches whose arms close nothing implicitly, by reference.
    private readonly HashSet<Expr> _unclosedResourceScrutinees = new(ReferenceEqualityComparer.Instance);

    // The owners of the resource-bearing values their scope names more than once.
    private readonly HashSet<OwnershipInfo> _reusedResourceValues = new(ReferenceEqualityComparer.Instance);

    // The owners of the values a match could not read the arms of.
    private readonly HashSet<OwnershipInfo> _valuesWithUnreadArms = new(ReferenceEqualityComparer.Instance);

    // The owners this rule took the close from.
    private readonly HashSet<OwnershipInfo> _valuesLeftOpen = new(ReferenceEqualityComparer.Instance);

    private void NoteReusedResourceValue(string name, Expr scope)
    {
        NoteResultsOfResourceScope(name, scope);
        if (LookupOwnedValue(name) is not { IsResourceBearing: true } owner)
        {
            if (LookupOwnedValue(name) is { IsResource: true } resource)
            {
                _resourceOwnerScopes[resource] = scope;
            }

            return;
        }

        _resourceOwnerScopes[owner] = scope;
        NoteReusedResourceRecord(owner, name, scope);
        if (CountNameOccurrences(scope, name) > 1)
        {
            _reusedResourceValues.Add(owner);
        }
    }

    // Called when the arms do not borrow. True when no arm may close what it takes out.
    private bool ArmsCloseNothingOfValue(Expr.Match match, TypeRef valueType)
    {
        if (_inCoroutineBody || match.Value is not Expr.Var scrutinee)
        {
            return false;
        }

        OwnershipInfo? owner = LookupOwnedValue(scrutinee.Name);
        if (owner is null)
        {
            if (ArmsCloseNothingOfBorrowedChoice(match, scrutinee.Name, valueType))
            {
                return true;
            }

            if (Lookup(scrutinee.Name) is Binding.Local)
            {
                NoteReadingMatchOfUnownedValue(match, valueType);
            }

            return UnownedResourceValueArmEnabled && Lookup(scrutinee.Name) is Binding.Local or Binding.Env;
        }

        if (ReusedResourceValueArmEnabled
            && owner is { IsDropped: false, IsResourceBearing: true }
            && _valuesWithUnreadArms.Contains(owner)
            && _reusedResourceValues.Contains(owner))
        {
            owner.ReleaseKind = ResourceReleaseKind.Moved;
            _valuesLeftOpen.Add(owner);
            return true;
        }

        // A later match of a value left open closes nothing either: a third one may follow.
        return _valuesLeftOpen.Contains(owner);
    }
}
