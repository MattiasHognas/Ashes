// expect: s1!2s11,s2!3s22,s3!4s33, s1m2s11,s2m2s22,s3m2s33,s4m2s44, k3ls1,k3ls2,k3ls3, s11,s22,s33, s11,s22,s33,s44, 2893 8370
// A function walks lists of pairs and puts each pair, as it is, into a tuple beside a new pair or a
// new list. The lists it read are walked again by later calls, a hundred times, and read once more
// after 1,000 further allocations.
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

let recursive items (n: Int) (acc: List((Str, Int))) =
    if n <= 0
    then acc
    else items(n - 1)(item(n) :: acc)

let recursive zip (xs: List((Str, Int))) (ys: List((Str, Int))) =
    match xs with
        | [] -> []
        | (s, i) :: xr ->
            match ys with
                | [] -> []
                | y :: yr -> ((s + "!", i + 1), y) :: zip(xr)(yr)

let recursive around (xs: List((Str, Int))) =
    match xs with
        | [] -> []
        | x :: rest ->
            (x, ("m" + Ashes.Text.fromInt(noise(2)), 0), x) :: around(rest)

let recursive listBeside (xs: List((Str, Int))) =
    match xs with
        | [] -> []
        | x :: rest ->
            ("k" + Ashes.Text.fromInt(noise(3)) :: "l" :: [], x) :: listBeside(rest)

let recursive show (ps: List(((Str, Int), (Str, Int)))) (acc: Str) =
    match ps with
        | [] -> acc
        | ((a, i), (b, j)) :: rest -> show(rest)(acc + a + Ashes.Text.fromInt(i) + b + Ashes.Text.fromInt(j) + ",")

let recursive showAround (ps: List(((Str, Int), (Str, Int), (Str, Int)))) (acc: Str) =
    match ps with
        | [] -> acc
        | ((a, _), (b, _), (c, i)) :: rest -> showAround(rest)(acc + a + b + c + Ashes.Text.fromInt(i) + ",")

let recursive showBeside (ps: List((List(Str), (Str, Int)))) (acc: Str) =
    match ps with
        | [] -> acc
        | (ks, (a, _)) :: rest -> showBeside(rest)(acc + joinAll("")(ks) + a + ",")

let recursive showItems (xs: List((Str, Int))) (acc: Str) =
    match xs with
        | [] -> acc
        | (a, i) :: rest -> showItems(rest)(acc + a + Ashes.Text.fromInt(i) + ",")

let xs = items(3)([])

let ys = items(4)([])

let recursive loop (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        loop(i - 1)(acc + Ashes.Text.length(show(zip(xs)(ys))("")) + Ashes.Text.length(show(zip(item(i) :: item(i + 1) :: [])(item(i) :: []))("")) + Ashes.Text.length(showAround(around(xs))("")) + Ashes.Text.length(showBeside(listBeside(ys))("")))

let z = zip(xs)(ys)

let w = around(ys)

let v = listBeside(xs)

let n = loop(100)(0)

let k = noise(1000)

Ashes.IO.print(show(z)("") + " " + showAround(w)("") + " " + showBeside(v)("") + " " + showItems(xs)("") + " " + showItems(ys)("") + " " + Ashes.Text.fromInt(k) + " " + Ashes.Text.fromInt(n))
