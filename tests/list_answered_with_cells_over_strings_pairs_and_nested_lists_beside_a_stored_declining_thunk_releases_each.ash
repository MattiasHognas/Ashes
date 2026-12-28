// expect: used! 18 14 12 17 8 102 1020 2000
// The cells of an answered list are built over strings, pairs, lists of lists and lists of pairs
// that calls returned, one value in several cells, and over a function capturing one. Each value
// has one owner in the function that built the cells, released by the caller behind the answer.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

type S =
    | Words(List(Str))
    | Pairs(List((Str, Int)))
    | Nested(List(List(Str)))
    | Part((Str, List(Str)))
    | Text(Str)
    | Run(Int -> Int)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive pairs n acc =
    if n == 0
    then acc
    else pairs(n - 1)((Ashes.Text.fromInt(n) + "p", n) :: acc)

let recursive nested n acc =
    if n == 0
    then acc
    else nested(n - 1)(churn(n)([]) :: acc)

let part n = (Ashes.Text.fromInt(n) + "q", churn(n)([]))

let label n = Ashes.Text.fromInt(n) + "label"

let len xs = Ashes.Collection.List.length(xs)

let recursive size xss acc =
    match xss with
        | [] -> acc
        | xs :: rest ->
            size(rest)(acc + Ashes.Text.byteLength(Ashes.Text.join("")(xs)))

let recursive pairSize xs acc =
    match xs with
        | [] -> acc
        | (s, k) :: rest -> pairSize(rest)(acc + k + Ashes.Text.byteLength(s))

let weight a =
    match a with
        | Words(js) -> size([js])(0)
        | Pairs(ps) -> pairSize(ps)(0)
        | Nested(xss) -> size(xss)(0)
        | Part((s, js)) -> Ashes.Text.byteLength(s) + size([js])(0)
        | Text(s) -> Ashes.Text.byteLength(s)
        | Run(f) -> f(0)

let recursive total xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + weight(x))

let one n =
    [[]
    |> pairs(n)
    |> Pairs]

let two n =
    [[]
    |> nested(n)
    |> Nested, []
    |> churn(n)
    |> Words]

let three n =
    Part(part(n)) :: Text(label(n)) :: []

let twice n =
    (let names = churn(n)([])
    in [Words(names), Nested([names, names]), Words("x" :: names)])

let run n =
    (let names = churn(n)([])
    in
        [Run(given (x) -> x + len(names)), Words(names)])

let swap n =
    (let names = churn(n)([])
    in
        let other = one(n)
        in
            if n % 2 == 0
            then Words(names) :: other
            else other)

let recursive turns i n sum =
    if i == n
    then sum
    else
        turns(i + 1)(n)(sum + total(twice(i % 5))(0) + total(run(i % 3))(0) + total(swap(i % 4))(0))

let recursive held i acc =
    if i == 0
    then acc
    else
        match swap(i) with
            | x :: _ -> held(i - 1)(x :: acc)
            | [] -> acc

let a = one(4)

let b = two(4)

let c = three(4)

let d = twice(4)

let e = run(4)

let f = held(8)([])

let noise =
    []
    |> churn(2000)
    |> len

let show =
    given (n) -> Ashes.Text.fromInt(n)

let texts =
    [total(a)(0), total(b)(0), total(c)(0), total(d)(0), total(e)(0), total(f)(0), turns(0)(60)(0), noise]
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join(" ")

Ashes.IO.print(usedThunk(Unit) + " " + texts)
