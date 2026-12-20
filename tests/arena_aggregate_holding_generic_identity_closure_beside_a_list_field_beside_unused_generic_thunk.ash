// expect: 12312123 2893
// A function returns an arena record and an arena list holding counted closures a callee built over
// fresh lists and handed through a generic identity; the aggregate gets arena copies running the
// closures' twins and the closures are released. Read after 1,000 further allocations.
// A tuple holds the closure twice beside a fresh list (left as it was). Beside an unused generic thunk.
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
        given (u: Unit) -> joinAll("")(xs))

let both (n: Int) =
    (let ys = build(2)([])
    in
        let f =
            n
            |> mk
            |> same
        in (f, ys, f))

let r = both(3)

let count = noise(1000)

match r with
    | (f, ys, g) -> f(Unit) + joinAll("")(ys) + g(Unit) + " " + Ashes.Text.fromInt(count) |> Ashes.IO.print
