using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A let-bound arena tuple over a matched text, captured by an arena closure a tail self call
    // hands on (`| (_s, h :: t) -> let v = (h, t) in loop(i + 1)(n)(last)((given (x) -> size(v) + x)
    // :: acc)`): the closure carries the tuple out of the iteration, and the reference the tuple
    // took to the text, real once the text's own owner is placed, was released by nobody. The tuple
    // holds a copy of the text in the arena instead, which lives as long as the tuple does
    // (GRC_NO_CAPTUREDTUPLETEXTCOPY).
    private void CopyTextsOfTuplesCapturedByArenaSuccessorClosures(List<Expr> arguments, int[] argumentTemps)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_CAPTUREDTUPLETEXTCOPY") is not null || !GeneralRcEnabled)
        {
            return;
        }

        for (int i = 0; i < arguments.Count && i < argumentTemps.Length; i++)
        {
            if (IsRuntimeRcTemp(argumentTemps[i]))
            {
                continue;
            }

            HashSet<Expr.Lambda> closures = new(ReferenceEqualityComparer.Instance);
            CollectClosureLiterals(arguments[i], closures);
            foreach (string name in closures.SelectMany(ClosureLiteralCaptures).Distinct(StringComparer.Ordinal))
            {
                if (SlotBindingOf(name) is { } binding && Prune(binding.Type) is TypeRef.TTuple tuple)
                {
                    CopyTextsOfCapturedArenaTuple(binding.Slot, tuple);
                }
            }
        }
    }

    private void CopyTextsOfCapturedArenaTuple(int slot, TypeRef.TTuple tuple)
    {
        if (_inst.FindLast(instruction => instruction is IrInst.StoreLocal store && store.Slot == slot) is not IrInst.StoreLocal bound
            || DefinitionOf(bound.Source) is not IrInst.Alloc { RuntimeManaged: false })
        {
            return;
        }

        for (int i = 0; i < _inst.Count; i++)
        {
            if (_inst[i] is not IrInst.StoreMemOffset store
                || store.BasePtr != bound.Source
                || store.OffsetBytes / 8 >= tuple.Elements.Count
                || !IsFlatCountedType(tuple.Elements[store.OffsetBytes / 8])
                || !PatternOwnerAggregateDuplicates.Contains(store.Source))
            {
                continue;
            }

            int index = _inst.FindLastIndex(i, instruction => instruction is IrInst.RcDup duplicate && duplicate.Target == store.Source);
            if (index >= 0 && _inst[index] is IrInst.RcDup { RuntimeManaged: false } marker)
            {
                _inst[index] = new IrInst.CopyOutArena(
                    marker.Target,
                    marker.SourceTemp,
                    TcoRuntimeManagedCopySize(Prune(tuple.Elements[store.OffsetBytes / 8])),
                    RuntimeManaged: false,
                    IrInst.CopyOutPurpose.ArenaScopeBoundary)
                { Location = marker.Location };
                PatternOwnerAggregateDuplicates.Remove(marker.Target);
            }
        }
    }
}
