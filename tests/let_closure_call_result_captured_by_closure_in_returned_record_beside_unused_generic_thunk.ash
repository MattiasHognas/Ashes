// expect: 1234! 2893
// A let bound to a counted closure a callee builds over a fresh list is captured by a closure
// stored in a record the function returns, run after 1,000 further allocations. Beside an unused
// generic thunk that keeps the closure type out of counted data.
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

type Held =
    | label: Str
    | run: Unit -> Str

let wrap (n: Int) =
    (let f = mk(n)
    in
        Held(label = "h", run = given (u: Unit) -> f(u) + "!"))

let w = wrap(4)

let count = noise(1000)

w.run(Unit) + " " + Ashes.Text.fromInt(count) |> Ashes.IO.print
