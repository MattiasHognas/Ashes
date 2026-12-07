namespace Ashes.Semantics;

/// <summary>
/// The hand-over of a result that is a part of an owned value: a function matching an owned call
/// result and returning what a pattern bound (<c>match lookup(key)(table) with Some(found) -> found</c>)
/// returns a field of a cell it owns, so the owned slot is in the result's reach and was left
/// unreleased behind it. A caller that asks for its whole result (the tuple-parts request naming no
/// parts) gets the part as its own owned value instead: when the result is, at run time, a
/// reference-counted field of a reference-counted owned slot's cell, the part is retained, the slot
/// is released whole, and <see cref="WholeResultHandedOverBit"/> is written into the caller's mask.
/// A counted cell holds only counted or immortal parts, so the retained part is never an arena
/// value. A caller that does not ask keeps the slot unreleased, as before.
/// </summary>
public sealed partial class Lowering
{
    private static bool OwnedScrutineePartResultEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_OWNEDSCRUTINEEPART") is null;

    // The functions, by label, that hand a part of an owned value over when asked.
    private readonly HashSet<string> _ownedPartResultHandOverLabels = new(StringComparer.Ordinal);

    // A field of an owned slot's constructor that holds a value of the result's type.
    private sealed record OwnedSlotPartField(GeneralRcOwnedSlot Slot, int Tag, bool Tagless, int Field);

    // The fields of the candidates' constructors a result of the given type can be.
    private List<OwnedSlotPartField> OwnedSlotPartFields(TypeRef resultType, List<GeneralRcOwnedSlot> candidates)
    {
        List<OwnedSlotPartField> fields = [];
        if (!OwnedScrutineePartResultEnabled || Prune(resultType) is not TypeRef.TNamedType resultNamed || !IsGeneralRcAdmissible(resultNamed))
        {
            return fields;
        }

        string resultKey = Pretty(resultNamed);
        foreach (GeneralRcOwnedSlot candidate in candidates)
        {
            if (Prune(candidate.Type) is not TypeRef.TNamedType named || ContainsUnresolvedLayoutType(named, []))
            {
                continue;
            }

            foreach (ConstructorSymbol constructor in named.Symbol.Constructors)
            {
                for (int field = 0; field < constructor.Arity; field++)
                {
                    TypeRef fieldType = Prune(InstantiateConstructorParameterType(constructor, field, named));
                    if (string.Equals(Pretty(fieldType), resultKey, StringComparison.Ordinal))
                    {
                        fields.Add(new OwnedSlotPartField(candidate, GetConstructorTag(constructor), IsTaglessConstructor(constructor), field));
                    }
                }
            }
        }

        return fields;
    }

    /// <summary>
    /// Inside the requested, reference-counted branch of the whole-result hand-over: for each field
    /// an owned slot's cell may hand the result out of, the check that the result is that field, and
    /// then the retain, the hand-over mask, the release of the releasable slots and of the owned slot
    /// itself, and the jump to <paramref name="doneLabel"/>.
    /// </summary>
    private void EmitOwnedPartResultHandOvers(string label, int resultTemp, TypeRef resultType, List<GeneralRcOwnedSlot> candidates, List<GeneralRcOwnedSlot> releasable, string doneLabel)
    {
        foreach (OwnedSlotPartField part in OwnedSlotPartFields(resultType, candidates))
        {
            string otherLabel = NewLabel("owned_part_result_other");
            int ownerTemp = NewTemp();
            Emit(new IrInst.LoadLocal(ownerTemp, part.Slot.Slot));
            EmitSkipUnlessReferenceCounted(ownerTemp, otherLabel);
            if (!part.Tagless)
            {
                int tagTemp = NewTemp();
                Emit(new IrInst.GetAdtTag(tagTemp, ownerTemp));
                int expectedTemp = NewTemp();
                Emit(new IrInst.LoadConstInt(expectedTemp, part.Tag));
                int sameTagTemp = NewTemp();
                Emit(new IrInst.CmpIntEq(sameTagTemp, tagTemp, expectedTemp));
                Emit(new IrInst.JumpIfFalse(sameTagTemp, otherLabel));
            }

            int fieldTemp = NewTemp();
            Emit(new IrInst.GetAdtField(fieldTemp, ownerTemp, part.Field, part.Tagless));
            int sameTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(sameTemp, fieldTemp, resultTemp));
            Emit(new IrInst.JumpIfFalse(sameTemp, otherLabel));
            int retainedTemp = NewTemp();
            Emit(new IrInst.RcDup(retainedTemp, resultTemp, RuntimeManaged: true));
            EmitResultHandOverMask(WholeResultHandedOverBit);
            EmitGeneralRcOwnedSlotDrops(releasable);
            EmitGeneralRcOwnedSlotDrops([part.Slot]);
            Emit(new IrInst.Jump(doneLabel));
            Emit(new IrInst.Label(otherLabel));
            _ownedPartResultHandOverLabels.Add(label);
        }
    }

    // A named result of a callee that hands an owned value's part over is asked for whole: the
    // caller then owns what the callee hands over. A contract result is owned by its caller anyway,
    // and a closure is asked for by its own rule.
    private bool RequestsOwnedPartResult(string label, TypeRef resultType)
        => _ownedPartResultHandOverLabels.Contains(label) && TakesOwnedPartResult(resultType);

    // A result type the caller takes a handed-over part of into an owned slot: a resolved named
    // type outside the contract, kept as the call returned it (no copy-out).
    private bool TakesOwnedPartResult(TypeRef resultType)
        => OwnedScrutineePartResultEnabled
            && GeneralRcEnabled
            && WholeResultHandOverEnabled
            && !_inCoroutineBody
            && Prune(resultType) is TypeRef.TNamedType named
            && !ContainsUnresolvedLayoutType(named, [])
            && IsGeneralRcAdmissible(named)
            && !IsGeneralRcValueType(named)
            && GetCallCopyOutKind(named, out _, out _) == CopyOutKind.None;
}
