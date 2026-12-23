using Ashes.Frontend;

namespace Ashes.Semantics;

// A top-level function given only scalars returns nothing of its caller's: not in a value the caller
// takes over, and not in one it leaves in the arena (`Name(text)`, a closure over an int), which no
// owned slot of the caller holds. A function returning such a result, picked among several
// (`match (mk(n), mk(n + 1)) with | (a, _) -> a`), kept every owned value the result might have been,
// since it equalled none. Where every value the result can be is the whole result of such a call,
// read through locals and tuples built here, it holds nothing of any other: each owned value that is
// not the result itself is released, and nothing is copied. A part of such a result, or a value built
// from one, may hold a reference without being it, and keeps the others
// (GRC_NO_SELFCONTAINEDCALLRESULT).
public sealed partial class Lowering
{
    private readonly Dictionary<object, HashSet<int>> _selfContainedCallResults = NewFunctionTempNotes();

    private int NoteSelfContainedCallResult(Expr rootExpr, int argumentCount, int resultTemp)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_SELFCONTAINEDCALLRESULT") is null
            && !_inCoroutineBody
            && IsTopLevelFunctionOfScalars(rootExpr, argumentCount))
        {
            NoteFunctionTemp(_selfContainedCallResults, resultTemp);
        }

        return resultTemp;
    }

    private bool IsTopLevelFunctionOfScalars(Expr rootExpr, int argumentCount)
    {
        if (argumentCount == 0
            || rootExpr is not Expr.Var callee
            || Lookup(callee.Name) is not { DefinitionSpan: { } definition } binding
            || definition == default
            || !_topLevelFunctionDefinitionSpans.Contains(definition))
        {
            return false;
        }

        TypeRef type = Prune(binding.Type);
        for (int index = 0; index < argumentCount; index++)
        {
            if (type is not TypeRef.TFun function
                || Prune(function.Arg) is not (TypeRef.TInt or TypeRef.TUInt or TypeRef.TFloat or TypeRef.TBool or TypeRef.TRune))
            {
                return false;
            }

            type = Prune(function.Ret);
        }

        return true;
    }

    private bool IsWholeSelfContainedCallResult(int temp, int depth)
    {
        if (depth > 32)
        {
            return false;
        }

        if (IsNotedFunctionTemp(_selfContainedCallResults, temp))
        {
            return true;
        }

        return DefinitionOf(temp) switch
        {
            IrInst.Borrow borrow => IsWholeSelfContainedCallResult(borrow.SourceTemp, depth + 1),
            IrInst.LoadLocal load => LocalSources(load.Slot) is { Count: > 0 } sources
                && sources.TrueForAll(source => IsWholeSelfContainedCallResult(source, depth + 1)),
            IrInst.LoadMemOffset field => TupleBuiltHere(field.BasePtr, depth + 1) is int tuple
                && _inst.OfType<IrInst.StoreMemOffset>().Where(store => store.BasePtr == tuple && store.OffsetBytes == field.OffsetBytes).ToList() is { Count: > 0 } stores
                && stores.TrueForAll(store => IsWholeSelfContainedCallResult(store.Source, depth + 1)),
            _ => false,
        };
    }

    // The values stored into a local of the function, the empty value left out; none for the
    // environment and the argument, which come in unstored.
    private List<int> LocalSources(int slot)
        => slot <= 1 || IsLoopParameterRead(slot)
            ? []
            : [.. _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == slot && DefinitionOf(store.Source) is not IrInst.LoadConstInt { Value: 0 }).Select(store => store.Source)];

    private int? TupleBuiltHere(int temp, int depth)
        => depth > 32
            ? null
            : DefinitionOf(temp) switch
            {
                IrInst.Alloc => temp,
                IrInst.Borrow borrow => TupleBuiltHere(borrow.SourceTemp, depth + 1),
                IrInst.LoadLocal load => LocalSources(load.Slot) is [int source] ? TupleBuiltHere(source, depth + 1) : null,
                _ => null,
            };
}
