// expect: 1:z 123:z1 123:z11234 8003 1 2893
// A loop carries a closure that came back through a generic identity beside a growing string and
// returns both in a pair at 0, 1, 2 and 2,000 iterations; the caller runs the closure after 1,000
// further allocations. Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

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

let recursive gs (i: Int) (a: Unit -> Str) (s: Str) =
    if i <= 0
    then (a, s)
    else
        let next =
            i % 5 + 2
            |> mk
            |> same
        in gs(i - 1)(next)(s + a(Unit))

let showS p =
    match p with
        | (x, s) -> x(Unit) + ":" + s

let f =
    1
    |> mk
    |> same

let s0 = gs(0)(f)("z")

let s1 = gs(1)(f)("z")

let s2 = gs(2)(f)("z")

let s9 = gs(2000)(f)("z")

let count =
    noise(Ashes.Text.byteLength(usedThunk(0)) + 995)

showS(s0) + " " + showS(s1) + " " + showS(s2) + " " + Ashes.Text.fromInt(s9
|> showS
|> Ashes.Text.length) + " " + f(Unit) + " " + Ashes.Text.fromInt(count) |> Ashes.IO.print
