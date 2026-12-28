// expect: 4028000 3893 5
// A function builds a list, binds two closures over it and returns them in a pair. Both are
// counted, so the pair owns them, and the caller's match releases the pair, both closures and
// the list each iteration.
// Beside them a thunk is kept and used, so its function type is declined from counted data.
let recursive build (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else build(n - 1)("j" + Ashes.Text.fromInt(n) :: acc)

let recursive lengths (xs: List(Str)) (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> lengths(rest)(acc + Ashes.Text.byteLength(x))

let recursive noise (n: Int) (acc: Int) =
    if n == 0
    then acc
    else noise(n - 1)(acc + Ashes.Text.byteLength("n" + Ashes.Text.fromInt(n)))

let mk (i: Int) =
    (let xs = build(i % 5 + 1)([])
    in
        let f =
            given (k: Int) -> lengths(xs)(k)
        in
            let g =
                given (k: Int) -> lengths(xs)(k + 1)
            in (f, g))

let recursive loop (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        match mk(i) with
            | (f, g) -> loop(i - 1)(acc + f(i) + g(i))

let total = loop(2000)(0)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let usedLength =
    Unit
    |> usedThunk
    |> Ashes.Text.byteLength

Ashes.IO.print(Ashes.Text.fromInt(total) + " " + Ashes.Text.fromInt(noise(1000)(0)) + " " + Ashes.Text.fromInt(usedLength))
