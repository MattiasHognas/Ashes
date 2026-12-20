// expect-compile-error: Unknown type name 'B'.
// Type declarations are scoped sequentially, so a constructor field naming a type declared later
// is an unknown name. The error points at the field's constructor in this file, not at the start
// of the first source the compilation reads (the position is pinned by TypeResolutionTests).
type A =
    | A0
    | A1(B)

type B =
    | B0
    | B1(A)

Ashes.IO.print("unreachable")
