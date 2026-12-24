using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A captured value of a named type only the general contract's normalizer copies (a recursive
    // syntax tree, say) left the closure without an environment normalizer, so its type was never
    // admitted to reference-counted data and a function returning such a closure, alone or in a
    // constructor, could not release the owned values the closure borrows. The normalizer copies the
    // capture as a call result of the type is normalized (retained when it is reference-counted,
    // otherwise copied by the synthesized normalizer) and the dropper releases it through the
    // general dropper of the type. Only a type whose graph holds no closure qualifies, so the capture
    // adds no function type to the label's coverage (`GRC_NO_CONTRACTCLOSURECAPTURE`).
    private static bool ContractClosureCaptureEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CONTRACTCLOSURECAPTURE") is null;

    private bool IsContractClosureCapture(TypeRef type)
        => ContractClosureCaptureEnabled
            && GeneralRcEnabled
            && (Prune(type) is TypeRef.TNamedType named
                ? !BuiltinRegistry.IsResourceTypeName(named.Symbol.Name)
                    && !ValueTypeRemainsAbstract(named)
                    && ResultCopyHoldsNoClosure(named, [])
                    && NeedsRuntimeManagedAdtNormalizer(named)
                : IsContractCompositeClosureCapture(type));

    // A list or tuple of the contract's values (`List((Pat, Int, Maybe(Int)))` over a recursive
    // pattern type) is copied the way a call result of its type is normalized and released through
    // the general dropper (`GRC_NO_CONTRACTCOMPOSITECAPTURE`).
    private bool IsContractCompositeClosureCapture(TypeRef type)
        => Environment.GetEnvironmentVariable("GRC_NO_CONTRACTCOMPOSITECAPTURE") is null
            && Prune(type) is TypeRef.TList or TypeRef.TTuple
            && ResultCopyHoldsNoClosure(type, [])
            && IsGeneralRcValueType(type);

    // A function returning a closure, or data holding closures, that reads an owned value of the
    // function left the value unreleased, since the arena closure borrows it, unless the closure was
    // a literal of the function or a curry stage. When the closure type is admitted to
    // reference-counted data every closure of it carries the environment-owned-when-copied bit, so
    // wherever it was made a reference-counted copy of the result holds references of its own: the
    // result is copied, the owned values are released behind the copy, and the caller owns it
    // (`GRC_NO_ADMITTEDCLOSURERESULTCOPY`).
    private static bool AdmittedClosureResultCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ADMITTEDCLOSURERESULTCOPY") is null;

    private int OwnAdmittedClosureResult(int bodyTemp, TypeRef resultType)
    {
        // A loop answering an arena cell from one exit and its parameter from another hands the caller
        // a value of its own either way: the parameter is released behind the copy.
        bool keptOwners = HasKeptOwnersAwaitingResultCopy || IsMixedParameterJoin(bodyTemp);
        if (!GeneralRcEnabled
            || !AdmittedClosureResultCopyEnabled
            || (_generalRcOwnedSlots.Count == 0 && !keptOwners)
            || IsRuntimeManagedResultTemp(bodyTemp)
            || !IsAdmittedClosureResultType(resultType)
            || (!keptOwners && OwnedSlotsOutOfResultReach(bodyTemp, resultType, _generalRcOwnedSlots).Count == _generalRcOwnedSlots.Count))
        {
            return -1;
        }

        return EmitAdmittedClosureResultCopy(bodyTemp, resultType);
    }

    private bool IsAdmittedClosureResultType(TypeRef resultType)
        => !ContainsUnresolvedLayoutType(resultType, [])
            && (resultType is TypeRef.TFun ? IsClosureDataAdmissible(resultType) : !ResultCopyHoldsNoClosure(resultType, []) && IsGeneralRcAdmissible(resultType));

    private int EmitAdmittedClosureResultCopy(int bodyTemp, TypeRef resultType)
    {
        _resultCopyOwnsClosureCaptures = true;
        _admittedClosureResultCopied = true;
        return resultType is TypeRef.TFun
            ? EmitStageClosureResultCopy(bodyTemp, resultType, answersCaller: true)
            : EmitAdmittedClosureDataResultCopy(bodyTemp, resultType);
    }

    // A reference-counted result may be a value the function only borrows (a parameter, a capture)
    // or one an owned slot released behind the copy holds: it is retained, so the result handed to
    // the caller as owned holds a reference of its own (`GRC_NO_ADMITTEDCLOSURERESULTCOUNTEDDUP`).
    private static bool AdmittedClosureResultCountedDupEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ADMITTEDCLOSURERESULTCOUNTEDDUP") is null;

    // The data is copied only when it is in the arena; a reference-counted result is retained.
    private int EmitAdmittedClosureDataResultCopy(int bodyTemp, TypeRef resultType)
    {
        bool ownsReference = OwnsRetainMovedThroughJoins(bodyTemp);
        int resultSlot = NewLocal();
        Emit(new IrInst.StoreLocal(resultSlot, bodyTemp));
        string copyLabel = NewLabel("rc_closure_data_result_copy");
        string doneLabel = NewLabel("rc_closure_data_result_done");
        int zeroTemp = NewTemp();
        int presentTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.CmpIntNe(presentTemp, bodyTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, doneLabel));
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, bodyTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, copyLabel));
        if (AdmittedClosureResultCountedDupEnabled && !ownsReference)
        {
            int dupTemp = NewTemp();
            Emit(new IrInst.RcDup(dupTemp, bodyTemp, RuntimeManaged: true));
            Emit(new IrInst.StoreLocal(resultSlot, dupTemp));
        }

        Emit(new IrInst.Jump(doneLabel));
        Emit(new IrInst.Label(copyLabel));
        int copyTemp = EmitRuntimeManagedTcoDeepCopyByCopy(bodyTemp, resultType, releaseAdtSourceChildren: false, sourceExpression: null);
        Emit(new IrInst.StoreLocal(resultSlot, copyTemp));
        Emit(new IrInst.Label(doneLabel));
        int resultTemp = NewTemp();
        Emit(new IrInst.LoadLocal(resultTemp, resultSlot));
        MarkRuntimeManagedTemp(resultTemp, type: resultType);
        return resultTemp;
    }
}
