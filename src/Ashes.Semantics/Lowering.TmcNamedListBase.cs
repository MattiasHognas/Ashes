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
}
