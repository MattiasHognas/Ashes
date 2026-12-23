using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// The back edge releases an earlier iteration's owned call result when no successor names a part of
/// a loop parameter bare, and a name bound out of this iteration's owned call result counts as that
/// result's part, never a parameter's. A name bound to a join is both: in
/// <c>let a = match mk(i) with | Ls(js, _) -> (match st with | Ls(_, g) -> Ls(js, g) | o -> o) | o -> o
/// in loop(i + 1)(a)</c> the name <c>a</c> is the call's result in one arm and the parameter itself,
/// or a cell built over the parameter's closure, in another. The parameter may be the earlier
/// iteration's result, so the release freed the value the loop went on with. Such a name stays a
/// parameter part (<c>GRC_NO_OWNEDBINDERHOLDINGPARAMETERPART</c>).
/// </summary>
public sealed partial class Lowering
{
    private static bool OwnedBinderHoldingParameterPartEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_OWNEDBINDERHOLDINGPARAMETERPART") is null;

    // The binders of the loop's owned call results that may hold a part of a parameter bare all the
    // same: the names reached from the parameters of a heap type through values that hold a part
    // bare, binders of owned results included. A parameter of an inline type holds nothing, so a
    // call it is an argument of (`mk(i)`) is not a value that holds a parameter's part.
    private HashSet<string> OwnedBindersHoldingParameterPart(PendingTcoReset info, Expr body, HashSet<string> ownedBinders)
    {
        if (!OwnedBinderHoldingParameterPartEnabled || ownedBinders.Count == 0)
        {
            return [];
        }

        TcoContext tco = info.Tco;
        List<string> parameters = tco.ParamNames;
        List<string> heapParameters = [.. parameters.Where((_, ordinal) =>
            !(tco.ParamTypes.TryGetValue(ordinal, out TypeRef? type) && CanArenaReset(Prune(type))))];
        HashSet<Expr.Call> ownedCalls = _loopOwnedSlotCalls.GetValueOrDefault(tco) ?? new HashSet<Expr.Call>(ReferenceEqualityComparer.Instance);
        HashSet<string> names = new(heapParameters, StringComparer.Ordinal);
        HashSet<string> none = new(StringComparer.Ordinal);
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (Expr? node in EnumerateFlowNodes(body))
            {
                changed |= node switch
                {
                    Expr.Match match when HoldsPartBare(match.Value, names, ownedCalls, 0) => AddArmBinders(match, names, none),
                    Expr.Let let when HoldsPartBare(let.Value, names, ownedCalls, 0) => names.Add(let.Name),
                    Expr.LetResult letResult when HoldsPartBare(letResult.Value, names, ownedCalls, 0) => names.Add(letResult.Name),
                    Expr.LetRecursive letRecursive when HoldsPartBare(letRecursive.Value, names, ownedCalls, 0) => names.Add(letRecursive.Name),
                    Expr.Call call => AddLambdaApplicationBinders(call, names, parameters, tco.FlowPolicy),
                    _ => false,
                };
            }
        }

        names.IntersectWith(ownedBinders);
        return names;
    }
}
