// expect: 4 4 8 | 22 22 | 7 | 1800 | 200000 | 16 1000
// `levels` adds values of an open type, takes a dictionary first and returns a pair of a closure
// over the closure of the level below and a string of its scope. The closure in the pair has no
// arena copy of its own, so the stage that made it, whose dictionary it reads, was kept behind the
// pair and never released. The function that applied the stage owns it until it returns. Pairs
// taken apart where they are made, a closure returned out of its pair and called after further
// allocations, pairs kept in a list, carried through a loop and wrapped in a constructor, at depths
// of zero to a thousand and in a loop of 100000 rounds.
type Held =
    | Held(Int -> Int, Str)

let make (n: Int) = Ashes.Text.fromInt(n) + "ab"

let base = make(7)

let recursive levels (n: Int) =
    if n == 0
    then
        let twice x = x + x
        in (twice, base)
    else
        match levels(n - 1) with
            | (g, u) ->
                let next x = g(x)
                in (next, base)

let recursive churn (i: Int) acc =
    if i <= 0
    then acc
    else churn(i - 1)(Ashes.Text.fromInt(i) :: acc)

let apply (n: Int) (x: Int) =
    match levels(n) with
        | (f, u) -> f(x)

let closureOf (n: Int) =
    match levels(n) with
        | (f, u) ->
            given (x: Int) -> f(x) + Ashes.Text.byteLength(u)

let pairOf (n: Int) =
    (let p = levels(n)
    in
        match p with
            | (f, u) ->
                let a = f(1)
                in (f, u + Ashes.Text.fromInt(a)))

let hold (n: Int) =
    match levels(n) with
        | (f, u) -> Held(f)(u)

let useHeld h (x: Int) =
    match h with
        | Held(f, u) -> f(x) + Ashes.Text.byteLength(u)

let recursive collect (i: Int) acc =
    if i <= 0
    then acc
    else collect(i - 1)(closureOf(i % 3) :: acc)

let recursive total fs acc =
    match fs with
        | [] -> acc
        | f :: rest -> total(rest)(acc + f(3))

let recursive rounds (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        match levels(i % 3) with
            | (f, u) -> rounds(i - 1)(acc + f(1))

let recursive carry (i: Int) pair =
    if i <= 0
    then
        match pair with
            | (f, u) -> f(8)
    else
        i % 4
        |> levels
        |> carry(i - 1)

let kept = closureOf(2)

let first = kept(4)

let held = hold(3)

let couple = pairOf(2)

let spare =
    []
    |> churn(1000)
    |> Ashes.Collection.List.length

let show n = Ashes.Text.fromInt(n)

Ashes.IO.print(show(apply(0)(2)) + " " + show(apply(1)(2)) + " " + show(apply(1000)(4)) + " | " + show(first + kept(4)) + " " + show(kept(4) + kept(4)) + " | " + show(useHeld(held)(2)) + " | " + show(total(collect(200)([]))(0)) + " | " + show(rounds(100000)(0)) + " | " + show(0
|> levels
|> carry(100)) + " " + show(match couple with
    | (f, u) -> f(496) + Ashes.Text.byteLength(u) + 4))
