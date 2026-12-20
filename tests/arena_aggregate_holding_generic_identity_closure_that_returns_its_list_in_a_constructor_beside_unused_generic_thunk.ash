// expect: 1234 12 123 12 2893
// A function returns an arena record and an arena list holding counted closures a callee built over
// fresh lists and handed through a generic identity; the aggregate gets arena copies running the
// closures' twins and the closures are released. Read after 1,000 further allocations.
// The closure returns its list in a constructor cell. Beside an unused generic thunk.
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
        given (u: Unit) -> Some(xs))

type Held =
    | label: Str
    | run: Unit -> Maybe(List(Str))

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
    in
        let g =
            n + 1
            |> mk
            |> same
        in [f, g, f])

let held = hold(4)

let packed = pack(2)

let count = noise(1000)

let use (x: Unit -> Maybe(List(Str))) =
    match x(Unit) with
        | Some(ys) -> joinAll("")(ys)
        | None -> "none"

let recursive runAll acc (xs: List(Unit -> Maybe(List(Str)))) =
    match xs with
        | [] -> acc
        | x :: rest -> runAll(acc + use(x) + " ")(rest)

use(held.run) + " " + runAll("")(packed) + Ashes.Text.fromInt(count) |> Ashes.IO.print
