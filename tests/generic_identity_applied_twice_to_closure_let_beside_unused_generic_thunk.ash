// expect: 12345 123 2893
// A counted closure a callee builds over a fresh list passes through a generic identity applied
// twice, into a let that is returned and run after 1,000 further allocations, and into one called
// at once. Beside an unused generic thunk that keeps the closure type out of counted data.
let thunk f x =
    given (_u) -> f(x)

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (u: Unit) -> joinAll("")(xs))

let same x = x

let noise (k: Int) =
    []
    |> build(k)
    |> joinAll("")
    |> Ashes.Text.length

let keep (n: Int) =
    (let f =
        n
        |> mk
        |> same
        |> same
    in f)

let probe (n: Int) =
    (let f =
        n
        |> mk
        |> same
        |> same
    in f(Unit))

let g = keep(5)

let count = noise(1000)

g(Unit) + " " + probe(3) + " " + Ashes.Text.fromInt(count) |> Ashes.IO.print
