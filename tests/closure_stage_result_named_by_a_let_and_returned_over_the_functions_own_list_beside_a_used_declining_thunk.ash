// expect: 1233 1233 2893
// A function binds the closure a curried call builds over its own list to a let and returns the
// let: the closure is copied onto the counted heap with a reference of its own, so the list is
// released when the function returns. Both results run after 1,000 further allocations. Beside a
// used declining thunk.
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
    (let xs = build(3)([])
    in
        let f = countOf(xs)
        in f)

let a = pick(true)

let b = pick(false)

let count =
    noise(Ashes.Text.byteLength(usedThunk(0)) + 995)

a(Unit) + " " + b(Unit) + " " + Ashes.Text.fromInt(count) |> Ashes.IO.print
