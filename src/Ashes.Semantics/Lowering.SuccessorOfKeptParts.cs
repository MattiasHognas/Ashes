using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A let-bound arena cell over a part matched out of a value of the round, handed to a parameter
/// left in the arena (<c>match [Name(tx(i))] with | x :: _ -> let a = match x with | Name(s) ->
/// Name(s) | _ -> Other(0) in pong(i + 1)(n)(a)(acc)</c>), was given a reference of its own to the
/// part, kept on a list beside the successor (KeepMatchedPartsOfArenaSuccessorLetCells). The owned
/// slot holding the round's value was still taken for one the successor may read, and was stored
/// again unreleased: one value a round. A successor each word of whose cells is a kept part, a
/// literal, an inline value or another such cell reads nothing of the round without a reference:
/// where every other successor predates the round or holds its own references, the slot is released
/// (<c>GRC_NO_SUCCESSOROFKEPTPARTS</c>).
/// </summary>
public sealed partial class Lowering
{
    // Per back edge, the successors holding nothing of the round but parts kept beside them. Read
    // off the function's instructions when the tail call is lowered.
    private readonly Dictionary<int, bool[]> _successorsOfKeptParts = [];

    private void NoteSuccessorsOfKeptParts(int pendingId, TcoContext tco, IReadOnlyList<int> argumentTemps, IReadOnlyList<TypeRef> argumentTypes)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_SUCCESSOROFKEPTPARTS") is not null
            || !_keptMatchedPartsOfArenaLetCells.Any(kept => ReferenceEquals(kept.Body, _inst)))
        {
            return;
        }

        HashSet<int> parameterSlots = [.. tco.ParamSlots];
        bool[] ofKeptParts = new bool[argumentTemps.Count];
        for (int index = 0; index < ofKeptParts.Length; index++)
        {
            TypeRef type = Prune(argumentTypes[index]);
            ofKeptParts[index] = ReadsLoopParameterOnly(argumentTemps[index], parameterSlots)
                || (TryCollectSuccessorCells(argumentTemps[index], parameterSlots, out List<int> cells, [])
                    && cells.TrueForAll(cell => HoldsNoUnkeptPart(cell, type, depth: 0)));
        }

        _successorsOfKeptParts[pendingId] = ofKeptParts;
    }

    // A parameter handed on, directly or under the name the member of a group gave it.
    private bool ReadsLoopParameterOnly(int temp, HashSet<int> parameterSlots)
    {
        for (int step = 0; step < 16; step++)
        {
            switch (DefinitionOf(temp))
            {
                case IrInst.Borrow borrow:
                    temp = borrow.SourceTemp;
                    break;
                case IrInst.LoadLocal load when parameterSlots.Contains(load.Slot):
                    return true;
                case IrInst.LoadLocal load when _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == load.Slot).ToList() is [IrInst.StoreLocal only]:
                    temp = only.Source;
                    break;
                default:
                    return false;
            }
        }

        return false;
    }

    private bool HoldsNoUnkeptPart(int temp, TypeRef type, int depth)
    {
        type = Prune(type);
        if (CanArenaReset(type) || _keptMatchedPartsOfArenaLetCells.Contains((_inst, temp)))
        {
            return true;
        }

        if (depth > 8 || ContainsUnresolvedLayoutType(type, []))
        {
            return false;
        }

        switch (DefinitionOf(temp))
        {
            case IrInst.LoadConstStr or IrInst.LoadConstInt { Value: 0 }:
                return true;
            case IrInst.AllocAdt { RuntimeManaged: false } cell when type is TypeRef.TNamedType named
                && named.Symbol.Constructors.FirstOrDefault(candidate => GetConstructorTag(candidate) == cell.Tag) is { } constructor:
                return _inst.OfType<IrInst.SetAdtField>()
                    .Where(field => field.Ptr == temp && field.FieldIndex < constructor.Arity)
                    .All(field => HoldsNoUnkeptPart(field.Source, InstantiateConstructorParameterType(constructor, field.FieldIndex, named), depth + 1));
            case IrInst.Alloc { RuntimeManaged: false } when type is TypeRef.TList list:
                return _inst.OfType<IrInst.StoreMemOffset>()
                    .Where(word => word.BasePtr == temp)
                    .All(word => HoldsNoUnkeptPart(
                        word.Source,
                        word.OffsetBytes == HeapLayouts.List.PayloadWordOffsetBytes(HeapLayouts.ListHeadIndex) ? list.Element : list,
                        depth + 1));
            default:
                return false;
        }
    }

    // Asked behind the test that the slot's value is this round's: a parameter, or a part of one, is
    // older.
    private bool SuccessorsHoldOnlyKeptParts(PendingTcoReset info, bool[] parameterParts, bool successorsNormalized)
        => _successorsOfKeptParts.TryGetValue(_generalRcBackEdgeId, out bool[]? ofKeptParts)
            && Enumerable.Range(0, info.ArgTypes.Length).All(index =>
                SuccessorOwnsItsParts(info, index, parameterParts, successorsNormalized)
                || (index < parameterParts.Length && parameterParts[index])
                || (index < ofKeptParts.Length && ofKeptParts[index]));
}
