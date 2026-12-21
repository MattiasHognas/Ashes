// expect: 1+234! 2893
// A callee's counted closure over fresh values, whose body rebuilds the head cell of its list,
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

let bump xs =
    match xs with
        | [] -> []
        | x :: rest -> x + "+" :: rest

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (u: Unit) ->
            xs
            |> bump
            |> joinAll(""))

let wrap (n: Int) =
    (let f = mk(n)
    in
        given (u: Unit) -> f(u) + "!")

let w = wrap(4)

let count = noise(1000)

w(Unit) + " " + Ashes.Text.fromInt(count) |> Ashes.IO.print
