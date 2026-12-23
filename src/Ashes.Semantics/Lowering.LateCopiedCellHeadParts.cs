using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// The constructors written inside the head of a successor cell the back edge copies
/// (`loop(n - 1)(Wrapped(instruction = Jump(label), location = None) :: acc)`). A constructor left
/// in the arena retains an owned binding it stores (`label`) because the value leaves the
/// iteration's scopes, but the back edge copies the whole head onto the reference-counted heap with
/// references of its own, and the arena constructor releases nothing. The retain is released after
/// that copy, as the duplicates the cell itself took are.
/// </summary>
public sealed partial class Lowering
{
    private static bool LateCopiedCellHeadPartRuleEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_LATECOPIEDCELLHEADPART") is null;

    // While the head of a late-copied successor cell is lowered: the argument expressions of the
    // constructors, records and tuples it is built of, and the retains taken for them.
    private HashSet<Expr>? _lateCopiedCellHeadParts;

    private readonly Dictionary<Expr, List<(int Temp, TypeRef Type)>> _lateCopiedCellHeadPartRetains =
        new(ReferenceEqualityComparer.Instance);

    private LoweredValue LowerSuccessorCellHead(Expr.Cons cons, LoweredValueRequest request, TypeRef? expectedElementType)
    {
        HashSet<Expr>? outer = _lateCopiedCellHeadParts;
        List<(int Temp, TypeRef Type)>? outerRetains = _lateCopiedCellHeadPartRetainsInProgress;
        bool collects = LateCopiedCellHeadPartRuleEnabled
            && GeneralRcEnabled
            && _backEdgeArgumentPosition is not null
            && _backEdgeLateCopiedCells.Contains(cons);
        _lateCopiedCellHeadParts = collects ? CollectCellHeadParts(cons.Head) : null;
        _lateCopiedCellHeadPartRetainsInProgress = null;
        try
        {
            LoweredValue head = NotingCopiedHeads(cons, () => LowerRuntimeManagedListElement(cons.Head, request, expectedElementType));
            if (collects)
            {
                _lateCopiedCellHeadPartRetains[cons] = _lateCopiedCellHeadPartRetainsInProgress ?? [];
            }
            else if (FunctionScopedStateEnabled)
            {
                // The same cell lowered before, in a body lowered again as another function.
                _lateCopiedCellHeadPartRetains.Remove(cons);
            }

            return head;
        }
        finally
        {
            _lateCopiedCellHeadParts = outer;
            _lateCopiedCellHeadPartRetainsInProgress = outerRetains;
        }
    }

    private List<(int Temp, TypeRef Type)>? _lateCopiedCellHeadPartRetainsInProgress;

    private HashSet<Expr> CollectCellHeadParts(Expr head)
    {
        HashSet<Expr> parts = new(ReferenceEqualityComparer.Instance);
        CollectCellHeadPartsOf(head, parts);
        return parts;
    }

    private void CollectCellHeadPartsOf(Expr expression, HashSet<Expr> parts)
    {
        IEnumerable<Expr> children = StripOrSelf(expression) switch
        {
            Expr.RecordLit record => record.Fields.Select(field => field.Value),
            Expr.TupleLit tuple => tuple.Elements,
            Expr.Call call when IsConstructorApplication(call, out List<Expr> arguments) => arguments,
            _ => [],
        };
        foreach (Expr child in children)
        {
            if (parts.Add(child))
            {
                CollectCellHeadPartsOf(child, parts);
            }
        }
    }

    private bool IsConstructorApplication(Expr.Call call, out List<Expr> arguments)
    {
        arguments = [];
        Expr cursor = call;
        while (cursor is Expr.Call application)
        {
            arguments.Insert(0, application.Arg);
            cursor = application.Func;
        }

        return cursor is Expr.Var variable && TryResolveConstructorSymbol(variable.Name, GetSpan(variable), out _);
    }

    // A retain an arena constructor in a late-copied cell's head took for an owned value it stores.
    private void NoteLateCopiedCellHeadPartRetain(Expr argument, int borrowedTemp, int retainedTemp, TypeRef type, bool runtimeManagedCandidate)
    {
        if (runtimeManagedCandidate
            || retainedTemp == borrowedTemp
            || _lateCopiedCellHeadParts is not { } parts
            || !parts.Contains(argument)
            || DefinitionOf(retainedTemp) is not IrInst.RcDup { RuntimeManaged: true })
        {
            return;
        }

        (_lateCopiedCellHeadPartRetainsInProgress ??= []).Add((retainedTemp, type));
    }

    // At the cell: an arena cell's head is copied by the back edge, so its parts' retains are
    // released after that copy.
    private void RecordLateCopiedCellHeadPartRetains(Expr.Cons cons, int cellTemp)
    {
        if (!_lateCopiedCellHeadPartRetains.Remove(cons, out List<(int Temp, TypeRef Type)>? retains)
            || retains.Count == 0
            || IsRuntimeManagedResultTemp(cellTemp)
            || _backEdgeArgumentPosition is not (TcoContext loop, int index))
        {
            return;
        }

        foreach ((int temp, TypeRef type) in retains)
        {
            _lateCopiedHeadTupleDuplicates.Add(new LateCopiedHeadTupleDuplicate(loop, index, temp, type) { CellHead = true });
        }
    }
}
