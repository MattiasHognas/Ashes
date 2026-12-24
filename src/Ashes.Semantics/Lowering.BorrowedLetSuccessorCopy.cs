using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A constructor written in a tail self call's argument over a `let` that only another argument of
/// the call makes counted (`loop(Some(more))(more)`, `loop(more)(Some(more) :: acc)`) stored a
/// borrow of the binding: when the cell was built the binding was not counted yet. The copy of the
/// cell, at the back edge or as the head of a counted list cell, then retains the field for itself
/// and releases nothing for the dying cell. Lifetime placement, seeing a copy of the cell, took it
/// for one that releases the cell's children and made the store retain the binding: one reference
/// of the binding left behind at every iteration. A cell copied this way whose every field is a
/// borrowed binding is named to placement, where a store into it borrows the owner until the copy
/// has read the field (GRC_NO_BORROWEDLETSUCCESSORCOPY).
/// </summary>
public sealed partial class Lowering
{
    private static bool BorrowedLetSuccessorCopyEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_BORROWEDLETSUCCESSORCOPY") is null;

    // Called once the releasing copy of the successor cell is emitted: every heap child of the
    // constructor written there is one that copy leaves to its binding. A constructor written in
    // a field is an arena cell that copy walks the same way, so it is looked at on its own
    // (`loop(Both(Cell(more))(Cell(fresh(i))))(more)` names the first inner cell).
    private void NoteBorrowedLetSuccessorCopy(int sourceTemp, TypeRef.TNamedType named, Expr? sourceExpression)
    {
        if (!BorrowedLetSuccessorCopyEnabled
            || sourceExpression is null
            || !TryDescribeConstructorExpression(sourceExpression, out ConstructorSymbol? found, out List<Expr>? arguments, out _)
            || found is null
            || arguments is null
            || named.Symbol.Constructors.FirstOrDefault(candidate => string.Equals(candidate.Name, found.Name, StringComparison.Ordinal)) is not { } constructor
            || arguments.Count != constructor.Arity
            || DefinitionOf(sourceTemp) is not IrInst.AllocAdt { RuntimeManaged: false })
        {
            return;
        }

        bool borrowsABinding = false;
        bool holdsOnlyBorrowedChildren = true;
        foreach (OrdinaryHeapLayoutChild child in GetOwnedOrdinaryHeapChildren(named, constructor))
        {
            if (child.Index >= arguments.Count)
            {
                return;
            }

            int? stored = ConstructionFieldSource(sourceTemp, child.Index);
            if (IsBorrowedBindingChild(arguments[child.Index], stored))
            {
                borrowsABinding = true;
            }
            else if (stored is int nested
                && Prune(child.Type) is TypeRef.TNamedType nestedType
                && TryDescribeConstructorExpression(arguments[child.Index], out _, out _, out _)
                && DefinitionOf(nested) is IrInst.AllocAdt { RuntimeManaged: false })
            {
                NoteBorrowedLetSuccessorCopy(nested, nestedType, arguments[child.Index]);
            }
            else
            {
                holdsOnlyBorrowedChildren = false;
            }
        }

        if (borrowsABinding && holdsOnlyBorrowedChildren)
        {
            NameCellCopiedWithoutRelease(sourceTemp);
        }
    }

