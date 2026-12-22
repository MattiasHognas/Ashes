using Ashes.Frontend;

namespace Ashes.Semantics;

// A result handed over because it is one owned slot's counted value (`match (mk(n), mk(n + 1)) with
// | (a, _) -> a`, or the same pick made by a closure over the pair) left every other owned value the
// result might have been unreleased. A counted value holds a reference of its own to each of its
// parts, so once the result is known to be one slot's value the other slots are released behind it;
// a slot holding the very value handed over is left alone. A value that may hold a reference its
// type does not name (a closure's captures) keeps the others: of a type with such constructors, the
// result's own constructor is tested first (GRC_NO_OTHERRESULTVALUERELEASE).
public sealed partial class Lowering
{
    // The label a hand-over of a slot's value jumps to: the shared release of the other candidates
    // when that is sound for some constructor, the end of the hand-over otherwise.
    private string HandedOverValueLabel(TypeRef resultType, List<GeneralRcOwnedSlot> candidates, string doneLabel)
        => ConstructorsNamingTheirReferences(resultType, candidates) is not null ? OtherValuesLabel(doneLabel) : doneLabel;

    private static string OtherValuesLabel(string doneLabel) => doneLabel + "_releasing_others";

    // The constructors of the result whose cells hold no hidden reference: empty when no cell of the
    // type does, null when the others are kept whatever the result is.
    private List<WrappedResultConstructor>? ConstructorsNamingTheirReferences(TypeRef resultType, List<GeneralRcOwnedSlot> candidates)
    {
        TypeRef type = Prune(resultType);
        if (Environment.GetEnvironmentVariable("GRC_NO_OTHERRESULTVALUERELEASE") is not null
            || candidates.Count < 2
            || type is TypeRef.TFun
            || ContainsUnresolvedLayoutType(type, []))
        {
            return null;
        }

        if (!MayHoldHiddenReference(type, new HashSet<string>(StringComparer.Ordinal)))
        {
            return [];
        }

        if (type is not TypeRef.TNamedType named
            || BuiltinRegistry.IsResourceTypeName(named.Symbol.Name)
            || IsNonRegularRecursiveType(named)
            || named.Symbol.Constructors.Any(IsTaglessConstructor))
        {
            return null;
        }

        List<WrappedResultConstructor> naming = [.. named.Symbol.Constructors
            .Where(constructor => Enumerable.Range(0, constructor.Arity).All(index =>
                !MayHoldHiddenReference(InstantiateConstructorParameterType(constructor, index, named), new HashSet<string>(StringComparer.Ordinal))))
            .Select(constructor => new WrappedResultConstructor(GetConstructorTag(constructor), constructor.Arity, Tagless: false, -1, []))];
        return naming.Count > 0 ? naming : null;
    }

    private void EmitOtherResultValueReleases(int resultTemp, TypeRef resultType, List<GeneralRcOwnedSlot> candidates, string doneLabel)
    {
        List<WrappedResultConstructor>? naming = ConstructorsNamingTheirReferences(resultType, candidates);
        bool selfContained = IsWholeSelfContainedCallResult(resultTemp, 0);
        if (naming is null && !selfContained)
        {
            return;
        }

        if (!selfContained)
        {
            Emit(new IrInst.Jump(doneLabel));
        }

        if (naming is not null)
        {
            Emit(new IrInst.Label(OtherValuesLabel(doneLabel)));
        }

        if (!selfContained)
        {
            EmitSkipUnlessWrappedConstructor(resultTemp, naming!, doneLabel);
        }

        foreach (GeneralRcOwnedSlot other in candidates)
        {
            int valueTemp = NewTemp();
            Emit(new IrInst.LoadLocal(valueTemp, other.Slot));
            int differsTemp = NewTemp();
            Emit(new IrInst.CmpIntNe(differsTemp, valueTemp, resultTemp));
            string handedLabel = NewLabel("whole_result_value_handed_over");
            Emit(new IrInst.JumpIfFalse(differsTemp, handedLabel));
            EmitGeneralRcOwnedSlotDrops([other]);
            Emit(new IrInst.Label(handedLabel));
        }
    }
}
