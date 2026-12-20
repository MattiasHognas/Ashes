// expect: used! 12341234! 2893
// The declining helper is used: called once, its result printed before the rest.
// A callee's counted closure over fresh values, that the holder puts in a list and runs,
// is captured by a closure (the holder) the function returns, run after 1,000 further
// allocations.
// Beside a used generic thunk that keeps the holder in the arena: it holds an arena copy
// of the counted closure, whose code reads every capture as a view.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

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

let recursive runAll (u: Unit) fs =
    match fs with
        | [] -> ""
        | h :: rest -> h(u) + runAll(u)(rest)

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (u: Unit) -> joinAll("")(xs))

let wrap (n: Int) =
    (let f = mk(n)
    in
        given (u: Unit) -> runAll(u)([f, f]) + "!")

let w = wrap(4)

let count = noise(1000)

w(Unit) + " " + Ashes.Text.fromInt(count) |> Ashes.IO.print
