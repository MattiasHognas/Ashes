// expect: lit3Q 0 2 2893
// A loop hands a fresh closure to its next iteration and returns its closure parameter: when no
// back edge runs the result is the closure the caller built in the argument of the call, kept in a
// `let` and run after 1,000 further allocations, beside the results of one and of three iterations.
// Beside a used declining thunk.
let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let same x = x

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let noise (k: Int) =
    []
    |> build(k)
    |> joinAll("")
    |> Ashes.Text.length

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (u: Unit) -> joinAll("")(xs))

let recursive g (i: Int) (b: Unit -> Str) =
    if i <= 0
    then b
    else
        g(i - 1)(given (u: Unit) -> Ashes.Text.fromInt(i - 1))

let lit =
    "lit" + Ashes.Text.fromInt(noise(3))

let none =
    g(0)(given (u: Unit) -> lit + "Q")

let one =
    g(1)(given (u: Unit) -> lit + "R")

let three =
    g(3)(given (u: Unit) -> lit + "S")

let count =
    noise(Ashes.Text.byteLength(usedThunk(0)) + 995)

none(Unit) + " " + one(Unit) + " " + Ashes.Text.fromInt(Ashes.Text.length(three(Unit)) + 1) + " " + Ashes.Text.fromInt(count) |> Ashes.IO.print
