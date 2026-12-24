using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A let's counted value read into a cell a loop accumulates (<c>let names = churn(3)([]) in
/// loop(Jobs(names) :: acc)</c>, or a text, <c>let label = .. in loop(Name(label) :: acc)</c>). The
/// let releases its reference at the back edge, and the cell took one of its own, which an arena
/// cell never gives back: one value was left behind every iteration. The cell takes an arena copy
/// instead (<c>GRC_NO_ACCUMULATEDCELLLETOWNER</c>), on two conditions. The let must be the sole
/// owner of the value's cells (Lowering.SoleOwnerCopy.cs), and no successor may keep the value
/// but an accumulator: then the let's release frees the cells the copy was made of, and none is
/// copied twice. A value the loop hands on as well (<c>loop(names)(Jobs(names) :: acc)</c>)
/// outlives the iteration, and copying what a later one builds onto it would copy it each time.
/// </summary>
public sealed partial class Lowering
{
    // The reads of a let whose cell holds a copy, or a reference of its own, in the let's place: what
    // is built from the cell does not reach the let.
    private readonly HashSet<Expr> _letOwnerReadsWithOwnValue = new(ReferenceEqualityComparer.Instance);

    private static bool AccumulatedCellLetOwnerEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_ACCUMULATEDCELLLETOWNER") is null;

    // The arguments of the self call being lowered.
    private List<Expr>? _loweringSelfCallArguments;

    // Whether the argument reads a counted let of this iteration, the temp being the reference taken
    // for the cell, and every self call the cell goes to hands the let's value to accumulators only.
    private bool IsAccumulatedLetOwnerRead(IReadOnlyList<Expr> arguments, int index, int temp)
    {
        if (!AccumulatedCellLetOwnerEnabled
            || arguments[index] is not Expr.Var variable
            || _tcoCtx is not { TmcShapePresent: false, Body: { } body } tco
            || !(TakesReferenceForCell(temp) || IsBorrowOfLetBoundCell(arguments, variable.Name, temp))
            || LookupOwnedValue(variable.Name) is not
            { RuntimeManaged: true, IsDropped: false, PerceusPatternOwner: false, IsResource: false, IsResourceBearing: false } owner
            || owner.FrameDepth != _lambdaDepth
            || tco.ParamSlots.Contains(owner.Slot))
        {
            return false;
        }

        List<List<Expr>> selfCalls = _accumulatedLet is { } let ? let.SelfCalls
            : _loweringSelfCallArguments is { } selfCallArguments ? [selfCallArguments]
            : [];
        HashSet<string> names = CollectDerivedNames(body, [variable.Name], tco.ParamNames, tco.FlowPolicy);
        HashSet<string> builtFrom = NamedThroughLoopLets(new HashSet<string>(StringComparer.Ordinal) { variable.Name }, tco);
        return selfCalls.Count > 0
            && selfCalls.TrueForAll(call => AccumulatesNamedValue(call, names, tco) && !ReplacesWhatItIsBuiltFrom(call, names, builtFrom, tco));
    }

    private bool TakesReferenceForCell(int temp)
        => DefinitionOf(temp) is IrInst.RcDup { RuntimeManaged: true };

    // The cell is itself a let's whole value (`let w = Jobs(names) in loop(w :: acc)`): it reads the
    // owner without a reference, the let's name standing for a borrow of it, and every read of the
    // owner there is a field of the cell.
    private bool IsBorrowOfLetBoundCell(IReadOnlyList<Expr> arguments, string ownerName, int temp)
        => _accumulatedLet is { } let
            && IsConstructionOf(let.Value, arguments)
            && BorrowedCountedLet(arguments, ownerName, temp) is not null;

    // The counted let of this frame the temp reads without a reference, when every read of it among
    // the arguments is a field of its own.
    private OwnershipInfo? BorrowedCountedLet(IReadOnlyList<Expr> arguments, string ownerName, int temp)
        => LookupOwnedValue(ownerName) is
        { RuntimeManaged: true, IsDropped: false, PerceusPatternOwner: false, IsResource: false, IsResourceBearing: false } owner
            && owner.FrameDepth == _lambdaDepth
            && ReadsSlot(temp, owner.Slot)
            && arguments.All(argument => argument is Expr.Var || !ExprMentionsName(argument, ownerName, 0))
            ? owner
            : null;

    private bool ReadsSlot(int temp, int slot)
        => DefinitionOf(temp) switch
        {
            IrInst.LoadLocal load => load.Slot == slot,
            IrInst.Borrow borrow => ReadsSlot(borrow.SourceTemp, slot),
            _ => false,
        };

    // The let-bound cell holds a copy or a reference of its own, so its name borrows the owner no
    // longer, and no reference is taken for it where the name is stored.
    private void ForgetOwnersOfCopiedLetCell(Expr.Let let, AccumulatedLet? accumulated)
    {
        if (accumulated is { CopiedOwners: { Count: > 0 } copied } && LookupOwnedValue(let.Name) is { BorrowedRuntimeOwners: { } borrowed })
        {
            borrowed.RemoveAll(copied.Contains);
        }
    }

