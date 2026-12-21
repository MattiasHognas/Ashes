// expect: 32 2893
// A loop whose only other parameters are integers carries counted closures that came back through a
// generic identity in two parameters; each iteration releases the one it drops.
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

let recursive go2 (i: Int) (a: Unit -> Str) (b: Unit -> Str) (acc: Int) =
    if i <= 0
    then
        acc + Ashes.Text.length(a(Unit))
    else
        let next =
            i % 7 + 2
            |> mk
            |> same
        in
            go2(i - 1)(next)(a)(acc + Ashes.Text.length(b(Unit)))

let start =
    1
    |> mk
    |> same

let second =
    2
    |> mk
    |> same

let total = go2(6)(start)(second)(0)

let count = noise(1000)

Ashes.Text.fromInt(total) + " " + Ashes.Text.fromInt(count + Ashes.Text.byteLength(usedThunk(0)) - 5) |> Ashes.IO.print
