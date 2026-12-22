namespace Ashes.Semantics;

/// <summary>
/// The test every arena copy of a counted value a loop is about to release makes first: that the
/// value alone owns each cell it reaches (<c>GRC_NO_SOLEOWNERCOPY</c>). Such cells are freed by the
/// release, and each was built once, so a loop copying them does no more work, and keeps no more
/// memory, than it did building them. A value sharing a cell with another (<c>push("q")(big)</c>,
/// one new cell over a list the loop keeps) was built for less than its copy costs: copied in every
/// iteration, a loop over such values used memory quadratic in its length. It is left as it was, its
/// reference unreleased.
/// </summary>
public sealed partial class Lowering
{
    private static bool SoleOwnerCopyEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_SOLEOWNERCOPY") is null;

    private readonly Dictionary<string, string> _soleOwnerTestLabels = new(StringComparer.Ordinal);

    // Jumps to the label unless the counted value owns every cell it reaches alone.
    private void EmitSkipUnlessSoleOwner(int valueTemp, TypeRef type, string sharedLabel)
    {
        if (!SoleOwnerCopyEnabled)
        {
            return;
        }

        Emit(new IrInst.JumpIfFalse(EmitSoleOwnerTest(valueTemp, type), sharedLabel));
    }

    private int EmitSoleOwnerTest(int valueTemp, TypeRef type)
    {
        int environmentTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(environmentTemp, 0));
        int resultTemp = NewTemp();
        Emit(new IrInst.CallKnown(resultTemp, SoleOwnerTestLabel(type), environmentTemp, valueTemp));
        return resultTemp;
    }

    private string SoleOwnerTestLabel(TypeRef type)
    {
        TypeRef pruned = Prune(type);
        string key = Pretty(pruned);
        if (_soleOwnerTestLabels.TryGetValue(key, out string? existing))
        {
            return existing;
        }

        string label = $"__rc_sole_owner_{_nextLambdaId++}";
        // Registered before the body, so a part of the same type calls this test.
        _soleOwnerTestLabels[key] = label;
        SynthesizedBodyState saved = BeginSynthesizedBody();
        NewLocal(); // slot 0: env (unused)
        int valueSlot = NewLocal();
        string sharedLabel = NewLabel("sole_owner_shared");
        EmitSoleOwnerTestBody(pruned, valueSlot, sharedLabel);
        int soleTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(soleTemp, 1));
        Emit(new IrInst.Return(soleTemp));
        Emit(new IrInst.Label(sharedLabel));
        int sharedTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(sharedTemp, 0));
        Emit(new IrInst.Return(sharedTemp));
        AddFunction(
            new IrFunction(label, new List<IrInst>(_inst), _nextLocalSlot, _nextTempSlot, HasEnvAndArgParams: true),
            new IrFunctionOrigin(
                label,
                IrFunctionOriginKind.SoleOwnerTest,
                CompilerOwner: new CompilerFunctionOwner(CompilerFunctionOwnerKind.Type, key),
                StableDiscriminator: key));
        RestoreEnclosingBodyState(saved);
        return label;
    }

    private void EmitSoleOwnerTestBody(TypeRef type, int valueSlot, string sharedLabel)
    {
        string endLabel = NewLabel("sole_owner_end");
        string nextLabel = NewLabel("sole_owner_cell");
        Emit(new IrInst.Label(nextLabel));
        int valueTemp = NewTemp();
        Emit(new IrInst.LoadLocal(valueTemp, valueSlot));
        // The empty list and a value of the program itself (a literal text) are nobody's to release.
        EmitSkipUnlessReferenceCounted(valueTemp, endLabel);
        int uniqueTemp = NewTemp();
        Emit(new IrInst.RcIsUnique(uniqueTemp, valueTemp));
        Emit(new IrInst.JumpIfFalse(uniqueTemp, sharedLabel));
        switch (type)
        {
            case TypeRef.TStr or TypeRef.TBytes or TypeRef.TBigInt:
                break;
            case TypeRef.TList list:
                EmitSoleOwnerPartTest(() => EmitCellWordLoad(valueTemp, 0), list.Element, sharedLabel);
                Emit(new IrInst.StoreLocal(valueSlot, EmitCellWordLoad(valueTemp, 1)));
                Emit(new IrInst.Jump(nextLabel));
                break;
            case TypeRef.TTuple tuple:
                for (int index = 0; index < tuple.Elements.Count; index++)
                {
                    int element = index;
                    EmitSoleOwnerPartTest(() => EmitCellWordLoad(valueTemp, element), tuple.Elements[index], sharedLabel);
                }

                break;
            case TypeRef.TNamedType { Symbol.IsZeroCost: false } named:
                EmitSoleOwnerFieldTests(valueTemp, named, endLabel, sharedLabel);
                break;
            default:
                Emit(new IrInst.Jump(sharedLabel));
                break;
        }

        Emit(new IrInst.Label(endLabel));
    }

    private int EmitCellWordLoad(int cellTemp, int index)
    {
        int wordTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(wordTemp, cellTemp, index * 8));
        return wordTemp;
    }

    private void EmitSoleOwnerPartTest(Func<int> loadPart, TypeRef partType, string sharedLabel)
    {
        TypeRef pruned = Prune(partType);
        if (!CanArenaReset(pruned))
        {
            Emit(new IrInst.JumpIfFalse(EmitSoleOwnerTest(loadPart(), pruned), sharedLabel));
        }
    }

    private void EmitSoleOwnerFieldTests(int valueTemp, TypeRef.TNamedType named, string endLabel, string sharedLabel)
    {
        bool tagless = IsTaglessAdt(named);
        int tagTemp = -1;
        if (!tagless)
        {
            tagTemp = NewTemp();
            Emit(new IrInst.GetAdtTag(tagTemp, valueTemp));
        }

        foreach (ConstructorSymbol constructor in named.Symbol.Constructors)
        {
            string otherLabel = NewLabel("sole_owner_other_constructor");
            if (!tagless)
            {
                int expectedTemp = NewTemp();
                Emit(new IrInst.LoadConstInt(expectedTemp, GetConstructorTag(constructor)));
                int sameTemp = NewTemp();
                Emit(new IrInst.CmpIntEq(sameTemp, tagTemp, expectedTemp));
                Emit(new IrInst.JumpIfFalse(sameTemp, otherLabel));
            }

            for (int index = 0; index < constructor.Arity; index++)
            {
                int field = index;
                EmitSoleOwnerPartTest(
                    () =>
                    {
                        int fieldTemp = NewTemp();
                        Emit(new IrInst.GetAdtField(fieldTemp, valueTemp, field, tagless));
                        return fieldTemp;
                    },
                    InstantiateConstructorParameterType(constructor, index, named),
                    sharedLabel);
            }

            Emit(new IrInst.Jump(endLabel));
            Emit(new IrInst.Label(otherLabel));
        }
    }
}
