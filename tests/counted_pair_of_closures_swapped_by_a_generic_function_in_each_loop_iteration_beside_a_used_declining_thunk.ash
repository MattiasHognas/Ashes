// expect: used! 123/12 2893
// The same loop beside a used declining helper, called once, its result printed first.
// Each of 100,000 iterations swaps a fresh counted pair of closures through a generic function
// and calls the swapped pair; the closures of every pair are released once called.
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

let flip (n: Int) =
    n
    |> fresh
    |> swap

let recursive loop (i: Int) (acc: Str) =
    if i <= 0
    then acc
    else
        i % 4 + 1
        |> flip
        |> run2
        |> loop(i - 1)

let count = noise(1000)

usedThunk(Unit) + " " + loop(100000)("") + " " + Ashes.Text.fromInt(count) |> Ashes.IO.print
