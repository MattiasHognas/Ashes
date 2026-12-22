using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A let-bound arena cell holding constructor retains that is stored into another let-bound
    // arena cell (`let context = Context(registry = registry, ..) in let wrapped = Wrap(inner =
    // context, ..)`) is read through the outer cell for as long as that one is: a closure capturing
    // `wrapped` reads `context.registry` after the back edge released the retains of `context`,
    // whose owner no closure captured. The outer cell's owner knows the cells it stores, and a
    // capture of it keeps their retains as a capture of their own would
    // (GRC_NO_STOREDLETCELLRETAIN).
    private List<OwnershipInfo>? _storedLetArenaCells;
    private readonly Dictionary<(object Function, int Temp), List<OwnershipInfo>> _letArenaCellsStoredIn = [];

    private static bool StoredLetCellRetainRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_STOREDLETCELLRETAIN") is null;

    private List<OwnershipInfo>? LetArenaCellsAmong(IReadOnlyList<Expr> arguments)
    {
        if (!StoredLetCellRetainRuleEnabled || !LetArenaCellRetainRuleEnabled)
        {
            return null;
        }

        List<OwnershipInfo>? stored = null;
        foreach (Expr argument in arguments)
        {
            if (argument is Expr.Var variable
                && LookupOwnedValue(variable.Name) is { RuntimeManaged: false, ArenaCellRetainsKeptForever: false } owner
                && (owner.ArenaCellRetains is not null || owner.ParkedArenaCellRetains is not null || owner.InnerArenaCellOwners is not null))
            {
                (stored ??= []).Add(owner);
            }
        }

        return stored;
    }

    private void NoteLetArenaCellsStoredIn(int cellTemp)
    {
        if (_storedLetArenaCells is { } stored)
        {
            _letArenaCellsStoredIn[(TempNoteScopeKey, cellTemp)] = stored;
        }

        _storedLetArenaCells = null;
    }

    private void HandStoredLetArenaCellsToLetOwner(int valueTemp, OwnershipInfo owner)
    {
        if (_letArenaCellsStoredIn.Remove((TempNoteScopeKey, valueTemp), out List<OwnershipInfo>? stored))
        {
            owner.InnerArenaCellOwners = stored;
        }
    }

    // A capture of the outer cell is a capture of every cell it stores.
    private static void KeepStoredLetArenaCellRetains(OwnershipInfo? owned)
    {
        if (owned?.InnerArenaCellOwners is not { } inner)
        {
            return;
        }

        owned.InnerArenaCellOwners = null;
        foreach (OwnershipInfo stored in inner)
        {
            KeepArenaCellRetainsWithCapture(stored);
        }
    }

    // A capture of the outer cell is a capture of every cell it stores: each waits for the same
    // closure's creation.
    private static void ParkStoredLetArenaCellRetains(OwnershipInfo? owned)
    {
        if (owned?.InnerArenaCellOwners is { } inner)
        {
            foreach (OwnershipInfo stored in inner)
            {
                ParkArenaCellRetainsForClosureCapture(stored);
            }
        }
    }

    // The owners a closure's captures name, each followed by the let cells its cell stores.
    private List<OwnershipInfo?> WithStoredLetArenaCells(IReadOnlyList<string> captures)
    {
        List<OwnershipInfo?> owners = [];
        foreach (string capture in captures)
        {
            OwnershipInfo? owned = LookupOwnedValue(capture);
            owners.Add(owned);
            AddStoredLetArenaCells(owned, owners);
        }

        return owners;
    }

    private static void AddStoredLetArenaCells(OwnershipInfo? owned, List<OwnershipInfo?> owners)
    {
        if (owned?.InnerArenaCellOwners is { } inner)
        {
            foreach (OwnershipInfo stored in inner)
            {
                owners.Add(stored);
                AddStoredLetArenaCells(stored, owners);
            }
        }
    }
}
