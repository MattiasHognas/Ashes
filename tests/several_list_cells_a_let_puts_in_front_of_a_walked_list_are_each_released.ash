// expect: xza2b,xza1b, a3a3!mb,b,a3a3!mb,b,a1a1!mb,b,a1a1!mb, gha33b 2893 3800
// A loop puts two or three elements in front of each list it walks and binds the new list with a let:
// constants, elements of the list itself, built strings. The new list is consed onto the
// accumulator, read only, or handed on. Every call walks lists of its own.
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

let recursive show (es: List(List(Str))) (acc: Str) =
    match es with
        | [] -> acc
        | e :: rest -> show(rest)(acc + joinAll("")(e) + ",")

let recursive two (xs: List(List(Str))) (acc: List(List(Str))) =
    match xs with
        | [] -> acc
        | e :: rest ->
            let y = "x" :: "z" :: e
            in two(rest)(y :: acc)

let recursive three (xs: List(List(Str))) (acc: List(List(Str))) =
    match xs with
        | [] -> acc
        | [] :: rest -> three(rest)(acc)
        | (s :: e) :: rest ->
            let y = s :: s + "!" :: "m" :: e
            in
                if Ashes.Text.length(s) > 2
                then three(rest)(e :: acc)
                else three(rest)(y :: e :: y :: acc)

let recursive grow (xs: List(List(Str))) (best: List(Str)) =
    match xs with
        | [] -> best
        | e :: rest ->
            let y = "g" :: "h" :: e
            in
                if Ashes.Text.length(joinAll("")(y)) > 5
                then grow(rest)(y)
                else grow(rest)(best)

let recursive loop (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        loop(i - 1)(acc + Ashes.Text.length(show(two(words(i % 9) :: words(3) :: [])([]))("") + show(three(words(i % 9) :: words(12) :: [])([]))("") + joinAll("")(grow(words(i % 9) :: words(44) :: [])([]))))

let a = two(words(1) :: words(2) :: [])([])

let b = three(words(1) :: words(22) :: words(3) :: [])([])

let c = grow(words(1) :: words(33) :: [])([])

let n = loop(100)(0)

let k = noise(1000)

Ashes.IO.print(show(a)("") + " " + show(b)("") + " " + joinAll("")(c) + " " + Ashes.Text.fromInt(k) + " " + Ashes.Text.fromInt(n))
