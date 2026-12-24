namespace Ashes.Semantics;

// A call bound before the branch that chooses between its result and another value:
//
//     let r = f(x) in if u % 2 == 0 then r else x
//
// The result reaches the returned value through the join alone, but the call runs on both paths.
// Handed this function's caller's request, the callee wrote into that caller's mask that it handed
// its cell over, and on the other path the caller took `x`, which it does not own, for that cell and
// released it. A call answers this function's caller only when every path that leaves it returns its
// result (GRC_NO_JOINEDCALLRETURNEDONEVERYPATH).
public sealed partial class Lowering
{
    private static bool JoinedCallReturnedOnEveryPathEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_JOINEDCALLRETURNEDONEVERYPATH") is null;

    // A position on a path out of the call, with the temps and locals holding the call's result there.
    private sealed record ReturnedValuePath(int Index, SortedSet<int> Temps, SortedSet<int> Slots)
    {
        public string Key => $"{Index}:{string.Join(',', Temps)};{string.Join(',', Slots)}";
    }

    // Follows the call's result through borrows and locals along every path to a return, or to the end
    // of the instructions emitted so far, where the function is about to return the result temp. A
    // path that comes back to the call has dropped the result.
    private bool IsReturnedOnEveryPath(IrInst.CallClosure call, int resultTemp)
    {
        int callIndex = _inst.FindLastIndex(instruction => ReferenceEquals(instruction, call));
        if (callIndex < 0)
        {
            return false;
        }

        Dictionary<string, int> labels = LabelIndices();
        HashSet<string> visited = new(StringComparer.Ordinal);
        Stack<ReturnedValuePath> pending = new([new ReturnedValuePath(callIndex + 1, [call.Target], [])]);
        while (pending.Count > 0)
        {
            ReturnedValuePath path = pending.Pop();
            if (!visited.Add(path.Key))
            {
                continue;
            }

            path = path with { Index = FollowReturnedValue(path, callIndex) };
            if (ReturnsHeldValue(path, callIndex, resultTemp) is { } returned)
            {
                if (!returned)
                {
                    return false;
                }

                continue;
            }

            foreach (string target in BranchTargets(_inst[path.Index]))
            {
                if (!labels.TryGetValue(target, out int targetIndex))
                {
                    return false;
                }

                pending.Push(new ReturnedValuePath(targetIndex, [.. path.Temps], [.. path.Slots]));
            }

            if (_inst[path.Index] is IrInst.JumpIfFalse)
            {
                pending.Push(path with { Index = path.Index + 1 });
            }
        }

        return true;
    }

    private Dictionary<string, int> LabelIndices()
    {
        Dictionary<string, int> labels = new(StringComparer.Ordinal);
        for (int i = 0; i < _inst.Count; i++)
        {
            if (_inst[i] is IrInst.Label label)
            {
                labels[label.Name] = i;
            }
        }

        return labels;
    }

    // Whether a path that ends here returns the value; null where it goes on over a branch. A path
    // that ends the program returns nothing to anyone.
    private bool? ReturnsHeldValue(ReturnedValuePath path, int callIndex, int resultTemp)
    {
        if (path.Index >= _inst.Count)
        {
            return path.Temps.Contains(resultTemp);
        }

        if (path.Index == callIndex)
        {
            return false;
        }

        return _inst[path.Index] switch
        {
            IrInst.Return returned => path.Temps.Contains(returned.Source),
            IrInst.PanicStr or IrInst.ExitProcess => true,
            _ => null,
        };
    }

    // Moves over straight-line instructions, keeping the temps and locals that hold the value, up to
    // the next branch, return or end of the program, or back to the call itself.
    private int FollowReturnedValue(ReturnedValuePath path, int callIndex)
    {
        int index = path.Index;
        for (; index < _inst.Count && index != callIndex; index++)
        {
            switch (_inst[index])
            {
                case IrInst.Jump or IrInst.JumpIfFalse or IrInst.SwitchTag or IrInst.Return or IrInst.PanicStr or IrInst.ExitProcess:
                    return index;
                case IrInst.StoreLocal store:
                    _ = path.Temps.Contains(store.Source) ? path.Slots.Add(store.Slot) : path.Slots.Remove(store.Slot);
                    break;
                case IrInst.LoadLocal load:
                    _ = path.Slots.Contains(load.Slot) ? path.Temps.Add(load.Target) : path.Temps.Remove(load.Target);
                    break;
                case IrInst.Borrow borrow when path.Temps.Contains(borrow.SourceTemp):
                    path.Temps.Add(borrow.Target);
                    break;
            }
        }

        return index;
    }

    private static IEnumerable<string> BranchTargets(IrInst instruction)
        => instruction switch
        {
            IrInst.Jump jump => [jump.Target],
            IrInst.JumpIfFalse jump => [jump.Target],
            IrInst.SwitchTag switchTag => [.. switchTag.Cases.Select(entry => entry.Label), switchTag.DefaultLabel],
            _ => [],
        };
}
