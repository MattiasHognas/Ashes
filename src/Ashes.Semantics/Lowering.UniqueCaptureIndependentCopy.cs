using Ashes.Frontend;

namespace Ashes.Semantics;

// An independent copy of a returned closure (Lowering.IndependentResultCopy.cs) takes no capture of
// unbounded size, since a function called once per element of a list its results all capture would
// copy that list on every call. A closure over the parts of a call's own result (`match
// store(maker(i)) with | (box, n) -> given (k) -> lengths(box.items)(k + n)`) captures a list built
// for it alone, and declining it kept the call's whole result. Such a capture is copied when every
// cell of it is counted and has one reference: nothing else holds it, so its copy costs no more than
// building it did. A cell someone else holds too, a tail shared by several results or a value in the
// arena, declines the copy as before (GRC_NO_UNIQUECAPTURECOPY).
public sealed partial class Lowering
{
    private const int MaxUniqueCaptureDepth = 3;

    private static bool UniqueCaptureCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_UNIQUECAPTURECOPY") is null;

    private bool HasIndependentCaptureCopy(TypeRef capture)
        => HasReturnedAggregateCopy(capture, 1) || IsUniqueCopiedCapture(capture);

    private bool IsUniqueCopiedCapture(TypeRef type)
        => UniqueCaptureCopyEnabled
            && !HasReturnedAggregateCopy(type, 1)
            && ArenaCopySharesNothingValue(type)
            && HasCheckableCells(type, 0);

    // A finite shape of scalars, strings, lists and aggregates whose every cell the check visits.
    private bool HasCheckableCells(TypeRef type, int depth)
        => depth <= MaxUniqueCaptureDepth && Prune(type) switch
        {
            TypeRef.TStr or TypeRef.TInt or TypeRef.TUInt or TypeRef.TFloat or TypeRef.TBool or TypeRef.TRune => true,
            TypeRef.TList list => HasCheckableCells(list.Element, depth + 1),
            TypeRef.TTuple tuple => tuple.Elements.All(element => HasCheckableCells(element, depth + 1)),
            TypeRef.TNamedType named => !named.Symbol.IsZeroCost
                && !BuiltinRegistry.IsResourceTypeName(named.Symbol.Name)
                && named.Symbol.Constructors.Count == 1
                && ConstructorFieldTypes(named).All(field => HasCheckableCells(field, depth + 1)),
            _ => false,
        };

    // Jumps to the label unless every cell of the value is counted and referenced once.
    private void EmitJumpUnlessUniquelyHeld(int valueTemp, TypeRef type, string sharedLabel)
    {
        switch (Prune(type))
        {
            case TypeRef.TList list:
                EmitJumpUnlessListUniquelyHeld(valueTemp, list.Element, sharedLabel);
                break;
            case TypeRef.TTuple tuple:
                EmitJumpUnlessUniqueCell(valueTemp, sharedLabel);
                for (int index = 0; index < tuple.Elements.Count; index++)
                {
                    int elementTemp = NewTemp();
                    Emit(new IrInst.LoadMemOffset(elementTemp, valueTemp, index * 8));
                    EmitJumpUnlessUniquelyHeld(elementTemp, tuple.Elements[index], sharedLabel);
                }

                break;
            case TypeRef.TNamedType named:
                EmitJumpUnlessUniqueCell(valueTemp, sharedLabel);
                ConstructorSymbol constructor = named.Symbol.Constructors[0];
                for (int index = 0; index < constructor.Arity; index++)
                {
                    int fieldTemp = NewTemp();
                    Emit(new IrInst.GetAdtField(fieldTemp, valueTemp, index, IsTaglessAdt(named)));
                    EmitJumpUnlessUniquelyHeld(fieldTemp, InstantiateConstructorParameterType(constructor, index, named), sharedLabel);
                }

                break;
        }
    }

    private void EmitJumpUnlessUniqueCell(int cellTemp, string sharedLabel)
    {
        EmitSkipUnlessReferenceCounted(cellTemp, sharedLabel);
        int uniqueTemp = NewTemp();
        Emit(new IrInst.RcIsUnique(uniqueTemp, cellTemp));
        Emit(new IrInst.JumpIfFalse(uniqueTemp, sharedLabel));
    }

    private void EmitJumpUnlessListUniquelyHeld(int listTemp, TypeRef elementType, string sharedLabel)
    {
        int cellSlot = NewLocal();
        Emit(new IrInst.StoreLocal(cellSlot, listTemp));
        string loopLabel = NewLabel("unique_capture_list");
        string endLabel = NewLabel("unique_capture_list_end");
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.Label(loopLabel));
        int cellTemp = NewTemp();
        Emit(new IrInst.LoadLocal(cellTemp, cellSlot));
        int presentTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(presentTemp, cellTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, endLabel));
        EmitJumpUnlessUniqueCell(cellTemp, sharedLabel);
        int headTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(headTemp, cellTemp, 0));
        EmitJumpUnlessUniquelyHeld(headTemp, elementType, sharedLabel);
        int tailTemp = NewTemp();
        Emit(new IrInst.LoadMemOffset(tailTemp, cellTemp, 8));
        Emit(new IrInst.StoreLocal(cellSlot, tailTemp));
        Emit(new IrInst.Jump(loopLabel));
        Emit(new IrInst.Label(endLabel));
    }
}
