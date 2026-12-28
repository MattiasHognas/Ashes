namespace Ashes.Semantics;

// A constructor built in the arena as the head of a reference-counted cell (`Known(label) :: acc`
// over a reference-counted accumulator, a constructor of a type with several constructors) holds
// the retains it took for its fields (a pattern owner's duplicate, or the duplicate taken for a
// field that escapes with the transferred head), and the cell does not store it: the cell
// normalizes it into a reference-counted copy that takes references of its own to the fields. The
// arena constructor is garbage from then on, so the retains it holds are released once the copy is
// made, as for a tuple head.
public sealed partial class Lowering
{
    private static bool NormalizedHeadConstructorDuplicateReleaseEnabled
        => RuleSwitches.NORMALIZEDHEADCONSTRUCTORDUP;

    // Per function: the retains an arena constructor took for a field escaping with a transferred value.
    private readonly Dictionary<object, Dictionary<int, TypeRef>> _constructorTransferDuplicatesByFunction =
        new(ReferenceEqualityComparer.Instance);

    private Dictionary<int, TypeRef> ConstructorTransferDuplicates
    {
        get
        {
            if (!_constructorTransferDuplicatesByFunction.TryGetValue(PatternOwnerDuplicateScopeKey, out Dictionary<int, TypeRef>? temps))
            {
                temps = [];
                _constructorTransferDuplicatesByFunction[PatternOwnerDuplicateScopeKey] = temps;
            }

            return temps;
        }
    }

    private void NoteConstructorTransferDuplicate(int borrowedTemp, int retainedTemp, TypeRef type)
    {
        if (retainedTemp != borrowedTemp && DefinitionOf(retainedTemp) is IrInst.RcDup { RuntimeManaged: true })
        {
            ConstructorTransferDuplicates[retainedTemp] = Prune(type);
        }
    }

    private static bool NormalizedFieldConstructorDuplicateReleaseEnabled
        => RuleSwitches.NORMALIZEDFIELDCONSTRUCTORDUP;

    // The same for an arena constructor built as a field of a reference-counted parent
    // (`Instruction(instruction = Known(label), ..)`): the parent stores the normalized copy, so
    // the arena constructor's retains are released once the copy is made.
    private void ReleaseNormalizedFieldConstructorDuplicates(int constructorTemp, int normalizedTemp, TypeRef fieldType)
    {
        if (NormalizedFieldConstructorDuplicateReleaseEnabled
            && normalizedTemp != constructorTemp
            && Prune(fieldType) is TypeRef.TNamedType)
        {
            ReleaseNormalizedHeadConstructorDuplicates(constructorTemp);
        }
    }

    // A field's reference that a slot holds too, or will hold once its marker is settled, is
    // released through that slot at the back edge.
    private bool IsKeptOutsideCell(int fieldTemp)
        => _inst.Exists(instruction => instruction is IrInst.StoreLocal store && store.Source == fieldTemp)
            || _handedOverMarkerSlots.Exists(marker => ReferenceEquals(marker.Body, _inst) && marker.MarkerTemp == fieldTemp);

    // With exceptKept, a retain kept outside the constructor is left to whoever keeps it.
    private void ReleaseNormalizedHeadConstructorDuplicates(int constructorTemp, bool exceptKept = false)
    {
        if (!NormalizedHeadConstructorDuplicateReleaseEnabled
            || ReleaseRetainsOfJoinedPart(constructorTemp)
            || DefinitionOf(constructorTemp) is not IrInst.AllocAdt { RuntimeManaged: false }
            || !IsArenaCellConstruction(constructorTemp))
        {
            return;
        }

        foreach (IrInst instruction in _inst.ToList())
        {
            if (instruction is not IrInst.SetAdtField { Ptr: var ptr, Source: var source, FieldIndex: var fieldIndex }
                || ptr != constructorTemp
                || (exceptKept && IsKeptOutsideCell(source)))
            {
                continue;
            }

            // The successor-copy release behind the copy already settled this field's child, so a
            // noted duplicate here would release the same reference twice.
            if (IsFieldReleasedBySuccessorCopy(constructorTemp, fieldIndex))
            {
                continue;
            }

            if (PatternOwnerAggregateDuplicates.Contains(source)
                && _tempOwnershipFacts.TryGetValue(source, out LoweredTempOwnershipFact? fact)
                && fact.Type is { } ownerType)
            {
                ReleaseNormalizedPatternOwnerDuplicate(source, ownerType);
            }
            else if (ConstructorTransferDuplicates.Remove(source, out TypeRef? type))
            {
                EmitRuntimeManagedChildDrop(source, type);
            }
            else
            {
                // An arena constructor stored in this one (`Tagged(label, Known(label))`) was
                // copied with it, so its own retains are garbage too.
                if (NormalizedFieldConstructorDuplicateReleaseEnabled && source != constructorTemp)
                {
                    ReleaseNormalizedHeadConstructorDuplicates(source, exceptKept);
                }

                continue;
            }

            _lateCopiedCellHeadPartRetainsInProgress?.RemoveAll(retain => retain.Temp == source);
        }
    }

    // True when the release behind a successor's copy already emitted a drop for this cell's field.
    private bool IsFieldReleasedBySuccessorCopy(int cellTemp, int fieldIndex)
        => _childrenReleasedBySuccessorCopy.Any(child => ReferenceEquals(child.Function, TempNoteScopeKey)
            && child.Successor == cellTemp
            && child.Field == fieldIndex);
}
