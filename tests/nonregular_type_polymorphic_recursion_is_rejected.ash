// expect-compile-error: Occurs check failed (recursive type).
type T(a) =
    | L(a)
    | N(T(List(a)))

let recursive depth t =
    match t with
        | L(_) -> 0
        | N(inner) -> 1 + depth(inner)

N(L([1]))
|> depth
|> Ashes.Text.fromInt
|> Ashes.IO.print