    // The cell is itself bound by a `let` and handed on by name (`let t = tx(i) in let r = Hold(t)(given
    // (j) -> t + tx(j)) in loop(i - 1)(r)`): the copy knows of each child whether it released it
    // (NamedSuccessorBorrowsChild). Where it released none of those the cell reads out of a slot, no
    // store of a binding into the cell needs a reference. A cell some of whose bindings were released
    // keeps the retains of all (GRC_NO_BORROWEDLETNAMEDSUCCESSORCOPY).
    private void NoteBorrowedLetNamedSuccessorCopy(int sourceTemp, TypeRef.TNamedType named, Expr? sourceExpression)
    {
        if (!BorrowedLetSuccessorCopyEnabled
            || Environment.GetEnvironmentVariable("GRC_NO_BORROWEDLETNAMEDSUCCESSORCOPY") is not null
            || (sourceExpression is not null && TryDescribeConstructorExpression(sourceExpression, out _, out _, out _))
            || _successorCopyParameterSlots is not { } parameterSlots
            || (!TryCollectSuccessorCells(sourceTemp, parameterSlots, out List<int> cells, countedCallResults: true)
                && !TryCollectBorrowedLetCellsBesideParameter(sourceTemp, parameterSlots, out cells)))
        {
            return;
        }

        foreach (int cell in cells)
        {
            if (DefinitionOf(cell) is not IrInst.AllocAdt { RuntimeManaged: false, Tag: var tag }
                || named.Symbol.Constructors.FirstOrDefault(candidate => GetConstructorTag(candidate) == tag) is not { } constructor)
            {
                continue;
            }

            List<OrdinaryHeapLayoutChild> bindings =
            [
                .. GetOwnedOrdinaryHeapChildren(named, constructor)
                    .Where(child => ConstructionFieldSource(cell, child.Index) is int stored && IsReadOfSlot(stored)),
            ];
            if (bindings.Count > 0 && bindings.TrueForAll(child => LeftToItsBinding(sourceTemp, constructor, child)))
            {
                NameCellCopiedWithoutRelease(cell);
            }
        }
    }

    // The named cell chosen beside the loop's own parameter (`let q = if i % 3 == 0 then st else r in
    // loop(i - 1)(q)`): the parameter's value is counted, so the back edge retains it and copies only
    // the cells beside it (GRC_NO_BORROWEDLETSUCCESSORBESIDEPARAMETER).
    private bool TryCollectBorrowedLetCellsBesideParameter(int sourceTemp, HashSet<int> parameterSlots, out List<int> cells)
    {
        cells = [];
        return Environment.GetEnvironmentVariable("GRC_NO_BORROWEDLETSUCCESSORBESIDEPARAMETER") is null
            && TryCollectCellsBesideParameterArms(sourceTemp, parameterSlots, out cells, out _);
    }

    // The releases are noted by the field alone, and each constructor of the type has its own.
    private bool LeftToItsBinding(int sourceTemp, ConstructorSymbol constructor, OrdinaryHeapLayoutChild child)
        => !_childrenReleasedBySuccessorCopy.Contains((TempNoteScopeKey, sourceTemp, child.Index))
            || NamedSuccessorBorrowsChild(sourceTemp, constructor, child.Index, child.Type);

    private bool IsReadOfSlot(int temp)
        => DefinitionOf(temp) switch
        {
            IrInst.LoadLocal => true,
            IrInst.Borrow borrow => IsReadOfSlot(borrow.SourceTemp),
            _ => false,
        };

    // Called once an arena constructor is copied as the head of a counted list cell, before the
    // retains its construction took are released: a cell that stored borrowed bindings, and no
    // retained value or cell of its own beside them, has none.
    private void NoteBorrowedLetHeadCopy(int constructorTemp)
    {
        if (!BorrowedLetSuccessorCopyEnabled || _tcoCtx is null)
        {
            return;
        }

        bool borrowed = false;
        foreach (IrInst instruction in _inst)
        {
            if (instruction is not IrInst.SetAdtField { Ptr: var ptr, Source: var source } || ptr != constructorTemp)
            {
                continue;
            }

            if (IsDefinedBy<IrInst.Borrow>(source))
            {
                borrowed = true;
            }
            else if (PatternOwnerAggregateDuplicates.Contains(source)
                || ConstructorTransferDuplicates.ContainsKey(source)
                || DefinitionOf(source) is IrInst.AllocAdt or IrInst.RcDup)
            {
                return;
            }
        }

        if (borrowed)
        {
            NameCellCopiedWithoutRelease(constructorTemp);
        }
    }

    private void NameCellCopiedWithoutRelease(int cellTemp)
    {
        if (_inst.FindLast(instruction => instruction is IrInst.AllocAdt { RuntimeManaged: false } cell && cell.Target == cellTemp) is { } allocation)
        {
            _borrowedArgumentCalls.Add(allocation);
        }
    }
}
