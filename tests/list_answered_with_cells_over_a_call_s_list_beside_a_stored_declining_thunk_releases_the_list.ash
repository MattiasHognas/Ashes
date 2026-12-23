// expect: used! 5 11 6 7 2 20 12 48 6 423 2000
// A function answers a list of cells built over a list another call returned, of a type with a
// function field that stays in the arena beside a stored thunk. The list has its owner in the
// function, which hands it to the caller: by name, through another function, passed on, taken
// apart, and once per turn of a loop. Every answer is read after further allocations.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

type R =
    | Name(Str)
    | Jobs(List(Str))
    | Two(Str, List(Str))
    | Fn(Int -> Int)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let weight a =
    match a with
        | Name(s) -> Ashes.Text.byteLength(s)
        | Jobs(js) ->
            js
            |> Ashes.Text.join("")
            |> Ashes.Text.byteLength
        | Two(s, js) ->
            Ashes.Text.byteLength(s) + Ashes.Text.byteLength(Ashes.Text.join("")(js))
        | Fn(f) -> f(0)

let recursive total xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + weight(x))

let single n =
    [[]
    |> churn(n)
    |> Jobs]

let shared n =
    (let names = churn(n)([])
    in [Jobs(names), Two("k")(names)])

let branched n =
    if n % 2 == 0
    then Name("even") :: single(n)
    else
        [[]
        |> churn(n)
        |> Two("odd")]

let handedOn n =
    (let made = shared(n)
    in Name("on") :: made)

let paired n =
    (n, [[]
    |> churn(n)
    |> Jobs])

let tailOf n =
    match shared(n) with
        | _ :: rest -> rest
        | [] -> []

let firstOf n =
    match shared(n) with
        | first :: _ -> first
        | [] -> Name("none")

let recursive chain n =
    if n == 0
    then []
    else
        Name(Ashes.Text.fromInt(n)) :: Jobs(churn(n)([])) :: chain(n - 1)

let through f n = f(n)

let recursive eachTurn i n sum =
    if i == n
    then sum
    else
        let made = through(shared)(3)
        in
            eachTurn(i + 1)(n)(sum + total(made)(0) + total(single(i % 4))(0))

let recursive lastOne i n held =
    if i == n
    then held
    else
        i
        |> branched
        |> lastOne(i + 1)(n)

let recursive gathered i acc =
    if i == 0
    then acc
    else gathered(i - 1)(shared(i) :: acc)

let recursive totals xss acc =
    match xss with
        | [] -> acc
        | xs :: rest -> totals(rest)(acc + total(xs)(0))

let a = single(5)

let b = handedOn(4)

let c = paired(3)

let d = tailOf(6)

let e = firstOf(2)

let f = chain(5)

let g = lastOne(0)(9)([])

let h = gathered(6)([])

let i = through(branched)(3)

let noise =
    []
    |> churn(2000)
    |> Ashes.Collection.List.length

let pairTotal p =
    match p with
        | (n, xs) -> n + total(xs)(0)

let texts =
    [total(a)(0), total(b)(0), pairTotal(c), total(d)(0), weight(e), total(f)(0), total(g)(0), totals(h)(0), total(i)(0), eachTurn(0)(50)(0), noise]
    |> Ashes.Collection.List.map(given (v) -> Ashes.Text.fromInt(v))
    |> Ashes.Text.join(" ")

Ashes.IO.print(usedThunk(Unit) + " " + texts)
