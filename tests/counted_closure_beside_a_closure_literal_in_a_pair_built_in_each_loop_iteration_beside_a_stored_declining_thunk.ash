// expect: 400000 2893
// Each loop iteration pairs a counted closure over a fresh list with a closure literal and calls
// both through the pair; the count is read after 1,000 further allocations.
// Beside a used declining thunk.
let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let noise (k: Int) =
    []
    |> build(k)
    |> joinAll("")
    |> Ashes.Text.length

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (u: Unit) -> joinAll("")(xs))

let run2 p =
    match p with
        | (x, y) -> x(Unit) + "/" + y(Unit)

let thunk f x =
    given (_u) -> f(x)

// The thunk's closures are kept in a list that is read later: its label is held by data, so it
// declines every function type it may be.
let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

let recursive loop (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        let q =
            (mk(i % 3 + 1), given (u: Unit) -> "M")
        in
            loop(i - 1)(acc + Ashes.Text.byteLength(run2(q)))

let r = loop(100000)(0)

let count =
    noise(Ashes.Text.byteLength(usedThunk(0)) + 995)

Ashes.Text.fromInt(r) + " " + Ashes.Text.fromInt(count) |> Ashes.IO.print
