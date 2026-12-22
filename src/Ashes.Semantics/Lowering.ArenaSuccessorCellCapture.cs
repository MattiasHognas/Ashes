using Ashes.Frontend;

namespace Ashes.Semantics;

// A let-bound arena cell holding references its constructor retained (`let context =
// Context(registry = registry, ..)` over the loop's registry), captured by a closure literal handed
// to the next iteration that stays in the arena (its function type declined by the closure data
// gate): the retains were parked for the closure, and since no successor position copies an arena
// closure onto the counted heap, they were kept for the rest of the program, so every iteration's
// registry leaked. The closure stores an arena deep copy of the cell instead, sharing nothing with
// the counted values the cell retained, and the retains stay with the let's owner, released at the
// back edge as for a cell no closure captured (GRC_NO_ARENASUCCESSORCELLCOPY).
public sealed partial class Lowering
{
    private static bool ArenaSuccessorCellCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ARENASUCCESSORCELLCOPY") is null
            && ArenaSuccessorLetCopyEnabled;

    // The cell owners an arena successor closure stored an arena copy of.
    private readonly HashSet<OwnershipInfo> _arenaSuccessorCopiedCells = [];

    private bool TryCopyArenaSuccessorCellCapture(Expr.Lambda lambda, string capture, int captureTemp, LoweredValueRequest request, out int copyTemp)
    {
        copyTemp = -1;
        if (!ArenaSuccessorCellCopyEnabled
            || !GeneralRcEnabled
            || request.EmitsRuntime(LoweredValueRuntimeRepresentation.Closure)
            || !_arenaSuccessorClosureLambdas.Contains(lambda)
            || LookupOwnedValue(capture) is not { RuntimeManaged: false, IsDropped: false, ArenaCellRetainsKeptForever: false, Type: { } type } owner
            || !IsArenaCellRetainOwner(owner)
            || !CanNormalizeRuntimeManagedResultIntoArena(Prune(type))
            || !EmitDeepCopyIsComplete(Prune(type))
            || !(ArenaSuccessorLetCopyIsBounded(lambda, capture, Prune(type)) || CellReadsOnlyRebuiltLoopParameters(lambda, capture)))
        {
            return false;
        }

        copyTemp = EmitDeepCopyBehindRelease(captureTemp, Prune(type));
        _arenaSuccessorCopiedCells.Add(owner);
        _arenaSuccessorCopiedOwners.Add(owner);
        return true;
    }

    // The copy is taken on every iteration, so it is bounded by the iteration's own work only when
    // the cell reads scalars, top-level functions and loop parameters every self-call rebuilds from
    // scalars and top-level functions (`drive(fresh(i))(..)`): each iteration's parameter value was
    // built by the iteration before it. A parameter carried on or grown across iterations (an
    // accumulator) would make the copies quadratic, and keeps the retains as before.
    private bool CellReadsOnlyRebuiltLoopParameters(Expr.Lambda lambda, string capture)
        => _tcoCtx is { Body: { } body } tco
            && EnclosingLetValue(body, capture, lambda) is { } value
            && SelfCallArguments(body, tco) is { } calls
            && FreeVars(value, new HashSet<string>(StringComparer.Ordinal))
                .All(name => IsScalarOrTopLevelFunctionName(name) || IsRebuiltLoopParameter(name, tco, calls));

    private bool IsRebuiltLoopParameter(string name, TcoContext tco, List<List<Expr>> calls)
    {
        int index = tco.ParamNames.IndexOf(name);
        return index >= 0
            && calls.Count > 0
            && calls.All(arguments => FreeVars(arguments[index], new HashSet<string>(StringComparer.Ordinal)).All(IsScalarOrTopLevelFunctionName));
    }

    // The arguments of every full self-call in the loop body; null when the loop's name occurs
    // anywhere else (a partial self-call, the function passed as a value).
    private static List<List<Expr>>? SelfCallArguments(Expr body, TcoContext tco)
    {
        List<List<Expr>> calls = [];
        CollectSelfCallArguments(body, tco, calls, 0);
        Dictionary<string, int> occurrences = new(StringComparer.Ordinal) { [tco.SelfName] = 0 };
        CountNameOccurrences(body, occurrences);
        return occurrences[tco.SelfName] == calls.Count ? calls : null;
    }

    private static void CollectSelfCallArguments(Expr expression, TcoContext tco, List<List<Expr>> calls, int depth)
    {
        if (depth > 64)
        {
            calls.Add([]);
            return;
        }

        if (expression is Expr.Call call)
        {
            List<Expr> arguments = [];
            Expr root = call;
            while (root is Expr.Call applied)
            {
                arguments.Insert(0, applied.Arg);
                root = applied.Func;
            }

            if (root is Expr.Var self && string.Equals(self.Name, tco.SelfName, StringComparison.Ordinal) && arguments.Count == tco.ParamCount)
            {
                calls.Add(arguments);
                foreach (Expr argument in arguments)
                {
                    CollectSelfCallArguments(argument, tco, calls, depth + 1);
                }

                return;
            }
        }

        foreach (Expr child in BinderScanChildren(expression))
        {
            CollectSelfCallArguments(child, tco, calls, depth + 1);
        }
    }

    // A cell whose capturing closure stored its copy keeps its retains with its owner, unless another
    // capture parked them meanwhile.
    private bool KeepsCellRetainsBesideArenaCopy(OwnershipInfo? owned)
        => owned is { ArenaCellRetains: not null, PendingArenaCellCaptures: 0 }
            && _arenaSuccessorCopiedCells.Contains(owned);
}
