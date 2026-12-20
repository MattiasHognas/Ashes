// expect: 1x2x3x4x! 2893
// A counted closure a callee builds over a fresh list passes through a generic identity into a let
// a returned closure captures; the returned closure holds an arena copy of it running its twin and
// runs after 1,000 further allocations.
// The captured closure maps its list, a callee that may reuse it in place. Beside an unused generic thunk.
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
        given (u: Unit) ->
            xs
            |> Ashes.Collection.List.map(given (s) -> s + "x")
            |> joinAll(""))

let wrap (n: Int) =
    (let f =
        n
        |> mk
        |> same
    in
        given (u: Unit) -> f(u) + "!")

let w = wrap(4)

let count = noise(1000)

w(Unit) + " " + Ashes.Text.fromInt(count) |> Ashes.IO.print
