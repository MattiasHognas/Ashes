// expect: used! 3 4 5 | 3 4 5 3600 66 1000
// A loop hands a closure over a pair of closures to its next round, so that parameter stays in the
// arena and the loop's result counts as an arena closure. An exit returning the closure a call made
// returns a counted one the loop owns: alone, beside an exit returning the parameter (nested and as
// a match arm), after 0, 1, 2 and 100,000 rounds, applied at once and bound to a name, read after
// 1,000 further allocations.
// Beside a declining thunk that data keeps.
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

let recursive build (i: Int) (acc: List(Int)) =
    if i <= 0
    then acc
    else build(i - 1)(i :: acc)

let same x = x

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (x: Int) -> x + Ashes.Collection.List.length(xs))

let both p x =
    match p with
        | (f, g) -> f(x) + g(x)

let pair f g = (f, g)

let recursive sole (i: Int) (f: Int -> Int) =
    if i == 100
    then mk(i % 7)
    else
        let p =
            1
            |> mk
            |> same
            |> pair(f)
        in
            sole(i - 1)(given (x: Int) -> both(p)(x) - x)

let recursive nested (i: Int) (f: Int -> Int) =
    if i <= 0
    then f
    else
        if i == 100
        then mk(i % 7)
        else
            let p =
                1
                |> mk
                |> same
                |> pair(f)
            in
                nested(i - 1)(given (x: Int) -> both(p)(x) - x)

let recursive flat (i: Int) (f: Int -> Int) =
    match i with
        | 0 -> f
        | 100 -> mk(i % 7)
        | _ ->
            let p =
                1
                |> mk
                |> same
                |> pair(f)
            in
                flat(i - 1)(given (x: Int) -> both(p)(x) - x)

let recursive applied (n: Int) (acc: Int) =
    if n <= 0
    then acc
    else
        applied(n - 1)(acc + sole(100 + n % 3)(mk(n % 4))(5) + nested(100)(mk(2))(5) + flat(100)(mk(3))(5) + nested(n % 3)(mk(2))(5) + flat(n % 3)(mk(1))(5))

let bound (n: Int) =
    (let g =
        1
        |> mk
        |> sole(100 + n)
    in
        let h = mk(2)
        in g(1) + g(2) + nested(0)(h)(3) + h(1) + flat(100)(h)(1) + h(2))

let early =
    3
    |> mk
    |> sole(100)

let late =
    3
    |> mk
    |> sole(102)

let long =
    1
    |> mk
    |> sole(100100)

let noise =
    []
    |> build(1000)
    |> Ashes.Collection.List.length

let show u =
    Ashes.Text.fromInt(early(1)) + " " + Ashes.Text.fromInt(late(2)) + " " + Ashes.Text.fromInt(long(3))

Ashes.IO.print(usedThunk(0) + " " + show(Unit) + " | " + show(Unit) + " " + Ashes.Text.fromInt(applied(100)(0)) + " " + Ashes.Text.fromInt(bound(0) + bound(1) + bound(2)) + " " + Ashes.Text.fromInt(noise))
