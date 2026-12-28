// expect: 1/12 12/1 12/123 12/123! 112 2893
// A loop threads a pair of closures, building a fresh one each iteration, and a closure captures
// the pair the loop returns: the captured tuple is copied with the closures it holds, so the type
// stays admitted and each iteration's pair is released. Read after 1,000 further allocations.
// Beside a used declining thunk.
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

let run2 p =
    match p with
        | (x, y) -> x(Unit) + "/" + y(Unit)

let recursive tq (i: Int) (p: (Unit -> Str, Unit -> Str)) =
    if i <= 0
    then p
    else
        match p with
            | (x, _) ->
                tq(i - 1)((i % 4 + 1
                |> mk
                |> same, x))

let capturePair (p: (Unit -> Str, Unit -> Str)) =
    given (u: Unit) -> run2(p) + "!"

let f =
    1
    |> mk
    |> same

let g =
    2
    |> mk
    |> same

let q0 = tq(0)((f, g))

let q1 = tq(1)((f, g))

let q2 = tq(2)((f, g))

let q9 = tq(100000)((f, g))

let wrapped = capturePair(q9)

let count =
    noise(Ashes.Text.byteLength(usedThunk(0)) + 995)

run2(q0) + " " + run2(q1) + " " + run2(q2) + " " + wrapped(Unit) + " " + f(Unit) + g(Unit) + " " + Ashes.Text.fromInt(count) |> Ashes.IO.print
