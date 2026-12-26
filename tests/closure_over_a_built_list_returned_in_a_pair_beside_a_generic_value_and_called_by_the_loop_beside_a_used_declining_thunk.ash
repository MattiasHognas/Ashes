// expect: 4014000 3893 5
// Beside a used thunk whose closure type the closure data gate declines.
// A generic function builds a list, binds a closure over it and returns it in a pair beside its
// argument of unresolved type, so the pair is an arena cell. The caller copying the pair out asks
// for the closure: the function replaces it by its counted copy, releases the list behind it and
// hands the copy over, and the caller releases the pair, the closure and the list each iteration.
type Person =
    | name: Str
    | age: Int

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

let mk (i: Int) (x: a) =
    (let xs = build(i % 5 + 1)([])
    in
        let f =
            given (k: Int) -> lengths(xs)(k)
        in (f, x))

let recursive loop (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        match mk(i)(i) with
            | (f, n) -> loop(i - 1)(acc + f(i) + n)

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
