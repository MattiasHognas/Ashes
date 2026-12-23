// expect: a1b,a22b,a3b, a1b,a2b,;a4b,a5b,; a9b a6b,a7b, 14 2893 9394
// Lists of lists built with cells: bound at the top level and read by functions throughout the
// program, bound in a function that returns one of the inner lists or all of them, and written as
// arguments. The inner lists are released with the list, and read after 1,000 allocations before.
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

let words (n: Int) = "a" + Ashes.Text.fromInt(n) :: "b" :: []

let nums (n: Int) = n :: n + 1 :: []

let deep (n: Int) = words(n) :: words(n + 1) :: []

let recursive show (es: List(List(Str))) (acc: Str) =
    match es with
        | [] -> acc
        | e :: rest -> show(rest)(acc + joinAll("")(e) + ",")

let recursive showDeep (es: List(List(List(Str)))) (acc: Str) =
    match es with
        | [] -> acc
        | e :: rest -> showDeep(rest)(acc + show(e)("") + ";")

let recursive sum (xs: List(Int)) (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> sum(rest)(acc + x)

let recursive total (es: List(List(Int))) (acc: Int) =
    match es with
        | [] -> acc
        | e :: rest -> total(rest)(acc + sum(e)(0))

let ws = words(1) :: words(22) :: words(3) :: []

let ns = nums(1) :: nums(5) :: []

let ds = deep(1) :: deep(4) :: []

let second (n: Int) =
    (let es = words(n) :: words(n + 1) :: []
    in
        match es with
            | _ :: e :: _ -> e
            | _ -> [])

let all (n: Int) =
    (let es = words(n) :: words(n + 1) :: []
    in es)

let kept (n: Int) =
    (let e = words(n)
    in (e :: words(n + 1) :: e :: [], e))

let recursive loop (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        match kept(i % 7) with
            | (es, e) -> loop(i - 1)(acc + Ashes.Text.length(show(ws)("") + show(second(i % 7) :: all(i % 7))("") + show(e :: es)("") + showDeep(all(i % 7) :: ds)("")) + total(ns)(0) + total(nums(i % 7) :: nums(2) :: [])(0))

let one = second(8)

let two = all(6)

let n = loop(100)(0)

let k = noise(1000)

Ashes.IO.print(show(ws)("") + " " + showDeep(ds)("") + " " + joinAll("")(one) + " " + show(two)("") + " " + Ashes.Text.fromInt(total(ns)(0)) + " " + Ashes.Text.fromInt(k) + " " + Ashes.Text.fromInt(n))
