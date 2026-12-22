// expect: 12 1 12 2893
// A function that owns a closure of its own returns a top-level closure it captures instead; the
// top level still holds that closure and runs both after 1,000 further allocations. Beside a used
// declining thunk.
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

let first =
    1
    |> mk
    |> same

let second =
    2
    |> mk
    |> same

let pickTop (c: Int) =
    (let t =
        7
        |> mk
        |> same
    in
        if c > 0
        then t
        else second)

let z = pickTop(0)

let count =
    noise(Ashes.Text.byteLength(usedThunk(0)) + 995)

z(Unit) + " " + first(Unit) + " " + second(Unit) + " " + Ashes.Text.fromInt(count) |> Ashes.IO.print
