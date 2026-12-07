// expect: 123292 18893
// A closure capturing a closure capturing a list, three levels deep, in a record in a list
type Holder =
    | name: Str
    | run: Int -> Int

let recursive sum (xs: List(Int)) (t: Int) =
    match xs with
        | [] -> t
        | x :: rest -> sum(rest)(t + x)

let level1 (xs: List(Int)) =
    given (k: Int) -> k + sum(xs)(0)

let level2 (f: Int -> Int) =
    given (k: Int) -> f(k) * 2

let level3 (g: Int -> Int) =
    given (k: Int) -> g(k + 1)

let holder (n: Int) =
    Holder(name = "h" + Ashes.Text.fromInt(n), run = [n, n + 1, n + 2]
    |> level1
    |> level2
    |> level3)

let recursive build (n: Int) (acc: List(Holder)) =
    if n == 0
    then acc
    else build(n - 1)(holder(n) :: acc)

let recursive noise (n: Int) (acc: Int) =
    if n == 0
    then acc
    else noise(n - 1)(acc + Ashes.Text.byteLength(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz"))

let recursive apply (hs: List(Holder)) (t: Int) =
    match hs with
        | [] -> t
        | h :: rest -> apply(rest)(t + h.run(1) + Ashes.Text.byteLength(h.name))

let hs = build(200)([])

let spent = noise(1000)(0)

Ashes.IO.print(Ashes.Text.fromInt(apply(hs)(0)) + " " + Ashes.Text.fromInt(spent))
