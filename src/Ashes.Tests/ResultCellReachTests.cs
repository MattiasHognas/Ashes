using Ashes.Semantics;
using Shouldly;

namespace Ashes.Tests;

/// <summary>
/// The arena cells a loop's result may be read from, where a local slot is stored from a read of
/// itself: each shape has to settle instead of being followed round and round.
/// </summary>
public sealed class ResultCellReachTests
{
    private const int ParameterSlot = 1;
    private const int WalkSlot = 2;

    // [text] :: nil in cells 11 and 12: cell 11 holds 21 and cell 12, cell 12 holds 22 and nil (23).
    private static readonly IrInst[] TwoCells =
    [
        new IrInst.LoadConstInt(23, 0),
        new IrInst.LoadLocal(5, ParameterSlot),
        new IrInst.LoadMemOffset(21, 5, 0),
        new IrInst.LoadConstInt(22, 7),
        new IrInst.Alloc(12, 16),
        new IrInst.StoreMemOffset(12, 0, 22),
        new IrInst.StoreMemOffset(12, 8, 23),
        new IrInst.Alloc(11, 16),
        new IrInst.StoreMemOffset(11, 0, 21),
        new IrInst.StoreMemOffset(11, 8, 12),
    ];

    [Test]
    public void Slot_walked_down_a_list_reaches_every_cell_of_it()
    {
        Lowering.ResultCellReach reach = Reach([
            .. TwoCells,
            new IrInst.StoreLocal(WalkSlot, 11),
            new IrInst.LoadLocal(30, WalkSlot),
            new IrInst.LoadMemOffset(31, 30, 8),
            new IrInst.StoreLocal(WalkSlot, 31),
            new IrInst.LoadLocal(32, WalkSlot),
        ]);

        reach.CellsHeldBy([32]).ShouldBe([11, 12], ignoreOrder: true);
        reach.CellsHeldBy([31]).ShouldBe([12]);
    }

    [Test]
    public void Head_read_through_a_walked_slot_is_known_for_a_part_of_the_parameter()
    {
        Lowering.ResultCellReach reach = Reach([
            .. TwoCells,
            new IrInst.StoreLocal(WalkSlot, 5),
            new IrInst.LoadLocal(30, WalkSlot),
            new IrInst.LoadMemOffset(31, 30, 8),
            new IrInst.StoreLocal(WalkSlot, 31),
            new IrInst.LoadMemOffset(33, 30, 0),
        ]);

        reach.ReadsPartOf(33, [ParameterSlot]).ShouldBeTrue();
        reach.ReadsPartOf(22, [ParameterSlot]).ShouldBeFalse();
        reach.CellsHeldBy([33]).ShouldBeEmpty();
    }

    [Test]
    public void Cell_built_over_the_slot_it_is_stored_into_settles()
    {
        Lowering.ResultCellReach reach = Reach([
            .. TwoCells,
            new IrInst.StoreLocal(WalkSlot, 11),
            new IrInst.LoadLocal(30, WalkSlot),
            new IrInst.Alloc(40, 16),
            new IrInst.StoreMemOffset(40, 0, 21),
            new IrInst.StoreMemOffset(40, 8, 30),
            new IrInst.StoreLocal(WalkSlot, 40),
            new IrInst.LoadMemOffset(41, 40, 8),
        ]);

        reach.CellsHeldBy([41]).ShouldBe([11, 12, 40], ignoreOrder: true);
    }

    private static Lowering.ResultCellReach Reach(List<IrInst> instructions) => new(instructions, [ParameterSlot]);
}
