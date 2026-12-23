// expect: 273 2085936 521484 used!
// A loop a parallel worker runs hands on a closure over the one before it, 20,000 deep, directly or
// through a closure the iteration names; others close over a list the loop builds or over what the
// iteration made. Copying the chain at every iteration overflowed the worker's stack.
// Outside the general contract: the closures a link takes from a call are not released. Beside a stored
// declining thunk.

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
    else build(i - 1)(i :: acc)

let recursive total (xs: List(Int)) (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + x)

let same x = x

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (x: Int) -> x + total(xs)(0))

// Every closure of the chain calls the one before it.
let recursive chain (i: Int) (f: Int -> Int) =
    if i <= 0
    then f
    else
        let next =
            i % 3 + 1
            |> mk
            |> same
        in
            chain(i - 1)(given (x: Int) ->
                if x < 0
                then i
                else f(x) + next(x))

// The closure before is reached through one the iteration names.
let recursive nested (i: Int) (f: Int -> Int) =
    if i <= 0
    then f
    else
        let g =
            given (x: Int) -> f(x) + i
        in
            nested(i - 1)(given (x: Int) ->
                if x < 0
                then i
                else g(x))

// The closure is over the list the loop builds beside it.
let recursive over (i: Int) (xs: List(Int)) (f: Int -> Int) =
    if i <= 0
    then f
    else
        let next =
            1
            |> mk
            |> same
        in
            over(i - 1)(i :: xs)(given (x: Int) ->
                if x < 0
                then i
                else next(x) + total(xs)(0))

// The closure is over nothing but what the iteration made.
let recursive replaced (i: Int) (f: Int -> Int) =
    if i <= 0
    then f
    else
        let next =
            i % 3 + 1
            |> mk
            |> same
        in
            replaced(i - 1)(given (x: Int) -> next(x) + i)

let run (n: Int) =
    chain(n)(1
    |> mk
    |> same)(-1) + chain(n / 100)(1
    |> mk
    |> same)(1) + nested(n)(1
    |> mk
    |> same)(-1) + nested(n / 100)(1
    |> mk
    |> same)(1) + over(n / 20)([])(1
    |> mk
    |> same)(2) + replaced(n)(1
    |> mk
    |> same)(3)

let small = Ashes.Task.Parallel.map(run)([100, 200, 300])

let large = Ashes.Task.Parallel.map(run)([20000, 20000, 20000, 20000])

let here = run(20000)

Ashes.IO.print(Ashes.Text.fromInt(total(small)(0)) + " " + Ashes.Text.fromInt(total(large)(0)) + " " + Ashes.Text.fromInt(here) + " " + usedThunk(0))
