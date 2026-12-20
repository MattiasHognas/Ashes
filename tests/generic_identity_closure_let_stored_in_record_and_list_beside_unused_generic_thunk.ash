// expect: 1234 123 123 2893
// A counted closure a callee builds over a fresh list passes through a generic identity into a
// let that the function returns in a record and twice in a list; all run after 1,000 further
// allocations. Beside an unused generic thunk that keeps the closure type out of counted data.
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

let hold (n: Int) =
    (let f =
        n
        |> mk
        |> same
    in Held(label = "h", run = f))

let pack (n: Int) =
    (let f =
        n
        |> mk
        |> same
    in [f, f])

let held = hold(4)

let packed = pack(3)

let count = noise(1000)

let recursive runAll acc (xs: List(Unit -> Str)) =
    match xs with
        | [] -> acc
        | x :: rest -> runAll(acc + x(Unit) + " ")(rest)

held.run(Unit) + " " + runAll("")(packed) + Ashes.Text.fromInt(count) |> Ashes.IO.print
