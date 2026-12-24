namespace Ashes.Semantics;

// A function returning a constructor it built on the reference-counted heap, of a type with several
// constructors and no place in the contract (`type Box = | Box(Str) | Empty`, `let boxOf n =
// Box("b" + Text.fromInt(n))`). A caller that names it knows the result is its own. Called through a
// function that cannot name it (`let apply f x = f(x)`, `apply(boxOf)(v)`), the caller asks for the
// whole result, the request reaches the function that built the cell, and nothing answered: the
// caller took the cell for an arena value and it stayed behind with its fields. Asked, the function
// says it handed the cell over, as one building a constructor with a function field does. A caller
// that knows the result owned without asking does not ask, and one that reads the closure's header
// keeps no second reference (GRC_NO_OWNEDCELLANSWER).
public sealed partial class Lowering
{
    private bool AnswersForOwnedCell(TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_OWNEDCELLANSWER") is null
            && TakesWrappedOwnFieldResult(resultType)
            && IsWrappedOwnFieldType(resultType);

    private static bool AnsweredCellArenaCopyEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_ANSWEREDCELLARENACOPY") is null;

    // Unlike a constructor with a function field, such a cell (`Some(h)`, `Node(h)(t)`) can have an
    // arena copy, which the return makes for a caller asking for an arena result, releasing the
    // counted cell right behind it. A caller collecting owners beside that request was given the
    // released cell as one more owner and released it again. No owner is pushed for a result copied
    // so, and a cell answered for in the mask stays counted, as a counted list does
    // (GRC_NO_ANSWEREDCELLARENACOPY).
    private bool NoteAnsweredCellWithArenaCopy(int resultTemp, TypeRef resultType)
    {
        if (!AnsweredCellArenaCopyEnabled
            || !IsRuntimeManagedResultTemp(resultTemp)
            || !CanNormalizeRuntimeManagedResultIntoArena(resultType))
        {
            return false;
        }

        _answeredCountedListBody = _inst;
        return true;
    }
}
