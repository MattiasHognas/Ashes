namespace Ashes.Semantics;

// `match op(i) with | Some(x) -> pong(i + 1)(Ashes.Byte.fromText(Ashes.Byte.subView(x)(0)(2)))`: the
// next round's text is a view into `x`, a counted value this round releases at the back edge. A
// parameter on the reference-counted heap copies its new value before that release; one kept in the
// arena took the view as it was and read released bytes from then on. The view is copied into a
// counted text of its own where the argument is evaluated, which the back edge then treats as any
// counted value handed on (GRC_NO_SUCCESSORVIEWOFROUNDOWNER). A view of the loop's own parameter is
// left as it is: a loop stepping a view along a text copies nothing.
public sealed partial class Lowering
{
    private static bool SuccessorViewOfRoundOwnerEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_SUCCESSORVIEWOFROUNDOWNER") is null;

    private int CopySuccessorViewOfRoundOwner(TcoContext tco, int argumentTemp, TypeRef argumentType)
    {
        if (!SuccessorViewOfRoundOwnerEnabled
            || !GeneralRcEnabled
            || KeepsViewedBackingsOfTaskBody
            || Prune(argumentType) is not (TypeRef.TStr or TypeRef.TBytes)
            || IsRuntimeManagedResultTemp(argumentTemp)
            || !_inst.Exists(static instruction => IsArenaViewInstruction(instruction)))
        {
            return argumentTemp;
        }

        HashSet<int> ownerSlots = [.. _ownershipScopes
            .SelectMany(static scope => scope.Values)
            .Where(owner => owner is { RuntimeManaged: true, IsDropped: false } && owner.FrameDepth == _lambdaDepth)
            .Select(static owner => owner.Slot)];
        if (ownerSlots.Count == 0 || !ViewsBytesOfSlot(argumentTemp, ownerSlots, tco))
        {
            return argumentTemp;
        }

        int copyTemp = EmitRuntimeManagedTcoDeepCopy(argumentTemp, argumentType);
        MarkRuntimeManagedTemp(copyTemp, type: Prune(argumentType));
        return copyTemp;
    }

    private static bool IsArenaViewInstruction(IrInst instruction)
        => instruction is IrInst.BytesSubView
            or IrInst.TextUncons { RuntimeManaged: false }
            or IrInst.TextUnconsText { RuntimeManaged: false }
            or IrInst.RegexCaptures;

    // Whether the value of the temp is read, through a viewing instruction, out of one of the slots:
    // followed backwards through the locals it was kept in, the cells it was read out of and the
    // views taken of views. A parameter of the loop ends the walk.
    private bool ViewsBytesOfSlot(int temp, HashSet<int> ownerSlots, TcoContext tco)
    {
        var definitions = new Dictionary<int, IrInst>();
        var slotStores = new Dictionary<int, List<int>>();
        foreach (IrInst instruction in _inst)
        {
            if (instruction is IrInst.StoreLocal store)
            {
                if (!slotStores.TryGetValue(store.Slot, out List<int>? sources))
                {
                    slotStores[store.Slot] = sources = [];
                }

                sources.Add(store.Source);
            }
            else if (ViewStepSource(instruction) is not null)
            {
                foreach (int defined in StateMachineTransform.GetDefinedTemps(instruction))
                {
                    definitions[defined] = instruction;
                }
            }
        }

        var visited = new HashSet<(int Temp, bool Viewed)>();
        var pending = new Stack<(int Temp, bool Viewed)>();
        pending.Push((temp, false));
        while (pending.TryPop(out (int Temp, bool Viewed) current))
        {
            if (!visited.Add(current) || !definitions.TryGetValue(current.Temp, out IrInst? definition))
            {
                continue;
            }

            if (definition is not IrInst.LoadLocal load)
            {
                pending.Push((ViewStepSource(definition)!.Value, current.Viewed || IsArenaViewInstruction(definition)));
                continue;
            }

            if (current.Viewed && ownerSlots.Contains(load.Slot))
            {
                return true;
            }

            if (!tco.ParamSlots.Contains(load.Slot) && slotStores.TryGetValue(load.Slot, out List<int>? stored))
            {
                stored.ForEach(source => pending.Push((source, current.Viewed)));
            }
        }

        return false;
    }

    // The temp the instruction's value is read out of (a local's slot stands for itself), or null
    // for an instruction that makes a value of its own.
    private static int? ViewStepSource(IrInst instruction)
        => instruction switch
        {
            IrInst.LoadLocal load => load.Slot,
            IrInst.Borrow borrow => borrow.SourceTemp,
            IrInst.BytesSubView view => view.BytesTemp,
            IrInst.TextUncons { RuntimeManaged: false } uncons => uncons.TextTemp,
            IrInst.TextUnconsText { RuntimeManaged: false } uncons => uncons.TextTemp,
            IrInst.RegexCaptures captures => captures.Subject,
            IrInst.GetAdtField field => field.Ptr,
            IrInst.LoadMemOffset read => read.BasePtr,
            _ => null,
        };
}
