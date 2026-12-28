// expect: 28 28 | 73 | 2950 | 56 28 | 28 | 98 | 2800000
// A tuple with a closure and a string list, made by a named function in one branch and by a function
// handed over in the other. The named function's tuple is the caller's own, the other's belongs to
// whoever keeps its parts, and the join was taken as borrowed: a function returning it retained it
// once more and left its own reference behind. Joined by an if, a match and a nested if, returned,
// read where it stands, kept in a list and in a let, carried through a loop, picked beside a tuple
// handed in, and called after further allocations.
type Action =
    | Action(Int -> Int)

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive sumLen (xs: List(Str)) =
    match xs with
        | [] -> 0
        | h :: r -> Ashes.Text.byteLength(h) + sumLen(r)

let make v =
    (let names = churn(4)([])
    in
        (Action(given (x) -> x + sumLen(names) * 5), names))

let bare v =
    (let names = churn(3)([])
    in
        (given (x) -> x + sumLen(names) * 10, "ab"))

let run f = f(0)

let use p =
    match p with
        | (Action(f), ns) -> f(4) + sumLen(ns)

let pick c =
    if c
    then run(make)
    else make(2)

let pickMatch (n: Int) =
    match n with
        | 0 -> make(1)
        | 1 -> run(make)
        | _ -> make(3)

let pickNested (n: Int) =
    if n == 0
    then make(1)
    else
        if n == 1
        then run(make)
        else make(2)

let pickBare c =
    if c
    then bare(1)
    else run(bare)

let pickOr c p =
    if c
    then p
    else make(5)

let recursive collect (n: Int) acc =
    if n == 0
    then acc
    else collect(n - 1)(pick(n % 2 == 0) :: acc)

let recursive total ps (acc: Int) =
    match ps with
        | [] -> acc
        | p :: rest -> total(rest)(acc + use(p))

let recursive carry (n: Int) p =
    if n == 0
    then use(p)
    else
        n % 2 == 0
        |> pick
        |> carry(n - 1)

let recursive loop (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        loop(n - 1)(acc + use(pick(n % 2 == 0)))

let kept = pick(false)

let held = make(9)

let list = collect(100)([])

let later =
    []
    |> churn(1000)
    |> Ashes.Collection.List.length

let show n = Ashes.Text.fromInt(n)

Ashes.IO.print(show(true
|> pick
|> use) + " " + show(false
|> pick
|> use) + " | " + show(match pickBare(true) with
    | (f, s) ->
        f(1) + (match pickBare(false) with
            | (g, t) -> g(10) + Ashes.Text.byteLength(s + t) - 2)) + " | " + show(total(list)(0) + 150) + " | " + show(use(pickMatch(0)) + use(pickMatch(1)) + use(pickMatch(2)) - use(pickNested(2))) + " " + show(0
|> pickNested
|> use) + " | " + show(1
|> make
|> carry(5)) + " | " + show(use(kept) + use(pickOr(true)(held)) + use(pickOr(false)(held)) + use(held) - 14 + later - 1000) + " | " + show(loop(100000)(0)))
