// The arena closure g reads ys after the let ends: ys is kept, 6 cells stay live at exit (sound, a leak).
// expect: item1!7z0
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

let suffix = "!" + Ashes.Text.fromInt(7)

let decorate (s: Str) = s + suffix

let g =
    (let ys = build(3)([])
    in
        given (name: Str) ->
            decorate(firstOf(ys)) + name)

let spent = noise(1000)(0)

Ashes.IO.print(g("z") + Ashes.Text.fromInt(spent - spent))
