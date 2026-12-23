namespace Ashes.Semantics;

// Whether an arena value of a type can be copied onto the reference-counted heap. The head of a cell
// over a counted cell is copied there so that its cell can be counted too (`[run(make), make(1)]`,
// `run f = f(0)`, the first left in the arena, the second counted). A constructor holding a closure
// (`Action(Int -> Int)`) has a copy only once the closure's type is admitted to counted data, and no
// type is in the first lowering of a program, so there the compiler had none to make and gave the
// program up. A head with no such copy stays where it is, and so does its cell
// (GRC_NO_COUNTEDHEADCOPYCHECK).
public sealed partial class Lowering
{
    private bool HeadHasCountedCopy(TypeRef type)
        => Environment.GetEnvironmentVariable("GRC_NO_COUNTEDHEADCOPYCHECK") is not null || HasCountedCopy(type);

    // The cases of EmitRuntimeManagedTcoDeepCopyByCopy that have a copy to make.
    private bool HasCountedCopy(TypeRef type)
    {
        TypeRef value = Prune(type);
        return CanArenaReset(value) || value switch
        {
            TypeRef.TStr or TypeRef.TBytes or TypeRef.TBigInt or TypeRef.TFun => true,
            TypeRef.TList list => TryGetRuntimeManagedListHeadCopy(list.Element, out _) || HasCountedCopy(list.Element),
            TypeRef.TTuple tuple => tuple.Elements.All(HasCountedCopy),
            TypeRef.TNamedType named => CanCopyOutAdt(named, out _)
                || CanRuntimeManageTcoAdt(named)
                || NeedsRuntimeManagedAdtNormalizer(named)
                || IsInlineCopiedContractRecord(named),
            _ => false,
        };
    }
}
