// expect: 7 7 0 hello,world, 1000 4000
let recursive build (n: Int) (acc: List(Int)) =
    if n == 0
    then acc
    else build(n - 1)(n :: acc)

let recursive dropUntil (temps: List(Int)) (limit: Int) =
    match temps with
        | [] -> (0, temps)
        | t :: rest ->
            if t == limit
            then (t, temps)
            else dropUntil(rest)(limit)
and refill (n: Int) (limit: Int) =
    match build(n)([]) with
        | [] -> (0, [])
        | fresh -> dropUntil(fresh)(limit)

let recursive findWord (words: List(Str)) (first: Str) =
    match words with
        | [] -> (false, words)
        | w :: rest ->
            if w == first
            then (true, words)
            else findWord(rest)(first)
and wordsFrom (n: Int) (first: Str) =
    if n == 0
    then findWord(["skip" + Ashes.Text.fromInt(n), "hello", "world"])(first)
    else wordsFrom(n - 1)(first)

let recursive churn (i: Int) (acc: List(Str)) =
    if i == 0
    then Ashes.Collection.List.length(acc)
    else churn(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive sum (xs: List(Int)) (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> sum(rest)(acc + x)

let recursive join (xs: List(Str)) =
    match xs with
        | [] -> ""
        | x :: rest -> x + "," + join(rest)

let total (pair: (Int, List(Int))) =
    match pair with
        | (_, xs) -> sum(xs)(0)

let recursive repeat (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        repeat(i - 1)(acc + total(refill(4)(3)) - 3 + total(refill(2)(9)))

let a = refill(4)(3)

let b =
    dropUntil(build(4)([]))(3)

let c = refill(3)(9)

let w = wordsFrom(3)("hello")

let spent = churn(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(total(a)) + " " + Ashes.Text.fromInt(total(b)) + " " + Ashes.Text.fromInt(total(c)) + " " + (match w with
    | (_, words) -> join(words)) + " " + Ashes.Text.fromInt(spent) + " " + Ashes.Text.fromInt(repeat(1000)(0)))
