// expect: used! 453424 12 13 15 52 13 21 5 | 453424 12 13 15 52 13 21 5 1000
// A loop builds a tuple of a new closure and one of its closure parameters on every round, under a
// let, and returns the last one; the tuples of the other rounds are dead. The parameters are
// exchanged, rotated, or handed on, and in one loop the tuple is called on every round as well.
// 0, 1, 2, 3 and 2,000 rounds, 20,000 results kept in a list, read twice after 1,000 further
// allocations.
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

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)("b" + Ashes.Text.fromInt(i) :: acc)

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (x: Int) -> x + Ashes.Collection.List.length(xs))

let recursive swapped (n: Int) (a: Int -> Int) (b: Int -> Int) =
    (let t =
        let c = mk(n % 5)
        in (c, a)
    in
        if n <= 0
        then t
        else swapped(n - 1)(b)(a))

let recursive rotated (n: Int) (a: Int -> Int) (b: Int -> Int) (c: Int -> Int) =
    (let t =
        let d = mk(n % 3)
        in (b, d)
    in
        if n <= 0
        then t
        else
            if n == 7
            then (c, a)
            else rotated(n - 1)(b)(c)(a))

let recursive called (n: Int) (sum: Int) (a: Int -> Int) (b: Int -> Int) =
    (let t =
        let c = mk(n % 4)
        in (c, b)
    in
        match t with
            | (f, g) ->
                if n <= 0
                then (f, g)
                else called(n - 1)(sum + f(1) + g(sum % 3))(b)(a))

let recursive renewed (n: Int) (a: Int -> Int) (b: Int -> Int) =
    (let t =
        let c = mk(n % 4)
        in (a, c)
    in
        if n <= 0
        then t
        else
            renewed(n - 1)(mk(n % 3))(a))

let sum p =
    match p with
        | (f, g) -> f(1) * 10 + g(1)

let shared = mk(4)

let recursive keep (i: Int) acc =
    if i <= 0
    then acc
    else
        keep(i - 1)(swapped(i % 5)(shared)(mk(i % 3)) :: rotated(i % 9)(mk(1))(shared)(mk(2)) :: called(i % 4)(0)(shared)(mk(1)) :: renewed(i % 4)(shared)(shared) :: acc)

let recursive total ps (acc: Int) =
    match ps with
        | [] -> acc
        | p :: rest -> total(rest)(acc + sum(p))

let kept = keep(5000)([])

let noise =
    []
    |> build(1000)
    |> Ashes.Collection.List.length

let show u =
    Ashes.Text.fromInt(total(kept)(0)) + " " + Ashes.Text.fromInt(2
    |> mk
    |> swapped(0)(mk(1))
    |> sum) + " " + Ashes.Text.fromInt(2
    |> mk
    |> swapped(1)(mk(1))
    |> sum) + " " + Ashes.Text.fromInt(2
    |> mk
    |> swapped(2000)(shared)
    |> sum) + " " + Ashes.Text.fromInt(2
    |> mk
    |> rotated(2000)(shared)(mk(1))
    |> sum) + " " + Ashes.Text.fromInt(2
    |> mk
    |> called(2000)(0)(shared)
    |> sum) + " " + Ashes.Text.fromInt(2
    |> mk
    |> renewed(2000)(shared)
    |> sum) + " " + Ashes.Text.fromInt(shared(1))

Ashes.IO.print(usedThunk(0) + " " + show(Unit) + " | " + show(Unit) + " " + Ashes.Text.fromInt(noise))
