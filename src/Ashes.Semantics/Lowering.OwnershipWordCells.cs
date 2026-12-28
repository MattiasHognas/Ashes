namespace Ashes.Semantics;

/// <summary>
/// The hidden ownership word of a call holds request bits and the address of one cell the callee may
/// answer into: a cell of this function's own, or the one its own caller passed. The word is composed
/// in several places, each joining what it asks for to what the call already passes, and two different
/// addresses joined are an address no cell has, which the callee reads. A debug build looks at every
/// call of the lowered program and asserts that at most one cell reaches its word.
/// </summary>
public sealed partial class Lowering
{
    // Stands for the cell of this function's own caller, whose address comes out of its own word.
    private const int CallersCell = -1;

    [System.Diagnostics.Conditional("DEBUG")]
    private static void AssertOneCellPerOwnershipWord(IrProgram program)
    {
        foreach (IrFunction function in program.Functions.Append(program.EntryFunction))
        {
            Dictionary<int, IrInst> definitions = [];
            Dictionary<int, List<int>> stores = [];
            foreach (IrInst instruction in function.Instructions)
            {
                switch (instruction)
                {
                    case IrInst.Alloc alloc: definitions[alloc.Target] = alloc; break;
                    case IrInst.AllocStack alloc: definitions[alloc.Target] = alloc; break;
                    case IrInst.LoadConstInt constant: definitions[constant.Target] = constant; break;
                    case IrInst.LoadArgumentOwnership word: definitions[word.Target] = word; break;
                    case IrInst.OrInt joined: definitions[joined.Target] = joined; break;
                    case IrInst.AndInt masked: definitions[masked.Target] = masked; break;
                    case IrInst.MulInt product: definitions[product.Target] = product; break;
                    case IrInst.LoadLocal load: definitions[load.Target] = load; break;
                    case IrInst.StoreLocal store:
                        if (!stores.TryGetValue(store.Slot, out List<int>? sources))
                        {
                            stores[store.Slot] = sources = [];
                        }

                        sources.Add(store.Source);
                        break;
                }
            }

            foreach (IrInst.CallClosure call in function.Instructions.OfType<IrInst.CallClosure>())
            {
                HashSet<int> cells = CellsJoinedInto(call.RuntimeManagedArgumentFlagTemp, definitions, stores, depth: 0);
                System.Diagnostics.Debug.Assert(cells.Count <= 1, $"the ownership word of the call into temp {call.Target} of {function.Label} joins the addresses of {cells.Count} cells");
            }
        }
    }

    private static HashSet<int> CellsJoinedInto(int temp, Dictionary<int, IrInst> definitions, Dictionary<int, List<int>> stores, int depth)
    {
        if (temp < 0 || depth > 32 || !definitions.TryGetValue(temp, out IrInst? definition))
        {
            return [];
        }

        HashSet<int> Of(int part) => CellsJoinedInto(part, definitions, stores, depth + 1);
        bool ClearsAddress(int part) => definitions.TryGetValue(part, out IrInst? mask)
            && mask is IrInst.LoadConstInt constant
            && (constant.Value & TupleResultPartsMaskAddressBits) == 0;
        return definition switch
        {
            IrInst.Alloc or IrInst.AllocStack => [temp],
            IrInst.LoadArgumentOwnership => [CallersCell],
            IrInst.AndInt masked when ClearsAddress(masked.Left) || ClearsAddress(masked.Right) => [],
            IrInst.AndInt masked => [.. Of(masked.Left), .. Of(masked.Right)],
            IrInst.OrInt joined => [.. Of(joined.Left), .. Of(joined.Right)],
            IrInst.MulInt product => [.. Of(product.Left), .. Of(product.Right)],
            // The stores are alternatives, not joined with one another.
            IrInst.LoadLocal load when stores.TryGetValue(load.Slot, out List<int>? sources) => sources.Select(Of).MaxBy(cells => cells.Count) ?? [],
            _ => [],
        };
    }
}
