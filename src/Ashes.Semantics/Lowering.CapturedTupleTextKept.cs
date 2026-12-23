using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A let-bound arena tuple over a matched text, captured by an arena closure a tail self call
    // hands on (`| (_s, h :: t) -> let v = (h, t) in loop(i + 1)(n)(last)((given (x) -> size(v) + x)
    // :: acc)`): the closure carries the tuple out of the iteration, and the reference the tuple
    // took to the text, real once the text's own owner is placed, was released by nobody. The
    // reference is put on a list kept beside the successor until the function returns or hands it
    // on with its result (GRC_NO_CAPTUREDTUPLETEXTKEPT).
    private void KeepTextsOfTuplesCapturedByArenaSuccessorClosures(List<Expr> arguments, int[] argumentTemps)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_CAPTUREDTUPLETEXTKEPT") is not null || !GeneralRcEnabled)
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
                    KeepTextsOfCapturedArenaTuple(binding.Slot, tuple, argumentTemps[i]);
                }
            }
        }
    }

    private void KeepTextsOfCapturedArenaTuple(int slot, TypeRef.TTuple tuple, int successorTemp)
    {
        if (_inst.FindLast(instruction => instruction is IrInst.StoreLocal store && store.Slot == slot) is not IrInst.StoreLocal bound
            || DefinitionOf(bound.Source) is not IrInst.Alloc { RuntimeManaged: false })
        {
            return;
        }

        // The keep stands right behind the retain, where the pair is bound, so that a path leaving
        // the loop without the tail call (`let v = (h, t) in if c then acc else loop(..)`) has it
        // as well.
        for (int i = _inst.Count - 1; i >= 0; i--)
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
                _inst[index] = marker with { RuntimeManaged = true };
                PatternOwnerAggregateDuplicates.Remove(marker.Target);
                int emitted = _inst.Count;
                KeepOwnerBehindArenaValue(marker.Target, Prune(tuple.Elements[store.OffsetBytes / 8]), successorTemp);
                List<IrInst> keep = _inst.GetRange(emitted, _inst.Count - emitted);
                _inst.RemoveRange(emitted, keep.Count);
                _inst.InsertRange(index + 1, keep);
                i = _inst.Count;
            }
        }
    }
}
