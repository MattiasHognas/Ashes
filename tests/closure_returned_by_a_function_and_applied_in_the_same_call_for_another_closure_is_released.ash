// expect: 6 6 7 | 6 12 | 6 | 1800 | 10 | 6 | 600000 1000
// `chosen` returns its local function, and that one returns a closure. A call applying both at once
// (`chosen(1)(2)`) was lowered as a curried chain, whose stages borrow what they captured: the
// closure `chosen` returned, which owns its string, was left with it, and the closure it returned
// had no owner either. Bound by a let, a match and a list, handed to a function, returned by the
// function that made the call, called twice, made by a recursive local function, called after
// further allocations, and in a loop of 100000 rounds.
let make (n: Int) = Ashes.Text.fromInt(n) + "q"

let chosen (i: Int) =
    (let base = make(i)
    in
        let over (n: Int) =
            let now = base + "d" + Ashes.Text.fromInt(n)
            in
                given (x: Str) -> x + now
        in over)

let deep (i: Int) =
    (let base = make(i)
    in
        let recursive over (n: Int) =
            if n == 0
            then
                given (x: Str) -> x + base
            else
                let below = over(n - 1)
                in
                    given (x: Str) -> x + below("d")
        in over)

let apply f x = f(x)

let size (s: Str) = Ashes.Text.byteLength(s)

let viaLet (i: Int) =
    (let f = chosen(i)(1)
    in
        "zz"
        |> f
        |> size)

let viaMatch (i: Int) =
    match chosen(i)(1) with
        | f ->
            "zz"
            |> f
            |> size

let viaList (i: Int) =
    match [chosen(i)(1), chosen(i)(2)] with
        | f :: g :: _ ->
            size(f("z")) + size(g("")) - 2
        | _ -> 0

let handed (i: Int) = chosen(i)(i)

let twice (i: Int) =
    (let f = handed(i)
    in
        size(f("a")) + size(f("bcd")) - 2)

let recursive collect (n: Int) acc =
    if n == 0
    then acc
    else collect(n - 1)(chosen(n % 9)(n % 3) :: acc)

let recursive total fs (acc: Int) =
    match fs with
        | [] -> acc
        | f :: rest ->
            total(rest)(acc + size(f("yy")))

let recursive churn (n: Int) (acc: List(Int)) =
    if n <= 0
    then acc
    else churn(n - 1)(n :: acc)

let recursive rounds (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        rounds(i - 1)(acc + size(apply(chosen(i % 9)(1))("zz")))

let kept = handed(4)

let first =
    "xx"
    |> kept
    |> size

let list = collect(300)([])

let later =
    []
    |> churn(1000)
    |> Ashes.Collection.List.length

let show n = Ashes.Text.fromInt(n)

Ashes.IO.print(show(viaLet(1)) + " " + show(viaMatch(2)) + " " + show(viaList(3)) + " | " + show(first) + " " + show(first + size(kept("xx"))) + " | " + show("zz"
|> apply(chosen(1)(1))
|> size) + " | " + show(total(list)(0)) + " | " + show(twice(3)) + " | " + show(size(apply(deep(1)(2))("w")) + size(deep(1)(0)("")) - 1) + " | " + show(rounds(100000)(0)) + " " + show(later))
