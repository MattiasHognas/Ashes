// expect: 12 1 12 2893
// A loop that runs no iteration returns one of two closure arguments its caller still holds,
// chosen by a condition; all are run after 1,000 further allocations. Beside a used declining
// thunk.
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

let recursive go2 (i: Int) (a: Unit -> Str) (b: Unit -> Str) =
    if i <= 0
    then
        if Ashes.Text.length(b(Unit)) > 1
        then b
        else a
    else
        let next =
            i + 2
            |> mk
            |> same
        in go2(i - 1)(next)(a)

let first =
    1
    |> mk
    |> same

let second =
    2
    |> mk
    |> same

let z = go2(0)(second)(first)

let count =
    noise(Ashes.Text.byteLength(usedThunk(0)) + 995)

z(Unit) + " " + first(Unit) + " " + second(Unit) + " " + Ashes.Text.fromInt(count) |> Ashes.IO.print
