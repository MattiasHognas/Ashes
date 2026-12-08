using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// The head duplicate of an arena successor cell over an arena-placed loop. A tail self-call
/// argument consing a pattern-bound string onto an arena parameter
/// (`name :: more -> sccs(order)(more)(name :: component)(components)`) built an arena cell that took
/// the pattern owner's duplicate of its head. A string is protected even when its root parameter
/// stays in the arena, so the duplicate became a retain, and an arena cell releases nothing: every
/// iteration left one reference behind.
///
/// Where the binding's root parameter and the parameter the cell becomes both stay in the arena,
/// the cell borrows its head as the root's own arena cells do: the root's cells hold no reference
/// either, so the string's owner is outside the loop and outlives every arena cell the loop builds
/// over it, and the result leaves the loop through the boundary copy that takes references of its
/// own. The duplicate stays an unplaced marker.
/// </summary>
public sealed partial class Lowering
{
    private static bool ArenaSuccessorCellBorrowEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_ARENASUCCESSORCELLBORROW") is null;

    // The tail self-call argument being lowered (LowerTcoArgumentForSlot).
    private Expr? _tcoArgumentExpression;

    // Per function: the pattern-owner duplicates an arena successor cell took of its head, with the
    // loop parameter slot the cell becomes.
    private readonly Dictionary<object, Dictionary<int, int>> _arenaSuccessorCellDuplicatesByFunction =
        new(ReferenceEqualityComparer.Instance);

    private Dictionary<int, int> ArenaSuccessorCellDuplicates
    {
        get
        {
            if (!_arenaSuccessorCellDuplicatesByFunction.TryGetValue(_tempOwnershipFacts, out Dictionary<int, int>? duplicates))
            {
                duplicates = [];
                _arenaSuccessorCellDuplicatesByFunction[_tempOwnershipFacts] = duplicates;
            }

            return duplicates;
        }
    }

    private void RecordArenaSuccessorCellHeadDuplicate(Expr.Cons cons, int cellTemp, int headDuplicate)
    {
        if (headDuplicate < 0
            || !ArenaSuccessorCellBorrowEnabled
            || !GeneralRcEnabled
            || _tcoArgumentDestination is not (TcoContext loop, int slot)
            || !ReferenceEquals(_tcoCtx, loop)
            || _tcoArgumentExpression is null
            || !ReferenceEquals(StripOrSelf(_tcoArgumentExpression), cons)
            || _callArgumentRetainFrame is not null
            || IsRuntimeManagedResultTemp(cellTemp)
            || DefinitionOf(cellTemp) is not IrInst.Alloc { RuntimeManaged: false }
            || DefinitionOf(headDuplicate) is not IrInst.RcDup { RuntimeManaged: false })
        {
            return;
        }

        ArenaSuccessorCellDuplicates[headDuplicate] = slot;
    }

    // True when a pattern owner's duplicate is an arena successor cell's head that stays a borrow:
    // the owner's root parameter and the cell's parameter both ended up in the arena.
    private bool ArenaSuccessorCellBorrowsDuplicate(TcoContext tco, PatternBindingPlacementSite site, int duplicateTemp)
        => site.RootParameterSlot >= 0
            && !tco.IsRuntimeManagedSlot(site.RootParameterSlot)
            && !site.HeldByReferenceCountedTuple
            && ArenaSuccessorCellDuplicates.TryGetValue(duplicateTemp, out int slot)
            && !tco.IsRuntimeManagedSlot(slot);
}
