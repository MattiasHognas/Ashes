// expect: used! 12345 12345. 12345.. 12................................................................................................... | 12345 12345. 12345.. 12................................................................................................... | 4 | 2893
// A loop that never names its parameter `a` (every iteration replaces it) is handed a fresh
// counted closure for it, and a plain function that never names its first parameter is handed a
// fresh list: the parameter borrows and nothing holds the argument, so the caller releases it.
// The loop parks a fresh closure each iteration and hands on a wrapper over `b` or a literal,
// neither of which can hold a parked closure, so each parked closure is released at the back
// edge. Loops of 0, 1, 2 and 100,000 iterations, each result read twice after 1,000 further
// allocations.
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

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let same x = x

let noise (k: Int) =
    []
    |> build(k)
    |> joinAll("")
    |> Ashes.Text.length

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (u: Unit) -> joinAll("")(xs))

let recursive deep (i: Int) (a: Unit -> Str) (b: Unit -> Str) =
    if i <= 0
    then b
    else
        let next =
            i % 5 + 1
            |> mk
            |> same
        in
            if i % 100 == 0
            then
                deep(i - 1)(next)(given (u: Unit) -> "12")
            else
                deep(i - 1)(next)(given (u: Unit) -> b(u) + ".")

let ignoreFirst (_unused: List(Str)) (n: Int) = n + 1

let results =
    [5
    |> mk
    |> deep(0)(mk(5)), 5
    |> mk
    |> deep(1)(mk(5)), 5
    |> mk
    |> deep(2)(mk(5)), 5
    |> mk
    |> deep(100000)(mk(5))]

let counted =
    []
    |> build(1000)
    |> ignoreFirst
    |> (given (f) -> f(3))

let spare = noise(1000)

let shown =
    results
    |> Ashes.Collection.List.map(given (r) -> r(Unit))
    |> Ashes.Text.join(" ")

let again =
    results
    |> Ashes.Collection.List.map(given (r) -> r(Unit))
    |> Ashes.Text.join(" ")

usedThunk(0) + " " + shown + " | " + again + " | " + Ashes.Text.fromInt(counted) + " | " + Ashes.Text.fromInt(spare) |> Ashes.IO.print
