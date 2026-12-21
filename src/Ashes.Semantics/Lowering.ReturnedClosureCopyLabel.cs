namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A function whose body binds the closure it returns (`let own = ... in given (x) -> ...`) and
    // then hands it over when asked (HandOverFreshClosureResult) stores into its result slot both
    // the closure and the copy that runs the same code, so the single-store test found no returned
    // closure: a caller's curried call could not release the stage, and a let owner the closure
    // retained stayed unreleased behind a call of the function returning it. The slot's stores are
    // followed through reloads and closure copies to the one closure they all are; the label is kept
    // in a map of its own, read only by the stage release, the retained-owner test
    // (ResultIsRetainingClosureOfLocalCall) and the call-returned label of a caller returning the
    // call (GRC_NO_RETURNEDCLOSURECOPYLABEL).
    private readonly Dictionary<string, string> _copiedReturnedClosureLabels = new(StringComparer.Ordinal);

    private static bool ReturnedClosureCopyLabelEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_RETURNEDCLOSURECOPYLABEL") is null;

    private void RecordCopiedReturnedClosureLabel(string label, int bodyTemp)
    {
        int budget = 16;
        if (ReturnedClosureCopyLabelEnabled
            && SingleReturnedClosureSource(bodyTemp, ref budget) is >= 0 and int closureTemp
            && DefinitionOf(closureTemp) is IrInst.MakeClosure closure)
        {
            _copiedReturnedClosureLabels[label] = closure.FuncLabel;
        }
    }

    private bool TryGetReturnedOrCopiedClosureLabel(string label, out string returned)
    {
        if (_functionReturnedClosureLabels.TryGetValue(label, out string? found)
            || (ReturnedClosureCopyLabelEnabled && _copiedReturnedClosureLabels.TryGetValue(label, out found)))
        {
            returned = found;
            return true;
        }

        returned = "";
        return false;
    }

    // The closure or call result every value flowing into the temp is, directly, borrowed or as a
    // closure copy; -1 when they are not all one value.
    private int SingleReturnedClosureSource(int temp, ref int budget)
    {
        if (--budget < 0)
        {
            return -1;
        }

        switch (DefinitionOf(temp))
        {
            case IrInst.MakeClosure or IrInst.CallKnown or IrInst.CallClosure:
                return temp;
            case IrInst.Borrow borrow:
                return SingleReturnedClosureSource(borrow.SourceTemp, ref budget);
            case IrInst.CopyOutClosure copy:
                return SingleReturnedClosureSource(copy.SrcTemp, ref budget);
            case IrInst.LoadLocal load:
                int found = -1;
                foreach (IrInst instruction in _inst)
                {
                    if (instruction is not IrInst.StoreLocal store || store.Slot != load.Slot)
                    {
                        continue;
                    }

                    int source = SingleReturnedClosureSource(store.Source, ref budget);
                    if (source < 0 || (found >= 0 && found != source))
                    {
                        return -1;
                    }

                    found = source;
                }

                return found;
            default:
                return -1;
        }
    }
}

public sealed partial class Lowering
{
    // A curried call through an applied-closure let (`pair(xs)(2)(30)`, its first stage bound by
    // the call) follows the callee's returned labels to the stage it applies; a function whose
    // result is a call of its local function (`... in mk(1)`) records its returned label only in
    // the call-returned map, which the walk did not read, so the later stages were never released
    // (GRC_NO_APPLIEDCALLRETURNEDSTAGE).
    private bool TryGetAppliedOriginReturnedLabel(string label, out string returned)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_APPLIEDCALLRETURNEDSTAGE") is null)
        {
            return TryGetStageReturnedClosureLabel(label, out returned);
        }

        bool found = _functionReturnedClosureLabels.TryGetValue(label, out string? known);
        returned = known ?? "";
        return found;
    }
}

public sealed partial class Lowering
{
    // A function result that is a call's closure handed over or copied on its way out (the call
    // result kept by KeepHandedOverClosureResult, then returned as it is or copied by
    // EmitStageClosureResultCopy) is still that call's closure: the stores into its result slots
    // are followed back to the call (GRC_NO_RETURNEDCLOSURECOPYLABEL).
    private int ReturnedCallSourceTemp(int temp)
    {
        if (!ReturnedClosureCopyLabelEnabled || DefinitionOf(temp) is IrInst.CallKnown or IrInst.CallClosure)
        {
            return temp;
        }

        int budget = 16;
        return SingleReturnedClosureSource(temp, ref budget) is >= 0 and int source
            && DefinitionOf(source) is IrInst.CallKnown or IrInst.CallClosure
                ? source
                : temp;
    }
}

public sealed partial class Lowering
{
    // A stage the call stored into a general-RC owned slot (a known function's closure result, kept
    // as a call result) is released by that slot at the end of its scope; the stage release would
    // drop it a second time, and its releaser clears the dropper first, so the slot's release then
    // left the captures unreleased (GRC_NO_OWNEDSLOTSTAGESKIP).
    private bool StageHeldByOwnedSlot(int stageTemp)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_OWNEDSLOTSTAGESKIP") is not null)
        {
            return false;
        }

        foreach (IrInst instruction in _inst)
        {
            if (instruction is IrInst.StoreLocal store
                && store.Source == stageTemp
                && _generalRcOwnedSlots.Exists(owned => owned.Slot == store.Slot && !owned.Predecessor))
            {
                return true;
            }
        }

        return false;
    }
}
