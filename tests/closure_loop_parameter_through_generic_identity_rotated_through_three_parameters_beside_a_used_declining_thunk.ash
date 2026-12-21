// expect: used! 1/12/123|1234567/1/12|123456/1234567/1|12345/123456/1234567|1234/12345/123456|123123412345 2893
// A loop hands a counted closure that came back through a generic identity to the first of three
// closure parameters and rotates the others, reading all three each iteration; results read after
// 1,000 further allocations.
// Beside a used declining thunk, called once and printed first.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let recursive rev xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> rev(rest)(x :: acc)

let same x = x

let noise (k: Int) =
    []
    |> build(k)
    |> joinAll("")
    |> Ashes.Text.length

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (u: Unit) -> joinAll("")(xs))

let recursive go3 (i: Int) (a: Unit -> Str) (b: Unit -> Str) (c: Unit -> Str) (text: Str) =
    if i <= 0
    then text + a(Unit) + b(Unit) + c(Unit)
    else
        let next =
            i + 2
            |> mk
            |> same
        in go3(i - 1)(next)(a)(b)(text + a(Unit) + "/" + b(Unit) + "/" + c(Unit) + "|")

let out =
    go3(5)(1
    |> mk
    |> same)(2
    |> mk
    |> same)(3
    |> mk
    |> same)("")

let count = noise(1000)

out + " " + Ashes.Text.fromInt(count) |> Ashes.IO.print
