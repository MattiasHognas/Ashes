namespace Ashes.Semantics;

/// <summary>
/// A counted tuple with a list nothing names the element of beside parts of known types
/// (<c>(k, s, [])</c>) has no complete copy by its type, so a function returning one left a request
/// for an arena result unanswered: the caller, a generic body applying the function it was handed
/// (<c>f(1) :: gwalk(rest)(acc)</c>), stored a counted tuple nobody releases. An empty list has
/// nothing to copy whatever its element is. The request is answered where every such list is empty
/// when the function returns, the other parts being copied and released by their types; a list with
/// elements leaves it unanswered as before (<c>GRC_NO_REQUESTEDTUPLEWITHOPENLIST</c>).
/// </summary>
public sealed partial class Lowering
{
    // The tuple's type with each open list taken for a list of scalars, which is what an empty list
    // copies and releases like; null for a type without such a part.
    private TypeRef? RequestedTupleWithEmptyOpenLists(TypeRef resultType)
        => System.Environment.GetEnvironmentVariable("GRC_NO_REQUESTEDTUPLEWITHOPENLIST") is null
            && Prune(resultType) is TypeRef.TTuple tuple
            && tuple.Elements.Any(IsListOfOpenElement)
                ? new TypeRef.TTuple([.. tuple.Elements.Select(element => IsListOfOpenElement(element) ? new TypeRef.TList(new TypeRef.TInt()) : element)])
                : null;

    private void EmitSkipUnlessOpenListsEmpty(int resultTemp, TypeRef resultType, string skipLabel)
    {
        if (Prune(resultType) is not TypeRef.TTuple tuple)
        {
            return;
        }

        for (int index = 0; index < tuple.Elements.Count; index++)
        {
            if (!IsListOfOpenElement(tuple.Elements[index]))
            {
                continue;
            }

            int listTemp = NewTemp();
            Emit(new IrInst.LoadMemOffset(listTemp, resultTemp, index * 8));
            int emptyTemp = NewTemp();
            Emit(new IrInst.LoadConstInt(emptyTemp, 0));
            int isEmptyTemp = NewTemp();
            Emit(new IrInst.CmpIntEq(isEmptyTemp, listTemp, emptyTemp));
            Emit(new IrInst.JumpIfFalse(isEmptyTemp, skipLabel));
        }
    }
}
