// expect: 6
// The chain of successor closures over a let-bound list consed onto the growing accumulator, beside
// a used declining thunk, run for 20,000 iterations: the list is never copied per iteration.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let usedLength =
    Unit
    |> usedThunk
    |> Ashes.Text.byteLength

let headLength (xs: List(Str)) =
    match xs with
        | [] -> 0
        | x :: _ -> Ashes.Text.byteLength(x)

let push (x: Str) (xs: List(Str)) = x :: xs

let recursive drive (acc: List(Str)) (f: Unit -> Str) (i: Int) =
    if i == 0
    then f
    else
        let xs = push("r" + Ashes.Text.fromInt(i))(acc)
        in
            drive("s" + Ashes.Text.fromInt(i) :: acc)(given (u: Unit) ->
                Ashes.Text.fromInt(headLength(xs) % 3 + Ashes.Text.byteLength(f(u)) % 7))(i - 1)

let g =
    drive([])(given (u: Unit) -> "z")(20000)

Ashes.Text.byteLength(g(Unit)) + usedLength
|> Ashes.Text.fromInt
|> Ashes.IO.print
