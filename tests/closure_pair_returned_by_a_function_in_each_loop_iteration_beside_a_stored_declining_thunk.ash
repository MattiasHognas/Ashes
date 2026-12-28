// expect: 8691000 used!
// Each iteration calls a function that returns a pair holding a counted closure fresh from a call and
// calls the closures after 1,000 further allocations.
// Beside a stored declining thunk.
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

let pairOf (n: Int) =
    (mk(n), given (u: Unit) -> "M")

let recursive loop (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        let q = pairOf(i % 3 + 1)
        in
            let z = noise(1000)
            in
                loop(i - 1)(acc + z + Ashes.Text.byteLength(run2(q)))

Ashes.Text.fromInt(loop(3000)(0)) + " " + usedThunk(0) |> Ashes.IO.print
