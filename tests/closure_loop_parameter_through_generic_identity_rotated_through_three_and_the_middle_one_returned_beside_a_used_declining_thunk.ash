// expect: 1234567 2893
// A loop rotates counted closures that came back through a generic identity through three parameters,
// every third iteration without a new one, and returns the middle one, run after 1,000 further
// allocations.
// Beside a used declining thunk.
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

let recursive go3 (i: Int) (a: Unit -> Str) (b: Unit -> Str) (c: Unit -> Str) =
    if i <= 0
    then b
    else
        if i % 3 == 0
        then go3(i - 1)(c)(a)(b)
        else
            let next =
                i + 2
                |> mk
                |> same
            in go3(i - 1)(next)(c)(a)

let kept =
    3
    |> mk
    |> same
    |> go3(7)(1
    |> mk
    |> same)(2
    |> mk
    |> same)

let count = noise(1000)

kept(Unit) + " " + Ashes.Text.fromInt(count + Ashes.Text.byteLength(usedThunk(0)) - 5) |> Ashes.IO.print
