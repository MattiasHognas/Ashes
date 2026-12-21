// expect: used! 1/12|12/1|123456/12|12/123456|1234/12|121234 2893
// A loop hands either a counted closure that came back through a generic identity or the older
// closure parameter to its next iteration, carrying the other in a second parameter; results read
// after 1,000 further allocations.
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

let recursive go2 (i: Int) (a: Unit -> Str) (b: Unit -> Str) (text: Str) =
    if i <= 0
    then text + a(Unit) + b(Unit)
    else
        let next =
            i + 2
            |> mk
            |> same
        in
            go2(i - 1)(if i % 2 == 0
            then next
            else b)(a)(text + a(Unit) + "/" + b(Unit) + "|")

let out =
    go2(5)(1
    |> mk
    |> same)(2
    |> mk
    |> same)("")

let count = noise(1000)

out + " " + Ashes.Text.fromInt(count) |> Ashes.IO.print
