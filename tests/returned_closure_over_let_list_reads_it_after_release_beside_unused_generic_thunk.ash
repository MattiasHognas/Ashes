// expect: item1a0
let recursive build (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else build(n - 1)("item" + Ashes.Text.fromInt(n) :: acc)

let firstOf (xs: List(Str)) =
    match xs with
        | [] -> "none"
        | head :: _ -> head

let recursive noise (n: Int) (acc: Int) =
    if n == 0
    then acc
    else noise(n - 1)(acc + Ashes.Text.byteLength(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz"))

let thunk f x =
    given (_u) -> f(x)

let mkGreeter (n: Int) =
    (let ys = build(n)([])
    in
        given (name: Str) -> firstOf(ys) + name)

let g = mkGreeter(3)

let spent = noise(1000)(0)

Ashes.IO.print(g("a") + Ashes.Text.fromInt(spent - spent))
