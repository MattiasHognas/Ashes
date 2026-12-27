namespace Ashes.Semantics;

public static partial class IrOptimizer
{
    /// <summary>
    /// The labels of the functions that cannot run because the only thing naming them is the closure
    /// of a top-level binding nothing reads, whatever that closure captures. The image keeps such a
    /// function when its closure captures a binding still live (eliding the pair would drop a
    /// release), so it stays reachable there; nothing ever calls it all the same.
    /// </summary>
    internal static HashSet<string> FunctionsOnlyUnreadBindingsName(IrProgram program)
    {
        List<IrInst> instructions = program.EntryFunction.Instructions;
        var analysis = BindingAnalysis.Build(instructions);
        var unread = new HashSet<int>(analysis.ClosureConstructions);
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (int index in unread.ToList())
            {
                if (!IsDeadBindingStore(DescribeClosure(instructions[index]).Target, instructions, analysis, unread, MaxAliasDepth))
                {
                    unread.Remove(index);
                    changed = true;
                }
            }
        }

        var cannotRun = new HashSet<string>(StringComparer.Ordinal);
        if (unread.Count == 0)
        {
            return cannotRun;
        }

        IrFunction entry = program.EntryFunction with { Instructions = [.. instructions.Where((_, index) => !unread.Contains(index))] };
        var functionsByLabel = new Dictionary<string, IrFunction>(StringComparer.Ordinal);
        foreach (IrFunction function in program.Functions)
        {
            functionsByLabel[function.Label] = function;
        }

        var reachable = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<IrFunction>();
        pending.Push(entry);
        while (pending.Count > 0)
        {
            foreach (string label in ReferencedFunctionLabels(pending.Pop()))
            {
                MarkFunctionReachable(label, functionsByLabel, reachable, pending);
            }
        }

        foreach (IrFunction function in program.Functions)
        {
            if (!reachable.Contains(function.Label))
            {
                cannotRun.Add(function.Label);
            }
        }

        return cannotRun;
    }
}
