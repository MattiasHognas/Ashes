// expect: used! 12419991 36500 23 32 55 55 45 14 5 | 12419991 36500 23 32 55 55 45 14 5 1000
// A loop with several exits, each returning a tuple of its closure parameters: in either order, the
// same closure twice, beside a number, or one a let bound in the exit. The return copies whichever
// tuple it is, and each closure is counted once for the copy. 0, 1, 2 and more rounds and 100,000
// results kept in a list, read twice after 1,000 further allocations.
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

let recursive pick (n: Int) (a: Int -> Int) (b: Int -> Int) =
    if n == 0
    then (a, b)
    else
        if n == 1
        then (b, a)
        else
            if n % 3 == 0
            then
                pick(n - 1)(mk(n % 4))(a)
            else pick(n - 1)(b)(a)

let recursive same (n: Int) (a: Int -> Int) (b: Int -> Int) =
    if n == 0
    then (a, a)
    else
        if n == 1
        then (b, a)
        else
            if n == 2
            then (b, b)
            else
                same(n - 3)(mk(n % 4))(a)

let recursive fresh (n: Int) (a: Int -> Int) (b: Int -> Int) =
    if n == 0
    then (a, b)
    else
        if n == 1
        then
            let c = mk(3)
            in (c, a)
        else
            n % 4
            |> mk
            |> fresh(n - 2)(b)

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

let shared = mk(4)

let recursive keep (i: Int) acc =
    if i <= 0
    then acc
    else
        keep(i - 1)(pick(i % 5)(shared)(mk(i % 3)) :: same(i % 5)(mk(1))(shared) :: fresh(i % 5)(shared)(shared) :: acc)

let recursive total ps (acc: Int) =
    match ps with
        | [] -> acc
        | p :: rest -> total(rest)(acc + sum(p))

let recursive rounds (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        rounds(i - 1)(acc + sumCounted(counted(i % 7)(0)(shared)) + sum(2
        |> mk
        |> pick(i % 7)(mk(1))))

let kept = keep(100000)([])

let noise =
    []
    |> build(1000)
    |> Ashes.Collection.List.length

let show u =
    Ashes.Text.fromInt(total(kept)(0)) + " " + Ashes.Text.fromInt(rounds(700)(0)) + " " + Ashes.Text.fromInt(2
    |> mk
    |> pick(0)(mk(1))
    |> sum) + " " + Ashes.Text.fromInt(2
    |> mk
    |> pick(1)(mk(1))
    |> sum) + " " + Ashes.Text.fromInt(2
    |> mk
    |> same(0)(shared)
    |> sum) + " " + Ashes.Text.fromInt(shared
    |> same(2)(mk(1))
    |> sum) + " " + Ashes.Text.fromInt(shared
    |> fresh(1)(shared)
    |> sum) + " " + Ashes.Text.fromInt(shared
    |> counted(1001)(0)
    |> sumCounted) + " " + Ashes.Text.fromInt(shared(1))

Ashes.IO.print(usedThunk(0) + " " + show(Unit) + " | " + show(Unit) + " " + Ashes.Text.fromInt(noise))
