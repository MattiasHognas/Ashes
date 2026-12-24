namespace Ashes.Semantics;

// A closure label whose every closure is only ever the callee of a call (a curry intermediate such as
// foldLeft's inner `go` stage after its first argument, made and called at once) is no value
// reference-counted data can hold, so the closure data gate leaves it out of its facts, as it does
// for the closures of functions that never run. The proof is over the whole lowered program: each
// closure of the label is followed through borrows, retains, local slots, the returns of functions
// whose own call results are followed in turn, and the captures of closures that are themselves
// only called and whose environment only their own body reads; any use other than being called,
// read for its packed word or environment, retained or released keeps the label in the facts
// (GRC_NO_CALLEEONLYCLOSURELABEL).
public sealed partial class Lowering
{
    private const int MaxCalleeOnlyClosureRounds = 64;

    private static bool CalleeOnlyClosureLabelsEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CALLEEONLYCLOSURELABEL") is null;

    private static bool CalleeOnlyHeaderWriteEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_CALLEEONLYHEADERWRITE") is null;

    private sealed class CalleeOnlyIndex(List<IrFunction> functions)
    {
        public List<IrFunction> Functions { get; } = functions;
        public List<Dictionary<int, List<int>>> UsesByTemp { get; } = [];
        public List<Dictionary<int, List<int>>> ReadsBySlot { get; } = [];
        public List<Dictionary<int, List<int>>> EnvironmentReads { get; } = [];
        public List<HashSet<int>> FreshEnvironments { get; } = [];
        public Dictionary<string, int> FunctionByLabel { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, List<(int Function, int Temp)>> Made { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, List<(int Function, int Temp)>> KnownCalls { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Addressed { get; } = new(StringComparer.Ordinal);

        // The labels a closure is made of over an environment read out of another closure (a function's
        // copy at one type): their bodies read the other closure's words.
        public HashSet<string> OverLoadedEnvironment { get; } = new(StringComparer.Ordinal);

        // Whether a capture is followed into the environment of a closure that is a value itself.
        public bool FollowsValueHolders { get; init; }
    }

    // A label's trace: the call results of its closures, whether some use read their environment
    // pointer (which keeps the label from holding a followed capture), and whether a closure that is
    // a value itself holds one. Such a label is copied with that closure: its calls are all known,
    // but it stays in the facts.
    private sealed record CalleeOnlyTrace(HashSet<(int Function, int Temp)> CallResults, bool ReadsEnvironment, bool HeldByValue);

    private sealed class CalleeOnlyState(CalleeOnlyIndex index, HashSet<string> candidates, Dictionary<string, CalleeOnlyTrace> traces)
    {
        public CalleeOnlyIndex Index { get; } = index;
        public HashSet<string> Candidates { get; } = candidates;
        public Dictionary<string, CalleeOnlyTrace> Traces { get; } = traces;
        public HashSet<(int Function, int Temp)> Results { get; } = [];
        public HashSet<(int Function, int Slot)> Slots { get; } = [];
        public Stack<(int Function, int Temp)> Pending { get; } = new();
        public bool ReadsEnvironment { get; set; }
        public bool HeldByValue { get; set; }
    }

    // The labels whose closures are callee-only, a greatest fixpoint: a label returned by a function,
    // or captured by a closure, is callee-only only while that function's or closure's label is, and
    // the call results grow as the labels returning into them are followed.
    private static HashSet<string> CollectCalleeOnlyClosureLabels(IrProgram program, bool followsValueHolders = false)
        => CollectCalleeOnlyClosureLabels([program.EntryFunction, .. program.Functions], followsValueHolders);

    // The program's entry comes first.
    private static HashSet<string> CollectCalleeOnlyClosureLabels(List<IrFunction> functions, bool followsValueHolders = false)
        => Ashes.Frontend.CompilePhaseTiming.Measure("lower.callee-only-labels", () => FindCalleeOnlyClosureLabels(functions, followsValueHolders));

    private static HashSet<string> FindCalleeOnlyClosureLabels(List<IrFunction> functions, bool followsValueHolders)
    {
        HashSet<string> none = new(StringComparer.Ordinal);
        if (!CalleeOnlyClosureLabelsEnabled)
        {
            return none;
        }

        CalleeOnlyIndex index = IndexCalleeOnlyUses(functions, followsValueHolders);
        HashSet<string> candidates = new(index.Made.Keys.Where(label => !index.Addressed.Contains(label)), StringComparer.Ordinal);
        Dictionary<string, CalleeOnlyTrace> traces = new(StringComparer.Ordinal);
        for (int round = 0; round < MaxCalleeOnlyClosureRounds; round++)
        {
            bool changed = false;
            foreach (string label in candidates.Order(StringComparer.Ordinal).ToList())
            {
                CalleeOnlyTrace? trace = TraceCalleeOnlyClosures(new CalleeOnlyState(index, candidates, traces), label);
                if (trace is null)
                {
                    candidates.Remove(label);
                    traces.Remove(label);
                    changed = true;
                }
                else if (!traces.TryGetValue(label, out CalleeOnlyTrace? previous)
                    || previous.CallResults.Count != trace.CallResults.Count
                    || previous.ReadsEnvironment != trace.ReadsEnvironment
                    || previous.HeldByValue != trace.HeldByValue)
                {
                    traces[label] = trace;
                    changed = true;
                }
            }

            if (!changed)
            {
                candidates.RemoveWhere(label => traces[label].HeldByValue);
                TraceCalleeOnlyLabels(candidates);
                return candidates;
            }
        }

        return none;
    }

    private static void TraceCalleeOnlyLabels(HashSet<string> labels)
    {
        if (Environment.GetEnvironmentVariable("ASHES_CLOSURE_DATA_TRACE") is not null && labels.Count > 0)
        {
            Console.Error.WriteLine($"closure-data callee-only: {string.Join(" ", labels.Order(StringComparer.Ordinal))}");
        }
    }

    private static CalleeOnlyIndex IndexCalleeOnlyUses(List<IrFunction> functions, bool followsValueHolders)
    {
        CalleeOnlyIndex index = new(functions) { FollowsValueHolders = followsValueHolders };
        HashSet<int> used = [];
        for (int f = 0; f < functions.Count; f++)
        {
            Dictionary<int, List<int>> uses = [];
            Dictionary<int, List<int>> reads = [];
            Dictionary<int, List<int>> environment = [];
            List<IrInst> instructions = functions[f].Instructions;
            index.FunctionByLabel.TryAdd(functions[f].Label, f);
            for (int i = 0; i < instructions.Count; i++)
            {
                IrInst instruction = instructions[i];
                used.Clear();
                IrOptimizer.CollectUsedTemps(instruction, used);
                foreach (int temp in used)
                {
                    AddIndexEntry(uses, temp, i);
                }

                foreach (int slot in StateMachineTransform.GetReadLocalSlots(instruction))
                {
                    AddIndexEntry(reads, slot, i);
                }

                if (instruction is IrInst.LoadEnv load)
                {
                    AddIndexEntry(environment, load.Index, load.Target);
                }

                IndexCalleeOnlyLabelReference(index, f, instruction);
            }

            index.UsesByTemp.Add(uses);
            index.ReadsBySlot.Add(reads);
            index.EnvironmentReads.Add(environment);
            index.FreshEnvironments.Add([.. instructions.Select(FreshEnvironmentOf).OfType<int>()]);
            IndexLoadedEnvironments(index, instructions, uses);
        }

        return index;
    }

    private static void IndexLoadedEnvironments(CalleeOnlyIndex index, List<IrInst> instructions, Dictionary<int, List<int>> uses)
    {
        foreach (int environment in instructions.OfType<IrInst.LoadMemOffset>().Where(load => load.OffsetBytes == 8).Select(load => load.Target))
        {
            foreach (int at in uses.GetValueOrDefault(environment) ?? [])
            {
                switch (instructions[at])
                {
                    case IrInst.MakeClosure make when make.EnvPtrTemp == environment:
                        index.OverLoadedEnvironment.Add(make.FuncLabel);
                        break;
                    case IrInst.MakeClosureStack stack when stack.EnvPtrTemp == environment:
                        index.OverLoadedEnvironment.Add(stack.FuncLabel);
                        break;
                }
            }
        }
    }

    private static void IndexCalleeOnlyLabelReference(CalleeOnlyIndex index, int function, IrInst instruction)
    {
        switch (instruction)
        {
            case IrInst.MakeClosure make:
                AddLabelEntry(index.Made, make.FuncLabel, (function, make.Target));
                break;
            case IrInst.MakeClosureStack stack:
                AddLabelEntry(index.Made, stack.FuncLabel, (function, stack.Target));
                break;
            case IrInst.CallKnown call:
                AddLabelEntry(index.KnownCalls, call.FuncLabel, (function, call.Target));
                break;
            case IrInst.LoadFuncAddr address:
                index.Addressed.Add(address.FuncLabel);
                break;
        }
    }

    private static void AddIndexEntry(Dictionary<int, List<int>> index, int key, int value)
    {
        if (!index.TryGetValue(key, out List<int>? entries))
        {
            entries = [];
            index[key] = entries;
        }

        entries.Add(value);
    }

    private static void AddLabelEntry(Dictionary<string, List<(int Function, int Temp)>> index, string label, (int Function, int Temp) entry)
    {
        if (!index.TryGetValue(label, out List<(int Function, int Temp)>? entries))
        {
            entries = [];
            index[label] = entries;
        }

        entries.Add(entry);
    }

    // The trace of the label's closures, or null when one of them has a use that is not a call of it.
    private static CalleeOnlyTrace? TraceCalleeOnlyClosures(CalleeOnlyState state, string label)
    {
        HashSet<(int Function, int Temp)> seen = [];
        foreach ((int Function, int Temp) made in state.Index.Made[label])
        {
            state.Pending.Push(made);
        }

        while (state.Pending.TryPop(out (int Function, int Temp) value))
        {
            if (!seen.Add(value))
            {
                continue;
            }

            IrFunction function = state.Index.Functions[value.Function];
            if (function.Coroutine is not null)
            {
                return null;
            }

            foreach (int at in state.Index.UsesByTemp[value.Function].GetValueOrDefault(value.Temp) ?? [])
            {
                if (!FollowCalleeOnlyUse(state, value, function.Instructions[at]))
                {
                    return null;
                }
            }
        }

        return new CalleeOnlyTrace(state.Results, state.ReadsEnvironment, state.HeldByValue);
    }

    private static bool FollowCalleeOnlyUse(CalleeOnlyState state, (int Function, int Temp) value, IrInst use)
    {
        int temp = value.Temp;
        switch (use)
        {
            case IrInst.CallClosure call when call.ClosureTemp == temp && call.ArgTemp != temp && call.RuntimeManagedArgumentFlagTemp != temp:
                state.Results.Add((value.Function, call.Target));
                return true;
            case IrInst.LoadMemOffset { OffsetBytes: 8 or 16 } load when load.BasePtr == temp:
                state.ReadsEnvironment |= load.OffsetBytes == 8;
                return true;
            case IrInst.RcDrop or IrInst.CleanupResource or IrInst.IsReferenceCounted or IrInst.RcIsUnique:
                return true;
            // A write of the closure's own header word (a forwarder inheriting the result-ownership
            // bits of the closure it forwards to) stores no closure anywhere
            // (GRC_NO_CALLEEONLYHEADERWRITE).
            case IrInst.StoreMemOffset { OffsetBytes: 16 } header when header.BasePtr == temp && header.Source != temp && CalleeOnlyHeaderWriteEnabled:
                return IsInheritedResultBitsWrite(state.Index.Functions[value.Function].Instructions, temp, header.Source);
            case IrInst.RcDup dup:
                state.Pending.Push((value.Function, dup.Target));
                return true;
            case IrInst.Borrow borrow:
                state.Pending.Push((value.Function, borrow.Target));
                return true;
            // The counted copy a closure that is a value takes of a function's own name: a closure of
            // the same label, whose uses are followed as the original's are. Its environment is
            // copied with it, so the label is held by value (GRC_NO_CALLEEHELDSTAGE).
            case IrInst.CopyOutClosure copy when state.Index.FollowsValueHolders && copy.SrcTemp == temp && copy.DestTemp != temp && CalleeHeldStageEnabled:
                state.HeldByValue = true;
                state.Pending.Push((value.Function, copy.DestTemp));
                return true;
            case IrInst.StoreLocal store:
                return FollowCalleeOnlySlot(state, (value.Function, store.Slot));
            case IrInst.StoreMemOffset store when store.Source == temp && store.BasePtr != temp:
                return FollowCalleeOnlyCapture(state, value.Function, store.BasePtr, store.OffsetBytes);
            case IrInst.Return:
                return FollowCalleeOnlyReturn(state, value.Function);
            default:
                return false;
        }
    }

    // A header write is accepted only as the forwarder writes it: the closure's own word OR-ed with
    // a word masked by a constant holding no bit but 63 and 60. Those two bits only tell a caller how
    // to take a call's result; the closure's own fate is read from bit 61 (counted or arena, at copy
    // and at drop), bit 58 (environment owned when copied), the size bits and the dropper word, so a
    // write that could reach them keeps the label in the facts (GRC_NO_CALLEEONLYHEADERWRITESHAPE
    // accepts every header write).
    private static bool IsInheritedResultBitsWrite(List<IrInst> instructions, int closure, int source)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_CALLEEONLYHEADERWRITESHAPE") is not null)
        {
            return true;
        }

        return SoleDefinitionOf(instructions, source) is IrInst.OrInt or
            && (IsOwnHeaderRead(instructions, closure, or.Left) && IsResultBitsMask(instructions, or.Right)
                || IsOwnHeaderRead(instructions, closure, or.Right) && IsResultBitsMask(instructions, or.Left));
    }

    private static bool IsOwnHeaderRead(List<IrInst> instructions, int closure, int temp)
        => SoleDefinitionOf(instructions, temp) is IrInst.LoadMemOffset { OffsetBytes: 16 } load && load.BasePtr == closure;

    private static bool IsResultBitsMask(List<IrInst> instructions, int temp)
        => SoleDefinitionOf(instructions, temp) is IrInst.AndInt and
            && (IsResultBitsConstant(instructions, and.Left) || IsResultBitsConstant(instructions, and.Right));

    private static bool IsResultBitsConstant(List<IrInst> instructions, int temp)
        => SoleDefinitionOf(instructions, temp) is IrInst.LoadConstInt constant
            && (constant.Value & ~ForwardedResultOwnershipBits) == 0;

    private static IrInst? SoleDefinitionOf(List<IrInst> instructions, int temp)
    {
        IrInst? definition = null;
        foreach (IrInst instruction in instructions)
        {
            if (StateMachineTransform.GetDefinedTemps(instruction).Contains(temp))
            {
                if (definition is not null)
                {
                    return null;
                }

                definition = instruction;
            }
        }

        return definition;
    }

    private static bool FollowCalleeOnlySlot(CalleeOnlyState state, (int Function, int Slot) slot)
    {
        if (!state.Slots.Add(slot))
        {
            return true;
        }

        List<IrInst> instructions = state.Index.Functions[slot.Function].Instructions;
        foreach (int at in state.Index.ReadsBySlot[slot.Function].GetValueOrDefault(slot.Slot) ?? [])
        {
            if (instructions[at] is not IrInst.LoadLocal load)
            {
                return false;
            }

            state.Pending.Push((slot.Function, load.Target));
        }

        return true;
    }

    // A closure returned by a function is each of that function's call results: known only when the
    // function is no entry point and its own closures are callee-only, so every call of it is one the
    // trace has seen (a known call by label or a call of one of its closures).
    private static bool FollowCalleeOnlyReturn(CalleeOnlyState state, int function)
    {
        string returning = state.Index.Functions[function].Label;
        if (function == 0 || !state.Candidates.Contains(returning))
        {
            return false;
        }

        foreach ((int Function, int Temp) result in state.Traces.GetValueOrDefault(returning)?.CallResults ?? [])
        {
            state.Pending.Push(result);
        }

        foreach ((int Function, int Temp) result in state.Index.KnownCalls.GetValueOrDefault(returning) ?? [])
        {
            state.Pending.Push(result);
        }

        return true;
    }

    // A closure stored into a fresh environment is each read of that word by the bodies of the
    // closures made over it: known only when the environment is an allocation used for nothing but
    // its stores and those closures, each holder's closures are callee-only (never copied, so no
    // normalizer reads the environment), and no holder's body or call site reads the environment
    // pointer itself.
    private static bool FollowCalleeOnlyCapture(CalleeOnlyState state, int function, int environment, int offset)
    {
        if (offset % 8 != 0 || !state.Index.FreshEnvironments[function].Contains(environment))
        {
            return false;
        }

        List<IrInst> instructions = state.Index.Functions[function].Instructions;
        List<int> holders = [];
        foreach (int at in state.Index.UsesByTemp[function].GetValueOrDefault(environment) ?? [])
        {
            string? holder = instructions[at] switch
            {
                IrInst.StoreMemOffset store when store.BasePtr == environment && store.Source != environment => "",
                IrInst.MakeClosure make when make.EnvPtrTemp == environment => make.FuncLabel,
                IrInst.MakeClosureStack stack when stack.EnvPtrTemp == environment => stack.FuncLabel,
                _ => null,
            };
            if (holder is null || holder.Length > 0 && !IsCalleeOnlyCaptureHolder(state, holder, holders))
            {
                return false;
            }
        }

        foreach (int body in holders)
        {
            foreach (int target in state.Index.EnvironmentReads[body].GetValueOrDefault(offset / 8) ?? [])
            {
                state.Pending.Push((body, target));
            }
        }

        return true;
    }

    // A stack-allocated environment (a top-level function's closure made over the program's lets
    // and called in place) is as fresh as a heap one: its word is read only by the bodies of the
    // closures made over it, and it dies with the frame (GRC_NO_CALLEEONLYSTACKENVIRONMENT).
    private static int? FreshEnvironmentOf(IrInst instruction)
        => instruction switch
        {
            IrInst.Alloc alloc => alloc.Target,
            IrInst.AllocStack stack when Environment.GetEnvironmentVariable("GRC_NO_CALLEEONLYSTACKENVIRONMENT") is null => stack.Target,
            _ => null,
        };

    //
    // A holder that is a value itself is followed only when asked for (CollectResourceStageLabels). It
    // is copied and dropped with its environment, and those only retain, copy and release the words in
    // it: the copy's word is read by the same body. Any closure made over an environment read out of a
    // closure may be made over that holder's, so its body is followed too. A body that makes a closure
    // over its own environment (its own name, or a member of its recursive group) shares its words
    // with that closure's body, which is followed as one more holder.
    private static bool IsCalleeOnlyCaptureHolder(CalleeOnlyState state, string holder, List<int> holders)
    {
        bool value = !state.Candidates.Contains(holder)
            || state.Traces.GetValueOrDefault(holder) is { HeldByValue: true };
        if (value && (!state.Index.FollowsValueHolders || state.Index.Addressed.Contains(holder))
            || !value && state.Traces.GetValueOrDefault(holder) is { ReadsEnvironment: true }
            || !state.Index.FunctionByLabel.TryGetValue(holder, out int body))
        {
            return false;
        }

        if (holders.Contains(body))
        {
            return true;
        }

        holders.Add(body);
        if (value)
        {
            state.HeldByValue = true;
            if (!state.Index.OverLoadedEnvironment.All(copy => IsCalleeOnlyCaptureHolder(state, copy, holders)))
            {
                return false;
            }
        }

        return AreOwnEnvironmentReadersHolders(state, body, holders);
    }

    private static bool AreOwnEnvironmentReadersHolders(CalleeOnlyState state, int body, List<int> holders)
    {
        List<IrInst> instructions = state.Index.Functions[body].Instructions;
        foreach (int read in state.Index.ReadsBySlot[body].GetValueOrDefault(0) ?? [])
        {
            if (!state.Index.FollowsValueHolders || instructions[read] is not IrInst.LoadLocal { Target: int environment })
            {
                return false;
            }

            foreach (int at in state.Index.UsesByTemp[body].GetValueOrDefault(environment) ?? [])
            {
                string? holder = instructions[at] switch
                {
                    IrInst.MakeClosure make when make.EnvPtrTemp == environment => make.FuncLabel,
                    IrInst.MakeClosureStack stack when stack.EnvPtrTemp == environment => stack.FuncLabel,
                    _ => null,
                };
                if (holder is null || !IsCalleeOnlyCaptureHolder(state, holder, holders))
                {
                    return false;
                }
            }
        }

        return true;
    }
}
