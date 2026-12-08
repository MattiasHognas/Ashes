using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private const int LambdaArgumentSlot = 1;

    private static bool ParameterPartGenericStringEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_PARAMETERPARTGENERICSTR") is null;

    // Per function body, the pattern-binding slots and whether every value stored into each was read
    // out of the function's own parameter (through field reads only). A slot one store fills from
    // anything else stays false.
    private readonly Dictionary<List<IrInst>, Dictionary<int, bool>> _functionParameterPartSlotsByBody =
        new(ReferenceEqualityComparer.Instance);

    private void ForgetFunctionParameterPartSlots()
        => _functionParameterPartSlotsByBody.Remove(_inst);

    private void RecordFunctionParameterPartSlot(int slot, int valueTemp)
    {
        if (!ParameterPartGenericStringEnabled)
        {
            return;
        }

        if (!_functionParameterPartSlotsByBody.TryGetValue(_inst, out Dictionary<int, bool>? slots))
        {
            slots = [];
            _functionParameterPartSlotsByBody[_inst] = slots;
        }

        bool derived = IsFunctionParameterDerivedTemp(valueTemp, 0);
        slots[slot] = derived && (!slots.TryGetValue(slot, out bool earlier) || earlier);
    }

    private bool IsFunctionParameterPartSlot(int slot)
        => _functionParameterPartSlotsByBody.TryGetValue(_inst, out Dictionary<int, bool>? slots)
            && slots.TryGetValue(slot, out bool derived)
            && derived;

    private bool IsFunctionParameterDerivedTemp(int temp, int depth)
    {
        if (depth > 8)
        {
            return false;
        }

        int index = DefinitionIndexOf(temp);
        return index >= 0 && _inst[index] switch
        {
            IrInst.LoadLocal load => load.Slot == LambdaArgumentSlot || IsFunctionParameterPartSlot(load.Slot),
            IrInst.LoadMemOffset field => TryGetLocalAggregateFieldSource(field.BasePtr, field.OffsetBytes, index, out int storedTemp)
                && IsFunctionParameterDerivedTemp(storedTemp, depth + 1),
            IrInst.GetAdtField field => IsFunctionParameterDerivedTemp(field.Ptr, depth + 1),
            IrInst.Borrow borrow => IsFunctionParameterDerivedTemp(borrow.SourceTemp, depth + 1),
            _ => false,
        };
    }

    // A string read out of a generic function's own parameter, passed to a generic parameter of a call
    // whose final result has no layout here, goes as it is instead of as a copy in the persistent blob
    // region, which nothing reclaims. The parameter's type has no layout either, so this function
    // never owns or releases it; the call's result is an arena value that aliases the parameter's
    // other parts uncopied (a rebuilt tree node's subtrees and value) and lives only until the caller
    // that resolves its type copies it out, while the parameter is still borrowed. The string is one
    // more such part: the copy-out retains or copies it as it does the subtrees.
    private bool PassesGenericParameterPartString(Expr argument, TypeRef argumentType, TypeRef.TFun funType, int remainingArguments)
    {
        if (!ParameterPartGenericStringEnabled
            || argumentType is not TypeRef.TStr
            || _tcoCtx is not null
            || argument is not Expr.Var variable
            || Lookup(variable.Name) is not Binding.Local local
            || local.Slot == LambdaArgumentSlot
            || !IsFunctionParameterPartSlot(local.Slot)
            || !_localTypes.TryGetValue(LambdaArgumentSlot, out TypeRef? parameterType)
            || Prune(parameterType) is TypeRef.TFun
            || !ContainsUnresolvedLayoutType(parameterType, []))
        {
            return false;
        }

        TypeRef resultType = Prune(funType.Ret);
        for (int remaining = remainingArguments; remaining > 0; remaining--)
        {
            if (resultType is not TypeRef.TFun stage)
            {
                return false;
            }

            resultType = Prune(stage.Ret);
        }

        return resultType is not TypeRef.TFun && ContainsUnresolvedLayoutType(resultType, []);
    }

    private static bool GenericShallowAdtArgumentEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_GENERICSHALLOWADTARG") is null;

    // A variant with a fixed shallow copy (an enum of nullary constructors, a record of scalars)
    // passed to a generic parameter goes as a reference-counted reference or copy, handed over and
    // released once the call's final result was copied out, instead of as a copy in the persistent
    // to-space region, which nothing reclaims: a loop inserting such a value into a map grew by one
    // copy per insert.
    private bool OwnsGenericShallowAdtArgument(TypeRef argumentType, TypeRef.TFun funType, int remainingArguments)
        => GenericShallowAdtArgumentEnabled
            && GeneralRcEnabled
            && CanTestRepresentation
            && argumentType is TypeRef.TNamedType named
            && !BuiltinRegistry.IsResourceTypeName(named.Symbol.Name)
            && (CanCopyOutAdt(named, out _) || IsHandedOverDeepAdtArgument(named))
            && FinalResultSettlesHandedOverArgument(funType, remainingArguments);

    // A recursive variant the caller deep-copies out of a call (a tree of scalars) goes the same
    // way: a reference-counted copy, or the reference itself, lent for the call and released after
    // the final result's deep copy, which shares nothing with it.
    private bool IsHandedOverDeepAdtArgument(TypeRef.TNamedType named)
        => Environment.GetEnvironmentVariable("GRC_NO_GENERICDEEPADTARG") is null
            && CanRuntimeManageRecursiveCopyAdt(named);

    // A final result of the contract's types (a tuple holding a tree, say) settles a handed-over
    // string as it does a list: the caller normalizes it, retaining or copying the string.
    private static bool GenericStringContractResultEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_GENERICSTRCONTRACTRESULT") is null;
}
