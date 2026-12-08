// expect: 13 9 hello 102
type Box =
    | items: List(Int)
    | words: List(Str)

let recursive build (n: Int) (acc: List(Int)) =
    if n == 0
    then acc
    else build(n - 1)(n :: acc)

let recursive dropUntil (temps: List(Int)) (limit: Int) =
    match temps with
        | [] -> []
        | t :: rest ->
            if t == limit
            then rest
            else dropUntil(rest)(limit)
and refill (n: Int) (limit: Int) =
    match build(n)([]) with
        | [] -> []
        | fresh -> dropUntil(fresh)(limit)

let recursive skipWords (words: List(Str)) (limit: Str) =
    match words with
        | [] -> []
        | w :: rest ->
            if w == limit
            then rest
            else skipWords(rest)(limit)
and wordsFrom (n: Int) (limit: Str) =
    match ["a", "b", "c" + Ashes.Text.fromInt(n), "hello"] with
        | [] -> []
        | fresh -> skipWords(fresh)(limit)

let mkBox (n: Int) = Box(items = build(n)([]), words = ["x" + Ashes.Text.fromInt(n), "y", "hello", "z"])

let recursive churn (i: Int) (acc: List(Str)) =
    if i == 0
    then Ashes.Collection.List.length(acc)
    else churn(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive sum (xs: List(Int)) (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> sum(rest)(acc + x)

let first (xs: List(Str)) =
    match xs with
        | [] -> "none"
        | x :: _ -> x

let fromBox (n: Int) =
    (let box = mkBox(n)
    in dropUntil(box.items)(3))

let wordsOfBox (n: Int) =
    (let box = mkBox(n)
    in skipWords(box.words)("y"))

let a = refill(4)(3)

let b = fromBox(5)

let c = wordsOfBox(2)

let d = wordsFrom(7)("b")

let spent = churn(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(sum(a)(0) + sum(b)(0)) + " " + Ashes.Text.fromInt(sum(b)(0)) + " " + first(c) + " " + Ashes.Text.fromInt(spent / 10 + Ashes.Collection.List.length(d)))
