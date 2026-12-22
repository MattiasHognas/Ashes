// expect: w7z 3893 5
// A loop that rebuilds its closure parameter on every iteration runs no iteration and returns the caller's
// closure, which captures a let-bound string of the caller, called after 1,000 further allocations and
// after the string's scope ended.
// Beside a used declining helper, which keeps the closure type out of reference-counted data.
type Pair =
    | a: Int
    | b: Str

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let recursive go (i: Int) (f: Unit -> Str) =
    if i <= 0
    then f
    else
        go(i - 1)(given (u: Unit) -> "s" + Ashes.Text.fromInt(i))

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let kept =
    (let w = "w" + Ashes.Text.fromInt(7)
    in
        go(0)(given (u: Unit) -> w + "z"))

let recursive noise (n: Int) (acc: Int) =
    if n == 0
    then acc
    else noise(n - 1)(acc + Ashes.Text.byteLength("n" + Ashes.Text.fromInt(n)))

let total = noise(1000)(0)

Ashes.IO.print(kept(Unit) + " " + Ashes.Text.fromInt(total) + " " + Ashes.Text.fromInt(Unit
|> usedThunk
|> Ashes.Text.byteLength))
