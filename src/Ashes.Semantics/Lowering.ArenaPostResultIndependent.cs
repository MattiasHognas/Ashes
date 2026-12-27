namespace Ashes.Semantics;

// An arena post whose result may hold a part of a counted value it reads (a list answered from the
// operation's argument, where the handle's value is a list). The reference the arm took for the
// post would have to stay with the result, and the fold releases nothing a result points at. A
// result the post owns as a reference-counted value holds references of its own to every part it
// reaches, so the post's reference is given back behind it. Any other result of a type the deep
// copy copies completely is copied into the arena first, which leaves it no part of the value; a
// result of another type keeps the reference (GRC_NO_ARENAPOSTRESULTINDEPENDENT).
public sealed partial class Lowering
{
    private bool TryMakeArenaPostResultIndependent(ref int resultTemp, TypeRef resultType)
    {
        if (!RuleSwitches.ARENAPOSTRESULTINDEPENDENT)
        {
            return false;
        }

        if (OwnsRuntimeManagedHandleValue(resultTemp))
        {
            return true;
        }

        if (ContainsUnresolvedLayoutType(resultType, []) || !EmitDeepCopyIsComplete(resultType))
        {
            return false;
        }

        resultTemp = EmitDeepCopy(resultTemp, resultType);
        return true;
    }
}
