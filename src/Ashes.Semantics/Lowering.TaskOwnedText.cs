namespace Ashes.Semantics;

public sealed partial class Lowering
{
    private static bool TaskOwnedTextEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_TASKOWNEDTEXT") is null;

    private string? _operationTextDropperLabel;

    // A text a runtime operation reads while its task runs, when nothing else owns it (a call's
    // result written in place), becomes the task's: it is stored in an owned word behind the task
    // header and released by the task's teardown, which the scheduler runs when the task completes
    // and when it is cancelled, after the operation itself is torn down. The task may be awaited at
    // once, bound first, or handed to a combinator.
    private void HandTextsToOperationTask(int taskTemp, params int[] textTemps)
    {
        if (!TaskOwnedTextEnabled)
        {
            return;
        }

        int word = 0;
        foreach (int textTemp in textTemps.Distinct())
        {
            if (_tempOwnershipFacts.GetValueOrDefault(textTemp) is not
                {
                    Representation: LoweredTempRepresentation.RuntimeRc,
                    Ownership: LoweredTempOwnershipKind.NewlyProduced,
                } handed)
            {
                word += RetainOwnedTextForOperationTask(taskTemp, textTemp, word);
                continue;
            }

            Emit(new IrInst.StoreMemOffset(taskTemp, TaskStructLayout.OwnedTextWords + (word * 8), textTemp));
            _tempOwnershipFacts[textTemp] = handed with { Ownership = LoweredTempOwnershipKind.Transferred };
            word++;
        }

        if (word == 0)
        {
            return;
        }

        int dropperTemp = NewTemp();
        Emit(new IrInst.LoadFuncAddr(dropperTemp, EnsureOperationTextDropper()));
        Emit(new IrInst.StoreMemOffset(taskTemp, TaskStructLayout.FrameDropper, dropperTemp));
    }

    private static bool OperationTaskRetainsTextEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_OPERATIONTASKRETAINSTEXT") is null;

    // A reference-counted text something else owns (a name, a part of a value a name holds) is
    // read by the task after its owner may be gone: the task is returned, or handed on, out of the
    // owner's scope. The task takes a reference of its own, kept in an owned word like a text
    // handed over and released by the same teardown. Returns the number of words taken.
    private int RetainOwnedTextForOperationTask(int taskTemp, int textTemp, int word)
    {
        if (!OperationTaskRetainsTextEnabled
            || !GeneralRcEnabled
            || _tempOwnershipFacts.GetValueOrDefault(textTemp) is not { Representation: LoweredTempRepresentation.RuntimeRc })
        {
            return 0;
        }

        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, textTemp));
        string arenaLabel = NewLabel("operation_text_in_arena");
        Emit(new IrInst.JumpIfFalse(countedTemp, arenaLabel));
        Emit(new IrInst.RcDup(NewTemp(), textTemp, RuntimeManaged: true));
        Emit(new IrInst.StoreMemOffset(taskTemp, TaskStructLayout.OwnedTextWords + (word * 8), textTemp));
        Emit(new IrInst.Label(arenaLabel));
        return 1;
    }

    // One teardown function for every such task: each owned word still set is released and cleared,
    // so a second call finds nothing.
    private string EnsureOperationTextDropper()
    {
        if (_operationTextDropperLabel is { } existing)
        {
            return existing;
        }

        const string label = "__operation_text_drop";
        _operationTextDropperLabel = label;
        SynthesizedBodyState saved = BeginSynthesizedBody();
        int taskSlot = NewLocal();
        _ = NewLocal();
        int taskTemp = NewTemp();
        Emit(new IrInst.LoadLocal(taskTemp, taskSlot));
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        for (int word = 0; word < TaskStructLayout.OwnedTextWordCount; word++)
        {
            int offset = TaskStructLayout.OwnedTextWords + (word * 8);
            int textTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(textTemp, taskTemp, offset));
            string clearedLabel = NewLabel("operation_text_cleared");
            Emit(new IrInst.JumpIfFalse(textTemp, clearedLabel));
            Emit(new IrInst.StoreMemOffset(taskTemp, offset, zeroTemp));
            Emit(new IrInst.RcDrop(textTemp, "String", RuntimeManaged: true));
            Emit(new IrInst.Label(clearedLabel));
        }

        Emit(new IrInst.Return(zeroTemp));
        AddFunction(
            new IrFunction(
                Label: label,
                Instructions: new List<IrInst>(_inst),
                LocalCount: _nextLocalSlot,
                TempCount: _nextTempSlot,
                HasEnvAndArgParams: true),
            new IrFunctionOrigin(
                label,
                IrFunctionOriginKind.CoroutineFrameDropper,
                null,
                label,
                new CompilerFunctionOwner(CompilerFunctionOwnerKind.Program, "operation text"),
                "operation-text-drop",
                null));
        RestoreEnclosingBodyState(saved);
        return label;
    }
}
