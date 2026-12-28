// expect: used! 500000 7 15 22 10184 15 | 500000 7 15 22 10184 15 1000
// A loop hands a fresh closure to a call and keeps the pair the call makes of it. The pair stays in
// the arena when the function type is declined and borrows the closure, so the closures the loop
// handed out go to its caller with the result and are released once that is done. Loops of 0, 1, 2
// and 100,000 iterations, one leaving early and one keeping only the last pair, each result read
// twice after 1,000 further allocations.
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

let recursive build (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else build(n - 1)("j" + Ashes.Text.fromInt(n) :: acc)

let recursive lengths (xs: List(Str)) (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> lengths(rest)(acc + Ashes.Text.byteLength(x))

let maker (i: Int) =
    (let xs = build(i % 3 + 1)([])
    in
        given (k: Int) -> lengths(xs)(k))

let store f = (f(0), 1)

let named (own: Int -> Int) =
    given (_z: Int) -> own

let recursive keep (i: Int) acc =
    if i <= 0
    then acc
    else
        keep(i - 1)(store(i
        |> maker
        |> named) :: acc)

let recursive keepSome (i: Int) acc =
    if i <= 0
    then acc
    else
        if i % 7 == 6
        then
            store(i
            |> maker
            |> named) :: acc
        else
            if i % 2 == 0
            then keepSome(i - 1)(acc)
            else
                keepSome(i - 1)(store(i
                |> maker
                |> named) :: acc)

let recursive lastOf (i: Int) (last: (Int -> Int, Int)) =
    if i <= 0
    then last
    else
        i
        |> maker
        |> named
        |> store
        |> lastOf(i - 1)

let recursive total ps (acc: Int) =
    match ps with
        | [] -> acc
        | (g, n) :: rest -> total(rest)(acc + g(n))

let first ps =
    match ps with
        | [] ->
            1
            |> maker
            |> named
            |> store
        | p :: _ -> p

let measure (n: Int) =
    total(keep(n)([]))(0) + total(keepSome(n)([]))(0) + total([2
    |> maker
    |> named
    |> store
    |> lastOf(n)])(0)

let recursive rounds (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        rounds(i - 1)(acc + measure(i % 9) + Ashes.Collection.List.length(keep(i % 4)([])))

let kept = keep(100000)([])

let one =
    []
    |> keep(3)
    |> first

let none =
    []
    |> keep(0)
    |> first

let noise =
    []
    |> build(1000)
    |> Ashes.Collection.List.length

let show u =
    Ashes.Text.fromInt(total(kept)(0)) + " " + Ashes.Text.fromInt(measure(0)) + " " + Ashes.Text.fromInt(measure(1)) + " " + Ashes.Text.fromInt(measure(2)) + " " + Ashes.Text.fromInt(rounds(300)(0)) + " " + Ashes.Text.fromInt(total([one, none, one])(0))

Ashes.IO.print(usedThunk(0) + " " + show(Unit) + " | " + show(Unit) + " " + Ashes.Text.fromInt(noise))
