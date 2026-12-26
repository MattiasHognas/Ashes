// expect: 12/M 2893
// A top-level pair holds a counted closure over a released list beside a closure literal; the
// pair is taken apart and both closures are called after 1,000 further allocations.
// Beside a used declining thunk.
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

let run2 p =
    match p with
        | (x, y) -> x(Unit) + "/" + y(Unit)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let q =
    (mk(2), given (u: Unit) -> "M")

let count =
    noise(Ashes.Text.byteLength(usedThunk(0)) + 995)

run2(q) + " " + Ashes.Text.fromInt(count) |> Ashes.IO.print
