using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A loop that ran no iteration still holds its closure parameters as the caller's (`go(0)(second)(first)`
    // returning `second`): the exit hand-over finds no reference of the loop's own to pass on, yet
    // the caller releases a counted closure result as its own. The exit retains the returned
    // parameter once, so the caller's release of the result and the release of the argument's owner
    // each have a reference (GRC_NO_BORROWEDCLOSUREEXITRETAIN).
    private void EmitBorrowedClosureParameterExitRetain(
        TcoContext tco,
        int slot,
        int sourceTemp,
        int activeSlot,
        int matchesResultTemp,
        int transferSelectedSlot)
    {
        if (!tco.IsRuntimeManagedClosureSlot(slot)
            || Environment.GetEnvironmentVariable("GRC_NO_BORROWEDCLOSUREEXITRETAIN") is not null)
        {
            return;
        }

        string skipLabel = NewLabel("rc_borrowed_closure_exit_not_retained");
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int activeTemp = NewTemp();
        Emit(new IrInst.LoadLocal(activeTemp, activeSlot));
        int borrowedTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(borrowedTemp, activeTemp, zeroTemp));
        int selectedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(selectedTemp, transferSelectedSlot));
        int availableTemp = NewTemp();
        Emit(new IrInst.CmpIntEq(availableTemp, selectedTemp, zeroTemp));
        int borrowedMatchTemp = NewTemp();
        Emit(new IrInst.AndInt(borrowedMatchTemp, borrowedTemp, matchesResultTemp));
        int retainTemp = NewTemp();
        Emit(new IrInst.AndInt(retainTemp, borrowedMatchTemp, availableTemp));
        Emit(new IrInst.JumpIfFalse(retainTemp, skipLabel));
        string entryLabel = NewLabel("rc_borrowed_closure_exit_entry_value");
        Dictionary<string, Func<int>> entries = new(StringComparer.Ordinal);
        AddLoopEntryClosureSources(tco, entries, includeCounted: true);
        foreach (Func<int> load in entries.Values)
        {
            int entryTemp = load();
            int changedTemp = NewTemp();
            Emit(new IrInst.CmpIntNe(changedTemp, entryTemp, sourceTemp));
            Emit(new IrInst.JumpIfFalse(changedTemp, entryLabel));
        }

        Emit(new IrInst.Jump(skipLabel));
        Emit(new IrInst.Label(entryLabel));
        int countedTemp = NewTemp();
        Emit(new IrInst.IsReferenceCounted(countedTemp, sourceTemp));
        Emit(new IrInst.JumpIfFalse(countedTemp, skipLabel));
        Emit(new IrInst.RcDup(NewTemp(), sourceTemp, RuntimeManaged: true));
        int oneTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(oneTemp, 1));
        Emit(new IrInst.StoreLocal(transferSelectedSlot, oneTemp));
        Emit(new IrInst.Label(skipLabel));
    }

    // The copy a function makes of a closure result takes a closure that already is counted as it is:
    // in a loop that may be a counted parameter (`match names with | [] -> f | _ :: rest -> let g =
    // given (k) -> .. rest .. in if i == 0 then g else now(rest)(g)(i - 1)`), whose release at the
    // exit then freed the closure returned (GRC_NO_CLOSURECOPYMAYBEPARAMETER).
    private bool ClosureCopyMayBeLoopParameter(TcoContext tco, int bodyTemp)
        => Environment.GetEnvironmentVariable("GRC_NO_CLOSURECOPYMAYBEPARAMETER") is null
            && DefinitionOf(bodyTemp) is { } definition
            && _stageClosureResultCopies.Contains(definition)
            && tco.RuntimeManagedSlotsInOrder.Any(tco.IsRuntimeManagedClosureSlot);

    private Expr.Lambda? _borrowedResultFunction;

    private TcoContext? _borrowedResultLoop;

    private int _borrowedResultEntryArgumentSlot = -1;

    // The same result where the function's counted closures sit in owned slots rather than in
    // counted parameters (`then same(a)` in a loop, `if .. then t else a` in a function owning `t`):
    // a counted result the caller takes over as its own that is, at run time, a closure the function
    // only borrows (a parameter, or a closure captured from an enclosing scope, returned as it is
    // or through a generic identity) and that no owned slot of the function holds is retained first.
    private void RetainBorrowedClosureStageResult(int resultTemp, bool answersCaller)
    {
        if (_borrowedResultFunction is not { } function
            || Environment.GetEnvironmentVariable("GRC_NO_BORROWEDCLOSUREEXITRETAIN") is not null)
        {
            return;
        }

        Dictionary<string, Func<int>> sources = new(StringComparer.Ordinal);
        List<Expr> exits = BorrowedResultExits(function);
        foreach (Expr exit in exits)
        {
            AddBorrowedClosureResultSource(function, StripGenericIdentityCalls(exit), sources);
        }

        if (sources.Count == 0)
        {
            return;
        }

        string skipLabel = NewLabel("rc_borrowed_closure_result_not_retained");
        string retainLabel = NewLabel("rc_borrowed_closure_result_retained");
        foreach (GeneralRcOwnedSlot owned in _generalRcOwnedSlots)
        {
            int heldTemp = NewTemp();
            Emit(new IrInst.LoadLocal(heldTemp, owned.Slot));
            int differsTemp = NewTemp();
            Emit(new IrInst.CmpIntNe(differsTemp, heldTemp, resultTemp));
            Emit(new IrInst.JumpIfFalse(differsTemp, skipLabel));
        }

        foreach (Func<int> load in sources.Values)
        {
            int sourceTemp = load();
            int differsTemp = NewTemp();
            Emit(new IrInst.CmpIntNe(differsTemp, sourceTemp, resultTemp));
            Emit(new IrInst.JumpIfFalse(differsTemp, retainLabel));
        }

        Emit(new IrInst.Jump(skipLabel));
        Emit(new IrInst.Label(retainLabel));
        Emit(new IrInst.RcDup(NewTemp(), resultTemp, RuntimeManaged: true));
        if (answersCaller && BorrowedClosureResultAnswerEnabled)
        {
            AnswerCallerWithClosureCopy();
        }

        Emit(new IrInst.Label(skipLabel));
    }

    // The function's own call asks for its closure (`let r = loop(i + 1)(n)(cl(tx(i))) in r`), and the
    // exit returning the parameter as it was given retained it for the caller without a word: the
    // closure stayed behind with all it captures. It answers as the exits beside it do, and the
    // caller then holds the closure twice, by the argument it passed and by the result, of which its
    // own result takes one (GRC_NO_BORROWEDCLOSURERESULTANSWER).
    private static bool BorrowedClosureResultAnswerEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_BORROWEDCLOSURERESULTANSWER") is null;

    private int WithBorrowedResultFunction(Expr.Lambda function, TcoContext? loop, Func<int> finish)
    {
        (_borrowedResultFunction, _borrowedResultLoop, _borrowedResultEntryArgumentSlot) = (function, loop, -1);
        try
        {
            return finish();
        }
        finally
        {
            (_borrowedResultFunction, _borrowedResultLoop) = (null, null);
        }
    }

    private Expr StripGenericIdentityCalls(Expr expression)
    {
        while (expression is Expr.Call { Arg: var argument } && IsGenericIdentityCall(expression))
        {
            expression = argument;
        }

        return expression;
    }

    // A closure the function borrows, with the code that reads it again at the exit: its own
    // parameter, a capture of its environment, a field of a record that is one of those, or, in a
    // loop, the closures its uncounted parameters were entered with (a later value of such a
    // parameter is a closure the loop produced, never the caller's).
    private void AddBorrowedClosureResultSource(Expr.Lambda function, Expr exit, Dictionary<string, Func<int>> sources)
    {
        if (exit is Expr.QualifiedVar field)
        {
            if (!sources.ContainsKey(field.Module + "." + field.Name)
                && Lookup(field.Module) is { } record
                && Prune(record.Type) is TypeRef.TNamedType
                && IsBorrowedBinding(function, field.Module, record))
            {
                sources[field.Module + "." + field.Name] = () => LowerExpr(field).AsPair().Temp;
            }

            return;
        }

        if (exit is not Expr.Var variable
            || sources.ContainsKey(variable.Name)
            || Lookup(variable.Name) is not { } binding
            || Prune(binding.Type) is not TypeRef.TFun
            || !IsBorrowedBinding(function, variable.Name, binding))
        {
            return;
        }

        switch (binding)
        {
            case Binding.Env env:
                sources[variable.Name] = () => EmitBorrowedSourceLoad(new IrInst.LoadEnv(NewTemp(), env.Index));
                break;
            case Binding.EnvScheme env:
                sources[variable.Name] = () => EmitBorrowedSourceLoad(new IrInst.LoadEnv(NewTemp(), env.Index));
                break;
            case Binding.Local when _borrowedResultLoop is { } loop:
                AddLoopEntryClosureSources(loop, sources);
                break;
            case Binding.Local local:
                sources[variable.Name] = () => EmitBorrowedSourceLoad(new IrInst.LoadLocal(NewTemp(), local.Slot));
                break;
        }
    }

    private bool IsBorrowedBinding(Expr.Lambda function, string name, Binding binding)
        => binding switch
        {
            Binding.Env or Binding.EnvScheme => true,
            Binding.Local local => _borrowedResultLoop is { } loop
                ? loop.ParamSlots.Contains(local.Slot) && !loop.IsRuntimeManagedSlot(local.Slot)
                : string.Equals(name, function.ParamName, StringComparison.Ordinal),
            _ => false,
        };

    // The entry value of each uncounted closure parameter of the loop: an earlier curried parameter
    // is still in the environment it was read from, and the direct argument, which the back edge
    // overwrites, is saved in a slot of its own at the function's entry.
    private void AddLoopEntryClosureSources(TcoContext loop, Dictionary<string, Func<int>> sources, bool includeCounted = false)
    {
        for (int ordinal = 0; ordinal < loop.ParamSlots.Count; ordinal++)
        {
            int slot = loop.ParamSlots[ordinal];
            string key = "loop entry " + slot.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (sources.ContainsKey(key)
                || (!includeCounted && loop.IsRuntimeManagedSlot(slot))
                || (loop.ParamTypes.TryGetValue(ordinal, out TypeRef? type) && Prune(type) is not (TypeRef.TFun or TypeRef.TVar)))
            {
                continue;
            }

            if (slot == 1)
            {
                if (_borrowedResultEntryArgumentSlot < 0)
                {
                    _borrowedResultEntryArgumentSlot = NewLocal();
                    int entryTemp = NewTemp();
                    _inst.InsertRange(0, [new IrInst.LoadLocal(entryTemp, slot), new IrInst.StoreLocal(_borrowedResultEntryArgumentSlot, entryTemp)]);
                }

                int savedSlot = _borrowedResultEntryArgumentSlot;
                sources[key] = () => EmitBorrowedSourceLoad(new IrInst.LoadLocal(NewTemp(), savedSlot));
            }
            else if (EntryEnvironmentIndexOf(slot) is int index)
            {
                sources[key] = () => EmitBorrowedSourceLoad(new IrInst.LoadEnv(NewTemp(), index));
            }
            else
            {
                sources[key] = () => EmitBorrowedSourceLoad(new IrInst.LoadLocal(NewTemp(), slot));
            }
        }
    }

    // The environment index a loop parameter's slot is filled from before the loop's first label.
    private int? EntryEnvironmentIndexOf(int slot)
    {
        Dictionary<int, int> environmentReads = [];
        foreach (IrInst instruction in _inst)
        {
            switch (instruction)
            {
                case IrInst.Label:
                    return null;
                case IrInst.LoadEnv read:
                    environmentReads[read.Target] = read.Index;
                    break;
                case IrInst.StoreLocal store when store.Slot == slot:
                    return environmentReads.TryGetValue(store.Source, out int index) ? index : null;
            }
        }

        return null;
    }

    private int EmitBorrowedSourceLoad(IrInst load)
    {
        Emit(load);
        return load is IrInst.LoadEnv env ? env.Target : ((IrInst.LoadLocal)load).Target;
    }
}
