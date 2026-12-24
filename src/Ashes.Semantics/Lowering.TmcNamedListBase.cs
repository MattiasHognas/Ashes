namespace Ashes.Semantics;

/// <summary>
/// The base case of a tail-modulo-cons producer over a list of a constructor type the ownership
/// contract does not admit (`Read(Int, Int) | Skip`, say): the spine's cells are reference-counted
/// all the same, and the close-out copies the base-case list onto the counted heap when it becomes
/// the last cell's tail. The other branch of the close-out (no cell built) returned the arena literal
/// itself, so the joined result was reported arena and the caller never released the counted spine
/// of a run that did build cells: every cell of every call stayed behind.
///
/// That branch now copies the base-case list as the tail does, so both branches leave an owned
/// counted list and the result is reported so.
/// </summary>
public sealed partial class Lowering
{
    private bool IsTmcNamedListBaseElement(TypeRef element)
        => Environment.GetEnvironmentVariable("GRC_NO_TMCNAMEDLISTBASE") is null
            && Prune(element) is TypeRef.TNamedType named
            && !ContainsUnresolvedLayoutType(named, []);

    // The same for a list of tuples holding closures whose types are admitted to counted data
    // (`up(e) :: append(rest)(ys)`, `up` returning a closure and a number). Reported arena, the
    // finished spine was retained at the return like a list the function only borrows, and its first
    // cell kept a reference nobody released (GRC_NO_TMCCLOSURELISTBASE).
    private bool IsTmcClosureListBaseElement(TypeRef element)
    {
        TypeRef pruned = Prune(element);
        if (Environment.GetEnvironmentVariable("GRC_NO_TMCCLOSURELISTBASE") is not null
            || !(pruned is TypeRef.TFun or TypeRef.TTuple || IsTmcNestedListBaseElement(pruned))
            || ContainsUnresolvedLayoutType(pruned, [])
            || !HoldsClosurePart(pruned, 0))
        {
            return false;
        }

        List<TypeRef> functions = [];
        AddFunctionPartTypes(pruned, functions, new HashSet<string>(StringComparer.Ordinal));
        return functions.TrueForAll(IsClosureTypeAdmitted) && CanRuntimeManageTcoListElement(pruned);
    }

    // The same for a list of lists of closures (`st :: loop(i + 1)(n)(mk(i))`, whose last arm
    // answers `[st]`) (GRC_NO_TMCNESTEDCLOSURELISTBASE).
    private static bool IsTmcNestedListBaseElement(TypeRef element)
        => element is TypeRef.TList
            && Environment.GetEnvironmentVariable("GRC_NO_TMCNESTEDCLOSURELISTBASE") is null;
}
