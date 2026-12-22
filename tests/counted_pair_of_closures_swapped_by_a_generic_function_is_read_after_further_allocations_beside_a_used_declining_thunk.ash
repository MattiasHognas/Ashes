// expect: used! 12345/1234 2893
// The same swap beside a used declining helper, called once, its result printed first.
// A counted pair of closures over fresh lists goes into a generic swap, whose arena pair holds
// the closures; the swapped pair is called after 1,000 further allocations.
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

let run2 p =
    match p with
        | (x, y) -> x(Unit) + "/" + y(Unit)

let fresh (n: Int) = (mk(n), mk(n + 1))

let swap p =
    match p with
        | (x, y) -> (y, x)

let same x = x

let noise (k: Int) =
    []
    |> build(k)
    |> joinAll("")
    |> Ashes.Text.length

let r =
    4
    |> fresh
    |> swap

let count = noise(1000)

usedThunk(Unit) + " " + run2(r) + " " + Ashes.Text.fromInt(count) |> Ashes.IO.print
