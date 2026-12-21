namespace Ashes.Semantics;

// A let whose value is a match choosing between a call of a local function returning a counted
// closure that retained every owner it captured (`| h :: _ -> let mk k = ... in mk(3)`) and a closure
// capturing nothing (`| [] -> given (x) -> ...`) holds no closure borrowing the let owner either: the
// single-call test (ResultIsRetainingClosureOfLocalCall) saw only the join, so the owner stayed
// unreleased. Every value stored into the join is followed back; each must be such a call, a closure
// with an empty environment, or the constant a failed match stores (GRC_NO_RETAININGCLOSUREJOIN).
public sealed partial class Lowering
{
    private bool ResultIsRetainingClosureJoin(int resultTemp, TypeRef resultType)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_RETAININGCLOSUREJOIN") is not null
            || Prune(resultType) is not TypeRef.TFun)
        {
            return false;
        }

        List<int> sources = [];
        int budget = 32;
        if (!CollectJoinSources(resultTemp, sources, ref budget) || sources.Count < 2)
        {
            return false;
        }

        bool anyCall = false;
        foreach (int source in sources)
        {
            switch (DefinitionOf(source))
            {
                case IrInst.MakeClosure { EnvSizeBytes: 0 }:
                case IrInst.LoadConstInt:
                    break;
                case IrInst.CallKnown or IrInst.CallClosure when ResultIsRetainingClosureOfLocalCall(source, resultType):
                    anyCall = true;
                    break;
                default:
                    return false;
            }
        }

        return anyCall;
    }

    // The values flowing into the temp through borrows and reloads of the slots they were stored in.
    private bool CollectJoinSources(int temp, List<int> sources, ref int budget)
    {
        if (--budget < 0)
        {
            return false;
        }

        switch (DefinitionOf(temp))
        {
            case IrInst.Borrow borrow:
                return CollectJoinSources(borrow.SourceTemp, sources, ref budget);
            case IrInst.LoadLocal load:
                bool any = false;
                foreach (IrInst instruction in _inst)
                {
                    if (instruction is IrInst.StoreLocal store && store.Slot == load.Slot)
                    {
                        any = true;
                        if (!CollectJoinSources(store.Source, sources, ref budget))
                        {
                            return false;
                        }
                    }
                }

                return any;
            default:
                if (!sources.Contains(temp))
                {
                    sources.Add(temp);
                }

                return true;
        }
    }
}
