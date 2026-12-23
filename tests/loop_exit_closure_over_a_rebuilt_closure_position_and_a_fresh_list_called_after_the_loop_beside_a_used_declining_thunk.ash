// expect: 12345123456789101112,11234567891011,112345678910,1123456789,1234512345678,11234567,1123456,112345,123451234,1123,112,11,123452893used!
// A loop rebuilds its closure parameter each iteration and its exit is a closure over that parameter
// and a fresh list; the closure is called after the loop released the parameter, for 0 to 3 iterations.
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

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive exitPick (i: Int) (n: Int) (f: Unit -> Str) =
    if i == 0
    then
        let xs = build(n)([])
        in
            given (u: Unit) ->
                joinAll(f(Unit))(xs)
    else
        exitPick(i - 1)(n)(if i % 2 == 0
        then
            let zs = build(1)([])
            in
                given (u: Unit) -> joinAll("y")(zs)
        else
            let ys = build(i)([])
            in
                given (u: Unit) -> joinAll("")(ys))

let mkc (n: Int) =
    (let xs = build(n)([])
    in
        given (u: Unit) -> joinAll("")(xs))

let p0 = mkc(5)

let recursive exits (i: Int) (acc: Str) =
    if i == 0
    then acc
    else exits(i - 1)(acc + exitPick(i % 4)(i)(p0)(Unit) + ",")

let z = noise(1000)

Ashes.IO.print(exits(12)("") + p0(Unit) + Ashes.Text.fromInt(z) + usedThunk(0))
