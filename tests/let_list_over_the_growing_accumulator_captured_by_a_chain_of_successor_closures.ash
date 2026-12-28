// expect: 1
// A chain of successor closures, each over the previous one and over a let-bound list consed onto
// the loop's growing accumulator, run for 20,000 iterations: the list shares the accumulator's cells,
// so a copy of it per iteration would make the loop quadratic in memory.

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

Unit
|> g
|> Ashes.Text.byteLength
|> Ashes.Text.fromInt
|> Ashes.IO.print
