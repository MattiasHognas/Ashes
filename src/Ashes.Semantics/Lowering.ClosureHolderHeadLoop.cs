using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// The head of a cell in front of the function's own recursive call (<c>up(e) :: map(rest)</c>),
/// when it is a closure or holds one. The cells are linked in a loop only when each can be counted
/// as it is built; an element still in the arena left the function plain recursion, one native frame
/// per element, and a list of some ten thousand closures overflowed the stack. The counted copy the
/// finished list needed anyway is made before the cell: a counted result is retained, an arena one
/// copied through the normalizers of its closures, which retain what is counted already
/// (<c>GRC_NO_CLOSUREHOLDERHEADLOOP</c>).
/// </summary>
public sealed partial class Lowering
{
    private LoweredValue OwnClosureHolderHeadForTmcCell(bool tmcCandidate, LoweredValueRequest request, LoweredValue head)
    {
        if (!tmcCandidate
            || Environment.GetEnvironmentVariable("GRC_NO_CLOSUREHOLDERHEADLOOP") is not null
            || !GeneralRcEnabled
            || _inCoroutineBody
            || !CanTestRepresentation
            || !request.EmitsRuntime(LoweredValueRuntimeRepresentation.List)
            || IsRuntimeManagedResultTemp(head.Temp)
            || !IsCountableClosureHolder(head.Type))
        {
            return head;
        }

        int ownedTemp = EmitRuntimeManagedTcoDeepCopy(head.Temp, Prune(head.Type));
        MarkRuntimeManagedTemp(ownedTemp, type: Prune(head.Type));
        return CreateLoweredValue(ownedTemp, head.Type);
    }

    // A closure, tuple or constructor whose parts a release knows and whose closures are all of a
    // type admitted to counted data.
    private bool IsCountableClosureHolder(TypeRef type)
    {
        TypeRef holder = Prune(type);
        if (holder is not (TypeRef.TFun or TypeRef.TTuple or TypeRef.TNamedType)
            || ContainsUnresolvedLayoutType(holder, [])
            || HasFreeTypeVariables(holder)
            || !HoldsClosurePart(holder, 0)
            || !HasReleasedParts(holder, 0))
        {
            return false;
        }

        List<TypeRef> functions = [];
        AddFunctionPartTypes(holder, functions, new HashSet<string>(StringComparer.Ordinal));
        return functions.TrueForAll(IsClosureDataAdmissible) && CanRuntimeManageTcoListElement(holder);
    }
}
