// expect: 3500 9500 k12345 2893used!
// A let names the closure a function parameter returns and applies it once. The closure is made by
// the arms of a match, or outlives the call and is applied again after it and 1,000 further
// allocations.
// Beside a stored declining thunk.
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

let noise (k: Int) =
    []
    |> build(k)
    |> joinAll("")
    |> Ashes.Text.length

let hold (xs: List(Str)) = xs

let arm (xs: List(Str)) =
    match hold(xs) with
        | x :: rest ->
            given (u: Unit) -> joinAll(x)(rest)
        | [] ->
            given (u: Unit) -> "e"

let held =
    (let kept =
        []
        |> build(5)
        |> joinAll("k")
    in
        given (u: Unit) -> kept)

let orHeld (xs: List(Str)) =
    match hold(xs) with
        | _ :: _ -> held
        | [] ->
            given (u: Unit) -> "e"

let bylet pick (xs: List(Str)) =
    (let f = pick(xs)
    in
        Unit
        |> f
        |> Ashes.Text.length)

let recursive loop go (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        loop(go)(i - 1)(acc + go(build(i % 4)([])))

let made =
    0
    |> loop(bylet(arm))(2000)
    |> Ashes.Text.fromInt

let kept =
    0
    |> loop(bylet(orHeld))(2000)
    |> Ashes.Text.fromInt

let count =
    1000
    |> noise
    |> Ashes.Text.fromInt

Ashes.IO.print(made + " " + kept + " " + held(Unit) + " " + count + usedThunk(0))
