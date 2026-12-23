using Ashes.Frontend;

namespace Ashes.Semantics;

// A loop binding an arena cell over its counted parameter and a closure over the cell before it
// decides to go on (`let context = Context(registry = registry, ..) in let g = given (k) -> ..
// context .. in if i == 0 then g else early(fresh(i))(i - 1)`) took a reference to the parameter for
// the cell. The back edges release it (Lowering.CapturedArenaCellRetains.cs), and the exit did not: the
// closure it returns reads the cell. The reference goes the way of the owners behind such a result:
// released behind a counted copy of the closure, or handed to the caller that asks
// (GRC_NO_CAPTUREDCELLRETAINATEXIT).
public sealed partial class Lowering
{
    private static bool CapturedCellRetainAtExitEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CAPTUREDCELLRETAINATEXIT") is null;

    // The references cells captured by a closure hold, by function body, with the cell's owner.
    private readonly Dictionary<(List<IrInst> Body, int Temp), (TypeRef Type, OwnershipInfo Owner)> _capturedCellRetains = [];

    // The stores that keep such a reference for the exit, with the retain each is of. A back edge
    // settled after its function may still withdraw one.
    private readonly Dictionary<IrInst, int> _cellRetainStores = new(ReferenceEqualityComparer.Instance);

    private void NoteCapturedCellRetains(OwnershipInfo owned)
    {
        foreach ((int temp, TypeRef type) in owned.ParkedArenaCellRetains ?? [])
        {
            _capturedCellRetains[(_inst, temp)] = (type, owned);
        }
    }

    // A result copied with references of its own reads none of the loop's cells, and neither does a
    // number, or a counted value the exit returns as it is (`if i == 0 then a else ..` beside a
    // closure over the cell that only the next iteration is given;
    // GRC_NO_CAPTUREDCELLRETAINBESIDERESULT).
    private void KeepCapturedCellRetainsBehindIndependentResult(TcoContext? tco, int resultTemp, TypeRef resultType)
    {
        if (tco is null
            || (_generalRcIndependentResultTemp < 0
                && (Environment.GetEnvironmentVariable("GRC_NO_CAPTUREDCELLRETAINBESIDERESULT") is not null
                    || !(CanArenaReset(resultType) || IsRuntimeManagedResultTemp(resultTemp)))))
        {
            return;
        }

        _ = _loopsReturningIndependentResults.Add(tco);
        KeepCapturedCellRetainsForExit(tco);
    }

    // At the loop's return: an owned slot for each reference, filled where the cell takes it and empty
    // on an iteration that does not reach the cell.
    private void KeepCapturedCellRetainsForExit(TcoContext tco)
    {
        if (!CapturedCellRetainAtExitEnabled || tco.BodyLabel.Length == 0)
        {
            return;
        }

        foreach (((List<IrInst> body, int temp), (TypeRef type, OwnershipInfo owner)) in _capturedCellRetains.Where(entry => ReferenceEquals(entry.Key.Body, _inst)).ToList())
        {
            _ = _capturedCellRetains.Remove((body, temp));
            int start = _inst.FindIndex(instruction => instruction is IrInst.Label label && string.Equals(label.Name, tco.BodyLabel, StringComparison.Ordinal));
            int retain = _inst.FindLastIndex(instruction => instruction is IrInst.RcDup { RuntimeManaged: true } duplicate && duplicate.Target == temp);
            if (start < 0 || retain < start || owner.ArenaCellRetainsKeptForever || !IsKeptOwnerReleasableType(type))
            {
                continue;
            }

            int ownedSlot = NewLocal();
            IrInst.StoreLocal store = new(ownedSlot, temp);
            _inst.Insert(retain + 1, store);
            ShiftRecordedInstructionIndices(retain, 1);
            int zeroTemp = NewTemp();
            _inst.InsertRange(start + 1, [new IrInst.LoadConstInt(zeroTemp, 0), new IrInst.StoreLocal(ownedSlot, zeroTemp)]);
            ShiftRecordedInstructionIndices(start, 2);
            _cellRetainStores[store] = temp;
            _generalRcOwnedSlots.Add(new GeneralRcOwnedSlot(ownedSlot, Prune(type), Loop: null, Branches: []));
            _ = _letOwnerSlotsBehindResult.Add((_inst, ownedSlot));
        }
    }

    // With every back edge settled: a store whose retain was withdrawn is taken out, and the slot
    // stays as empty as the iteration's start left it.
    private void RemoveWithdrawnCellRetainStores()
    {
        if (_cellRetainStores.Count == 0)
        {
            return;
        }

        foreach (List<IrInst> body in _funcs.Select(function => function.Instructions).Append(_inst))
        {
            _ = body.RemoveAll(store => _cellRetainStores.TryGetValue(store, out int temp)
                && !body.Exists(instruction => instruction is IrInst.RcDup { RuntimeManaged: true } duplicate && duplicate.Target == temp));
        }
    }
}
