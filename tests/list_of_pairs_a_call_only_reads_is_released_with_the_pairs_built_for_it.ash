// expect: s1!2,s2!3, s5!6, s7=7, 2893 2900
// Pairs of a string and a number are consed onto a list for a call whose result holds none of them:
// a map, a filter that builds new pairs, a sum. The pairs and their strings are released after the
// call; a call handing one of its argument's pairs back keeps that one.
let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let noise (k: Int) =
    []
    |> build(k)
    |> joinAll("")
    |> Ashes.Text.length

let hold (xs: List(Str)) = xs

let first f =
    Unit
    |> f
    |> Ashes.Text.length

let headOr (x: Str) (rest: List(Str)) =
    match rest with
        | [] -> x
        | y :: _ -> y

let over (g: Str -> Str) (xs: List(Str)) =
    match hold(xs) with
        | x :: rest ->
            given (u: Unit) ->
                rest
                |> headOr(x)
                |> g
        | [] ->
            given (u: Unit) -> "e"

let item (n: Int) = ("s" + Ashes.Text.fromInt(n), n)

let recursive map (xs: List((Str, Int))) =
    match xs with
        | [] -> []
        | (s, i) :: rest -> (s + "!", i + 1) :: map(rest)

let recursive odd (xs: List((Str, Int))) =
    match xs with
        | [] -> []
        | (s, i) :: rest ->
            if i % 2 == 1
            then (s + "!", i + 1) :: odd(rest)
            else odd(rest)

let recursive sum (xs: List((Str, Int))) (acc: Int) =
    match xs with
        | [] -> acc
        | (s, i) :: rest -> sum(rest)(acc + i + Ashes.Text.length(s))

let firstOr (d: (Str, Int)) (xs: List((Str, Int))) =
    match xs with
        | [] -> d
        | x :: _ -> x

let recursive show (xs: List((Str, Int))) (acc: Str) =
    match xs with
        | [] -> acc
        | (a, i) :: rest -> show(rest)(acc + a + Ashes.Text.fromInt(i) + ",")

let text (p: (Str, Int)) =
    match p with
        | (s, i) -> s + "=" + Ashes.Text.fromInt(i) + ","

let recursive loop (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        loop(i - 1)(acc + Ashes.Text.length(show(map(item(i % 9) :: item(3) :: []))("")) + Ashes.Text.length(show(odd(item(1) :: item(2) :: []))("")) + sum(item(2) :: item(3) :: [])(0) + Ashes.Text.length(item(i % 5) :: item(1) :: []
        |> firstOr(item(8))
        |> text))

let a = map(item(1) :: item(2) :: [])

let b = odd(item(4) :: item(5) :: [])

let c =
    firstOr(item(9))(item(7) :: item(8) :: [])

let k = noise(1000)

Ashes.IO.print(show(a)("") + " " + show(b)("") + " " + text(c) + " " + Ashes.Text.fromInt(k) + " " + Ashes.Text.fromInt(loop(100)(0)))
