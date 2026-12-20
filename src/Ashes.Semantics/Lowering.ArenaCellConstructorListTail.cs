using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// An arena cell consed onto a call's newly produced counted list of a constructor type the
/// contract does not admit (`fresh(k) = Skip :: mk(k)`, `mk` a producer of `List(Op)`): the cell
/// was the list's only holder and never released it, so every counted cell and constructor of it
/// stayed behind once per call. The cell takes an arena deep copy as its tail and the original is
/// released right away, as a fresh head of the same type is (GRC_NO_ARENACELLFRESHCTORLISTTAIL).
/// </summary>
public sealed partial class Lowering
{
    private int CopyFreshConstructorListTailIntoArenaCell(Expr.Cons cons, int tailTemp, TypeRef tailType)
    {
        if (!GeneralRcEnabled
            || Environment.GetEnvironmentVariable("GRC_NO_ARENACELLFRESHCTORLISTTAIL") is not null
            || Prune(tailType) is not TypeRef.TList list
            || !IsFreshConstructorListHead(list)
            || !IsNewlyProducedRcTemp(tailTemp)
            || IsBackEdgeCopiedCell(cons))
        {
            return tailTemp;
        }

        int copiedTemp = EmitDeepCopyBehindRelease(tailTemp, list);
        string skipLabel = NewLabel("arena_cell_list_tail_released");
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int presentTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(presentTemp, tailTemp, zeroTemp));
        Emit(new IrInst.JumpIfFalse(presentTemp, skipLabel));
        int referenceCountedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(referenceCountedTemp, tailTemp));
        Emit(new IrInst.JumpIfFalse(referenceCountedTemp, skipLabel));
        EmitRuntimeManagedChildDrop(tailTemp, tailType);
        Emit(new IrInst.Label(skipLabel));
        _tempOwnershipFacts[tailTemp] = _tempOwnershipFacts[tailTemp] with { Ownership = LoweredTempOwnershipKind.Transferred };
        return copiedTemp;
    }
}
