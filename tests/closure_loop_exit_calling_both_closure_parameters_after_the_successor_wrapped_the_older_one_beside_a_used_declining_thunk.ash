// expect: used! 121 123.12 123.12 112 2893
// A loop hands a closure that came back through a generic identity to its next iteration, wraps the
// older one in a fresh closure, and calls both at its exit; the caller's closures are run again
// after 1,000 further allocations.
let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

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

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive s6 (i: Int) (a: Unit -> Str) (b: Unit -> Str) =
    if i <= 0
    then b(Unit) + a(Unit)
    else
        let next =
            i % 5 + 1
            |> mk
            |> same
        in
            s6(i - 1)(next)(given (u: Unit) -> a(u) + ".")

let first =
    1
    |> mk
    |> same

let second =
    2
    |> mk
    |> same

let none = s6(0)(first)(second)

let two = s6(2)(first)(second)

let many = s6(200000)(first)(second)

let count = noise(1000)

usedThunk(Unit) + " " + none + " " + two + " " + many + " " + first(Unit) + second(Unit) + " " + Ashes.Text.fromInt(count) |> Ashes.IO.print
