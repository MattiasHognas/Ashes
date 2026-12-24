using System.Runtime.CompilerServices;
using Ashes.Frontend;

namespace Ashes.Semantics;

// A let whose value is a counted record, read by a field for the let's result
// (`let r = rec(i) in r.tags`, `match r.tags with | _ :: rest -> rest`, `let q = r in q.tags`). The
// field is a part the record holds the only reference of, and the let releases the record at its end:
// the function answered a list, a closure or a pair that was freed already. A part a pattern binds is
// retained where the arm hands it on; a field read had no such retain. The result takes a reference of
// its own ahead of the release, as the part of an owner a function matched does, and the record is read
// once more behind it, so the release placed behind the record's last read stays behind the retain
// (GRC_NO_LETOWNERPARTRESULT). A result no reference can be taken for keeps the owner alive instead.
public sealed partial class Lowering
{
    private static bool LetOwnerPartResultEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_LETOWNERPARTRESULT") is null;

    private (int Temp, TypeRef Type)? OwnPartOfLetOwner(string name, (int Temp, TypeRef Type) result)
        => LookupOwnedValue(name) is { } owner ? OwnPartOfOwners([owner], result) : null;

    // The same of a match arm, whose scope releases the value matched
    // (`match rec(i) with | r -> r.tags`, `match (rec(i), i) with | (r, _) -> r.tags`).
    private int OwnPartOfArmOwner(int bodyTemp, TypeRef bodyType)
        => _ownershipScopes.Count > 0 && OwnPartOfOwners([.. _ownershipScopes.Peek().Values], (bodyTemp, bodyType)) is { Temp: int ownedTemp }
            ? ownedTemp
            : bodyTemp;

    private bool ReleasesItsPartsHere(OwnershipInfo owner)
        => owner is { RuntimeManaged: true, IsDropped: false, IsResource: false, IsResourceBearing: false, PerceusPatternOwner: false, ReleaseKind: ResourceReleaseKind.None, Type: { } type }
            && owner.FrameDepth == _lambdaDepth
            && Prune(type) is TypeRef.TNamedType or TypeRef.TTuple or TypeRef.TList;

    private (int Temp, TypeRef Type)? OwnPartOfOwners(List<OwnershipInfo> owners, (int Temp, TypeRef Type) result)
    {
        TypeRef resultType = Prune(result.Type);
        if (!LetOwnerPartResultEnabled
            || !GeneralRcEnabled
            || _collectInferredTraitElaboration
            || result.Temp < 0
            || CanArenaReset(resultType)
            || IsRuntimeManagedResultTemp(result.Temp)
            || owners.FindAll(ReleasesItsPartsHere) is not { Count: > 0 } releasing)
        {
            return null;
        }

        PartReads reads = PartReadsOfFunction();
        if (releasing.Find(candidate => reads.ReadsPartOf(result.Temp, candidate.Slot)) is not { } owner)
        {
            return null;
        }

        if (ContainsUnresolvedLayoutType(resultType, [])
            || !(resultType is TypeRef.TFun
                ? IsClosureDataAdmissible(resultType)
                : IsGeneralRcAdmissible(resultType) || CanNormalizeIntoOwnedRuntimeValue(resultType)))
        {
            owner.ReleaseKind = ResourceReleaseKind.Moved;
            return null;
        }

        int ownedTemp = EmitAdmittedLetResultCopy(result.Temp, resultType);
        int ownerTemp = NewTemp();
        Emit(new IrInst.LoadLocal(ownerTemp, owner.Slot));
        Emit(new IrInst.Borrow(NewTemp(), ownerTemp));
        _ = _ownedCopiesOfCallResults.Add((_inst, ownedTemp));
        return (ownedTemp, result.Type);
    }

    // The name a match binds to a part of a field (`match r.tags with | _ :: t -> loop(n - 1)(t)`, `r`
    // the let's record): handed on, it takes a reference as the field itself would.
    private void NotePartOfOwnerField(string binder, Expr matchValue)
    {
        if (LetOwnerPartResultEnabled
            && LookupOwnedValue(binder) is { RuntimeManaged: false } part
            && OwnerOfFieldRead(matchValue) is { } owner)
        {
            part.PartOfOwner = owner;
        }
    }

    private OwnershipInfo? OwnerOfFieldRead(Expr matchValue)
        => matchValue switch
        {
            Expr.QualifiedVar field when LookupOwnedValue(field.Module) is { RuntimeManaged: true, PerceusPatternOwner: false, IsDropped: false } owner
                && !TryGetTraitMethod(field, out _, out _)
                && !_capabilitySymbols.ContainsKey(field.Module) => owner,
            Expr.Var variable => LookupOwnedValue(variable.Name)?.PartOfOwner,
            _ => null,
        };

    // The owner whose field the argument is a part of, still alive where the argument is handed on.
    private OwnershipInfo? LiveOwnerOfPart(Expr argument)
        => argument is Expr.Var variable
            && LookupOwnedValue(variable.Name) is { RuntimeManaged: false, PartOfOwner: { IsDropped: false } owner }
            && owner.FrameDepth == _lambdaDepth
                ? owner
                : null;

    private readonly ConditionalWeakTable<List<IrInst>, PartReads> _partReads = [];

    // The cells a record update built: its unchanged fields are the record's own, stored as they were
    // read. Any other cell over a value the scope releases has its owner kept by the rules for a
    // literal, and a copy made of it here would leave that owner to nobody.
    private readonly HashSet<IrInst> _recordUpdateCells = new(ReferenceEqualityComparer.Instance);

    private PartReads PartReadsOfFunction() => _partReads.GetOrCreateValue(_inst).UpTo(_inst, _identityCallsOfClosures, _recordUpdateCells);

