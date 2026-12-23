// expect: used! 674418 54422 44 23 5 | 674418 54422 44 23 5 1000 23343,23424
// Loops whose exits return tuples of closures: one parameter twice, one the loop only borrows, one a
// let binds in the exit, one matched out of an option, or a number beside a closure. Called by name,
// through a function given as a value, through one that hands the tuple on, and in a parallel worker;
// the closures of one tuple put into others. 0, 1, 2 and more rounds, 20,000 results kept in a list,
// read twice after 1,000 further allocations.
// Beside a declining thunk that data keeps.
import Ashes.Task.Parallel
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

let recursive mixed (n: Int) (a: Int -> Int) (b: Int -> Int) =
    if n == 0
    then (a, a)
    else
        if n == 1
        then
            let c = mk(3)
            in (c, a)
        else
            if n == 2
            then (b, b)
            else
                if n == 3
                then
                    let c = mk(2)
                    in (c, c)
                else
                    mixed(n - 4)(mk(n % 4))(a)

let recursive opened (n: Int) (m: Maybe(Int -> Int)) (b: Int -> Int) =
    if n <= 0
    then
        match m with
            | Some(f) -> (f, b)
            | None -> (b, b)
    else
        opened(n - 1)(n
        |> mk
        |> Some)(b)

let recursive counted (n: Int) (k: Int) (a: Int -> Int) =
    if n == 0
    then (k, a)
    else
        if n == 1
        then (n, a)
        else
            n % 4
            |> mk
            |> counted(n - 2)(k + 1)

let sum p =
    match p with
        | (f, g) -> f(1) * 10 + g(1)

let sumCounted p =
    match p with
        | (k, g) -> k * 10 + g(1)

let same x = x

let call f (n: Int) =
    2
    |> mk
    |> f(n)(mk(1))

let handedOn (n: Int) =
    1
    |> mk
    |> mixed(n)(mk(2))

let shared = mk(4)

let crossed (n: Int) =
    match 1
    |> mk
    |> mixed(n)(shared) with
        | (f, g) ->
            match mixed(n + 1)(g)(f) with
                | (h, k) -> (f, k)

let recursive keep (i: Int) acc =
    if i <= 0
    then acc
    else
        keep(i - 1)(crossed(i % 7) :: same(i % 3
        |> mk
        |> mixed(i % 7)(shared)) :: call(mixed)(i % 6) :: handedOn(i % 5) :: opened(i % 3)(None)(shared) :: acc)

let recursive total ps (acc: Int) =
    match ps with
        | [] -> acc
        | p :: rest -> total(rest)(acc + sum(p))

let recursive rounds (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        rounds(i - 1)(acc + sumCounted(counted(i % 5)(0)(shared)) + sum(crossed(i % 6)) + sum(call(mixed)(i % 7)))

let kept = keep(4000)([])

let workers =
    match Ashes.Task.Parallel.both(given (_u) -> rounds(300)(0))(given (_u) -> rounds(301)(0)) with
        | (a, b) -> Ashes.Text.fromInt(a) + "," + Ashes.Text.fromInt(b)

let noise =
    []
    |> build(1000)
    |> Ashes.Collection.List.length

let show u =
    Ashes.Text.fromInt(total(kept)(0)) + " " + Ashes.Text.fromInt(rounds(700)(0)) + " " + Ashes.Text.fromInt(1
    |> crossed
    |> sum) + " " + Ashes.Text.fromInt(2
    |> crossed
    |> sum) + " " + Ashes.Text.fromInt(shared(1))

Ashes.IO.print(usedThunk(0) + " " + show(Unit) + " | " + show(Unit) + " " + Ashes.Text.fromInt(noise) + " " + workers)
