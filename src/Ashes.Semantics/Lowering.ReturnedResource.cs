using Ashes.Frontend;

namespace Ashes.Semantics;

// A resource, or a value holding one, that is the result of the scope owning it
// (`match File.open(path) with | Ok(file) -> file | ..`, `let opened = File.open(path) in opened`)
// leaves the scope with the result. The scope closed it at its end, and the caller was handed a
// closed one, which it closed again where it bound it. The owner is moved where the name is read as
// the result, so another branch that returns something else still closes the resource
// (GRC_NO_RETURNEDRESOURCE).
public sealed partial class Lowering
{
    // The reads that are the result of a scope owning a resource, with those owners.
    private readonly Dictionary<Expr, List<OwnershipInfo>> _resourceScopeResults = new(ReferenceEqualityComparer.Instance);

    // Called where the scope's expression is about to be lowered.
    private void NoteResultsOfResourceScope(string name, Expr scope)
    {
        if (!_collectInferredTraitElaboration
            && Environment.GetEnvironmentVariable("GRC_NO_RETURNEDRESOURCE") is null
            && LookupOwnedValue(name) is { } owner
            && (owner.IsResource || owner.IsResourceBearing))
        {
            NoteResourceScopeResults(owner, scope);
        }
    }

    private void NoteResourceScopeResults(OwnershipInfo owner, Expr expression)
    {
        switch (expression)
        {
            case Expr.Var or Expr.QualifiedVar:
                if (!_resourceScopeResults.TryGetValue(expression, out List<OwnershipInfo>? owners))
                {
                    owners = [];
                    _resourceScopeResults[expression] = owners;
                }

                owners.Add(owner);
                break;
            case Expr.Lambda or Expr.TupleLit or Expr.ListLit or Expr.Cons:
                NoteKeptLiterals(expression);
                break;
            case Expr.Let let:
                NoteResourceScopeResults(owner, let.Body);
                break;
            case Expr.LetRecursive let:
                NoteResourceScopeResults(owner, let.Body);
                break;
            case Expr.LetResult let:
                NoteResourceScopeResults(owner, let.Body);
                break;
            case Expr.If conditional:
                NoteResourceScopeResults(owner, conditional.Then);
                NoteResourceScopeResults(owner, conditional.Else);
                break;
            case Expr.Match match:
                foreach (MatchCase matchCase in match.Cases)
                {
                    NoteResourceScopeResults(owner, matchCase.Body);
                }

                break;
        }
    }

    // The name of the read value, or of the record whose field is read.
    private (int, TypeRef) MovingReturnedResource(Expr read, string name, (int, TypeRef) lowered)
    {
        NoteReadOfBorrowedChoice(read, name);
        NoteCapturedResourceRead(name);
        if (_chosenResourceReads.Contains(read))
        {
            MoveChosenResource(read);
        }
        else if (_resourceScopeResults.TryGetValue(read, out List<OwnershipInfo>? owners)
            && LookupOwnedValue(name) is { } owner
            && owners.Contains(owner))
        {
            MarkResourceArgMoved(read);
        }

        if (_readsHandedToNewOwner.Remove(read, out GivenAway? givenAway))
        {
            return (HandleUnlessReleased(read, givenAway, lowered.Item1, lowered.Item2), lowered.Item2);
        }

        return lowered;
    }
}
