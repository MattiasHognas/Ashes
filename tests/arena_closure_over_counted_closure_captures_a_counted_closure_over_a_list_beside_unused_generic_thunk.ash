// expect: 1234-! 2893
// A callee's counted closure over fresh values, itself over a counted closure over a list,
// is captured by a closure (the holder) the function returns, run after 1,000 further
// allocations.
// Beside an unused generic thunk that keeps the holder in the arena: it holds an arena copy
// of the counted closure, whose code reads every capture as a view.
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

let noise (k: Int) =
    []
    |> build(k)
    |> joinAll("")
    |> Ashes.Text.length

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (u: Unit) -> joinAll("")(xs))

let mk2 (n: Int) =
    (let g = mk(n)
    in
        given (u: Unit) -> g(u) + "-")

let wrap (n: Int) =
    (let f = mk2(n)
    in
        given (u: Unit) -> f(u) + "!")

let w = wrap(4)

let count = noise(1000)

w(Unit) + " " + Ashes.Text.fromInt(count) |> Ashes.IO.print
