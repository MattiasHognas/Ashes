// expect: 123! 123 2893
// A counted closure a callee builds over a fresh list passes through a generic identity into a
// let that is passed to a higher-order function and called again after 1,000 further allocations.
// Beside an unused generic thunk that keeps the closure type out of counted data.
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

let apply (g: Unit -> Str) = g(Unit) + "!"

let probe (n: Int) =
    (let f =
        n
        |> mk
        |> same
    in
        let first = apply(f)
        in
            let count = noise(1000)
            in first + " " + f(Unit) + " " + Ashes.Text.fromInt(count))

3
|> probe
|> Ashes.IO.print