    // The let's value goes back into a parameter it was built from (`let names = push("q")(prev) in
    // loop(names)(Jobs(names) :: acc)`): it grows from one iteration to the next.
    private bool ReplacesWhatItIsBuiltFrom(List<Expr> arguments, HashSet<string> names, HashSet<string> builtFrom, TcoContext tco)
        => Enumerable.Range(0, Math.Min(arguments.Count, tco.ParamNames.Count)).Any(position =>
            builtFrom.Contains(tco.ParamNames[position])
            && FreeVars(arguments[position], new HashSet<string>(StringComparer.Ordinal)).Overlaps(names));

    // A value shared with something the cell holds as well (`let s = f(i) in let a = Fn(s, cl(s)) in
    // loop(if c then a else st)`, the closure having captured it) is not copied, and the arena cell
    // never gives its reference back. It is kept beside the loop as long as the cell is, and handed on
    // with a result that reaches the cell (GRC_NO_SHAREDLETOWNERBEHINDCELL).
    private void KeepSharedLetOwnerBehindCell(int retainedTemp, TypeRef type)
    {
        TypeRef valueType = Prune(type);
        if (Environment.GetEnvironmentVariable("GRC_NO_SHAREDLETOWNERBEHINDCELL") is null
            && !CanArenaReset(valueType)
            && !ContainsUnresolvedLayoutType(valueType, []))
        {
            KeepOwnerBehindArenaValue(retainedTemp, valueType, retainedTemp);
            _ = _parkedSuccessorLists.Add((_inst, _generalRcOwnedSlots[^1].Slot));
        }
    }

    // The let's value read anew out of its slot. The let is released behind its last read, and where
    // the cell also holds a closure over the value (`let a = (let s = f(i) in Run(s)(given (u) -> s))
    // in ..`) that was the read the closure captured it by, ahead of the test here: with the cell's
    // reference given back as well the value was freed, and the copy was made of a freed value
    // (GRC_NO_LETOWNERREADFORCOPY). The slot is the one the cell's reference was taken from: that of a
    // name matched out of the let's value holds the part.
    private int ReadOfLetOwner(int retainedTemp)
    {
        IrInst? source = DefinitionOf(retainedTemp) is IrInst.RcDup retain ? DefinitionOf(retain.SourceTemp) : null;
        while (source is IrInst.Borrow borrow)
        {
            source = DefinitionOf(borrow.SourceTemp);
        }

        if (source is not IrInst.LoadLocal read || Environment.GetEnvironmentVariable("GRC_NO_LETOWNERREADFORCOPY") is not null)
        {
            return retainedTemp;
        }

        int ownedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(ownedTemp, read.Slot));
        return ownedTemp;
    }

    // The cell's own reference is given back before the test, which counts the let's alone, and taken
    // again when the value is shared.
    private int EmitArenaCopyOfLetOwner(Expr argument, int retainedTemp, TypeRef type)
    {
        _letOwnerReadsWithOwnValue.Add(argument);
        bool takesReference = TakesReferenceForCell(retainedTemp);
        if (!takesReference && argument is Expr.Var variable && LookupOwnedValue(variable.Name) is { } owner)
        {
            _accumulatedLet!.CopiedOwners.Add(owner);
        }

        int storedSlot = NewLocal();
        Emit(new IrInst.StoreLocal(storedSlot, retainedTemp));
        string keptLabel = NewLabel("accumulated_cell_let_owner_kept");
        string sharedLabel = NewLabel("accumulated_cell_let_owner_shared");
        EmitSkipUnlessReferenceCounted(retainedTemp, keptLabel);
        int ownedTemp = retainedTemp;
        if (takesReference)
        {
            Emit(new IrInst.RcDrop(retainedTemp, GetOwnedTypeName(type) ?? "Value", RuntimeManaged: true));
            ownedTemp = ReadOfLetOwner(retainedTemp);
        }

        Emit(new IrInst.JumpIfFalse(EmitSoleOwnerTest(ownedTemp, type), sharedLabel));
        Emit(new IrInst.StoreLocal(storedSlot, EmitDeepCopyBehindRelease(ownedTemp, type)));
        Emit(new IrInst.Jump(keptLabel));
        Emit(new IrInst.Label(sharedLabel));
        int retainedAgainTemp = NewTemp();
        Emit(new IrInst.RcDup(retainedAgainTemp, ownedTemp, RuntimeManaged: true));
        Emit(new IrInst.StoreLocal(storedSlot, retainedAgainTemp));
        KeepSharedLetOwnerBehindCell(retainedAgainTemp, type);
        Emit(new IrInst.Label(keptLabel));
        int storedTemp = NewTemp();
        Emit(new IrInst.LoadLocal(storedTemp, storedSlot));
        return storedTemp;
    }
}
