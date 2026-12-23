using Ashes.Frontend;

namespace Ashes.Semantics;

public sealed partial class Lowering
{
    // A loop that keeps its last lists (`loop(n - 1)(last)(build(n)([]))`, the one before moving to
    // `older`) hands one list parameter on as another. A position only ever given a sibling's list
    // had no shape of its own to be counted by, stayed in the arena, and kept its sibling there too:
    // nothing released the lists the calls built. The positions linked this way are counted together
    // when each is only given one of their lists or a call's result, and some call's result comes in
    // (GRC_NO_HANDEDOVERLISTS).
    private bool IsHandedOverList(TcoContext tco, TcoParamStaticFacts facts, TypeRef.TList list)
    {
        if (!GeneralRcEnabled
            || Environment.GetEnvironmentVariable("GRC_NO_HANDEDOVERLISTS") is not null
            || tco.TmcShapePresent
            || facts.ConsumedListTail
            || facts.LoopInvariant
            || tco.Body is not { } body
            || !CanRuntimeManageTcoListElement(list.Element))
        {
            return false;
        }

        List<List<Expr>> calls = [];
        foreach (Expr? node in EnumerateFlowNodes(body))
        {
            if (node is null)
            {
                return false;
            }

            if (TryUnwindSelfCall(node, tco.SelfName, tco.ParamNames.Count, out List<Expr> arguments))
            {
                calls.Add(arguments);
            }
        }

        return HandedOverPositionsReceiveCallResult(tco, body, facts.ParameterOrdinal, calls);
    }

    private static bool HandedOverPositionsReceiveCallResult(TcoContext tco, Expr body, int start, List<List<Expr>> calls)
    {
        HashSet<int> positions = [start];
        Stack<int> pending = new([start]);
        bool receivesCallResult = false;
        while (pending.TryPop(out int position))
        {
            if (LambdaMayCaptureParameter(tco, body, position))
            {
                return false;
            }

            foreach (Expr argument in calls.Select(arguments => arguments[position]))
            {
                if (argument is Expr.Var variable && tco.ParamNames.IndexOf(variable.Name) is >= 0 and var source)
                {
                    if (positions.Add(source))
                    {
                        pending.Push(source);
                    }
                }
                else if (IsForeignCallResult(argument, tco.SelfName))
                {
                    receivesCallResult = true;
                }
                else
                {
                    return false;
                }
            }
        }

        return receivesCallResult && positions.Count > 1;
    }
}
