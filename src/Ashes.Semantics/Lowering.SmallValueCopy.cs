namespace Ashes.Semantics;

// Whether a value reaches few enough cells to copy it whatever else holds it: a copy of at most
// MaxSharedCopyCells cells costs a constant, so a loop making one per iteration stays linear, where
// one of a long list others share would not (Lowering.SoleOwnerCopy.cs).
public sealed partial class Lowering
{
    private const int MaxSharedCopyCells = 64;

    private readonly Dictionary<string, string> _cellBudgetTestLabels = new(StringComparer.Ordinal);

    // Jumps to the label unless the value reaches fewer cells than the limit.
    private void EmitSkipUnlessSmall(int valueTemp, TypeRef type, string largeLabel)
    {
        int budgetTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(budgetTemp, MaxSharedCopyCells + 1));
        int leftTemp = NewTemp();
        Emit(new IrInst.CallKnown(leftTemp, CellBudgetTestLabel(type), budgetTemp, valueTemp));
        Emit(new IrInst.JumpIfFalse(leftTemp, largeLabel));
    }

    // The test of a type: given a budget as its environment, answers what is left of it once every
    // cell of the value is counted, 0 when it ran out.
    private string CellBudgetTestLabel(TypeRef type)
    {
        TypeRef pruned = Prune(type);
        string key = Pretty(pruned);
        if (_cellBudgetTestLabels.TryGetValue(key, out string? existing))
        {
            return existing;
        }

        string label = $"__rc_cell_budget_{_nextLambdaId++}";
        // Registered before the body, so a part of the same type calls this test.
        _cellBudgetTestLabels[key] = label;
        SynthesizedBodyState saved = BeginSynthesizedBody();
        int budgetSlot = NewLocal();
        int valueSlot = NewLocal();
        string endLabel = NewLabel("cell_budget_end");
        EmitCellBudgetTestBody(pruned, budgetSlot, valueSlot, endLabel);
        Emit(new IrInst.Label(endLabel));
        int leftTemp = NewTemp();
        Emit(new IrInst.LoadLocal(leftTemp, budgetSlot));
        Emit(new IrInst.Return(leftTemp));
        AddFunction(
            new IrFunction(label, new List<IrInst>(_inst), _nextLocalSlot, _nextTempSlot, HasEnvAndArgParams: true),
            new IrFunctionOrigin(
                label,
                IrFunctionOriginKind.SoleOwnerTest,
                CompilerOwner: new CompilerFunctionOwner(CompilerFunctionOwnerKind.Type, "cells " + key),
                StableDiscriminator: "cells " + key));
        RestoreEnclosingBodyState(saved);
        return label;
    }

    private void EmitCellBudgetTestBody(TypeRef type, int budgetSlot, int valueSlot, string endLabel)
    {
        string nextLabel = NewLabel("cell_budget_cell");
        Emit(new IrInst.Label(nextLabel));
        int valueTemp = NewTemp();
        Emit(new IrInst.LoadLocal(valueTemp, valueSlot));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int presentTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(presentTemp, valueTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, endLabel));
        int budgetTemp = NewTemp();
        Emit(new IrInst.LoadLocal(budgetTemp, budgetSlot));
        int oneTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(oneTemp, 1));
        int leftTemp = NewTemp();
        Emit(new IrInst.SubInt(leftTemp, budgetTemp, oneTemp));
        Emit(new IrInst.StoreLocal(budgetSlot, leftTemp));
        Emit(new IrInst.JumpIfFalse(leftTemp, endLabel));
        switch (type)
        {
            case TypeRef.TStr or TypeRef.TBytes or TypeRef.TBigInt:
                break;
            case TypeRef.TList list:
                EmitCellBudgetPart(EmitCellWordLoad(valueTemp, 0), list.Element, budgetSlot, endLabel);
                Emit(new IrInst.StoreLocal(valueSlot, EmitCellWordLoad(valueTemp, 1)));
                Emit(new IrInst.Jump(nextLabel));
                break;
            case TypeRef.TTuple tuple:
                for (int index = 0; index < tuple.Elements.Count; index++)
                {
                    EmitCellBudgetPart(EmitCellWordLoad(valueTemp, index), tuple.Elements[index], budgetSlot, endLabel);
                }

                break;
            case TypeRef.TNamedType { Symbol.IsZeroCost: false } named:
                EmitCellBudgetFields(valueTemp, named, budgetSlot, endLabel);
                break;
            default:
                Emit(new IrInst.StoreLocal(budgetSlot, zeroTemp));
                break;
        }
    }

    private void EmitCellBudgetPart(int partTemp, TypeRef partType, int budgetSlot, string endLabel)
    {
        TypeRef pruned = Prune(partType);
        if (CanArenaReset(pruned))
        {
            return;
        }

        int budgetTemp = NewTemp();
        Emit(new IrInst.LoadLocal(budgetTemp, budgetSlot));
        int leftTemp = NewTemp();
        Emit(new IrInst.CallKnown(leftTemp, CellBudgetTestLabel(pruned), budgetTemp, partTemp));
        Emit(new IrInst.StoreLocal(budgetSlot, leftTemp));
        Emit(new IrInst.JumpIfFalse(leftTemp, endLabel));
    }

    private void EmitCellBudgetFields(int valueTemp, TypeRef.TNamedType named, int budgetSlot, string endLabel)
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
            string otherLabel = NewLabel("cell_budget_other_constructor");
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
                TypeRef fieldType = InstantiateConstructorParameterType(constructor, index, named);
                if (!CanArenaReset(Prune(fieldType)))
                {
                    int fieldTemp = NewTemp();
                    Emit(new IrInst.GetAdtField(fieldTemp, valueTemp, index, tagless));
                    EmitCellBudgetPart(fieldTemp, fieldType, budgetSlot, endLabel);
                }
            }

            Emit(new IrInst.Jump(endLabel));
            Emit(new IrInst.Label(otherLabel));
        }
    }
}
