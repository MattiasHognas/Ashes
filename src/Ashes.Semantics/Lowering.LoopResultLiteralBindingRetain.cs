using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool LoopResultLiteralBindingRetainRuleEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_LOOPRESULTLITERALBINDING") is null;

    // A loop's result literal holding a string a pattern or let bound in the exiting arm
    // (`| name :: [] -> [name]`) stays in the arena, and its cell retains the string because the
    // value leaves the loop, while the binding's owner is released in the arm. The return copies the
    // result with references of its own (a string head is copied whole), and an arena cell releases
    // nothing, so the retain goes to an owned slot released behind that copy, as a loop parameter's
    // does (KeepLoopResultLiteralParameterRetainOwned); a retain a later rule withdraws leaves the
    // slot zero. A reference the escaping cell's own rule gave a slot already has its one owner
    // (KeepEscapingArenaCellNamedHeadOwned).
    private void KeepLoopResultLiteralBindingRetainOwned(Expr element, LoweredValue head, bool isLoopResult)
    {
        if (!LoopResultLiteralBindingRetainRuleEnabled
            || !GeneralRcEnabled
            || !isLoopResult
            || _tcoCtx is null
            || _tcoArgumentDestination is not null
            || _backEdgeArgumentPosition is not null
            || _callArgumentRetainFrame is not null
            || IsFreshHeadOwnedBySlot(head.Temp)
            || element is not Expr.Var variable
            || Lookup(variable.Name) is not Binding.Local local
            || _tcoCtx.ParamSlots.Contains(local.Slot)
            || Prune(head.Type) is not (TypeRef.TStr or TypeRef.TBytes or TypeRef.TBigInt)
            || DefinitionOf(head.Temp) is not IrInst.RcDup { RuntimeManaged: true })
        {
            return;
        }

        int ownedSlot = NewLocal();
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        Emit(new IrInst.StoreLocal(ownedSlot, zeroTemp));
        RegisterGeneralRcOwnedSlot(ownedSlot, Prune(head.Type));
        IrInst.StoreLocal store = new(NewLocal(), head.Temp);
        Emit(store);
        _pendingArmCellHeadWrites.Add(new PendingArmCellHeadWrite(_inst, store, head.Temp, ownedSlot));
    }
}
