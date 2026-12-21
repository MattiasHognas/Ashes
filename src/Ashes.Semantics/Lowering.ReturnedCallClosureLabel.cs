namespace Ashes.Semantics;

// A function whose body ends in a call of a known function that returns a closure built by its own
// body (`let keep xs = (let mk k = given (x) -> ... in mk(1))`) returns that closure, a new one per
// call; the chain of returned closure labels records only a closure the body builds itself, so a
// caller applying the result (`keep(xs)(20)`) saw no known stage and never released it. The label
// the inner call returns is kept on its own, read only by the curried-call stage release, so the
// other readers of the returned-closure chain keep their facts (GRC_NO_RETURNEDCALLCLOSURELABEL).
public sealed partial class Lowering
{
    private readonly Dictionary<string, string> _callReturnedClosureLabels = new(StringComparer.Ordinal);

    private static bool ReturnedCallClosureLabelEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_RETURNEDCALLCLOSURELABEL") is null;

    private void RecordReturnedCallClosureLabel(string label, int bodyTemp)
    {
        if (!ReturnedCallClosureLabelEnabled || _functionReturnedClosureLabels.ContainsKey(label))
        {
            return;
        }

        int resultTemp = ReturnedCallSourceTemp(ReturnedSingleStoreTemp(bodyTemp));
        string? callee = DefinitionOf(resultTemp) switch
        {
            IrInst.CallKnown call => call.FuncLabel,
            IrInst.CallClosure call => KnownClosureLabelOf(call.ClosureTemp),
            _ => null,
        };
        if (callee is not null && TryGetReturnedOrCopiedClosureLabel(callee, out string returned))
        {
            _callReturnedClosureLabels[label] = returned;
        }
    }

    // The temp a value was copied from, through borrows and reloads of slots stored exactly once.
    private int ReturnedSingleStoreTemp(int temp)
    {
        for (int depth = 0; depth < 8; depth++)
        {
            switch (DefinitionOf(temp))
            {
                case IrInst.Borrow borrow:
                    temp = borrow.SourceTemp;
                    break;
                case IrInst.LoadLocal reload when _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == reload.Slot).ToList() is [var single]:
                    temp = single.Source;
                    break;
                default:
                    return temp;
            }
        }

        return temp;
    }

    // The code label of the closure a temp holds, through borrows and single-store slots.
    private string? KnownClosureLabelOf(int closureTemp)
        => DefinitionOf(ReturnedSingleStoreTemp(closureTemp)) switch
        {
            IrInst.MakeClosure closure => closure.FuncLabel,
            IrInst.MakeClosureStack closure => closure.FuncLabel,
            _ => null,
        };

    // The closure label applying a stage of this label returns, for the stage release alone.
    private bool TryGetStageReturnedClosureLabel(string label, out string returned)
    {
        if (_functionReturnedClosureLabels.TryGetValue(label, out string? found)
            || (ReturnedCallClosureLabelEnabled && _callReturnedClosureLabels.TryGetValue(label, out found))
            || (ReturnedClosureCopyLabelEnabled && _copiedReturnedClosureLabels.TryGetValue(label, out found)))
        {
            returned = found;
            return true;
        }

        returned = "";
        return false;
    }
}
