using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A list literal a loop binds with a `let` and reads once, as a call's argument
/// (`let entries = [(name, parts)] in append(entries)(acc)`), is an arena list of arena tuples.
/// A part that is not a string or bytes (a list) is retained by the tuple, and the arena tuple
/// never releases it. The call's result, normalized onto the reference-counted heap, takes
/// references of its own, so the tuple's retain is released after the call, as the retain of an
/// arena tuple built inside the argument is (RecordCallArgumentArenaRetain): no copy, one release
/// per retain.
/// </summary>
public sealed partial class Lowering
{
    private static bool LetBoundLiteralCallRetainsEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_LETBOUNDLITERALCALLRETAIN") is null;

    private sealed class LetBoundLiteralHeldRetains(Expr.Let let, List<IrInst> body, int start)
    {
        public Expr.Let Let { get; } = let;

        public List<IrInst> Body { get; } = body;

        public int Start { get; } = start;

        // Each retain a tuple of the literal holds, with whether it is a runtime retain (a marker
        // otherwise, promoted together with its owner).
        public List<(int Temp, TypeRef Type, bool Runtime)> Retains { get; } = [];

        public bool Declined { get; set; }

        public int ValueTemp { get; set; } = -1;
    }

    private LetBoundLiteralHeldRetains? _letBoundLiteralRetainsBuilding;

    private readonly List<LetBoundLiteralHeldRetains> _letBoundLiteralRetainsInScope = [];

    private LetBoundLiteralHeldRetains? EnterLetBoundLiteralHeldRetains(Expr.Let let)
    {
        LetBoundLiteralHeldRetains? outer = _letBoundLiteralRetainsBuilding;
        _letBoundLiteralRetainsBuilding = LetBoundLiteralCallRetainsEnabled
            && _letBoundLiteral is not null
            && CountNameOccurrences(let.Body, let.Name) == 1
                ? new LetBoundLiteralHeldRetains(let, _inst, _inst.Count)
                : null;
        return outer;
    }

    private void LeaveLetBoundLiteralHeldRetains(LetBoundLiteralHeldRetains? outer, int valueTemp)
    {
        if (_letBoundLiteralRetainsBuilding is { Declined: false } built
            && built.Retains.Count > 0
            && ReferenceEquals(built.Body, _inst))
        {
            built.ValueTemp = valueTemp;
            _letBoundLiteralRetainsInScope.Add(built);
            _letBoundLiteralRetainRecords.Add(built);
        }

        _letBoundLiteralRetainsBuilding = outer;
    }

    // A part of a let-bound literal's tuple that no arena copy replaces: its retain is kept for the
    // call reading the literal. A retain behind a branch of the literal declines the whole literal.
    private void HoldLetBoundLiteralTuplePartRetain(int temp, TypeRef type)
    {
        if (_letBoundLiteralRetainsBuilding is not { } building || temp < 0)
        {
            return;
        }

        int index = _inst.FindLastIndex(instruction => instruction is IrInst.RcDup duplicate && duplicate.Target == temp);
        if (!ReferenceEquals(building.Body, _inst)
            || index < building.Start
            || _inst[index] is not IrInst.RcDup duplicate
            || !BranchesClosedBetween(_inst, building.Start, index + 1)
            || ContainsUnresolvedLayoutType(type, [])
            || Prune(type) is TypeRef.TFun)
        {
            building.Declined = true;
            return;
        }

        building.Retains.Add((temp, Prune(type), duplicate.RuntimeManaged));
    }

    /// <summary>
    /// The call argument that reads a let-bound literal holding retains: the retains go to the
    /// call's frame, released once the call's result holds its own references.
    /// </summary>
    private void TakeLetBoundLiteralHeldRetains(Expr rootExpr, Expr argument, int argumentTemp)
    {
        if (argument is not Expr.Var variable
            || _letBoundLiteralRetainsInScope.Count == 0
            || _tcoCtx is { } tco && IsTcoSelfCallRoot(rootExpr, tco)
            || _callArgumentRetainFrame is not { } frame
            || !ReferenceEquals(frame.Body, _inst))
        {
            return;
        }

        int index = _letBoundLiteralRetainsInScope.FindIndex(held => ReferenceEquals(held.Body, _inst)
            && string.Equals(held.Let.Name, variable.Name, StringComparison.Ordinal)
            && ReadsLetBoundLiteralValue(argumentTemp, held.ValueTemp));
        if (index < 0)
        {
            return;
        }

        LetBoundLiteralHeldRetains taken = _letBoundLiteralRetainsInScope[index];
        _letBoundLiteralRetainsInScope.RemoveAt(index);
        foreach ((int temp, TypeRef type, bool runtime) in taken.Retains)
        {
            frame.LiteralRetains.Add((temp, type));
            if (runtime)
            {
                frame.Retains.Add((temp, type, -1));
            }
            else
            {
                frame.PatternOwnerDuplicates.Add((temp, type, true));
            }
        }
    }

    private static bool UnreadBranchLiteralRetainsEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_UNREADBRANCHLITERALRETAINS") is null;

    // Every literal whose retains were held, taken by a call or not, for the branches that never
    // read it.
    private readonly List<LetBoundLiteralHeldRetains> _letBoundLiteralRetainRecords = [];

    /// <summary>
    /// A branch of the let's body that does not read the literal, beside a sibling branch holding
    /// its one read (`match acc with | [] -> append(entries)(acc) | _ -> loop(rest)(acc)`): on that
    /// path nothing reads the literal again, so the retains its tuples hold are released as the
    /// branch begins. A branch nested in a branch holding the read never qualifies, since its own
    /// siblings hold no read, so each path releases them at most once.
    /// </summary>
    private void ReleaseLetBoundLiteralRetainsUnreadInBranch(Expr branch, IEnumerable<Expr> siblings)
    {
        NoteArmTupleBesideArenaTuple(branch, siblings);
        if (!UnreadBranchLiteralRetainsEnabled || _letBoundLiteralRetainRecords.Count == 0)
        {
            return;
        }

        foreach (LetBoundLiteralHeldRetains held in _letBoundLiteralRetainRecords)
        {
            string name = held.Let.Name;
            if (!ReferenceEquals(held.Body, _inst)
                || !IsInLetBoundLiteralScope(held)
                || CountNameOccurrences(branch, name) != 0
                || !siblings.Any(sibling => CountNameOccurrences(sibling, name) > 0))
            {
                continue;
            }

            foreach ((int temp, TypeRef type, bool runtime) in held.Retains)
            {
                if (runtime)
                {
                    EmitRuntimeManagedChildDropUnlessAbsent(temp, type);
                }
                else
                {
                    ReleasedPatternOwnerDuplicates.Add(temp);
                    NoteFunctionTemp(_unreadBranchReleasedLiteralMarkers, temp);
                    Emit(new IrInst.RcDrop(temp, GetOwnedTypeName(type) ?? "PatternBinding"));
                }
            }
        }
    }

    // Pattern-owner markers a branch released: the call reading the literal on another path
    // releases them too.
    private readonly Dictionary<object, HashSet<int>> _unreadBranchReleasedLiteralMarkers = NewFunctionTempNotes();

    // Inside the let's body: the name resolves to the local the let stored the literal in.
    private bool IsInLetBoundLiteralScope(LetBoundLiteralHeldRetains held)
        => Lookup(held.Let.Name) switch
        {
            Binding.Local local => local.Slot,
            Binding.Scheme scheme => scheme.Slot,
            _ => -1,
        } is int slot and >= 0
            && _inst.Exists(instruction => instruction is IrInst.StoreLocal store
                && store.Slot == slot
                && store.Source == held.ValueTemp);

    private void EmitRuntimeManagedChildDropUnlessAbsent(int temp, TypeRef type)
    {
        int zeroTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(zeroTemp, 0));
        int presentTemp = NewTemp();
        Emit(new IrInst.CmpIntNe(presentTemp, temp, zeroTemp));
        string skipLabel = NewLabel("unread_literal_retain_absent");
        Emit(new IrInst.JumpIfFalse(presentTemp, skipLabel));
        EmitRuntimeManagedChildDrop(temp, type);
        Emit(new IrInst.Label(skipLabel));
    }

    // Whether the argument is a read (through borrows) of the local the let stored its value in,
    // the only store to that local.
    private bool ReadsLetBoundLiteralValue(int argumentTemp, int valueTemp)
    {
        int temp = argumentTemp;
        while (true)
        {
            int index = _inst.FindLastIndex(instruction => StateMachineTransform.GetDefinedTemps(instruction).Contains(temp));
            switch (index < 0 ? null : _inst[index])
            {
                case IrInst.Borrow borrow:
                    temp = borrow.SourceTemp;
                    continue;
                case IrInst.LoadLocal load:
                    List<IrInst> stores = _inst.FindAll(instruction => instruction is IrInst.StoreLocal store && store.Slot == load.Slot);
                    return stores.Count == 1 && stores[0] is IrInst.StoreLocal { Source: var source } && source == valueTemp;
                default:
                    return false;
            }
        }
    }
}