    // The reads and stores a part of a value travels by: borrows, locals, generic identities and the
    // cells built in the function. A retain, a copy or another call ends the way.
    private sealed class PartReads
    {
        private readonly Dictionary<int, IrInst> _reads = [];
        private readonly Dictionary<int, List<int>> _slotStores = [];
        private readonly HashSet<int> _updatedCells = [];
        private readonly Dictionary<int, List<int>> _cellParts = [];

        // By the cell and the word written: the byte offset, or the field's index below zero.
        private readonly Dictionary<(int Cell, int Word), List<int>> _cellStores = [];

        private int _indexed;
        private IrInst? _lastIndexed;

        // Takes in the instructions emitted since the last call, so the scopes of a long function are
        // each read once; from the start again when the last one read was moved by an insertion.
        public PartReads UpTo(List<IrInst> instructions, HashSet<IrInst> identityCalls, HashSet<IrInst> updateCells)
        {
            if (_indexed > instructions.Count || (_indexed > 0 && !ReferenceEquals(instructions[_indexed - 1], _lastIndexed)))
            {
                _reads.Clear();
                _slotStores.Clear();
                _updatedCells.Clear();
                _cellParts.Clear();
                _cellStores.Clear();
                _indexed = 0;
            }

            for (; _indexed < instructions.Count; _indexed++)
            {
                _lastIndexed = instructions[_indexed];
                Index(_lastIndexed, identityCalls, updateCells);
            }

            return this;
        }

        private void Index(IrInst instruction, HashSet<IrInst> identityCalls, HashSet<IrInst> updateCells)
        {
            switch (instruction)
            {
                case IrInst.StoreLocal store:
                    Add(_slotStores, store.Slot, store.Source);
                    break;
                case IrInst.StoreMemOffset store:
                    Add(_cellStores, (store.BasePtr, store.OffsetBytes), store.Source);
                    Add(_cellParts, store.BasePtr, store.Source);
                    break;
                case IrInst.SetAdtField field:
                    Add(_cellStores, (field.Ptr, -1 - field.FieldIndex), field.Source);
                    Add(_cellParts, field.Ptr, field.Source);
                    break;
                case IrInst.AllocAdt { RuntimeManaged: false } cell when updateCells.Contains(cell):
                    _ = _updatedCells.Add(cell.Target);
                    break;
                case IrInst.CallClosure call when identityCalls.Contains(call):
                    _reads[call.Target] = call;
                    break;
                case IrInst.CallKnown call when identityCalls.Contains(call):
                    _reads[call.Target] = call;
                    break;
                case IrInst.LoadLocal read:
                    _reads[read.Target] = read;
                    break;
                case IrInst.Borrow read:
                    _reads[read.Target] = read;
                    break;
                case IrInst.LoadMemOffset read:
                    _reads[read.Target] = read;
                    break;
                case IrInst.GetAdtField read:
                    _reads[read.Target] = read;
                    break;
            }
        }

        // Whether the value may be a field, at any depth, of the value in the slot.
        public bool ReadsPartOf(int resultTemp, int ownerSlot)
        {
            HashSet<int> ownerTemps = [.. _slotStores.GetValueOrDefault(ownerSlot) ?? []];
            HashSet<PartRead> visited = [];
            Stack<PartRead> pending = new([new PartRead(resultTemp, null, false)]);
            while (pending.Count > 0)
            {
                PartRead current = pending.Pop();
                if (!visited.Add(current))
                {
                    continue;
                }

                IrInst? read = _reads.GetValueOrDefault(current.Temp);
                if (ownerTemps.Contains(current.Temp) || read is IrInst.LoadLocal { Slot: int slot } && slot == ownerSlot)
                {
                    if (current.Part || current.Word is not null)
                    {
                        return true;
                    }

                    continue;
                }

                foreach (PartRead source in SourcesOf(current, read))
                {
                    pending.Push(source);
                }
            }

            return false;
        }

        // The word of the value in `Temp` still to be read, or the value itself; `Part` when a word was
        // read out of what this one answers. A word read out of a cell built here is the value stored
        // there (`match Some(r) with | Some(x) -> x.go` reads a word of `r`, not of a part of it).
        private readonly record struct PartRead(int Temp, int? Word, bool Part);

        private IEnumerable<PartRead> SourcesOf(PartRead current, IrInst? read)
        {
            if (current.Word is int word && _cellStores.TryGetValue((current.Temp, word), out List<int>? stored))
            {
                return stored.Select(source => new PartRead(source, null, current.Part));
            }

            if (current.Word is null && _updatedCells.Contains(current.Temp))
            {
                return (_cellParts.GetValueOrDefault(current.Temp) ?? []).Select(source => current with { Temp = source });
            }

            return read switch
            {
                IrInst.CallClosure or IrInst.CallKnown => [current with { Temp = IdentityCallArgument(read) }],
                IrInst.Borrow borrow => [current with { Temp = borrow.SourceTemp }],
                IrInst.LoadLocal local => (_slotStores.GetValueOrDefault(local.Slot) ?? []).Select(source => current with { Temp = source }),
                IrInst.LoadMemOffset field => [new PartRead(field.BasePtr, field.OffsetBytes, current.Part || current.Word is not null)],
                IrInst.GetAdtField field => [new PartRead(field.Ptr, -1 - field.FieldIndex, current.Part || current.Word is not null)],
                _ => [],
            };
        }

        private static void Add<TKey>(Dictionary<TKey, List<int>> stores, TKey key, int source)
            where TKey : notnull
        {
            if (!stores.TryGetValue(key, out List<int>? sources))
            {
                sources = [];
                stores[key] = sources;
            }

            sources.Add(source);
        }
    }
}
