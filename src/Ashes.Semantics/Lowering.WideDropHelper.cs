namespace Ashes.Semantics;

/// <summary>
/// The release of a tuple or a list is written out where it stands, one loop for every list in the
/// type. A closure over a dozen lists, whose captures wait in a tuple, was released in every loop
/// that parks one, at every back edge and return and in every copy of the function: 1,600 list
/// loops in a program of 120 lines, half of its instructions and most of its compile time. A type
/// whose release is that wide has a function of its own, made once for the type, as a recursive
/// variant has (<c>GRC_NO_WIDEDROPHELPER</c>).
/// </summary>
public sealed partial class Lowering
{
    // About the release of two nested lists with their elements; what is no wider stays where it is.
    private const int WidestInlineDrop = 40;

    private static bool WideDropHelperEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_WIDEDROPHELPER") is null;

    // Whether the release of the value was emitted as a call. The helper's own body writes out the
    // type it is made for, and calls helpers for the parts that are wide themselves.
    private bool TryEmitWideDropCall(int valueTemp, TypeRef type)
    {
        if (!WideDropHelperEnabled
            || InlineDropCost(type) <= WidestInlineDrop
            || ContainsUnresolvedLayoutType(type, []))
        {
            return false;
        }

        string key = "wide " + Pretty(type);
        if (!_generalRcDropperLabels.TryGetValue(key, out string? label))
        {
            label = $"__rcdrop_wide_{_nextLambdaId++}";
            _generalRcDropperLabels[key] = label;
            SynthesizedBodyState saved = BeginSynthesizedBody();
            EmitWideDropBody(type);
            AddFunction(
                new IrFunction(
                    Label: label,
                    Instructions: new List<IrInst>(_inst),
                    LocalCount: _nextLocalSlot,
                    TempCount: _nextTempSlot,
                    HasEnvAndArgParams: true),
                new IrFunctionOrigin(
                    label,
                    IrFunctionOriginKind.RuntimeManagedAdtDropper,
                    CompilerOwner: new CompilerFunctionOwner(CompilerFunctionOwnerKind.Type, key),
                    StableDiscriminator: key));
            RestoreEnclosingBodyState(saved);
        }

        int envTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(envTemp, 0));
        Emit(new IrInst.CallKnown(NewTemp(), label, envTemp, valueTemp));
        return true;
    }

    private void EmitWideDropBody(TypeRef type)
    {
        NewLocal(); // slot 0: env (implicit)
        int argSlot = NewLocal(); // slot 1: value (implicit)
        int valueTemp = NewTemp();
        Emit(new IrInst.LoadLocal(valueTemp, argSlot));
        switch (type)
        {
            case TypeRef.TTuple tuple:
                EmitWrittenOutTupleDrop(valueTemp, tuple);
                break;
            case TypeRef.TList list:
                EmitWrittenOutListDrop(valueTemp, list.Element);
                break;
        }

        int resultTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(resultTemp, 0));
        Emit(new IrInst.Return(resultTemp));
    }

    // Roughly the instructions the release takes where it is written out. A named type counts as a
    // call, which ends every type that holds itself.
    private int InlineDropCost(TypeRef type)
        => Prune(type) switch
        {
            TypeRef.TTuple tuple => 4 + tuple.Elements.Sum(element => CanArenaReset(Prune(element)) ? 0 : 1 + InlineDropCost(element)),
            TypeRef.TList list => 14 + (CanArenaReset(Prune(list.Element)) ? 0 : 1 + InlineDropCost(list.Element)),
            TypeRef.TNamedType => 4,
            _ => 1,
        };
}
