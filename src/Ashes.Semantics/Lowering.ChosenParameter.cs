using System.Collections.Immutable;
using Ashes.Frontend;

namespace Ashes.Semantics;

// A parameter has no owner, so a binding chosen between parameters closes the one it was given, and the
// parameter is another name for it (`let shutBoth f g = let k = if c then f else g in let a =
// File.close(k) in File.close(f)`). Closing both, or closing the parameter in front of the binding's
// scope end, closed the resource twice. What the one released is asked of its flag, as between an owner
// and a choice, and a second choice over the same parameter closes nothing by itself
// (GRC_NO_CHOSENPARAMETER).
public sealed partial class Lowering
{
    private static bool ChosenParameterEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CHOSENPARAMETER") is null;

    // The owners that may hold the resource of a parameter. A binding made in a branch is forgotten
    // behind it (ResourceBranches): on the other paths its slot holds nothing.
    private ImmutableDictionary<(object Function, int Place), ImmutableList<OwnershipInfo>> _ownersOfChosenParameters =
        ImmutableDictionary<(object Function, int Place), ImmutableList<OwnershipInfo>>.Empty;

    // The locals holding the handles of parameters a choice may stand for: a parameter read from the
    // environment has no slot of its own.
    private readonly Dictionary<(object Function, int Place), int> _chosenParameterSlots = [];

    private IReadOnlyList<OwnershipInfo> BindingsThatMayHoldParameter(string name)
        => _ownersOfChosenParameters.Count > 0
            && LookupOwnedValue(name) is null
            && UnownedResourcePlace(name) is { } place
            && _ownersOfChosenParameters.TryGetValue(place, out ImmutableList<OwnershipInfo>? owners)
                ? owners
                : [];

    private void NoteOwnerOfChosenParameter((object Function, int Place) place, OwnershipInfo owner)
        => _ownersOfChosenParameters = _ownersOfChosenParameters.SetItem(
            place,
            _ownersOfChosenParameters.GetValueOrDefault(place, []).Add(owner));

    private int HandleSlotOfUnownedName((object Function, int Place) place)
        => place.Place >= 0 ? place.Place : _chosenParameterSlots.GetValueOrDefault(place, -1);

    // An owner whose scope ended closed its resource there, unless that was given away before.
    private bool IsOwnerOutOfScope(OwnershipInfo owner)
        => !_ownershipScopes.Any(scope => scope.Values.Contains(owner, ReferenceEqualityComparer.Instance));

    // Called in front of the body of a `let` that took one of several resources.
    private void NoteChosenParameters(Expr.Let let)
    {
        if (!ChosenParameterEnabled
            || _collectInferredTraitElaboration
            || !ResourcesChosenIn(let.Value)
            || LookupOwnedValue(let.Name) is not { } owner
            || !MayTakeResourceFrom(owner))
        {
            return;
        }

        var reads = new List<Expr>();
        CollectResultReads(let.Value, reads);
        HashSet<string> outer = FreeVars(let.Value, []);
        foreach (string name in reads.OfType<Expr.Var>().Where(_chosenResourceReads.Contains).Select(read => read.Name).Distinct(StringComparer.Ordinal))
        {
            if (!outer.Contains(name) || LookupOwnedValue(name) is not null || UnownedResourcePlace(name) is not { Place: >= 0 } place)
            {
                continue;
            }

            if (owner.OwnedFlagSlot < 0)
            {
                owner.OwnedFlagSlot = NewLocal();
                EmitOwnedFlag(owner, 1);
            }

            NoteOwnerOfChosenParameter(place, owner);
        }
    }

    // Keeps the handles of the parameters a borrowing choice is made of where they can be compared later.
    private void NoteParametersWhenBound(BorrowedResourceChoice choice, List<Expr> reads)
    {
        foreach (string name in reads.OfType<Expr.Var>().Select(read => read.Name))
        {
            if (!ChosenParameterEnabled
                || LookupOwnedValue(name) is not null
                || Lookup(name) is not { } binding
                || InvalidHandleOf(GetResourceTypeName(Prune(binding.Type))) is null
                || UnownedResourcePlace(name) is not { } place
                || BorrowedChoiceBoundTo(name) is not null
                || choice.Parameters.ContainsKey(place))
            {
                continue;
            }

            int handleTemp = NewTemp();
            Emit(place.Place >= 0 ? new IrInst.LoadLocal(handleTemp, place.Place) : new IrInst.LoadEnv(handleTemp, -1 - place.Place));
            int handleSlot = NewLocal();
            Emit(new IrInst.StoreLocal(handleSlot, handleTemp));
            choice.Parameters[place] = handleSlot;
            _chosenParameterSlots[place] = handleSlot;
        }
    }

    // Behind the choice: what it closes at its scope's end may be one of its parameters. The resource of
    // a pattern binder somebody else owns is not closed there.
    private void NoteOwnerOfParametersOf(BorrowedResourceChoice choice, OwnershipInfo own)
    {
        foreach ((object Function, int Place) place in choice.Parameters.Keys.Where(place => !_borrowedResourceBinderPlaces.Contains(place)))
        {
            NoteOwnerOfChosenParameter(place, own);
        }
    }

    // The locals with the handles of names without an owner that were released and may be the same
    // resource: the parameters of a choice, or the choices made of a parameter.
    private List<int> ReleasedNamesOfSameChoice(string name)
    {
        if (_borrowedResourceBindings.Count == 0
            || LookupOwnedValue(name) is not null
            || UnownedResourcePlace(name) is not { } place)
        {
            return [];
        }

        bool Released((object Function, int Place) other)
            => _releasedUnownedResources.ContainsKey(other) && !_perhapsReleasedUnownedResources.Contains(other);
        return _borrowedResourceBindings.TryGetValue(place, out BorrowedResourceChoice? choice)
            ? [.. choice.Parameters.Where(parameter => Released(parameter.Key)).Select(parameter => parameter.Value)]
            : [.. _borrowedResourceBindings
                .Where(binding => binding.Key.Place >= 0 && binding.Value.Parameters.ContainsKey(place) && Released(binding.Key))
                .Select(binding => binding.Key.Place)];
    }
}
