// expect: 123 1234 2893
// A function keeps two counted closures handed through a generic identity in owned slots and
// returns one by a branch; the other is released behind it. Both results run after 1,000 further
// allocations.
// A third closure is kept and never returned. Beside an unused generic thunk.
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

let countOf xs =
    given (u: Unit) ->
        joinAll("")(xs) + Ashes.Text.fromInt(Ashes.Collection.List.length(xs))

let pick (b: Bool) =
    (let f =
        3
        |> mk
        |> same
    in
        let g =
            4
            |> mk
            |> same
        in
            let h =
                5
                |> mk
                |> same
            in
                if b
                then f
                else g)

let a = pick(true)

let b = pick(false)

let count = noise(1000)

a(Unit) + " " + b(Unit) + " " + Ashes.Text.fromInt(count) |> Ashes.IO.print
