// expect: 123 1234 2893
// Two counted closures a callee builds over fresh lists pass through a generic identity into two
// lets; a branch returns one, the other is released at the end of the scope, and both returned
// closures run after 1,000 further allocations. Beside an unused generic thunk that keeps the
// closure type out of counted data.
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

let pick (b: Bool) =
    (let f =
        3
        |> mk
        |> same
    in
        let g =
            4
            |> mk
            |> same
        in
            if b
            then f
            else g)

let a = pick(true)

let b = pick(false)

let count = noise(1000)

a(Unit) + " " + b(Unit) + " " + Ashes.Text.fromInt(count) |> Ashes.IO.print
