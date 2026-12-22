using Ashes.Frontend;

namespace Ashes.Semantics;

// A loop that parks a fresh closure each iteration (`next = mk(i) |> same`) and hands on a
// wrapper of another closure parameter (`deep(i - 1)(next)(given (u) -> b(u) + ".")`) kept every
// parked closure to the end: the wrapper is an arena closure naming `b` bare, so the back edge
// could not prove it held no earlier parked closure. A position whose every successor is a
// parameter of such positions or a closure literal whose closure-typed captures are only such
// parameters never holds a closure this frame parked: it holds what the caller passed and wrappers
// over that. Its successor is no longer compared with the earlier parked closure, which is then
// released at the back edge as it is beside counted successors (GRC_NO_PARKFREECLOSURESUCCESSOR).
public sealed partial class Lowering
{
    private static bool ParkFreeClosureSuccessorEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_PARKFREECLOSURESUCCESSOR") is null;

    private readonly Dictionary<TcoContext, HashSet<string>> _parkFreeClosureParameters = new(ReferenceEqualityComparer.Instance);

    private bool IsParkFreeClosureSuccessor(PendingTcoReset info, int index)
    {
        TcoContext tco = info.Tco;
        if (!ParkFreeClosureSuccessorEnabled
            || index >= info.ArgExpressions.Length
            || index >= tco.ParamNames.Count
            || info.ArgExpressions[index] is not { } successor)
        {
            return false;
        }

        if (!_parkFreeClosureParameters.TryGetValue(tco, out HashSet<string>? parkFree))
        {
            parkFree = ComputeParkFreeClosureParameters(tco);
            _parkFreeClosureParameters[tco] = parkFree;
        }

        return parkFree.Contains(tco.ParamNames[index]) && NamesOnlyParkFreeClosures(successor, parkFree);
    }

    // The greatest set of parameters whose every successor names closures only through the set.
    private HashSet<string> ComputeParkFreeClosureParameters(TcoContext tco)
    {
        HashSet<string> parkFree = new(StringComparer.Ordinal);
        if (tco.Body is not { } body)
        {
            return parkFree;
        }

        List<Expr?> nodes = [.. EnumerateFlowNodes(body)];
        HashSet<string> parameters = [.. tco.ParamNames];
        if (parameters.Count != tco.ParamNames.Count
            || nodes.Exists(node => node is null or Expr.Handle)
            || BodyBinderNames(nodes).Overlaps(parameters))
        {
            return parkFree;
        }

        List<List<Expr>> selfCalls = [];
        foreach (Expr? node in nodes)
        {
            if (node is not null && TryUnwindSelfCall(node, tco.SelfName, tco.ParamNames.Count, out List<Expr> arguments))
            {
                selfCalls.Add(arguments);
            }
        }

        parkFree.UnionWith(tco.ParamNames.Where((_, ordinal) => tco.ParamTypes.TryGetValue(ordinal, out TypeRef? type) && TypeMayHoldClosure(Prune(type))));
        bool changed = true;
        while (changed)
        {
            changed = false;
            for (int ordinal = 0; ordinal < tco.ParamNames.Count; ordinal++)
            {
                string name = tco.ParamNames[ordinal];
                if (parkFree.Contains(name) && !selfCalls.TrueForAll(arguments => NamesOnlyParkFreeClosures(arguments[ordinal], parkFree)))
                {
                    parkFree.Remove(name);
                    changed = true;
                }
            }
        }

        return parkFree;
    }

    // A parameter of the set, or a closure literal whose captures that may hold a closure are all
    // parameters of the set.
    private bool NamesOnlyParkFreeClosures(Expr successor, HashSet<string> parkFree)
        => successor switch
        {
            Expr.Var { Name: var name } => parkFree.Contains(name),
            Expr.Lambda lambda => FreeVars(lambda.Body, new HashSet<string>(StringComparer.Ordinal) { lambda.ParamName })
                .All(name => parkFree.Contains(name)
                    || Lookup(name) is { Type: var captureType } && !TypeMayHoldClosure(Prune(captureType))),
            _ => false,
        };

    private static HashSet<string> BodyBinderNames(List<Expr?> nodes)
    {
        HashSet<string> binders = new(StringComparer.Ordinal);
        foreach (Expr? node in nodes)
        {
            switch (node)
            {
                case Expr.Let let:
                    binders.Add(let.Name);
                    break;
                case Expr.LetResult letResult:
                    binders.Add(letResult.Name);
                    break;
                case Expr.LetRecursive letRecursive:
                    binders.Add(letRecursive.Name);
                    break;
                case Expr.Lambda lambda:
                    binders.Add(lambda.ParamName);
                    break;
                case Expr.Match match:
                    foreach (MatchCase matchCase in match.Cases)
                    {
                        CollectPatternBinders(matchCase.Pattern, binders);
                    }

                    break;
            }
        }

        return binders;
    }
}
