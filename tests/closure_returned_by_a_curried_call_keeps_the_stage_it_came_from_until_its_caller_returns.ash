// expect: 17 9 | 9 9 | 1300 | 4 | 18 | 700000 | 28 | 1010
// `adder` reads an owned string of its scope, takes two arguments and returns a closure. The first
// argument's stage is a counted closure the caller applies at once, and the closure that comes back
// may read it, so the caller released it nowhere. It owns the stage until it returns, or until the
// round of its loop ends. Closures kept by a let, a match, a list and a pair, returned by the
// function that made them, carried through a loop, called after further allocations, and a loop of
// 100000 rounds.
let make (n: Int) = Ashes.Text.fromInt(n) + "ab"

let base = make(7)

let recursive adder (n: Int) (k: Int) =
    if n == Ashes.Text.byteLength(base) - 3
    then
        given (y: Int) -> y + k
    else
        let below = adder(n - 1)(k + 1)
        in
            given (y: Int) -> below(y) + n

let useLet (i: Int) =
    (let f = adder(i)(1)
    in f(2) + f(3))

let useMatch (i: Int) =
    match adder(i)(1) with
        | f -> f(2) + 1

let build (i: Int) = adder(i)(i)

let buildLet (i: Int) =
    (let f = adder(i)(1)
    in
        given (y: Int) -> f(y) + f(y))

let pair (i: Int) = (adder(i)(1), i)

let recursive collect (i: Int) acc =
    if i <= 0
    then acc
    else collect(i - 1)(build(i % 3) :: acc)

let recursive total fs (acc: Int) =
    match fs with
        | [] -> acc
        | f :: rest -> total(rest)(acc + f(1))

let recursive carry (i: Int) (f: Int -> Int) =
    if i <= 0
    then f(1)
    else
        i
        |> adder(i % 3)
        |> carry(i - 1)

let recursive chain (i: Int) (f: Int -> Int) =
    if i <= 0
    then f(1)
    else
        let g = adder(i % 2)(i)
        in
            chain(i - 1)(given (y: Int) ->
                g(f(0)) + y)

let recursive rounds (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else rounds(i - 1)(acc + useMatch(1) + 1)

let recursive upTo (n: Int) acc =
    if n <= 0
    then acc
    else upTo(n - 1)(n :: acc)

let kept = adder(2)(1)

let list = collect(300)([])

let doubled = buildLet(1)

let later =
    []
    |> upTo(1000)
    |> Ashes.Collection.List.length

let show n = Ashes.Text.fromInt(n)

Ashes.IO.print(show(useLet(2)) + " " + show(useMatch(2)) + " | " + show(kept(3)) + " " + show(kept(3)) + " | " + show(total(list)(0)) + " | " + show(carry(10)(given (y: Int) -> y)) + " | " + show(doubled(1) + doubled(2)) + " | " + show(rounds(100000)(0)) + " | " + show(chain(6)(given (y: Int) -> y)) + " | " + show(match pair(2) with
    | (f, i) -> f(i) + i + later))
