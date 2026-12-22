// expect: 500000 2893 used!
// Each loop iteration matches a pair of two counted closures fresh from calls, one capturing a
// counted closure over a fresh list; the count is read after 1,000 further allocations.
// Beside a stored declining thunk: the pair stays in the arena and stores arena copies.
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

let wrap (n: Int) =
    (let inner = mk(n)
    in
        given (u: Unit) -> inner(Unit) + "+")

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
        match (wrap(i % 3 + 1), mk(2)) with
            | (a, b) -> loop(i - 1)(acc + Ashes.Text.byteLength(a(Unit) + b(Unit)))

let r = loop(100000)(0)

let count = noise(1000)

Ashes.Text.fromInt(r) + " " + Ashes.Text.fromInt(count) + " " + usedThunk(0) |> Ashes.IO.print
