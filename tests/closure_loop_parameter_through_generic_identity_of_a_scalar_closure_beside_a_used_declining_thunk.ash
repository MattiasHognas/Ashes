// expect: used! 1/12|28/1|21/28|14/21|714 2893
// A loop hands a closure over a scalar that came back through a generic identity to its next
// iteration and carries the earlier one in a second parameter; results read after 1,000 further
// allocations.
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

let mkScalar (n: Int) =
    given (u: Unit) -> Ashes.Text.fromInt(n * 7)

let recursive go2 (i: Int) (a: Unit -> Str) (b: Unit -> Str) (text: Str) =
    if i <= 0
    then text + a(Unit) + b(Unit)
    else
        let next =
            i
            |> mkScalar
            |> same
        in go2(i - 1)(next)(a)(text + a(Unit) + "/" + b(Unit) + "|")

let out =
    go2(4)(1
    |> mk
    |> same)(2
    |> mk
    |> same)("")

let count = noise(1000)

out + " " + Ashes.Text.fromInt(count) |> Ashes.IO.print
