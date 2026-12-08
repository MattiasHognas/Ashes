namespace Ashes.Semantics;

public static partial class IrOptimizer
{
    /// <summary>
    /// The labels of the functions that may run on a structured-parallelism worker thread: the
    /// closures handed to a fork or a queued reduce and everything they name. A closure handed over
    /// through a temp this pass cannot trace to its construction, or a worker function calling a
    /// closure it was handed, widens the set to every function any instruction builds a closure of
    /// or takes the address of. Over-approximating only costs the per-thread owner test in more
    /// functions; a function left out would count another thread's cells.
    /// </summary>
    public static IReadOnlySet<string> ParallelWorkerFunctionLabels(IrProgram program)
    {
        var functionsByLabel = new Dictionary<string, IrFunction>(StringComparer.Ordinal);
        foreach (IrFunction function in program.Functions.Append(program.EntryFunction))
        {
            functionsByLabel[function.Label] = function;
        }

        var reachable = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<IrFunction>();
        bool unknownCallee = false;
        foreach (IrFunction function in functionsByLabel.Values)
        {
            bool forks = false;
            foreach (string? seed in WorkerClosureLabels(function))
            {
                forks = true;
                if (seed is null)
                {
                    unknownCallee = true;
                }
                else
                {
                    MarkFunctionReachable(seed, functionsByLabel, reachable, pending);
                }
            }

            // The forking function copies the worker's result after the join, through what it names.
            if (forks)
            {
                MarkFunctionReachable(function.Label, functionsByLabel, reachable, pending);
            }
        }

        bool widened = false;
        while (pending.Count > 0)
        {
            IrFunction current = pending.Pop();
            unknownCallee |= CallsUntracedClosure(current);
            foreach (string label in ReferencedFunctionLabels(current))
            {
                MarkFunctionReachable(label, functionsByLabel, reachable, pending);
            }

            if (unknownCallee && !widened)
            {
                widened = true;
                foreach (string label in ClosureTargetLabels(program))
                {
                    MarkFunctionReachable(label, functionsByLabel, reachable, pending);
                }
            }
        }

        return reachable;
    }

    // The label each closure handed to a worker was built from in the same function, or null for a
    // closure whose construction is not the instruction defining its temp.
    private static IEnumerable<string?> WorkerClosureLabels(IrFunction function)
    {
        List<int>? closureTemps = null;
        foreach (IrInst instruction in function.Instructions)
        {
            switch (instruction)
            {
                case IrInst.ParallelFork fork:
                    (closureTemps ??= []).Add(fork.RightClosureTemp);
                    break;
                case IrInst.ParallelQueueStart queue:
                    (closureTemps ??= []).Add(queue.FClosureTemp);
                    closureTemps.Add(queue.CombineClosureTemp);
                    break;
                default:
                    break;
            }
        }

        if (closureTemps is null)
        {
            yield break;
        }

        foreach (int temp in closureTemps)
        {
            yield return ClosureConstructionLabel(function, temp);
        }
    }

    private static string? ClosureConstructionLabel(IrFunction function, int temp)
    {
        string? label = null;
        int definitions = 0;
        foreach (IrInst instruction in function.Instructions)
        {
            switch (instruction)
            {
                case IrInst.MakeClosure closure when closure.Target == temp:
                    label = closure.FuncLabel;
                    definitions++;
                    break;
                case IrInst.MakeClosureStack closure when closure.Target == temp:
                    label = closure.FuncLabel;
                    definitions++;
                    break;
                default:
                    if (IrCompileTimeEval.TryGetTarget(instruction, out int target) && target == temp)
                    {
                        definitions++;
                    }

                    break;
            }
        }

        return definitions == 1 ? label : null;
    }

    private static IEnumerable<string> ClosureTargetLabels(IrProgram program)
    {
        foreach (IrFunction function in program.Functions.Append(program.EntryFunction))
        {
            foreach (IrInst instruction in function.Instructions)
            {
                switch (instruction)
                {
                    case IrInst.MakeClosure closure:
                        yield return closure.FuncLabel;
                        break;
                    case IrInst.MakeClosureStack closure:
                        yield return closure.FuncLabel;
                        break;
                    case IrInst.LoadFuncAddr address:
                        yield return address.FuncLabel;
                        break;
                    default:
                        break;
                }
            }
        }
    }

    // True when the function calls a closure it did not build itself: the callee may be any
    // function some closure is built from.
    private static bool CallsUntracedClosure(IrFunction function)
    {
        var definitions = new Dictionary<int, int>();
        var built = new HashSet<int>();
        var calledTemps = new List<int>();
        foreach (IrInst instruction in function.Instructions)
        {
            if (instruction is IrInst.CallClosure call)
            {
                calledTemps.Add(call.ClosureTemp);
            }

            if (instruction is IrInst.MakeClosure or IrInst.MakeClosureStack)
            {
                built.Add(instruction is IrInst.MakeClosure closure ? closure.Target : ((IrInst.MakeClosureStack)instruction).Target);
            }

            if (IrCompileTimeEval.TryGetTarget(instruction, out int target))
            {
                definitions[target] = definitions.GetValueOrDefault(target) + 1;
            }
        }

        return calledTemps.Any(temp => !built.Contains(temp) || definitions.GetValueOrDefault(temp) != 1);
    }
}
