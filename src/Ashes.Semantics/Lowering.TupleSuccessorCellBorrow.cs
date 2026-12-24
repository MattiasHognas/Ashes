using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A cell in a tuple successor that stores a name matched out of the loop's parameter
/// (<c>loop(i + 1)(((match st with | Fn(s, f) -> Fn(f(Unit), f)), tx(i)))</c>). The back edge's copy
/// of the tuple takes references of its own to all the cell stores and releases only what the
/// construction took. Lifetime placement, seeing a call's text copied in the same function, took the
/// cell for one whose copy releases its children and made the store of <c>f</c> retain it: the closure
/// was left behind on every round. The parameter's value holds <c>f</c> until the copy is done. A cell
/// that goes nowhere but into the tuple, and whose every stored name is such a part, is named to
/// placement as a cell copied without a release (<c>GRC_NO_TUPLESUCCESSORCELLBORROW</c>).
/// </summary>
public sealed partial class Lowering
{
    private void NameCellsBorrowingInTupleSuccessor(int sourceTemp, TypeRef.TTuple tuple, Expr.TupleLit? literal)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_TUPLESUCCESSORCELLBORROW") is not null
            || _resolvingBackEdgeLoop is not { } loop)
        {
            return;
        }

        HashSet<int> parameterSlots = [.. loop.ParamSlots];
        List<int> tuples = [sourceTemp];
        if (literal is null
            && (!ReachedOnlyByCellsOfOneHolder(sourceTemp, loop, _ => true)
                || !TryCollectSuccessorCells(sourceTemp, parameterSlots, out tuples)))
        {
            return;
        }

        NameCellsBorrowingInTuples(tuples, tuple, loop);
    }

    // The elements of the tuples a successor may be, and those of the tuples written in them.
    private void NameCellsBorrowingInTuples(List<int> tuples, TypeRef.TTuple tuple, TcoContext loop)
    {
        for (int index = 0; index < tuple.Elements.Count; index++)
        {
            TypeRef type = Prune(tuple.Elements[index]);
            if (type is not (TypeRef.TNamedType or TypeRef.TTuple))
            {
                continue;
            }

            foreach (int built in tuples)
            {
                if (ConstructionWordSource(built, index * 8) is not int stored
                    || !ReachedOnlyByCellsOfOneHolder(stored, loop, _ => true)
                    || !TryCollectSuccessorCells(stored, [.. loop.ParamSlots], out List<int> cells))
                {
                    continue;
                }

                if (type is TypeRef.TTuple inner)
                {
                    NameCellsBorrowingInTuples(cells, inner, loop);
                }
                else if (type is TypeRef.TNamedType named)
                {
                    cells.FindAll(cell => StoresOnlyBorrowedParameterParts(cell, named, loop)).ForEach(NameCellCopiedWithoutRelease);
                }
            }
        }
    }

    // Every name the cell stores is a part of a parameter's value, and none was released behind the
    // copy as a reference of the cell's own.
    private bool StoresOnlyBorrowedParameterParts(int cell, TypeRef.TNamedType named, TcoContext loop)
    {
        if (DefinitionOf(cell) is not IrInst.AllocAdt { RuntimeManaged: false, Tag: var tag }
            || named.Symbol.Constructors.FirstOrDefault(candidate => GetConstructorTag(candidate) == tag) is not { } constructor)
        {
            return false;
        }

        List<OrdinaryHeapLayoutChild> bindings =
        [
            .. GetOwnedOrdinaryHeapChildren(named, constructor)
                .Where(child => ConstructionFieldSource(cell, child.Index) is int stored && IsReadOfSlot(stored)),
        ];
        return bindings.Count > 0
            && bindings.TrueForAll(child => !CellOwnsChild(cell, child, loop)
                && (IsHeldByOwnedSlot(ConstructionFieldSource(cell, child.Index)!.Value, loop)
                    || IsPartOfParameterValue(ConstructionFieldSource(cell, child.Index)!.Value, [.. loop.ParamSlots], [])));
    }

    // Read, through any number of fields and pattern slots, out of a value a parameter's slot holds.
    private bool IsPartOfParameterValue(int temp, HashSet<int> parameterSlots, HashSet<int> visited)
    {
        if (!visited.Add(temp))
        {
            return true;
        }

        switch (DefinitionOf(temp))
        {
            case IrInst.Borrow borrow:
                return IsPartOfParameterValue(borrow.SourceTemp, parameterSlots, visited);
            case IrInst.RcDup duplicate:
                return IsPartOfParameterValue(duplicate.SourceTemp, parameterSlots, visited);
            case IrInst.GetAdtField field:
                return IsPartOfParameterValue(field.Ptr, parameterSlots, visited);
            case IrInst.LoadMemOffset word:
                return IsPartOfParameterValue(word.BasePtr, parameterSlots, visited);
            case IrInst.LoadLocal load when parameterSlots.Contains(load.Slot):
                return true;
            case IrInst.LoadLocal load:
                List<int> sources = [.. _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == load.Slot).Select(store => store.Source)];
                return sources.Count > 0 && sources.TrueForAll(source => IsPartOfParameterValue(source, parameterSlots, visited));
            default:
                return false;
        }
    }
}
